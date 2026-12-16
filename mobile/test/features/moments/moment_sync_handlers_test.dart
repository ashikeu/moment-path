import 'package:dio/dio.dart';
import 'package:drift/drift.dart' show Value;
import 'package:drift/native.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:moment_path/core/network/api_failure.dart';
import 'package:moment_path/data/local/app_database.dart';
import 'package:moment_path/data/local/dao/outbox_dao.dart';
import 'package:moment_path/core/privacy/published_coordinate.dart';
import 'package:moment_path/features/moments/data/moment_dao.dart';
import 'package:moment_path/features/moments/data/moment_sync_handlers.dart';
import 'package:moment_path/features/moments/data/moments_api.dart';
import 'package:moment_path/features/moments/data/captured_moment_media.dart';
import 'package:moment_path/features/moments/domain/moment.dart';
import 'package:moment_path/services/sync/outbox_worker.dart';

/// Tests for sending a queued Moment.
///
/// The decisions under test are which failures are worth retrying and which the user has to be
/// told about. Getting that wrong is not a crash: it is a phone that spends a day re-uploading a
/// photo to a place that is full, and a user who is never told why their Moment is not there.
///
/// The API is a fake rather than a mock HTTP server, because what is being tested is the handler's
/// reaction to a failure, and manufacturing an `ApiFailure` directly is both clearer and the same
/// code path - every repository in this app converts Dio's exceptions into that type at the edge.
void main() {
  late AppDatabase database;
  late MomentDao dao;
  late _FakeMomentsApi api;
  late List<String> removedFiles;
  late CaptureMomentHandler capture;
  late DeleteMomentHandler delete;

  final capturedAt = DateTime.utc(2026, 12, 11, 9);
  final now = DateTime.utc(2026, 12, 11, 9, 0, 30);
  final syncedAt = DateTime.utc(2026, 12, 11, 9, 1);

  setUp(() {
    database = AppDatabase(NativeDatabase.memory());
    dao = MomentDao(database, OutboxDao(database));
    api = _FakeMomentsApi();
    removedFiles = [];

    capture = CaptureMomentHandler(api, dao, clock: () => syncedAt);
    delete = DeleteMomentHandler(api, dao, (path) async {
      removedFiles.add(path);
    });
  });

  tearDown(() async {
    await database.close();
  });

  Future<void> store({
    String id = 'm1',
    String? text = 'A quiet afternoon.',
    MomentMediaKind? mediaKind,
    String? mediaPath,
    bool placeNeverPublic = false,
  }) {
    return dao.enqueueCapture(
      clientMomentId: id,
      capturedAt: capturedAt,
      latitude: 23.8103,
      longitude: 90.4125,
      accuracyMeters: 8,
      isMocked: false,
      visibility: MomentVisibility.onlyMe,
      now: now,
      text: text,
      mediaKind: mediaKind,
      mediaPath: mediaPath,
      placeNeverPublic: placeNeverPublic,
    );
  }

  Map<String, dynamic> payload([String id = 'm1']) => {'clientMomentId': id};

  ApiFailure failure(String code, ApiFailureKind kind) =>
      ApiFailure(kind: kind, code: code, message: 'For the test.');

  group('sending a capture', () {
    test('sends what the row says now, not what it said when it was queued', () async {
      await store(text: 'First attempt.');

      // The user corrected the caption while it waited. A frozen payload would upload the old
      // one, which is why a Moment's queued entry carries only its identifier.
      await (database.update(database.capturedMoments)
            ..where((row) => row.clientMomentId.equals('m1')))
          .write(const CapturedMomentsCompanion(
        momentText: Value('Corrected caption.'),
      ));

      await capture.handle(payload());

      expect(api.sentText, 'Corrected caption.');
    });

    test('records the server confirmation and what the server measured', () async {
      await store(mediaKind: MomentMediaKind.video, mediaPath: '/media/m1.mp4');

      api.mediaByteSize = 9001;
      api.mediaDuration = const Duration(milliseconds: 14500);

      await capture.handle(payload());

      final stored = (await dao.find('m1'))!;

      expect(stored.syncedAt, syncedAt);
      expect(stored.isQueued, isFalse);
      expect(stored.mediaByteSize, 9001);
      expect(stored.mediaDurationMs, 14500);
    });

    test('records the orientation the server rescued from the metadata it destroyed', () async {
      await store(mediaKind: MomentMediaKind.photo, mediaPath: '/media/m1.jpg');

      api.nextOrientation = MediaOrientation.rotate90;

      await capture.handle(payload());

      final stored = (await dao.find('m1'))!;

      // The device keeps the camera's own file, EXIF and all, so this is not about showing the
      // local copy. It is about the copy in the account: the server stripped that one (M-06), so
      // if this device ever has to download it back, the row is the only thing that knows which
      // way up it goes.
      expect(stored.orientation, MediaOrientation.rotate90);
    });

    test('records what Globe published about the place the upload reached', () async {
      // **The one frame in which the device can learn this.** The point is
      // HMAC(serverSecret, locationId) and the key is deliberately not on the phone (D-73), so the
      // upload's own answer is the first and cheapest chance to be told - and a Moment captured
      // offline has no circle on the map until exactly this runs.
      await store();

      api.nextPublicPoint = PublicPoint(
        latitude: 23.8145,
        longitude: 90.4100,
        radiusMeters: PublishedCoordinate.maxErrorMeters,
        publishedAt: DateTime.utc(2026, 12, 13, 8),
      );

      await capture.handle(payload());

      final stored = (await dao.find('m1'))!;

      expect(stored.publicLatitude, 23.8145);
      expect(stored.publicPublishedAt, DateTime.utc(2026, 12, 13, 8));
    });

    test('a confirmation with no published point leaves the row saying nothing', () async {
      // The ordinary case, and it must not be confused with a point at the origin.
      await store();

      await capture.handle(payload());

      expect((await dao.find('m1'))!.publicLatitude, null);
    });

    test('a Moment deleted on the device before it uploaded is not an error', () async {
      // Nothing to send and nothing wrong. Failing here would stall the queue on a Moment that
      // no longer exists, and the worker halts on a retryable failure.
      await expectLater(capture.handle(payload('gone')), completes);
      expect(api.captureCalls, 0);
    });

    test('a Moment the server already has is not uploaded again', () async {
      await store(mediaKind: MomentMediaKind.video, mediaPath: '/media/m1.mp4');
      await dao.markSynced(clientMomentId: 'm1', syncedAt: syncedAt);

      await capture.handle(payload());

      // The server is idempotent on the identifier, so re-sending would be harmless - and on a
      // video it would be 64 MiB of harmless.
      expect(api.captureCalls, 0);
    });

    test('an offline failure is retryable and nothing is reported to the user', () async {
      await store();

      api.failWith = failure('client_network_unreachable', ApiFailureKind.network);

      await expectLater(
        capture.handle(payload()),
        throwsA(isA<OutboxOperationFailure>()
            .having((f) => f.retryable, 'retryable', isTrue)),
      );

      final stored = (await dao.find('m1'))!;

      // Still queued, and no refusal on the row: there is nothing to tell the user yet.
      expect(stored.serverRefusalCode, isNull);
      expect(stored.isQueued, isTrue);
    });

    test('the place mark on the row is sent with the capture (D-84, option B)', () async {
      await store(placeNeverPublic: true);

      await capture.handle(payload());

      // **Read off the row, not the queue.** The outbox carries only the identifier (D-66), so a
      // mark the user set while offline reaches the server only if the handler reads the column -
      // and a capture that silently dropped it would create an unmarked place at somebody's home.
      expect(api.sentPlaceNeverPublic, isTrue);
    });

    test('an ordinary capture sends no mark at all', () async {
      await store();

      await capture.handle(payload());

      expect(api.sentPlaceNeverPublic, isFalse);
    });

    test('a lapsed session is retryable, because signing in again fixes it', () async {
      await store();

      api.failWith = failure('session_expired', ApiFailureKind.unauthenticated);

      await expectLater(
        capture.handle(payload()),
        throwsA(isA<OutboxOperationFailure>()
            .having((f) => f.retryable, 'retryable', isTrue)),
      );

      // The photo waits rather than being discarded because a token expired.
      expect((await dao.find('m1'))!.serverRefusalCode, isNull);
    });

    test('a refusal the user can act on is recorded and never retried', () async {
      await store(mediaKind: MomentMediaKind.photo, mediaPath: '/media/m1.jpg');

      api.failWith = failure('rewarded_ad_required', ApiFailureKind.forbidden);

      await expectLater(
        capture.handle(payload()),
        throwsA(isA<OutboxOperationFailure>()
            .having((f) => f.retryable, 'retryable', isFalse)),
      );

      final stored = (await dao.find('m1'))!;

      // The code is on the row, so a screen can offer the ad. Retrying for a day instead would
      // spend a day's battery discovering the same thing and never tell anybody.
      expect(stored.serverRefusalCode, 'rewarded_ad_required');

      // And the photo is still here. A refused Moment is not a discarded one.
      expect(stored.mediaPath, '/media/m1.jpg');
    });

    test('every product refusal is treated the same way', () async {
      const codes = [
        'rewarded_ad_required',
        'media_limit_reached',
        'outside_moment_radius',
        'current_location_unknown',
        'unsupported_media_type',
        'media_too_large',
        'media_unreadable',
        'video_too_long',
      ];

      for (final code in codes) {
        await store(id: code);

        api.failWith = failure(code, ApiFailureKind.forbidden);

        await expectLater(
          capture.handle(payload(code)),
          throwsA(isA<OutboxOperationFailure>()
              .having((f) => f.retryable, 'retryable', isFalse)),
          reason: code,
        );

        expect((await dao.find(code))!.serverRefusalCode, code, reason: code);
      }
    });

    test('a duplicate capture is not retried', () async {
      await store();

      // Two Moments at one place at one instant. No retry changes that, and the device has
      // nothing to ask the user either - it is the same capture arriving twice.
      api.failWith = failure('conflict', ApiFailureKind.conflict);

      await expectLater(
        capture.handle(payload()),
        throwsA(isA<OutboxOperationFailure>()
            .having((f) => f.retryable, 'retryable', isFalse)),
      );
    });

    test('a malformed payload is terminal rather than retried forever', () async {
      await expectLater(
        capture.handle(const {}),
        throwsA(isA<OutboxOperationFailure>()
            .having((f) => f.code, 'code', 'client_malformed_payload')
            .having((f) => f.retryable, 'retryable', isFalse)),
      );
    });
  });

  group('sending a deletion', () {
    test('removes the row and the file once the server confirms', () async {
      await store(mediaKind: MomentMediaKind.photo, mediaPath: '/media/m1.jpg');
      await dao.markSynced(clientMomentId: 'm1', syncedAt: syncedAt);
      await dao.enqueueDeletion(clientMomentId: 'm1', now: now);

      await delete.handle(payload());

      expect(await dao.find('m1'), isNull);
      expect(removedFiles, ['/media/m1.jpg']);
    });

    test('a server that does not have it counts as deleted', () async {
      await store();

      api.failWith = failure('not_found', ApiFailureKind.notFound);

      // The state the operation was asking for. Reporting it as a failure would leave a row the
      // user has already deleted on their screen for a day while the queue gave up on it.
      await expectLater(delete.handle(payload()), completes);
      expect(await dao.find('m1'), isNull);
    });

    test('an offline failure leaves the Moment alone and is retried', () async {
      await store(mediaKind: MomentMediaKind.photo, mediaPath: '/media/m1.jpg');

      api.failWith = failure('client_network_unreachable', ApiFailureKind.network);

      await expectLater(
        delete.handle(payload()),
        throwsA(isA<OutboxOperationFailure>()
            .having((f) => f.retryable, 'retryable', isTrue)),
      );

      // Nothing is removed until the server has confirmed. Deleting locally first would mean a
      // Moment that is gone from the phone and still on the server.
      expect(await dao.find('m1'), isNotNull);
      expect(removedFiles, isEmpty);
    });
  });

  test('both handlers are registered, with the operation types the queue stores', () {
    final handlers = momentOutboxHandlers(api, dao, removeFile: (_) async {});

    expect(
      handlers.map((handler) => handler.operationType),
      ['moment_create', 'moment_delete'],
    );
  });
}

