import 'dart:io';

import 'package:drift/drift.dart' show Value;
import 'package:drift/native.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:moment_path/core/network/api_failure.dart';
import 'package:moment_path/core/privacy/published_coordinate.dart';
import 'package:moment_path/data/local/app_database.dart';
import 'package:moment_path/data/local/dao/outbox_dao.dart';
import 'package:moment_path/features/moments/data/moment_dao.dart';
import 'package:moment_path/features/moments/data/moment_media_store.dart';
import 'package:moment_path/features/moments/data/moments_api.dart';
import 'package:moment_path/features/moments/domain/moment.dart';
import 'package:moment_path/features/moments/domain/moment_draft.dart';
import 'package:moment_path/features/moments/domain/moment_limits.dart';
import 'package:moment_path/features/moments/service/moment_edit_service.dart';
import 'package:moment_path/features/tracking/domain/location_fix.dart';

import '../../support/moment_test_doubles.dart';

/// Tests for the edit path.
///
/// Three properties carry most of the weight here, and none of them is about the happy path:
///
/// * **D-52 is applied before anything is sent**, with the server's own codes, so a screen cannot
///   tell a locally refused edit from a server-refused one and the two explanations cannot drift.
/// * **The local row ends up as the server describes it**, nulls included. A removed caption that
///   stays on the row is a Moment still showing words its owner deleted.
/// * **No file is left pointing nowhere, and none is deleted before the row is written.** The
///   ordering is D-63's, for the reason D-63 gives.
void main() {
  const momentLatitude = 23.8103;
  const momentLongitude = 90.4125;

  late Directory mediaRoot;
  late Directory cameraRoot;
  late AppDatabase database;
  late MomentDao dao;
  late MomentMediaStore mediaStore;
  late StubMomentsApi api;
  late MomentEditService service;

  final editedAt = DateTime.utc(2026, 12, 12, 11);

  /// A fix at the Moment itself, which is the only place an edit is allowed from (D-52).
  LocationFix here({double accuracyMeters = 8}) => LocationFix(
        recordedAt: DateTime.utc(2026, 12, 12, 11),
        latitude: momentLatitude,
        longitude: momentLongitude,
        accuracyMeters: accuracyMeters,
      );

  /// A fix 5 km away, which is a long walk and not a rounding error.
  LocationFix farAway() => LocationFix(
        recordedAt: DateTime.utc(2026, 12, 12, 11),
        latitude: momentLatitude + 5000 / 111320,
        longitude: momentLongitude,
        accuracyMeters: 8,
      );

  setUp(() {
    mediaRoot = Directory.systemTemp.createTempSync('edit_service_media');
    cameraRoot = Directory.systemTemp.createTempSync('edit_service_camera');
    database = AppDatabase(NativeDatabase.memory());
    dao = MomentDao(database, OutboxDao(database));
    mediaStore = MomentMediaStore(mediaRoot);
    api = StubMomentsApi();
    service = MomentEditService(api, dao, mediaStore, clock: () => editedAt);
  });

  tearDown(() async {
    await database.close();

    for (final directory in [mediaRoot, cameraRoot]) {
      try {
        if (directory.existsSync()) {
          directory.deleteSync(recursive: true);
        }
      } on FileSystemException {
        // The operating system owns the temporary directory.
      }
    }
  });

  /// Puts a row on the device, the way a confirmed capture would have left it.
  Future<void> seed({
    String id = 'm-1',
    String? text = 'As it was',
    MomentMediaKind? mediaKind,
    String? mediaPath,
    MomentVisibility visibility = MomentVisibility.onlyMe,
  }) async {
    await database.into(database.capturedMoments).insert(
          CapturedMomentsCompanion.insert(
            clientMomentId: id,
            capturedAt: DateTime.utc(2026, 12, 12, 10),
            latitude: momentLatitude,
            longitude: momentLongitude,
            accuracyMeters: 8,
            visibility: visibility,
            momentText: Value(text),
            mediaKind: Value(mediaKind),
            mediaPath: Value(mediaPath),
            isQueued: const Value(false),
            syncedAt: Value(DateTime.utc(2026, 12, 12, 10, 1)),
            createdAt: DateTime.utc(2026, 12, 12, 10),
          ),
        );
  }

  /// A file where the camera would have left one.
  String cameraFile(String name, {int bytes = 2048}) {
    final file = File('${cameraRoot.path}${Platform.pathSeparator}$name');

    file.writeAsBytesSync(List<int>.filled(bytes, 7));

    return file.path;
  }

  /// A file the app already owns, under the Moment's own deterministic name.
  Future<String> ownedFile(String id, MomentMediaKind kind) =>
      mediaStore.adopt(
        sourcePath: cameraFile('from_camera_${kind.fileExtension}'),
        clientMomentId: id,
        kind: kind,
      );

  Future<CapturedMoment> row([String id = 'm-1']) async =>
      (await dao.find(id))!;

  group('rewriting the caption', () {
    test('is sent with the current fix and stored as the server returned it', () async {
      await seed();
      api.momentResult = testMoment(text: 'Corrected.');

      final result = await service.editText(
        clientMomentId: 'm-1',
        momentLatitude: momentLatitude,
        momentLongitude: momentLongitude,
        fix: here(),
        text: 'Corrected.',
      );

      expect(result, isA<MomentEditApplied>());
      expect(api.editCalls, ['editText']);
      expect(api.sentFix?.latitude, momentLatitude);

      final stored = await row();

      expect(stored.momentText, 'Corrected.');
      expect(stored.syncedAt, editedAt);
      expect(stored.isQueued, isFalse);
    });

    test('is normalised before it is sent, not after', () async {
      await seed();
      api.momentResult = testMoment(text: 'Trailing space');

      await service.editText(
        clientMomentId: 'm-1',
        momentLatitude: momentLatitude,
        momentLongitude: momentLongitude,
        fix: here(),
        text: '  Trailing space  ',
      );

      // The server normalises too, and its answer is authoritative. Sending the normalised form
      // means the count the user was shown is the count the limit was applied to.
      expect(api.sentText, 'Trailing space');
    });

    test('is refused from somewhere else, without being sent', () async {
      await seed();

      final result = await service.editText(
        clientMomentId: 'm-1',
        momentLatitude: momentLatitude,
        momentLongitude: momentLongitude,
        fix: farAway(),
        text: 'Rewriting history',
      );

      // The code is the server's own (D-66), so this refusal and one the server produced are the
      // same thing to a screen. That is what stops two explanations of one rule drifting apart.
      expect(
        result,
        isA<MomentEditRefused>().having(
          (refused) => refused.refusal,
          'refusal',
          MomentRefusal.outsideMomentRadius,
        ),
      );
      expect(api.editCalls, isEmpty);

      // And the row is untouched, which is the part that matters: a refused edit must not look
      // half-applied.
      expect((await row()).momentText, 'As it was');
    });

    test('is refused with no fix at all, as a location problem rather than a place problem',
        () async {
      await seed();

      final result = await service.editText(
        clientMomentId: 'm-1',
        momentLatitude: momentLatitude,
        momentLongitude: momentLongitude,
        fix: null,
        text: 'Anywhere',
      );

      expect(
        result,
        isA<MomentEditRefused>().having(
          (refused) => refused.refusal,
          'refusal',
          MomentRefusal.currentLocationUnknown,
        ),
      );
      expect(api.editCalls, isEmpty);
    });

    test('is refused on a fix too vague to prove presence, even standing on the spot', () async {
      await seed();

      final result = await service.editText(
        clientMomentId: 'm-1',
        momentLatitude: momentLatitude,
        momentLongitude: momentLongitude,
        fix: here(accuracyMeters: 400),
        text: 'Standing right here, allegedly',
      );

      expect(
        result,
        isA<MomentEditRefused>().having(
          (refused) => refused.refusal,
          'refusal',
          MomentRefusal.currentLocationUnknown,
        ),
      );
      expect(api.editCalls, isEmpty);
    });

    test('over the limit is rejected by the device before the upload', () async {
      await seed();

      final result = await service.editText(
        clientMomentId: 'm-1',
        momentLatitude: momentLatitude,
        momentLongitude: momentLongitude,
        fix: here(),
        text: 'a' * (MomentLimits.maxTextGraphemes + 1),
      );

      expect(
        result,
        isA<MomentEditRejected>().having(
          (rejected) => rejected.problem,
          'problem',
          MomentDraftProblem.textTooLong,
        ),
      );
      expect(api.editCalls, isEmpty);
    });
  });

  group('removing the caption', () {
    test('needs no fix, and clears the column rather than leaving it', () async {
      await seed(text: 'Regretted immediately');
      api.momentResult = testMoment(mediaKind: MomentMediaKind.photo);

      final result = await service.removeText('m-1');

      expect(result, isA<MomentEditApplied>());

      // The null is the whole point. A column left alone by an "only write what changed" update
      // is how a Moment keeps showing a caption its owner deleted.
      expect((await row()).momentText, isNull);
      expect((await row()).textGraphemeLength, 0);
    });
  });

  group('changing who can see it', () {
    test('is applied from anywhere, because the freeze protects the record and not the choice',
        () async {
      await seed();
      api.momentResult = testMoment(
        text: 'As it was',
        visibility: MomentVisibility.public,
      );

      final result = await service.changeVisibility(
        clientMomentId: 'm-1',
        visibility: MomentVisibility.public,
      );

      expect(result, isA<MomentEditApplied>());
      expect(api.sentVisibility, MomentVisibility.public);
      expect((await row()).visibility, MomentVisibility.public);
    });

    test('making a Moment public records what Globe published about its place', () async {
      // **The other of the two frames in which the device can learn this** (the first is the
      // upload's own answer). Making a Moment public is the moment its place publishes, so this
      // response carries the point for the first time - and dropping it here would leave the map
      // silent about a place the user has just put on Globe.
      await seed();

      api.momentResult = testMoment(
        text: 'As it was',
        visibility: MomentVisibility.public,
        publicPoint: PublicPoint(
          latitude: 23.8145,
          longitude: 90.4100,
          radiusMeters: PublishedCoordinate.maxErrorMeters,
          publishedAt: DateTime.utc(2026, 12, 13, 8),
        ),
      );

      await service.changeVisibility(
        clientMomentId: 'm-1',
        visibility: MomentVisibility.public,
      );

      final stored = await row();

      expect(stored.publicLatitude, 23.8145);
      expect(stored.publicPublishedAt, DateTime.utc(2026, 12, 13, 8));
    });

    test('taking it private again keeps the published point, because the place keeps it',
        () async {
      // D-73 through the edit path: the response to a withdrawal carries the point that still
      // stands, and `applyServerState` writes nulls everywhere else - so this is the field that had
      // to be excepted from that rule, and this is the test that would catch it not being.
      await seed(visibility: MomentVisibility.public);

      api.momentResult = testMoment(
        text: 'As it was',
        visibility: MomentVisibility.public,
        publicPoint: PublicPoint(
          latitude: 23.8145,
          longitude: 90.4100,
          radiusMeters: PublishedCoordinate.maxErrorMeters,
          publishedAt: DateTime.utc(2026, 12, 13, 8),
        ),
      );

      await service.changeVisibility(
        clientMomentId: 'm-1',
        visibility: MomentVisibility.public,
      );

      // The withdrawal, answered without a point - which is not what the server does, and is the
      // shape of answer that would silently erase one if the DAO wrote nulls here.
      api.momentResult = testMoment(
        text: 'As it was',
        visibility: MomentVisibility.onlyMe,
      );

      await service.changeVisibility(
        clientMomentId: 'm-1',
        visibility: MomentVisibility.onlyMe,
      );

      final stored = await row();

      expect(stored.visibility, MomentVisibility.onlyMe);
      expect(stored.publicLatitude, 23.8145);
    });
  });

  group('keeping a place off Globe (D-84, option B)', () {
    test('marking it writes back the mark and whatever the cascade did', () async {
      await seed(visibility: MomentVisibility.public);

      // The server's answer to a mark: the place is marked, and this Moment - which was public -
      // came back private, because marking makes every Moment there private.
      api.momentResult = testMoment(
        text: 'As it was',
        visibility: MomentVisibility.onlyMe,
        placeNeverPublic: true,
      );

      final result = await service.setPlaceNeverPublic(
        clientMomentId: 'm-1',
        neverPublic: true,
      );

      expect(result, isA<MomentEditApplied>());
      expect(api.sentNeverPublic, isTrue);

      final stored = await row();

      // **Both fields come from the answer, not from the request.** The caller asked about a
      // place and the visibility changed; a service that wrote only what it sent would leave the
      // screen showing a public Moment the server holds as private.
      expect(stored.placeNeverPublic, isTrue);
      expect(stored.visibility, MomentVisibility.onlyMe);
    });

    test('withdrawing it clears the mark and publishes nothing', () async {
      await seed();

      api.momentResult = testMoment(text: 'As it was');

      await service.setPlaceNeverPublic(
        clientMomentId: 'm-1',
        neverPublic: false,
      );

      final stored = await row();

      expect(api.sentNeverPublic, isFalse);
      expect(stored.placeNeverPublic, isFalse);

      // Withdrawing removes a refusal. It does not make anything public, and nothing here is.
      expect(stored.visibility, MomentVisibility.onlyMe);
      expect(stored.publicLatitude, null);
    });

    test('a refusal is reported as one the user can act on', () async {
      await seed();
      api.editFailure = const ApiFailure(
        kind: ApiFailureKind.forbidden,
        code: 'place_never_public',
        message: 'The place is marked never public.',
        statusCode: 403,
      );

      final result = await service.changeVisibility(
        clientMomentId: 'm-1',
        visibility: MomentVisibility.public,
      );

      // Actionable rather than "something went wrong": the repair is a control the user has.
      expect(result, isA<MomentEditRefused>());
      expect(
        (result as MomentEditRefused).refusal,
        MomentRefusal.placeNeverPublic,
      );
    });
  });

  group('swapping the file', () {
    test('uploads, then takes ownership of the new file and deletes the old one', () async {
      final oldPath = await ownedFile('m-1', MomentMediaKind.photo);

      await seed(mediaKind: MomentMediaKind.photo, mediaPath: oldPath);

      api.momentResult = testMoment(
        text: 'As it was',
        mediaKind: MomentMediaKind.video,
        mediaDuration: const Duration(seconds: 7),
      );

      final source = cameraFile('replacement.mp4', bytes: 4096);

      final result = await service.replaceMedia(
        clientMomentId: 'm-1',
        momentLatitude: momentLatitude,
        momentLongitude: momentLongitude,
        fix: here(),
        sourcePath: source,
        kind: MomentMediaKind.video,
        duration: const Duration(seconds: 7),
      );

      expect(result, isA<MomentEditApplied>());
      expect(api.sentMediaPath, source);
      expect(api.sentMediaKind, MomentMediaKind.video);

      final stored = await row();

      expect(stored.mediaKind, MomentMediaKind.video);
      expect(stored.mediaDurationMs, 7000);
      expect(stored.mediaPath, isNot(oldPath));
      expect(File(stored.mediaPath!).existsSync(), isTrue);

      // The displaced photo is gone, and it went *after* the row was written - the ordering D-63
      // settled, because the other one can leave a Moment whose photo has been deleted.
      expect(File(oldPath).existsSync(), isFalse);
      expect(File(source).existsSync(), isFalse);
    });

    test('is refused from somewhere else, and the camera file is left alone', () async {
      await seed(mediaKind: MomentMediaKind.photo);

      final source = cameraFile('replacement.jpg');

      final result = await service.replaceMedia(
        clientMomentId: 'm-1',
        momentLatitude: momentLatitude,
        momentLongitude: momentLongitude,
        fix: farAway(),
        sourcePath: source,
        kind: MomentMediaKind.photo,
      );

      expect(
        result,
        isA<MomentEditRefused>().having(
          (refused) => refused.refusal,
          'refusal',
          MomentRefusal.outsideMomentRadius,
        ),
      );
      expect(api.editCalls, isEmpty);

      // Nothing of the app's was created, and the plugin's own file is the plugin's to tidy.
      expect(File(source).existsSync(), isTrue);
      expect(mediaRoot.listSync(), isEmpty);
    });

    test('a file over the ceiling is refused before the upload, not after it', () async {
      await seed();

      final source = cameraFile(
        'enormous.jpg',
        bytes: MomentLimits.maxPhotoBytes + 1,
      );

      final result = await service.replaceMedia(
        clientMomentId: 'm-1',
        momentLatitude: momentLatitude,
        momentLongitude: momentLongitude,
        fix: here(),
        sourcePath: source,
        kind: MomentMediaKind.photo,
      );

      expect(
        result,
        isA<MomentEditRejected>().having(
          (rejected) => rejected.problem,
          'problem',
          MomentDraftProblem.mediaTooLarge,
        ),
      );

      // The server would refuse it too, at the end of however long the upload took, on a
      // connection the user is standing outdoors with.
      expect(api.editCalls, isEmpty);
    });

    test('a clip over fifteen seconds is refused before the upload', () async {
      await seed();

      final result = await service.replaceMedia(
        clientMomentId: 'm-1',
        momentLatitude: momentLatitude,
        momentLongitude: momentLongitude,
        fix: here(),
        sourcePath: cameraFile('long.mp4'),
        kind: MomentMediaKind.video,
        duration: const Duration(seconds: 16),
      );

      expect(
        result,
        isA<MomentEditRejected>().having(
          (rejected) => rejected.problem,
          'problem',
          MomentDraftProblem.videoTooLong,
        ),
      );
      expect(api.editCalls, isEmpty);
    });

    test('a file the camera no longer has is reported rather than uploaded', () async {
      await seed();

      final result = await service.replaceMedia(
        clientMomentId: 'm-1',
        momentLatitude: momentLatitude,
        momentLongitude: momentLongitude,
        fix: here(),
        sourcePath: '${cameraRoot.path}${Platform.pathSeparator}vanished.jpg',
        kind: MomentMediaKind.photo,
      );

      expect(
        result,
        isA<MomentEditRejected>().having(
          (rejected) => rejected.problem,
          'problem',
          MomentDraftProblem.mediaMissing,
        ),
      );
      expect(api.editCalls, isEmpty);
    });

    test('a place that needs an ad is reported with the code that says so', () async {
      await seed();
      api.editFailure = const ApiFailure(
        kind: ApiFailureKind.forbidden,
        code: 'rewarded_ad_required',
        message: 'An ad is needed.',
        statusCode: 403,
      );

      final result = await service.replaceMedia(
        clientMomentId: 'm-1',
        momentLatitude: momentLatitude,
        momentLongitude: momentLongitude,
        fix: here(),
        sourcePath: cameraFile('swap.jpg'),
        kind: MomentMediaKind.photo,
      );

      expect(
        result,
        isA<MomentEditRefused>().having(
          (refused) => refused.refusal,
          'refusal',
          MomentRefusal.rewardedAdRequired,
        ),
      );

      // I-33's reading, visible as behaviour: a replacement draws on the same allowance as a new
      // upload, so it can cost an ad - and when it does, nothing local has changed.
      expect((await row()).mediaKind, isNull);
    });
  });

  group('removing the file', () {
    test('needs no fix, clears the row and deletes the bytes afterwards', () async {
      final path = await ownedFile('m-1', MomentMediaKind.photo);

      await seed(mediaKind: MomentMediaKind.photo, mediaPath: path);
      api.momentResult = testMoment(text: 'As it was');

      final result = await service.removeMedia('m-1');

      expect(result, isA<MomentEditApplied>());

      final stored = await row();

      expect(stored.mediaKind, isNull);
      expect(stored.mediaPath, isNull);
      expect(stored.mediaByteSize, isNull);
      expect(File(path).existsSync(), isFalse);
    });

    test('a row with no local file is not a failure', () async {
      await seed(mediaKind: MomentMediaKind.photo);
      api.momentResult = testMoment(text: 'As it was');

      expect(await service.removeMedia('m-1'), isA<MomentEditApplied>());
      expect((await row()).mediaPath, isNull);
    });
  });

  group("when the edit is nobody's fault", () {
    test('a connection failure is not reported as a refusal', () async {
      await seed();
      api.editFailure = const ApiFailure(
        kind: ApiFailureKind.network,
        code: 'network',
        message: 'No connection',
      );

      final result = await service.editText(
        clientMomentId: 'm-1',
        momentLatitude: momentLatitude,
        momentLongitude: momentLongitude,
        fix: here(),
        text: 'Written in a tunnel',
      );

      // The distinction the outbox already makes, and it matters here too: "you have to do
      // something" and "try again in a minute" are different sentences, and only one of them is
      // true.
      expect(result, isA<MomentEditFailed>());
      expect((await row()).momentText, 'As it was');
    });

    test('a failed edit never clears an earlier refusal from the row', () async {
      await seed();
      await dao.markRefused(clientMomentId: 'm-1', code: 'rewarded_ad_required');

      api.editFailure = const ApiFailure(
        kind: ApiFailureKind.network,
        code: 'network',
        message: 'No connection',
      );

      await service.removeText('m-1');

      // Only a server answer may clear it. Clearing it on a failure would hide, behind an
      // unrelated tap, the one thing the user still has to act on.
      expect((await row()).serverRefusalCode, 'rewarded_ad_required');
    });
  });
}
