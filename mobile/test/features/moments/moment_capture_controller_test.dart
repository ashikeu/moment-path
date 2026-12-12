import 'dart:io';

import 'package:drift/native.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:moment_path/core/network/api_failure.dart';
import 'package:moment_path/data/local/app_database.dart';
import 'package:moment_path/data/local/providers.dart';
import 'package:moment_path/features/moments/data/moments_api.dart';
import 'package:moment_path/features/moments/domain/moment.dart';
import 'package:moment_path/features/moments/domain/moment_draft.dart';
import 'package:moment_path/features/moments/domain/moment_limits.dart';
import 'package:moment_path/features/moments/service/moment_camera.dart';
import 'package:moment_path/features/moments/state/moment_capture_controller.dart';
import 'package:moment_path/features/moments/state/moment_providers.dart';
import 'package:moment_path/features/tracking/service/location_source.dart';
import 'package:moment_path/features/tracking/state/tracking_providers.dart';

import '../../support/moment_test_doubles.dart';

/// Tests for the rules the capture screen runs on.
///
/// Through a container rather than a widget, because what is worth testing here is not a layout:
/// it is that a recording stops itself at fifteen seconds, that no camera still leaves a text
/// Moment possible, that a missing fix stops a save, and that an allowance nobody could ask for
/// does not pretend to be known. All of those are timers and state, and asserting them through
/// pumped frames would be slower and less exact.
void main() {
  late Directory mediaRoot;
  late Directory cameraRoot;
  late AppDatabase database;
  late FakeMomentCamera camera;
  late FixedLocationSource location;
  late StubMomentsApi api;

  /// Two free uploads left here: the answer a place nobody has captured at gives.
  const freeAllowance = MomentAllowance(
    locationId: null,
    nextUpload: MediaUploadVerdict.free,
    nextReplacement: MediaUploadVerdict.free,
    freeUploadsRemaining: 2,
    storedMediaCount: 0,
    capacityRemaining: 5,
    radiusMeters: 100,
  );

  setUp(() {
    mediaRoot = Directory.systemTemp.createTempSync('capture_controller_media');
    cameraRoot = Directory.systemTemp.createTempSync('capture_controller_camera');
    database = AppDatabase(NativeDatabase.memory());
    camera = FakeMomentCamera(directory: cameraRoot);
    location = FixedLocationSource(fix: testFix());
    api = StubMomentsApi();
  });

  tearDown(() async {
    await database.close();

    for (final directory in [mediaRoot, cameraRoot]) {
      try {
        if (directory.existsSync()) {
          directory.deleteSync(recursive: true);
        }
      } on FileSystemException {
        // The operating system owns the temporary directory; a held handle is not a failure.
      }
    }
  });

  ProviderContainer makeContainer() {
    final container = ProviderContainer(
      overrides: [
        databaseProvider.overrideWithValue(database),
        momentMediaDirectoryProvider.overrideWithValue(mediaRoot),
        momentCameraProvider.overrideWithValue(camera),
        locationSourceProvider.overrideWithValue(location),
        momentsApiProvider.overrideWithValue(api),
      ],
    );

    addTearDown(container.dispose);

    return container;
  }

  /// Starts the controller and waits for the three things `start` does.
  Future<MomentCaptureController> start(ProviderContainer container) async {
    final controller = container.read(momentCaptureControllerProvider.notifier);

    await controller.start();

    return controller;
  }

  group('opening the screen', () {
    test('takes a fix, opens the camera and asks what an upload costs', () async {
      api.allowanceResult = freeAllowance;

      final container = makeContainer();

      await start(container);

      final state = container.read(momentCaptureControllerProvider);

      expect(state.fix, isNotNull);
      expect(camera.initialiseCount, 1);
      expect(api.allowanceCalls, 1);
      expect(state.isAllowanceKnown, isTrue);
      expect(state.stage, CaptureStage.framing);
    });

    test('starting twice opens the camera once', () async {
      final container = makeContainer();

      // The screen's build begins the start-up and a retry could ask again. Two overlapping
      // starts would open the camera twice, and the second open leaves the first holding the
      // hardware with nothing pointing at it - a camera busy until the app is killed.
      final controller = container.read(momentCaptureControllerProvider.notifier);

      await Future.wait([controller.start(), controller.start()]);

      expect(camera.initialiseCount, 1);
    });

    test('a camera lost to another app can be opened again', () async {
      camera.failure = const CameraFailure(CameraProblem.failed, 'Busy');

      final container = makeContainer();
      final controller = await start(container);

      expect(container.read(momentCaptureControllerProvider).hasCamera, isFalse);

      camera.failure = null;
      await controller.retryCamera();

      final state = container.read(momentCaptureControllerProvider);

      expect(state.hasCamera, isTrue);
      expect(camera.initialiseCount, 2);
    });

    test('no camera is not fatal: a written Moment is still possible', () async {
      camera.failure = const CameraFailure(CameraProblem.permissionDenied);

      final container = makeContainer();
      final controller = await start(container);

      expect(container.read(momentCaptureControllerProvider).hasCamera, isFalse);

      controller.setText('The gate was open today');

      // The whole point of recording the camera failure rather than throwing: text alone is a
      // Moment (M-04), and a refused camera permission must not take that away.
      expect(container.read(momentCaptureControllerProvider).canSave, isTrue);
    });

    test('an allowance that could not be asked for is not claimed as known', () async {
      api.allowanceFailure = const ApiFailure(
        kind: ApiFailureKind.network,
        code: 'network',
        message: 'No connection',
      );

      final container = makeContainer();

      await start(container);

      final state = container.read(momentCaptureControllerProvider);

      // The optimistic default stands, and it decides nothing: the server re-decides the limit
      // on the request that would spend it. What matters is that the screen does not assert a
      // number nobody gave it.
      expect(state.isAllowanceKnown, isFalse);
      expect(state.canSave || state.fix != null, isTrue);
    });

    test('a fix that cannot be taken leaves the Moment unsaveable', () async {
      location.failure = const LocationStreamException(
        LocationStreamFault.permissionRevoked,
      );

      final container = makeContainer();
      final controller = await start(container);

      controller.setText('Somewhere');

      final state = container.read(momentCaptureControllerProvider);

      // A Moment records where it happened. Without a place there is nothing to record, and the
      // alternative - storing it at 0,0 or at the last known place - would be a fabrication.
      expect(state.fix, isNull);
      expect(state.canSave, isFalse);

      expect(await controller.save(), isFalse);
      expect(
        container.read(momentCaptureControllerProvider).draftProblem,
        MomentDraftProblem.locationUnknown,
      );
    });

    test('the allowance is not asked for without a place to ask about', () async {
      location.fix = null;

      final container = makeContainer();

      await start(container);

      // An allowance is per place (D-49). Asking without one would either be a meaningless
      // question or an answer about the wrong place.
      expect(api.allowanceCalls, 0);
    });
  });

  group('taking a photo', () {
    test('moves to review and keeps the file the camera wrote', () async {
      final container = makeContainer();
      final controller = await start(container);

      await controller.takePhoto();

      final state = container.read(momentCaptureControllerProvider);

      expect(state.stage, CaptureStage.reviewing);
      expect(state.capture, isNotNull);
      expect(File(state.capture!.path).existsSync(), isTrue);
    });

    test('a retake goes back to the preview and forgets the capture', () async {
      final container = makeContainer();
      final controller = await start(container);

      await controller.takePhoto();
      controller.retake();

      final state = container.read(momentCaptureControllerProvider);

      expect(state.stage, CaptureStage.framing);
      expect(state.hasMedia, isFalse);
    });

    test('a camera that fails after it opened is reported, not swallowed', () async {
      final container = makeContainer();
      final controller = await start(container);

      // Another app taking the camera, which happens on a real device. The screen has to say so
      // rather than leaving a shutter that does nothing.
      camera.captureFailure = const CameraFailure(CameraProblem.failed, 'Gone');

      await controller.takePhoto();

      final state = container.read(momentCaptureControllerProvider);

      expect(state.hasMedia, isFalse);
      expect(state.cameraFailure?.problem, CameraProblem.failed);
    });

    test('a recording that will not start does not leave the screen recording', () async {
      final container = makeContainer();
      final controller = await start(container);

      camera.captureFailure = const CameraFailure(CameraProblem.permissionDenied);

      controller.setMode(MomentMediaKind.video);
      await controller.startRecording();

      final state = container.read(momentCaptureControllerProvider);

      // A screen showing a countdown over a camera that never started is the worst of both: the
      // user waits out fifteen seconds and gets nothing.
      expect(state.stage, isNot(CaptureStage.recording));
      expect(state.cameraFailure?.problem, CameraProblem.permissionDenied);
    });
  });

  group('recording a video', () {
    test('stops itself at the limit rather than refusing the clip afterwards', () async {
      final container = makeContainer();
      final controller = await start(container);

      controller.setMode(MomentMediaKind.video);
      await controller.startRecording();

      expect(container.read(momentCaptureControllerProvider).stage,
          CaptureStage.recording);

      // Past the limit. A clip recorded and then thrown away is a moment nobody can re-record,
      // which is why the app stops at fifteen seconds instead of letting the server refuse it.
      await Future<void>.delayed(const Duration(milliseconds: 50));

      await pumpUntil(
        () => container.read(momentCaptureControllerProvider).stage ==
            CaptureStage.reviewing,
        const Duration(seconds: 20),
      );

      final state = container.read(momentCaptureControllerProvider);

      expect(state.stage, CaptureStage.reviewing);
      expect(state.capture?.kind, MomentMediaKind.video);
      expect(camera.stopCount, 1);
      expect(state.recordedSoFar, greaterThanOrEqualTo(videoRecordingLimit));
    }, timeout: const Timeout(Duration(seconds: 40)));

    test('the countdown never goes below zero', () {
      // Asserted on the state rather than by recording for twenty seconds: one real-time
      // recording in this file is a price worth paying for the cap itself, two is waste.
      const overrun = MomentCaptureState(
        stage: CaptureStage.recording,
        recordedSoFar: Duration(seconds: 20),
      );

      expect(overrun.recordingRemaining, Duration.zero);
    });

    test('stopping early keeps what was recorded', () async {
      final container = makeContainer();
      final controller = await start(container);

      controller.setMode(MomentMediaKind.video);
      await controller.startRecording();
      await controller.stopRecording();

      final state = container.read(momentCaptureControllerProvider);

      expect(state.stage, CaptureStage.reviewing);
      expect(camera.stopCount, 1);
    });

    test('the mode cannot be changed while recording', () async {
      final container = makeContainer();
      final controller = await start(container);

      controller.setMode(MomentMediaKind.video);
      await controller.startRecording();

      controller.setMode(MomentMediaKind.photo);

      // Switching mode mid-recording would leave a clip running with nothing on screen to stop
      // it, which is how a camera stays open after the screen is gone.
      expect(container.read(momentCaptureControllerProvider).mode,
          MomentMediaKind.video);

      await controller.stopRecording();
    });
  });

  group('the caption', () {
    test('counts what the limit is expressed in, not code units', () async {
      final container = makeContainer();
      final controller = await start(container);

      // One Bengali conjunct: three UTF-16 code units, one grapheme cluster, and the number the
      // user is shown has to be the second one (D-51, D-57).
      controller.setText('ক্ষ');

      final state = container.read(momentCaptureControllerProvider);

      expect(state.graphemeLength, 1);
      expect(state.graphemesRemaining, MomentLimits.maxTextGraphemes - 1);
      expect(state.isOverTextLimit, isFalse);
    });

    test('over the limit the save is refused before anything is written', () async {
      final container = makeContainer();
      final controller = await start(container);

      controller.setText('a' * (MomentLimits.maxTextGraphemes + 1));

      expect(container.read(momentCaptureControllerProvider).isOverTextLimit, isTrue);
      expect(container.read(momentCaptureControllerProvider).canSave, isFalse);
    });

    test('whitespace alone is not something to save', () async {
      final container = makeContainer();
      final controller = await start(container);

      controller.setText('   \n  ');

      expect(container.read(momentCaptureControllerProvider).canSave, isFalse);
    });

    test('text is not rewritten while it is being typed', () async {
      final container = makeContainer();
      final controller = await start(container);

      // Trailing whitespace survives in the field and is trimmed on save. Rewriting text under
      // somebody's cursor is worse than a counter that settles by one when they save (D-67).
      controller.setText('Half a thought  ');

      expect(container.read(momentCaptureControllerProvider).text, 'Half a thought  ');
    });
  });

  group('saving', () {
    test('writes a row and a queue entry, and leaves the file in the app directory', () async {
      final container = makeContainer();
      final controller = await start(container);

      await controller.takePhoto();
      controller.setText('The gate was open');

      expect(await controller.save(), isTrue);
      expect(container.read(momentCaptureControllerProvider).stage,
          CaptureStage.saved);

      final rows = await database.select(database.capturedMoments).get();

      expect(rows, hasLength(1));
      expect(rows.single.momentText, 'The gate was open');
      expect(rows.single.isQueued, isTrue);
      expect(rows.single.syncedAt, isNull);
      expect(File(rows.single.mediaPath!).existsSync(), isTrue);

      // In the app's own directory, not the camera's: the plugin's temporary directory is not a
      // place a queued upload can wait.
      expect(rows.single.mediaPath, startsWith(mediaRoot.path));

      final queued = await database.select(database.outboxEntries).get();

      expect(queued, hasLength(1));
    });

    test('text alone is saved, with no media and no file', () async {
      final container = makeContainer();
      final controller = await start(container);

      controller.setText('Nothing to photograph, but I was here');

      expect(await controller.save(), isTrue);

      final row = (await database.select(database.capturedMoments).get()).single;

      expect(row.mediaPath, isNull);
      expect(row.mediaKind, isNull);
      expect(mediaRoot.existsSync() ? mediaRoot.listSync() : const [], isEmpty);
    });

    test('nothing to save is refused and nothing is written', () async {
      final container = makeContainer();
      final controller = await start(container);

      expect(await controller.save(), isFalse);
      expect(
        container.read(momentCaptureControllerProvider).draftProblem,
        MomentDraftProblem.nothingToSave,
      );
      expect(await database.select(database.capturedMoments).get(), isEmpty);
    });

    test('the chosen visibility is what is stored', () async {
      final container = makeContainer();
      final controller = await start(container);

      controller.setVisibility(MomentVisibility.earthMate);
      controller.setText('For my mates');

      expect(await controller.save(), isTrue);

      final row = (await database.select(database.capturedMoments).get()).single;

      expect(row.visibility, MomentVisibility.earthMate);
    });

    test('the caption is trimmed when it is stored, not while it is typed', () async {
      final container = makeContainer();
      final controller = await start(container);

      controller.setText('  Trailing space  ');

      expect(await controller.save(), isTrue);

      final row = (await database.select(database.capturedMoments).get()).single;

      expect(row.momentText, 'Trailing space');
    });

    test('a refused draft keeps the capture so it can be saved another way', () async {
      final container = makeContainer();
      final controller = await start(container);

      await controller.takePhoto();
      controller.setText('a' * (MomentLimits.maxTextGraphemes + 1));

      expect(await controller.save(), isFalse);

      final state = container.read(momentCaptureControllerProvider);

      // Back to the review screen with the photograph still there. Throwing away a photograph
      // because its caption was too long would be indefensible.
      expect(state.stage, CaptureStage.reviewing);
      expect(state.hasMedia, isTrue);
      expect(state.draftProblem, MomentDraftProblem.textTooLong);
    });
  });
}

/// Waits for a condition, polling with real time.
///
/// The recording timer is a real [Timer] and the capture path does real file work, so a fake
/// clock would have to fake both. Polling is slower to read but it is honest: the fifteen-second
/// cap is being asserted against fifteen actual seconds.
Future<void> pumpUntil(bool Function() condition, Duration timeout) async {
  final deadline = DateTime.now().add(timeout);

  while (!condition()) {
    if (DateTime.now().isAfter(deadline)) {
      fail('Condition was not met within $timeout.');
    }

    await Future<void>.delayed(const Duration(milliseconds: 50));
  }
}
