import 'dart:typed_data';

import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../../data/local/app_database.dart';
import '../../../services/sync/outbox_providers.dart';
import '../../tracking/domain/location_fix.dart';
import '../../tracking/domain/tracking_profile.dart';
import '../../tracking/service/location_source.dart';
import '../../tracking/state/tracking_providers.dart';
import '../data/moments_api.dart';
import '../domain/moment.dart';
import '../domain/moment_draft.dart';
import '../domain/moment_editability.dart';
import '../service/moment_camera.dart';
import '../service/moment_edit_service.dart';
import 'moment_providers.dart';

/// What the viewer is doing.
enum ViewerAction {
  none,
  savingText,
  removingText,
  savingMedia,
  removingMedia,
  visibility,

  /// Marking the place never-public, or withdrawing that (D-84, option B).
  placeNeverPublic,
}

/// Everything the viewer draws from, besides the row itself.
///
/// The row is **not** in here deliberately: it is watched from the database through
/// [capturedMomentProvider], so an edit that succeeds updates the screen because the row changed,
/// not because this controller copied it. A second copy of the Moment held here is how a screen
/// ends up showing a caption the database no longer has.
class MomentViewerState {
  const MomentViewerState({
    this.fix,
    this.isLocating = true,
    this.caption = '',
    this.isEditingCaption = false,
    this.action = ViewerAction.none,
    this.message,
    this.isMessageAProblem = false,
    this.serverMedia,
    this.isFetchingMedia = false,
    this.capture,
    this.cameraFailure,
    this.isCameraOpen = false,
  });

  /// Where the device is now. Null until the first fix, or when there is none to be had.
  final LocationFix? fix;

  /// True while the first fix is still being taken.
  ///
  /// Kept apart from a null fix so the screen can say "finding you" rather than "you have left",
  /// which is the difference between a wait and a refusal.
  final bool isLocating;

  /// The caption being typed, while [isEditingCaption].
  final String caption;
  final bool isEditingCaption;

  final ViewerAction action;

  /// What just happened, in the user's terms.
  final String? message;
  final bool isMessageAProblem;

  /// The file's bytes fetched from the server, for a Moment whose local copy has gone.
  final Uint8List? serverMedia;
  final bool isFetchingMedia;

  /// A replacement the camera has just produced, waiting to be kept or discarded.
  final CameraCapture? capture;

  final CameraFailure? cameraFailure;

  /// True while the replacement camera is on screen.
  final bool isCameraOpen;

  bool get isBusy => action != ViewerAction.none;

  MomentViewerState copyWith({
    LocationFix? fix,
    bool clearFix = false,
    bool? isLocating,
    String? caption,
    bool? isEditingCaption,
    ViewerAction? action,
    String? message,
    bool clearMessage = false,
    bool? isMessageAProblem,
    Uint8List? serverMedia,
    bool clearServerMedia = false,
    bool? isFetchingMedia,
    CameraCapture? capture,
    bool clearCapture = false,
    CameraFailure? cameraFailure,
    bool clearCameraFailure = false,
    bool? isCameraOpen,
  }) {
    return MomentViewerState(
      fix: clearFix ? null : fix ?? this.fix,
      isLocating: isLocating ?? this.isLocating,
      caption: caption ?? this.caption,
      isEditingCaption: isEditingCaption ?? this.isEditingCaption,
      action: action ?? this.action,
      message: clearMessage ? null : message ?? this.message,
      isMessageAProblem: isMessageAProblem ?? this.isMessageAProblem,
      serverMedia: clearServerMedia ? null : serverMedia ?? this.serverMedia,
      isFetchingMedia: isFetchingMedia ?? this.isFetchingMedia,
      capture: clearCapture ? null : capture ?? this.capture,
      cameraFailure:
          clearCameraFailure ? null : cameraFailure ?? this.cameraFailure,
      isCameraOpen: isCameraOpen ?? this.isCameraOpen,
    );
  }
}

