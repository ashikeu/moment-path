import 'dart:io';

import 'package:drift/native.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:moment_path/data/local/app_database.dart';
import 'package:moment_path/data/local/dao/outbox_dao.dart';
import 'package:moment_path/features/moments/data/moment_dao.dart';
import 'package:moment_path/features/moments/data/moment_media_store.dart';
import 'package:moment_path/features/moments/domain/moment.dart';
import 'package:moment_path/features/moments/service/moment_refresh_service.dart';

import '../../support/moment_test_doubles.dart';

/// Tests for asking the server what it knows about this device's Moments.
///
/// **The two rules worth reading first are both about restraint.** A refresh writes only onto rows
/// that are already synced, because a row the outbox is still working on belongs to the outbox; and
/// it never deletes anything because the server did not mention it, because the server answers with
/// the newest hundred and silence about the hundred-and-first is not a deletion. The second is the
/// most destructive mistake available in this feature, so it has a test of its own that would fail
/// loudly rather than a comment that would not.
void main() {
  late AppDatabase database;
  late MomentDao dao;
  late StubMomentsApi api;
  late Directory mediaRoot;
  late MomentMediaStore media;
  late MomentRefreshService service;

  final capturedAt = DateTime.utc(2026, 12, 14, 9);
  final syncedAt = DateTime.utc(2026, 12, 14, 9, 1);
  final refreshedAt = DateTime.utc(2026, 12, 15, 8);

  setUp(() async {
    database = AppDatabase(NativeDatabase.memory());
    dao = MomentDao(database, OutboxDao(database));
    api = StubMomentsApi();
    mediaRoot = await Directory.systemTemp.createTemp('moment-refresh-test');
    media = MomentMediaStore(mediaRoot);

    service = MomentRefreshService(api, dao, media, clock: () => refreshedAt);
  });

  tearDown(() async {
    await database.close();

    if (mediaRoot.existsSync()) {
      await mediaRoot.delete(recursive: true);
    }
  });

  /// A Moment on this device, captured and queued.
  Future<void> capture({
    String id = 'm-1',
    String? text = 'A quiet afternoon.',
    MomentMediaKind? mediaKind,
    String? mediaPath,
    int? byteSize,
    Duration? duration,
    MomentVisibility visibility = MomentVisibility.onlyMe,
  }) {
    return dao.enqueueCapture(
      clientMomentId: id,
      capturedAt: capturedAt,
      latitude: 23.8103,
      longitude: 90.4125,
      accuracyMeters: 8,
      isMocked: false,
      visibility: visibility,
      now: capturedAt,
      text: text,
      mediaKind: mediaKind,
      mediaPath: mediaPath,
      mediaByteSize: byteSize,
      mediaDuration: duration,
    );
  }

  /// The same Moment, confirmed by the server, which is the only state a refresh touches.
  Future<void> captureAndSync({
    String id = 'm-1',
    String? text = 'A quiet afternoon.',
    MomentMediaKind? mediaKind,
    String? mediaPath,
    int? byteSize,
    Duration? duration,
    MomentVisibility visibility = MomentVisibility.onlyMe,
    PublicPoint? publicPoint,
  }) async {
    await capture(
      id: id,
      text: text,
      mediaKind: mediaKind,
      mediaPath: mediaPath,
      byteSize: byteSize,
      duration: duration,
      visibility: visibility,
    );

    await dao.markSynced(
      clientMomentId: id,
      syncedAt: syncedAt,
      mediaByteSize: byteSize,
      mediaDuration: duration,
      publicPoint: publicPoint,
    );
  }

  Future<File> writeMediaFile(String name) async {
    final file = File('${mediaRoot.path}${Platform.pathSeparator}$name');

    await file.writeAsBytes(List<int>.filled(64, 7));

    return file;
  }

  group('the gap this closes', () {
    test('a published point the device was never told about is written down', () async {
      // **The whole reason this exists** (part 7's owed item). The point is
      // HMAC(serverSecret, locationId) and the key is not on the phone (D-73), so a Moment whose
      // place published after the last confirmation had no point and no way to get one.
      await captureAndSync();

      api.listResult = [
        testMoment(
          publicPoint: PublicPoint(
            latitude: 23.812,
            longitude: 90.418,
            radiusMeters: 1080,
            publishedAt: DateTime.utc(2026, 12, 14, 12),
          ),
        ),
      ];

      final report = await service.refresh();

      final row = await dao.find('m-1');

      expect(row!.publicLatitude, 23.812);
      expect(row.publicLongitude, 90.418);
      expect(row.publicPublishedAt, DateTime.utc(2026, 12, 14, 12));
      expect(report.reconciled, 1);
    });

    test('a point the row already holds is never erased by a later silence', () async {
      // A place publishes once and never un-publishes (D-73), so "the server did not mention one"
      // means this place has never published - not that it stopped. Writing null here would be the
      // app forgetting a disclosure that still stands, which is the rule `applyServerState` was
      // written around and which this is the second caller to depend on.
      await captureAndSync(
        publicPoint: PublicPoint(
          latitude: 23.812,
          longitude: 90.418,
          radiusMeters: 1080,
          publishedAt: DateTime.utc(2026, 12, 14, 12),
        ),
      );

      api.listResult = [testMoment()];

      await service.refresh();

      final row = await dao.find('m-1');

      expect(row!.publicLatitude, 23.812);
      expect(row.publicPublishedAt, DateTime.utc(2026, 12, 14, 12));
    });

    test('the page asked for is the most the server will name at once', () async {
      await service.refresh();

      expect(api.listCalls, [MomentRefreshService.pageSize]);
    });
  });

  group('what it refuses to touch', () {
    test('a queued Moment is left to the outbox, even when the server names it', () async {
      // The server having it means the upload landed and its confirmation was lost. The outbox's
      // own retry resolves that idempotently (D-66) *and* clears the queue entry, which this
      // cannot - so two writers to one row's delivery state is a bug waiting for a bad connection.
      await capture();

      api.listResult = [testMoment(text: 'Edited elsewhere.')];

      final report = await service.refresh();

      final row = await dao.find('m-1');

      expect(row!.isQueued, isTrue);
      expect(row.syncedAt, isNull);
      expect(row.momentText, 'A quiet afternoon.');
      expect(report.leftToTheOutbox, 1);
      expect(report.reconciled, 0);
    });

    test('a refused Moment keeps its refusal and its text', () async {
      // The user has an action pending on it - delete something at the place, or keep it as text
      // alone - and a refresh that cleared the code would take the explanation away mid-decision.
      await capture();
      await dao.markRefused(clientMomentId: 'm-1', code: 'rewarded_ad_required');

      api.listResult = [testMoment(text: 'Edited elsewhere.')];

      final report = await service.refresh();

      final row = await dao.find('m-1');

      expect(row!.serverRefusalCode, 'rewarded_ad_required');
      expect(row.momentText, 'A quiet afternoon.');
      expect(report.leftToTheOutbox, 1);
    });

    test('a row the server did not mention is kept exactly as it was', () async {
      // **The most destructive mistake available here, and the test that would catch it.** The
      // list answers with the newest hundred, so absence is overwhelmingly "older than the
      // hundredth Moment" rather than "deleted" - and a sync that read silence as a deletion would
      // delete the rest of the Moments of anybody who has more than a hundred.
      await captureAndSync(id: 'kept', text: 'Still here.');

      api.listResult = const [];

      final report = await service.refresh();

      final row = await dao.find('kept');

      expect(row, isNotNull);
      expect(row!.momentText, 'Still here.');
      expect(row.syncedAt, syncedAt);
      expect(report.reconciled, 0);
    });

    test('a Moment the server knows and this device does not is counted, not inserted', () async {
      // Usually the other phone's capture. Showing it would be the better product (I-40) and is a
      // decision with its own consequences - what the map groups, what the outbox watches, what
      // "unsynced" means - rather than a line of code.
      api.listResult = [testMoment(clientMomentId: 'from-another-phone')];

      final report = await service.refresh();

      expect(await dao.find('from-another-phone'), isNull);
      expect(report.notOnThisDevice, 1);
      expect(report.reconciled, 0);
    });
  });

  group('what it brings up to date', () {
    test('a caption edited on another device arrives, and one deleted there goes', () async {
      await captureAndSync(id: 'edited', text: 'The old caption.');
      await captureAndSync(id: 'cleared', text: 'Also old.');

      api.listResult = [
        testMoment(clientMomentId: 'edited', text: 'The new caption.'),
        testMoment(clientMomentId: 'cleared'),
      ];

      await service.refresh();

      expect((await dao.find('edited'))!.momentText, 'The new caption.');

      // Null rather than left alone: a caption its owner deleted has to come back as absent, which
      // is the rule every field here follows except the published point.
      expect((await dao.find('cleared'))!.momentText, isNull);
      expect((await dao.find('cleared'))!.textGraphemeLength, 0);
    });

    test('a visibility changed on another device arrives', () async {
      await captureAndSync(visibility: MomentVisibility.onlyMe);

      api.listResult = [testMoment(visibility: MomentVisibility.public)];

      await service.refresh();

      expect((await dao.find('m-1'))!.visibility, MomentVisibility.public);
    });

    test('the refresh is the new confirmation time', () async {
      await captureAndSync();

      api.listResult = [testMoment()];

      await service.refresh();

      expect((await dao.find('m-1'))!.syncedAt, refreshedAt);
    });
  });

  group('the file on disk', () {
    test('a local copy of the same file is kept', () async {
      // The ordinary case, and the one that must not cost a download: the figures compared are the
      // server's own numbers from the last confirmation, so matching means the server still holds
      // the file this row was told about.
      final file = await writeMediaFile('same.jpg');

      await captureAndSync(
        mediaKind: MomentMediaKind.photo,
        mediaPath: file.path,
        byteSize: 2048,
      );

      api.listResult = [testMoment(mediaKind: MomentMediaKind.photo, mediaByteSize: 2048)];

      await service.refresh();

      expect((await dao.find('m-1'))!.mediaPath, file.path);
      expect(file.existsSync(), isTrue);
    });

    test('a file replaced on another device is dropped rather than shown', () async {
      // **The case this part would otherwise have created.** Writing the server's new size onto a
      // row whose path still points at the old photograph gives a viewer every reason to show the
      // wrong picture confidently. Nothing is lost: the server holds the current file and the
      // viewer already knows how to fetch bytes for a row that has none.
      final file = await writeMediaFile('old.jpg');

      await captureAndSync(
        mediaKind: MomentMediaKind.photo,
        mediaPath: file.path,
        byteSize: 2048,
      );

      api.listResult = [testMoment(mediaKind: MomentMediaKind.photo, mediaByteSize: 9999)];

      await service.refresh();

      final row = await dao.find('m-1');

      expect(row!.mediaPath, isNull);
      expect(row.mediaByteSize, 9999);
      expect(file.existsSync(), isFalse);
    });

    test('a file removed on another device takes the local copy with it', () async {
      final file = await writeMediaFile('removed.jpg');

      await captureAndSync(
        mediaKind: MomentMediaKind.photo,
        mediaPath: file.path,
        byteSize: 2048,
      );

      api.listResult = [testMoment(text: 'Only words now.')];

      await service.refresh();

      final row = await dao.find('m-1');

      expect(row!.mediaPath, isNull);
      expect(row.mediaKind, isNull);
      expect(file.existsSync(), isFalse);
    });

    test('a file added on another device is recorded without inventing a path', () async {
      // The row says there is a photograph and says nothing about where it is, which is exactly
      // the state the viewer fetches from the account - the same state a restored backup leaves.
      await captureAndSync(text: 'Words only.');

      api.listResult = [testMoment(mediaKind: MomentMediaKind.photo, mediaByteSize: 4096)];

      await service.refresh();

      final row = await dao.find('m-1');

      expect(row!.mediaKind, MomentMediaKind.photo);
      expect(row.mediaByteSize, 4096);
      expect(row.mediaPath, isNull);
    });

    test('a video whose length differs is a different video', () async {
      // Kind and size can both match while the file is not the same one. Duration is the third
      // figure, and the only one that separates two clips of equal weight.
      final file = await writeMediaFile('clip.mp4');

      await captureAndSync(
        mediaKind: MomentMediaKind.video,
        mediaPath: file.path,
        byteSize: 2048,
        duration: const Duration(seconds: 9),
      );

      api.listResult = [
        testMoment(
          mediaKind: MomentMediaKind.video,
          mediaByteSize: 2048,
          mediaDuration: const Duration(seconds: 12),
        ),
      ];

      await service.refresh();

      expect((await dao.find('m-1'))!.mediaPath, isNull);
      expect(file.existsSync(), isFalse);
    });
  });

  group('what the report says', () {
    test('a full answer means there are probably older Moments it never asked about', () async {
      // The honest limit of one page, surfaced rather than hidden. Pagination is owed once, for the
      // feed (FD-02), and walking this list by capture time would be the second mechanism.
      api.listResult = [
        for (var index = 0; index < MomentRefreshService.pageSize; index++)
          testMoment(clientMomentId: 'server-$index'),
      ];

      final report = await service.refresh();

      expect(report.serverListed, MomentRefreshService.pageSize);
      expect(report.olderMomentsNotAskedAbout, isTrue);
    });

    test('a short answer means the account has been seen whole', () async {
      api.listResult = [testMoment()];

      final report = await service.refresh();

      expect(report.olderMomentsNotAskedAbout, isFalse);
    });

    test('an empty account changes nothing and says so', () async {
      final report = await service.refresh();

      expect(report.serverListed, 0);
      expect(report.reconciled, 0);
    });

    test('a failure is thrown rather than reported as an empty account', () async {
      // The two are not the same statement, and the difference is the whole of what the panel does
      // with it: no connection leaves the rows as correct as they were, while an empty account
      // would mean every row on this device is unknown to the server.
      await captureAndSync();

      api.listFailure = StateError('no connection');

      await expectLater(service.refresh(), throwsA(isA<StateError>()));

      expect((await dao.find('m-1'))!.syncedAt, syncedAt);
    });
  });
}