/// An API that records what it was asked to send and fails when told to.
class _FakeMomentsApi extends MomentsApi {
  _FakeMomentsApi() : super(Dio());

  ApiFailure? failWith;
  int captureCalls = 0;

  /// The orientation the server reports for the next upload.
  ///
  /// The server strips a photograph's metadata on arrival (M-06) and reports the orientation it
  /// found instead, so this is the only place the device can learn which way to turn the copy it
  /// may later download.
  MediaOrientation nextOrientation = MediaOrientation.normal;

  /// What the server says Globe published about this Moment's place, if anything (I-39).
  PublicPoint? nextPublicPoint;
  String? sentText;
  bool? sentPlaceNeverPublic;
  int? mediaByteSize;
  Duration? mediaDuration;

  @override
  Future<CaptureOutcome> capture({
    required String clientMomentId,
    required DateTime capturedAt,
    required double latitude,
    required double longitude,
    required double accuracyMeters,
    required bool isMocked,
    required MomentVisibility visibility,
    String? text,
    String? mediaPath,
    MomentMediaKind? mediaKind,
    bool placeNeverPublic = false,
  }) async {
    captureCalls++;
    sentText = text;
    sentPlaceNeverPublic = placeNeverPublic;

    final toThrow = failWith;

    if (toThrow != null) {
      throw toThrow;
    }

    return CaptureOutcome(
      wasCreated: true,
      moment: Moment(
        clientMomentId: clientMomentId,
        capturedAt: capturedAt,
        receivedAt: capturedAt,
        latitude: latitude,
        longitude: longitude,
        accuracyMeters: accuracyMeters,
        isMocked: isMocked,
        visibility: visibility,
        text: text,
        textGraphemeLength: text?.length ?? 0,
        media: mediaKind == null
            ? null
            : MomentMedia(
                kind: mediaKind,
                contentType: mediaKind.contentType,
                byteSize: mediaByteSize ?? 0,
                duration: mediaDuration,
                uploadTier: MediaUploadTier.free,
                orientation: nextOrientation,
                storedAt: capturedAt,
                updatedAt: capturedAt,
              ),
        createdAt: capturedAt,
        updatedAt: capturedAt,
        publicPoint: nextPublicPoint,
      ),
    );
  }

  @override
  Future<void> delete(String clientMomentId) async {
    final toThrow = failWith;

    if (toThrow != null) {
      throw toThrow;
    }
  }
}