/// Drives the screen that shows one Moment.
///
/// **The unusual thing this screen has to do is explain a permission that depends on where the
/// user is standing** (D-52). Everything here exists for that: a fix is taken on open and can be
/// retaken, the verdict is computed from it against the Moment's own coordinates, and each action
/// is offered or withheld accordingly - with the reason said out loud, because "the button does
/// nothing" is the worst possible explanation of a rule this unusual.
class MomentViewerController extends Notifier<MomentViewerState> {
  MomentViewerController(this.clientMomentId);

  final String clientMomentId;

  MomentCamera? _camera;

  MomentCamera? get camera => _camera;

  @override
  MomentViewerState build() {
    ref.onDispose(() {
      _camera?.dispose();
      _camera = null;
    });

    Future.microtask(refreshLocation);

    return const MomentViewerState();
  }

  /// The row this viewer is showing, or null once it has gone.
  CapturedMoment? get _row => ref.read(capturedMomentProvider(clientMomentId)).value;

  /// Whether an edit is allowed from where the device is now.
  ///
  /// Recomputed on demand rather than stored, so it cannot be stale: the answer depends on the
  /// current fix and on the Moment's coordinates, and both are read from their own source.
  MomentEditVerdict get verdict {
    final row = _row;

    if (row == null) {
      return MomentEditVerdict.noFix;
    }

    return MomentEditability.verdictFor(
      momentLatitude: row.latitude,
      momentLongitude: row.longitude,
      fix: state.fix,
    );
  }

  /// How far the device thinks it is from the Moment.
  double? get distanceMeters {
    final row = _row;

    if (row == null) {
      return null;
    }

    return MomentEditability.distanceFrom(
      momentLatitude: row.latitude,
      momentLongitude: row.longitude,
      fix: state.fix,
    );
  }

  /// Takes a fresh fix.
  ///
  /// Offered as an action as well as run on open, because this is the one screen where a better
  /// fix changes what the user is allowed to do. A user standing in the right place with a vague
  /// fix should be able to ask again rather than be told to come back later.
  Future<void> refreshLocation() async {
    state = state.copyWith(isLocating: true);

    try {
      final fix = await ref
          .read(locationSourceProvider)
          .currentFix(TrackingProfile.balanced);

      state = state.copyWith(
        fix: fix,
        clearFix: fix == null,
        isLocating: false,
      );
    } on LocationStreamException {
      // No fix is a state the screen describes, not an error it reports: indoors, or a
      // permission withdrawn since the capture. Either way the Moment is readable.
      state = state.copyWith(clearFix: true, isLocating: false);
    }
  }

  /// Starts editing the caption, seeded with what is there now.
  void beginEditingCaption() {
    state = state.copyWith(
      isEditingCaption: true,
      caption: _row?.momentText ?? '',
      clearMessage: true,
    );
  }

  void cancelEditingCaption() =>
      state = state.copyWith(isEditingCaption: false, caption: '');

  /// Deliberately not normalised while typing, for the reason capture does not (D-67).
  void setCaption(String caption) =>
      state = state.copyWith(caption: caption, clearMessage: true);

  Future<void> saveCaption() async {
    final row = _row;

    if (row == null || state.isBusy) {
      return;
    }

    state = state.copyWith(action: ViewerAction.savingText, clearMessage: true);

    final result = await ref.read(momentEditServiceProvider).editText(
          clientMomentId: clientMomentId,
          momentLatitude: row.latitude,
          momentLongitude: row.longitude,
          fix: state.fix,
          text: state.caption,
        );

    _report(result, done: 'The words were changed.');

    if (result is MomentEditApplied) {
      state = state.copyWith(isEditingCaption: false, caption: '');
    }
  }

  Future<void> removeCaption() async {
    if (state.isBusy) {
      return;
    }

    state = state.copyWith(action: ViewerAction.removingText, clearMessage: true);

    _report(
      await ref.read(momentEditServiceProvider).removeText(clientMomentId),
      done: 'The words were removed.',
    );
  }

  Future<void> setVisibility(MomentVisibility visibility) async {
    if (state.isBusy) {
      return;
    }

    state = state.copyWith(action: ViewerAction.visibility, clearMessage: true);

    _report(
      await ref.read(momentEditServiceProvider).changeVisibility(
            clientMomentId: clientMomentId,
            visibility: visibility,
          ),
      done: 'Who can see this was changed.',
    );
  }

