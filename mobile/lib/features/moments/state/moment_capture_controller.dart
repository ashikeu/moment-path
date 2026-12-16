import 'dart:async';

import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../tracking/domain/location_fix.dart';
import '../../tracking/domain/tracking_profile.dart';
import '../../tracking/service/location_permissions.dart';
import '../../tracking/service/location_source.dart';
import '../../../services/sync/outbox_providers.dart';
import '../../tracking/state/tracking_providers.dart';
import '../data/moments_api.dart';
import '../domain/moment.dart';
import '../domain/moment_draft.dart';
import '../domain/moment_limits.dart';
import '../domain/moment_text.dart';
import '../domain/moment_place.dart';
import '../domain/published_disclosure.dart';
import '../service/moment_camera.dart';
import '../service/moment_capture_service.dart';
import 'moment_providers.dart';

/// What the capture screen is doing.
enum CaptureStage {
  /// Finding the place and opening the camera.
  preparing,

  /// The preview is live and nothing has been captured yet.
  framing,

  /// Recording a video.
  recording,

  /// A photo or clip has been taken and is being reviewed, with a caption.
  reviewing,

  /// Being written to the device and queued.
  saving,

  /// Written. The screen can close.
  saved,
}

/// Everything the capture screen draws from.
class MomentCaptureState {
  const MomentCaptureState({
    this.stage = CaptureStage.preparing,
    this.mode = MomentMediaKind.photo,
    this.fix,
    this.allowance = MomentAllowance.unknown,
    this.isAllowanceKnown = false,
    this.capture,
    this.text = '',
    this.visibility = MomentVisibility.onlyMe,
    this.placeNeverPublic = false,
    this.recordedSoFar = Duration.zero,
    this.cameraFailure,
    this.draftProblem,
    this.saveFailureMessage,
  });

  final CaptureStage stage;

  /// Which kind of capture the shutter will produce.
  final MomentMediaKind mode;

  /// Where the device is. Null until the first fix arrives, and a capture cannot be saved
  /// without one: a Moment without a place is not a Moment this product stores.
  final LocationFix? fix;

  final MomentAllowance allowance;

  /// False while the allowance is still the optimistic default rather than the server's answer.
  ///
  /// Kept separate from the value so a screen can avoid asserting "2 free uploads left" before
  /// anybody has been asked. The default is optimistic on purpose - it decides nothing, and
  /// hiding the camera from a user who has never captured anything would be wrong far more often.
  final bool isAllowanceKnown;

  final CameraCapture? capture;
  final String text;
  final MomentVisibility visibility;

  /// Whether this capture should mark its **place** never-public (D-84, option B).
  ///
  /// **A property of the place, chosen before the place exists.** A first capture somewhere has no
  /// row to address the dedicated endpoint with, so the choice rides on the capture itself - which
  /// is the whole argument for having this control on this screen: standing at the place is when
  /// a person thinks of it.
  ///
  /// Pre-set from a matching place the device already knows about, so the switch shows what is
  /// already true rather than resetting to off at a place the user marked last week.
  final bool placeNeverPublic;

  /// How long the current recording has run, for the countdown.
  final Duration recordedSoFar;

  final CameraFailure? cameraFailure;

  /// Why the device refused the draft, if it did.
  final MomentDraftProblem? draftProblem;

  final String? saveFailureMessage;

  bool get hasCamera => cameraFailure == null;

  bool get hasMedia => capture != null;

  /// The count the user is shown, in the unit the limit is expressed in (D-51).
  int get graphemeLength => MomentText.countGraphemes(text);

  int get graphemesRemaining => MomentLimits.maxTextGraphemes - graphemeLength;

  bool get isOverTextLimit => graphemesRemaining < 0;

  Duration get recordingRemaining {
    final left = videoRecordingLimit - recordedSoFar;

    return left.isNegative ? Duration.zero : left;
  }

  /// Whether a media capture would be free, need an ad, or be refused outright.
  MediaUploadVerdict get mediaVerdict => allowance.nextUpload;

