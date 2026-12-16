import 'dart:io';

import 'package:drift/native.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:moment_path/data/local/app_database.dart';
import 'package:moment_path/data/local/dao/outbox_dao.dart';
import 'package:moment_path/features/moments/data/moment_dao.dart';
import 'package:moment_path/features/moments/data/moment_media_store.dart';
import 'package:moment_path/features/moments/domain/moment.dart';
import 'package:moment_path/features/moments/domain/moment_draft.dart';
import 'package:moment_path/features/moments/domain/moment_limits.dart';
import 'package:moment_path/features/moments/service/moment_capture_service.dart';

/// Tests for capturing a Moment on this device.
///
/// Against a real temporary directory and a real in-memory database, because what is worth
/// testing here is almost entirely about what is left on the disk afterwards: a file that moved
/// out of the camera's directory, a row that points at it, an oversized file removed rather than
/// kept, and nothing orphaned when a write fails.
void main() {
  late Directory root;
  late Directory camera;
  late AppDatabase database;
  late MomentDao dao;
  late MomentMediaStore mediaStore;
  late MomentCaptureService service;

  final capturedAt = DateTime.utc(2026, 12, 11, 9);
  final now = DateTime.utc(2026, 12, 11, 9, 0, 30);

  var nextId = 0;

  setUp(() {
    root = Directory.systemTemp.createTempSync('moment_media');
    camera = Directory.systemTemp.createTempSync('moment_camera');
    database = AppDatabase(NativeDatabase.memory());
    dao = MomentDao(database, OutboxDao(database));
    mediaStore = MomentMediaStore(root);
    nextId = 0;

    service = MomentCaptureService(
      dao,
      mediaStore,
      clock: () => now,
      identifiers: () => 'm${++nextId}',
    );
  });

  tearDown(() async {
    await database.close();

    for (final directory in [root, camera]) {
      try {
        if (directory.existsSync()) {
          directory.deleteSync(recursive: true);
        }
      } on FileSystemException {
        // Windows holds a handle briefly after a file is closed. The operating system owns the
        // temporary directory, and failing a passing test over it would be noise.
      }
    }
  });

  /// A file where a camera plugin would have left one.
  String cameraFile({String name = 'capture.jpg', int bytes = 1024}) {
    final file = File('${camera.path}${Platform.pathSeparator}$name');

    file.writeAsBytesSync(List<int>.filled(bytes, 7));

    return file.path;
  }

  MomentDraft draft({
    String? text = 'A quiet afternoon.',
    String? mediaPath,
    MomentMediaKind? mediaKind,
    Duration? mediaDuration,
    double latitude = 23.8103,
  }) {
    return MomentDraft(
      capturedAt: capturedAt,
      latitude: latitude,
      longitude: 90.4125,
      accuracyMeters: 8,
      visibility: MomentVisibility.onlyMe,
      text: text,
      mediaSourcePath: mediaPath,
      mediaKind: mediaKind,
      mediaDuration: mediaDuration,
    );
  }

  test('text alone is captured and queued', () async {
    final result = await service.capture(draft());

    expect(result, isA<MomentCaptured>());

    final stored = await dao.find((result as MomentCaptured).clientMomentId);

    expect(stored!.momentText, 'A quiet afternoon.');
    expect(stored.isQueued, isTrue);
    expect(stored.mediaPath, isNull);
  });

  test('a photo is moved out of the camera directory into the app own one', () async {
    final source = cameraFile();

    final result = await service.capture(
      draft(mediaPath: source, mediaKind: MomentMediaKind.photo),
    );

    final stored = await dao.find((result as MomentCaptured).clientMomentId);

    // The camera's temporary file is gone and the app's copy is where the row says it is. A
    // capture that depended on the plugin's temporary path surviving a restart would sometimes
    // vanish, which is the failure this move exists to prevent.
    expect(File(source).existsSync(), isFalse);
    expect(stored!.mediaPath, isNotNull);
    expect(File(stored.mediaPath!).existsSync(), isTrue);
    expect(stored.mediaPath, startsWith(root.path));
  });

  test('the byte size stored is the size of the file, measured after the move', () async {
    final result = await service.capture(
      draft(
        mediaPath: cameraFile(bytes: 2048),
        mediaKind: MomentMediaKind.photo,
      ),
    );

    final stored = await dao.find((result as MomentCaptured).clientMomentId);

    expect(stored!.mediaByteSize, 2048);
  });

  test('a file over the ceiling is refused and nothing is left behind', () async {
    final source = cameraFile(bytes: MomentLimits.maxPhotoBytes + 1);

    final result = await service.capture(
      draft(mediaPath: source, mediaKind: MomentMediaKind.photo),
    );

    expect(result, isA<MomentCaptureRejected>());
    expect(
      (result as MomentCaptureRejected).problem,
      MomentDraftProblem.mediaTooLarge,
    );

    // No row, and no bytes: a refusal that left either would be a Moment the user cannot see
    // and the app cannot account for.
    expect(await dao.watchRecent().first, isEmpty);
    expect(root.listSync(), isEmpty);
  });

  test('a camera file that is not there is refused rather than queued empty', () async {
    final result = await service.capture(
      draft(
        mediaPath: '${camera.path}${Platform.pathSeparator}never-written.jpg',
        mediaKind: MomentMediaKind.photo,
      ),
    );

    expect(
      (result as MomentCaptureRejected).problem,
      MomentDraftProblem.mediaMissing,
    );

    expect(await dao.watchRecent().first, isEmpty);
  });

  test('a draft the device refuses never reaches the disk', () async {
    final result = await service.capture(draft(text: null));

    expect(
      (result as MomentCaptureRejected).problem,
      MomentDraftProblem.nothingToSave,
    );

    expect(await dao.watchRecent().first, isEmpty);
  });

  test('a video over fifteen seconds is refused before its file is touched', () async {
    final source = cameraFile(name: 'clip.mp4');

    final result = await service.capture(
      draft(
        text: null,
        mediaPath: source,
        mediaKind: MomentMediaKind.video,
        mediaDuration: const Duration(seconds: 20),
      ),
    );

    expect(
      (result as MomentCaptureRejected).problem,
      MomentDraftProblem.videoTooLong,
    );

    // The draft is checked first, so the camera's file is still where it was: the user can
    // retake without the app having moved anything.
    expect(File(source).existsSync(), isTrue);
    expect(root.listSync(), isEmpty);
  });

  test('a failed write leaves no orphaned file', () async {
    // The file is moved before the row is written, deliberately: a row pointing at a file that
    // is not there loses the user's photo, while a file no row points at only wastes bytes. That
    // choice is only defensible if the second case is actually cleaned up, which is what this
    // asserts - with a store that fails at the write, because closing the database underneath
    // drift does not fail the way one might assume.
    final source = cameraFile();

    final failing = MomentCaptureService(
      _FailingMomentDao(database, OutboxDao(database)),
      mediaStore,
      clock: () => now,
      identifiers: () => 'm-failing',
    );

    await expectLater(
      failing.capture(draft(mediaPath: source, mediaKind: MomentMediaKind.photo)),
      throwsA(isA<StateError>()),
    );

    expect(root.listSync(), isEmpty);
    expect(await dao.watchRecent().first, isEmpty);
  });

  test('each capture gets its own identifier and its own file', () async {
    final first = await service.capture(
      draft(mediaPath: cameraFile(name: 'a.jpg'), mediaKind: MomentMediaKind.photo),
    );

    final second = await service.capture(
      draft(mediaPath: cameraFile(name: 'b.jpg'), mediaKind: MomentMediaKind.photo),
    );

    final firstStored = await dao.find((first as MomentCaptured).clientMomentId);
    final secondStored = await dao.find((second as MomentCaptured).clientMomentId);

    expect(firstStored!.clientMomentId, isNot(secondStored!.clientMomentId));
    expect(firstStored.mediaPath, isNot(secondStored.mediaPath));
    expect(root.listSync().length, 2);
  });

  test('deleting queues a deletion and keeps the Moment until it is confirmed', () async {
    final result = await service.capture(draft()) as MomentCaptured;

    await service.delete(result.clientMomentId);

    final stored = await dao.find(result.clientMomentId);

    expect(stored, isNotNull);
    expect(stored!.isQueued, isTrue);
  });
}

/// A store whose write fails, for the one case that cannot be provoked any other way.
class _FailingMomentDao extends MomentDao {
  _FailingMomentDao(super.db, super.outbox);

  @override
  Future<void> enqueueCapture({
    required String clientMomentId,
    required DateTime capturedAt,
    required double latitude,
    required double longitude,
    required double accuracyMeters,
    required bool isMocked,
    required MomentVisibility visibility,
    required DateTime now,
    String? text,
    MomentMediaKind? mediaKind,
    String? mediaPath,
    int? mediaByteSize,
    Duration? mediaDuration,
    bool placeNeverPublic = false,
  }) async {
    throw StateError('The disk is full.');
  }
}