  /// Marks this Moment's **place** never-public, or withdraws that (D-84, option B).
  ///
  /// **Marking makes every Moment at this place private, including this one**, so the message says
  /// so rather than reporting a flag that was set. The row this screen draws is watched from the
  /// database, so the visibility control springs to "Only me" because the row changed - not
  /// because anything here told it to.
  Future<void> setPlaceNeverPublic(bool neverPublic) async {
    if (state.isBusy) {
      return;
    }

    state = state.copyWith(
      action: ViewerAction.placeNeverPublic,
      clearMessage: true,
    );

    _report(
      await ref.read(momentEditServiceProvider).setPlaceNeverPublic(
            clientMomentId: clientMomentId,
            neverPublic: neverPublic,
          ),
      done: neverPublic
          ? 'This place is marked never public, and every Moment here is now private.'
          : 'This place can be put on Globe again. Nothing was published.',
    );
  }

  Future<void> removeMedia() async {
    if (state.isBusy) {
      return;
    }

    state = state.copyWith(action: ViewerAction.removingMedia, clearMessage: true);

    _report(
      await ref.read(momentEditServiceProvider).removeMedia(clientMomentId),
      done: 'The file was removed.',
    );

    // The bytes this screen had fetched are no longer this Moment's.
    state = state.copyWith(clearServerMedia: true);
  }

  /// Fetches the file from the server, for a Moment whose local copy has gone.
  ///
  /// A row can outlive its file: the user can clear the app's storage, and a restore from a backup
  /// brings rows back without them. The Moment is still on the server, so a viewer that could only
  /// read the local copy would show "missing" for something that is not missing at all.
  Future<void> fetchMediaFromServer() async {
    if (state.isFetchingMedia) {
      return;
    }

    state = state.copyWith(isFetchingMedia: true, clearMessage: true);

    try {
      final bytes = await ref.read(momentsApiProvider).mediaBytes(clientMomentId);

      state = state.copyWith(serverMedia: bytes, isFetchingMedia: false);
    } catch (_) {
      state = state.copyWith(
        isFetchingMedia: false,
        message: 'This file could not be downloaded.',
        isMessageAProblem: true,
      );
    }
  }

  /// Opens the camera to replace the file.
  ///
  /// Only ever reached from a permitted verdict, and it asks again here rather than trusting the
  /// screen: a fix can go stale between a button being drawn and a finger arriving on it, and the
  /// cost of being wrong is a camera opened for an upload that is going to be refused.
  Future<void> openCamera() async {
    if (!verdict.isPermitted) {
      state = state.copyWith(
        message: verdict.explanation,
        isMessageAProblem: true,
      );

      return;
    }

    state = state.copyWith(isCameraOpen: true, clearMessage: true, clearCapture: true);

    final camera = ref.read(momentCameraProvider);

    try {
      await camera.initialize();

      _camera = camera;
      state = state.copyWith(clearCameraFailure: true);
    } on CameraFailure catch (failure) {
      state = state.copyWith(cameraFailure: failure);
    }
  }

  Future<void> closeCamera() async {
    final camera = _camera;

    _camera = null;
    state = state.copyWith(
      isCameraOpen: false,
      clearCapture: true,
      clearCameraFailure: true,
    );

    await camera?.dispose();
  }

  Future<void> takeReplacement() async {
    final camera = _camera;

    if (camera == null) {
      return;
    }

    try {
      state = state.copyWith(capture: await camera.takePhoto());
    } on CameraFailure catch (failure) {
      state = state.copyWith(cameraFailure: failure);
    }
  }

  void discardReplacement() => state = state.copyWith(clearCapture: true);

  /// Uploads the replacement, which is charged like any other upload (I-33).
  Future<void> keepReplacement() async {
    final row = _row;
    final capture = state.capture;


    if (row == null || capture == null || state.isBusy) {
      return;
    }

    state = state.copyWith(action: ViewerAction.savingMedia, clearMessage: true);

    final result = await ref.read(momentEditServiceProvider).replaceMedia(
          clientMomentId: clientMomentId,
          momentLatitude: row.latitude,
          momentLongitude: row.longitude,
          fix: state.fix,
          sourcePath: capture.path,
          kind: capture.kind,
          duration: capture.duration,
        );

    _report(result, done: 'The file was replaced.');

    if (result is MomentEditApplied) {
      state = state.copyWith(clearServerMedia: true);

      await closeCamera();
    }
  }