  /// True when this place cannot hold another file at any price (D-49).
  bool get isPlaceFull => allowance.nextUpload == MediaUploadVerdict.atCapacity;

  /// True when a capture here would need a rewarded ad, which nothing can yet supply (I-12).
  bool get needsAd => allowance.nextUpload == MediaUploadVerdict.requiresAd;

  /// Whether the Save button does anything.
  ///
  /// Text or media, never neither, a fix, and within the text limit - the same conditions the
  /// draft rules apply, so the button and the refusal cannot disagree.
  bool get canSave =>
      fix != null &&
      !isOverTextLimit &&
      (hasMedia || MomentText.hasContent(text)) &&
      stage != CaptureStage.saving &&
      stage != CaptureStage.recording;

  MomentCaptureState copyWith({
    CaptureStage? stage,
    MomentMediaKind? mode,
    LocationFix? fix,
    MomentAllowance? allowance,
    bool? isAllowanceKnown,
    CameraCapture? capture,
    bool clearCapture = false,
    String? text,
    MomentVisibility? visibility,
    bool? placeNeverPublic,
    Duration? recordedSoFar,
    CameraFailure? cameraFailure,
    bool clearCameraFailure = false,
    MomentDraftProblem? draftProblem,
    bool clearDraftProblem = false,
    String? saveFailureMessage,
    bool clearSaveFailure = false,
  }) {
    return MomentCaptureState(
      stage: stage ?? this.stage,
      mode: mode ?? this.mode,
      fix: fix ?? this.fix,
      allowance: allowance ?? this.allowance,
      isAllowanceKnown: isAllowanceKnown ?? this.isAllowanceKnown,
      capture: clearCapture ? null : capture ?? this.capture,
      text: text ?? this.text,
      visibility: visibility ?? this.visibility,
      placeNeverPublic: placeNeverPublic ?? this.placeNeverPublic,
      recordedSoFar: recordedSoFar ?? this.recordedSoFar,
      cameraFailure:
          clearCameraFailure ? null : cameraFailure ?? this.cameraFailure,
      draftProblem: clearDraftProblem ? null : draftProblem ?? this.draftProblem,
      saveFailureMessage:
          clearSaveFailure ? null : saveFailureMessage ?? this.saveFailureMessage,
    );
  }
}

/// Drives the capture screen.
///
/// Three things happen when it starts, in this order of importance: a location fix is taken,
/// because a Moment without a place cannot be saved at all; the allowance is asked for, because
/// the worst moment to learn that an upload needs an ad is once the photo has been taken; and the
/// camera is opened, because without one a text Moment is still possible.
///
/// **None of the three failing is fatal to the others.** No camera means text only, and the screen
/// says so. No allowance - offline, usually - means the optimistic default, which decides nothing:
/// the server re-decides every limit on the request that would spend it. Only a missing fix stops
/// a capture, and that is a product rule rather than a technical one.
class MomentCaptureController extends Notifier<MomentCaptureState> {
  Timer? _recordingTimer;
  MomentCamera? _camera;

  /// The one start-up this controller performs, kept so a second caller joins it.
  ///
  /// Not caution for its own sake: the screen's `build` begins it and a retry button could ask
  /// again, and two overlapping starts would open the camera twice. The second open leaves the
  /// first controller holding the hardware with nothing left pointing at it, which on a real
  /// device is a camera that stays busy until the app is killed.
  Future<void>? _startup;

  /// Exposed so the screen can build the preview, which only the camera itself can.
  MomentCamera? get camera => _camera;

  @override
  MomentCaptureState build() {
    ref.onDispose(() {
      _recordingTimer?.cancel();
      _camera?.dispose();
      _camera = null;
    });

    Future.microtask(start);

    return const MomentCaptureState();
  }

  /// Takes a fix, asks for the allowance, and opens the camera. Safe to call more than once.
  Future<void> start() => _startup ??= _start();

  Future<void> _start() async {
    await _locate();
    await _openCamera();

    if (state.stage == CaptureStage.preparing) {
      state = state.copyWith(stage: CaptureStage.framing);
    }

    // Last, and not awaited by the stages above: an allowance is advice, and a screen that
    // waited for it would show a blank preview until the network answered.
    await refreshAllowance();
  }

  Future<void> _locate() async {
    final source = ref.read(locationSourceProvider);

    try {
      final fix = await source.currentFix(TrackingProfile.balanced);

      if (fix != null) {
        state = state.copyWith(fix: fix);

        // **Not awaited, and that is a rule rather than a shortcut.** A fix is what decides whether
        // a Moment can be saved at all; the place's mark decides which visibility is offered. The
        // second must never hold up the first, so this runs alongside and writes the switch when
        // the query answers. Awaiting it here hung every test that drives this controller without
        // pumping frames, which is the loudest possible version of the same point.
        unawaited(_syncPlaceMark(fix));
      }
    } on LocationStreamException {
      // Left as no fix. The screen says a place is needed rather than inventing one, and a
      // Moment with made-up coordinates would be worse than no Moment.
    }
  }

  /// Whether the place this fix would join is already marked never-public (D-84, option B).
  ///
  /// **So the switch reports rather than asks.** A place the user marked weeks ago must not show
  /// as unmarked here and invite them to mark it again; and a capture screen that quietly sent
  /// `false` for such a place would be sending a withdrawal nobody asked for - the server writes
  /// what the form says, so an unset switch is an instruction, not a silence.
  ///
  /// Answered from the places this device holds, by the radius rule the server anchors with
  /// (D-49). Its known gaps are the ones I-40 already records: a place filled from another phone
  /// is a place this answer does not know about, and the once-a-session refresh is what closes
  /// that (D-80). A position matching no place is not marked, which is simply true - there is no
  /// place yet.
  /// Shows the switch as on if the place this fix would join is already marked (D-84, option B).
  ///
  /// **So the switch reports rather than asks.** A place the user marked weeks ago must not appear
  /// unmarked here and invite them to mark it again - and the capture form writes what the switch
  /// says, so an unset switch at a marked place would send a withdrawal nobody asked for.
  ///
  /// **Subscribed rather than read, which is the trap this file already documents elsewhere.** A
  /// `StreamProvider` nothing is listening to has no value: `ref.read(...).value` is null every
  /// time here, because the only widget that watches it is built later. Reading `.future`
  /// subscribes and waits for the first emission.
  ///
  /// Answered from the places this device holds, by the radius rule the server anchors with
  /// (D-49), so it carries I-40's known gaps: a place marked from another phone is one this answer
  /// does not know about until the refresh brings it (D-80). The server refuses independently,
  /// which is what makes that survivable.
  Future<void> _syncPlaceMark(LocationFix fix) async {
    final List<CapturedPlace> places;

    try {
      places = await ref.read(capturedPlacesProvider.future);
    } catch (_) {
      // The switch stays off, which is the state of every place nobody has marked. A database this
      // cannot read is not a reason to claim a place is protected.
      return;
    }

    final place = PublishedDisclosure.nearestPlaceTo(
      fix.latitude,
      fix.longitude,
      places,
    );

    if (place?.isNeverPublic ?? false) {
      // Only ever turned on from here, never off. The user may have flicked the switch while this
      // was in flight, and a late answer that silently undid their choice would be worse than a
      // late answer that arrives too late to matter.
      state = state.copyWith(placeNeverPublic: true);
    }
  }

  /// Opens this app's settings page, where a refused camera permission can be granted.
  ///
  /// The only route out of a refused permission, and it has to exist: Android does not ask twice
  /// once somebody has chosen "don't allow", so a screen whose answer to that is a retry button
  /// is a screen with no answer at all. Reused from the tracking tier rather than reimplemented -
  /// `openAppSettings` opens *the app's* settings page, which is not specific to location.
  Future<bool> openAppSettings() =>
      ref.read(locationPermissionsProvider).openAppSettings();