  /// Queues a deletion. Always allowed, from anywhere (D-52).
  ///
  /// The one operation on this screen that works with no connection, which is why it is the one
  /// the screen offers when everything else is refused.
  Future<void> delete() async {
    await ref.read(momentCaptureServiceProvider).delete(clientMomentId);

    // Asked to go now, and it does not matter if it cannot: the deletion is in the queue either
    // way, and the row shows as being deleted until the server confirms.
    ref.read(outboxWorkerProvider).drain().ignore();
  }

  /// Turns a result into the one sentence the screen shows.
  void _report(MomentEditResult result, {required String done}) {
    final (message, isProblem) = switch (result) {
      MomentEditApplied() => (done, false),
      MomentEditRejected(:final problem) => (_describeProblem(problem), true),
      MomentEditRefused(:final refusal) => (_describeRefusal(refusal), true),

      // Deliberately not the server's message. Nothing from a response is shown as prose, and
      // "try again" is the only honest instruction for a failure that is not about this edit.
      MomentEditFailed() => (
          'This change could not be sent. An edit needs a connection, unlike capturing or '
              'deleting. Try again when you have one.',
          true,
        ),
    };

    state = state.copyWith(
      action: ViewerAction.none,
      message: message,
      isMessageAProblem: isProblem,
    );
  }

  static String _describeProblem(MomentDraftProblem problem) => switch (problem) {
        MomentDraftProblem.textTooLong =>
          'Those words are longer than this product stores.',
        MomentDraftProblem.nothingToSave =>
          'A Moment needs words or a file. Delete the Moment instead of emptying it.',
        MomentDraftProblem.locationUnknown =>
          'Where you are could not be established, and this change needs it.',
        MomentDraftProblem.mediaMissing =>
          'The photo is no longer where the camera left it. Take it again.',
        MomentDraftProblem.mediaTooLarge =>
          'That file is larger than this product stores. Take it again.',
        MomentDraftProblem.videoTooLong =>
          'A video may run up to 15 seconds.',
      };

  static String _describeRefusal(MomentRefusal refusal) => switch (refusal) {
        MomentRefusal.outsideMomentRadius =>
          'You have left this place, so this Moment can no longer be rewritten. You can still '
              'remove its words or its file, change who sees it, or delete it.',
        MomentRefusal.currentLocationUnknown =>
          'Your place could not be established accurately enough to make this change.',
        MomentRefusal.rewardedAdRequired =>
          'Both free uploads at this place are used. Rewarded ads are not available in this '
              'build yet, so the file cannot be replaced here.',
        MomentRefusal.mediaLimitReached =>
          'This place already holds the maximum number of files.',
        MomentRefusal.unsupportedMediaType =>
          'That file is not a kind this product stores.',
        MomentRefusal.mediaTooLarge =>
          'That file is larger than this product stores.',
        MomentRefusal.mediaUnreadable =>
          'The file could not be read as the kind it was sent as. Take it again.',
        MomentRefusal.videoTooLong => 'That video is longer than 15 seconds.',
        MomentRefusal.duplicateCapture =>
          'A Moment already exists at this place at that exact time.',

        // **The message names the repair, because the user has it on this screen.** This arrives
        // when the device offered Public at a place another phone marked and the refresh had not
        // brought the mark yet (D-80) - so the honest thing to say is what the server now knows
        // and what to do about it, not "not allowed".
        MomentRefusal.placeNeverPublic =>
          'This place is marked never public, so nothing here can go on Globe. Turn that off '
              'first if you want to publish it.',
        MomentRefusal.other => 'The server did not accept this change.',
      };
}

final momentViewerControllerProvider = NotifierProvider.autoDispose
    .family<MomentViewerController, MomentViewerState, String>(
  MomentViewerController.new,
);