  /// Opens the camera again after a failure the user may have fixed.
  ///
  /// Only offered for the failures worth retrying: a camera another app had taken, usually. A
  /// refused permission is not fixed by asking the same question again, which is why that banner
  /// sends the user to settings instead.
  Future<void> retryCamera() async {
    await _openCamera();
  }

  Future<void> _openCamera() async {
    final existing = _camera;

    // Let go of the previous one first. A plugin controller holds the device, so opening a
    // second while the first is alive is how a camera stays busy after the screen has gone.
    if (existing != null) {
      _camera = null;
      await existing.dispose();
    }

    final camera = ref.read(momentCameraProvider);

    try {
      await camera.initialize();

      _camera = camera;
      state = state.copyWith(clearCameraFailure: true);
    } on CameraFailure catch (failure) {
      // Not fatal: text alone is a Moment (M-04), so the screen keeps working and explains what
      // is missing.
      state = state.copyWith(cameraFailure: failure, mode: MomentMediaKind.photo);
    }
  }

  /// Asks the server what the next upload here would cost.
  Future<void> refreshAllowance() async {
    final fix = state.fix;

    if (fix == null) {
      return;
    }

    try {
      final allowance = await ref.read(momentsApiProvider).allowance(
            latitude: fix.latitude,
            longitude: fix.longitude,
          );

      state = state.copyWith(allowance: allowance, isAllowanceKnown: true);
    } catch (_) {
      // Offline, or not signed in. The optimistic default stands and the screen does not claim
      // to know: a capture that turns out to need an ad is refused with a code that says so.
      //
      // Caught broadly rather than as `ApiFailure`, which is the shape the interceptors produce.
      // An allowance is advice and decides nothing, so **nothing it can do should be able to stop
      // a capture** - and a narrower catch would mean a parse failure or a bug in this call took
      // the camera down with it, losing a Moment over a number the screen only displays.
      state = state.copyWith(isAllowanceKnown: false);
    }
  }

  void setMode(MomentMediaKind mode) {
    if (state.stage == CaptureStage.recording) {
      return;
    }

    state = state.copyWith(mode: mode, clearDraftProblem: true);
  }

  void setText(String text) {
    // Deliberately not normalised here. Rewriting text while somebody is typing - eating the
    // blank line they just made, moving their cursor - is worse than a counter that settles by
    // one or two when they save (D-67).
    state = state.copyWith(text: text, clearDraftProblem: true);
  }

  void setVisibility(MomentVisibility visibility) =>
      state = state.copyWith(visibility: visibility);

  /// Marks the place this capture will join as never-public, or withdraws that (D-84, option B).
  ///
  /// **Sets "Only me" as well when it is turned on, rather than refusing the pair later.** The
  /// server refuses a capture that is public and marks its place at once, because resolving that
  /// contradiction either way would decide something the user did not - so the screen must not be
  /// able to assemble one. Standing the visibility down here is the only resolution available
  /// before the request exists, and it is the conservative one.
  void setPlaceNeverPublic(bool neverPublic) {
    state = state.copyWith(
      placeNeverPublic: neverPublic,
      visibility: neverPublic && state.visibility == MomentVisibility.public
          ? MomentVisibility.onlyMe
          : state.visibility,
    );
  }

  /// Takes a photo and moves to the review stage.
  Future<void> takePhoto() async {
    final camera = _camera;

    if (camera == null || state.stage == CaptureStage.recording) {
      return;
    }

    try {
      final capture = await camera.takePhoto();

      state = state.copyWith(
        capture: capture,
        stage: CaptureStage.reviewing,
        clearDraftProblem: true,
      );
    } on CameraFailure catch (failure) {
      state = state.copyWith(cameraFailure: failure);
    }
  }

  /// Starts recording, and stops it at the limit without being asked.
  ///
  /// The app stops at 15 seconds rather than letting the user run past it and refusing
  /// afterwards, because a clip thrown away after being recorded is a moment nobody can get back.
  Future<void> startRecording() async {
    final camera = _camera;

    if (camera == null || state.stage == CaptureStage.recording) {
      return;
    }

    try {
      await camera.startVideo();
    } on CameraFailure catch (failure) {
      state = state.copyWith(cameraFailure: failure);

      return;
    }

    state = state.copyWith(
      stage: CaptureStage.recording,
      recordedSoFar: Duration.zero,
      clearDraftProblem: true,
    );

    _recordingTimer?.cancel();
    _recordingTimer = Timer.periodic(const Duration(milliseconds: 200), (timer) {
      final elapsed = state.recordedSoFar + const Duration(milliseconds: 200);

      state = state.copyWith(recordedSoFar: elapsed);

      if (elapsed >= videoRecordingLimit) {
        timer.cancel();

        // Fire and forget: stopRecording is idempotent on the stage, and awaiting inside a timer
        // callback would hold the tick.
        stopRecording();
      }
    });
  }

  Future<void> stopRecording() async {
    final camera = _camera;

    _recordingTimer?.cancel();
    _recordingTimer = null;

    if (camera == null || state.stage != CaptureStage.recording) {
      return;
    }

    try {
      final capture = await camera.stopVideo();

      state = state.copyWith(capture: capture, stage: CaptureStage.reviewing);
    } on CameraFailure catch (failure) {
      state = state.copyWith(
        cameraFailure: failure,
        stage: CaptureStage.framing,
      );
    }
  }

  /// Throws away what was captured and goes back to the preview.
  ///
  /// The file is the camera's temporary one and has not been adopted yet, so there is nothing of
  /// the app's to clean up: the plugin's directory is the plugin's to tidy, and deleting a path
  /// handed over by a plugin is not something to do on a guess.
  void retake() {
    state = state.copyWith(
      clearCapture: true,
      stage: CaptureStage.framing,
      recordedSoFar: Duration.zero,
      clearDraftProblem: true,
    );
  }

  /// Writes the Moment to this device and queues it.
  ///
  /// Returns true when it was stored. **Stored means on this phone**, not on the server: the
  /// screen may close, and the list shows what is still waiting.
  Future<bool> save() async {
    final fix = state.fix;

    if (fix == null) {
      state = state.copyWith(draftProblem: MomentDraftProblem.locationUnknown);

      return false;
    }

    state = state.copyWith(
      stage: CaptureStage.saving,
      clearDraftProblem: true,
      clearSaveFailure: true,
    );

    final capture = state.capture;

    final draft = MomentDraft(
      capturedAt: DateTime.now(),
      latitude: fix.latitude,
      longitude: fix.longitude,
      accuracyMeters: fix.accuracyMeters,
      isMocked: fix.isMocked,
      visibility: state.visibility,
      placeNeverPublic: state.placeNeverPublic,
      text: state.text,
      mediaSourcePath: capture?.path,
      mediaKind: capture?.kind,
      mediaDuration: capture?.duration,
    );

    try {
      final result = await ref.read(momentCaptureServiceProvider).capture(draft);

      switch (result) {
        case MomentCaptured():
          state = state.copyWith(stage: CaptureStage.saved);

          // Try to deliver it now. Whether this succeeds has no bearing on whether the Moment
          // was captured, which is why it is not awaited for the result.
          ref.read(outboxWorkerProvider).drain().ignore();

          return true;

        case MomentCaptureRejected(:final problem):
          state = state.copyWith(
            stage: capture == null ? CaptureStage.framing : CaptureStage.reviewing,
            draftProblem: problem,
          );

          return false;
      }
    } catch (error) {
      // The disk, usually. The capture is not stored and the screen says so rather than closing
      // and leaving the user to assume it was.
      state = state.copyWith(
        stage: capture == null ? CaptureStage.framing : CaptureStage.reviewing,
        saveFailureMessage: 'This Moment could not be saved on this device.',
      );

      return false;
    }
  }
}

final momentCaptureControllerProvider =
    NotifierProvider<MomentCaptureController, MomentCaptureState>(
  MomentCaptureController.new,
);
