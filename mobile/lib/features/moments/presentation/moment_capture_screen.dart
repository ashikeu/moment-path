import 'dart:io';

import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../../core/privacy/published_coordinate.dart';
import '../../../design_system/components/notice_banner.dart';
import '../../../design_system/tokens.dart';
import '../domain/moment.dart';
import '../domain/moment_draft.dart';
import '../domain/moment_limits.dart';
import '../domain/moment_place.dart';
import '../domain/published_disclosure.dart';
import '../service/moment_camera.dart';
import '../state/moment_capture_controller.dart';
import '../state/moment_providers.dart';
import 'first_publish_dialog.dart';
import 'never_public_dialog.dart';

/// Capturing a Moment: the camera, the caption, and who may see it.
///
/// **There is no gallery button on this screen and there never will be one.** M-01 is a
/// camera-only rule and the server cannot enforce it - a photograph taken on this phone and one
/// chosen from its gallery are the same JPEG. The only place that rule can be kept is here, by
/// omission, which is why its absence is written down rather than left to be noticed.
class MomentCaptureScreen extends ConsumerWidget {
  const MomentCaptureScreen({super.key});

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final state = ref.watch(momentCaptureControllerProvider);
    final controller = ref.read(momentCaptureControllerProvider.notifier);

    return Scaffold(
      appBar: AppBar(
        title: const Text('Capture a Moment'),
        leading: IconButton(
          icon: const Icon(Icons.close),
          onPressed: () => Navigator.of(context).maybePop(),
          tooltip: 'Close',
        ),
      ),
      body: SafeArea(
        // A scrolling body with the controls **pinned below it**, rather than one long scroll.
        //
        // This is a correction rather than a preference. With the shutter at the bottom of a
        // single ListView, a live preview tall enough to frame a photograph in pushed the shutter,
        // the caption and the save button off the screen entirely: on a phone the first thing the
        // user had to do on the capture screen was scroll down to find out how to capture. A
        // camera's controls belong where every camera puts them, and where they cannot be pushed
        // anywhere by what is above them.
        child: Column(
          children: [
            Expanded(
              child: ListView(
                padding: const EdgeInsets.all(Spacing.md),
                children: [
                  _PlaceBanner(state: state),
                  const SizedBox(height: Spacing.md),
                  _AllowanceBanner(state: state),
                  const SizedBox(height: Spacing.md),
                  _CaptureSurface(state: state, controller: controller),
                  const SizedBox(height: Spacing.md),
                  _CaptionField(state: state, controller: controller),
                  const SizedBox(height: Spacing.md),
                  _VisibilityPicker(state: state, controller: controller),
                  if (state.draftProblem != null || state.saveFailureMessage != null) ...[
                    const SizedBox(height: Spacing.md),
                    _ProblemBanner(state: state),
                  ],
                ],
              ),
            ),
            _ActionBar(state: state, controller: controller),
          ],
        ),
      ),
    );
  }
}

/// The shutter and the save, pinned to the bottom of the screen.
///
/// Both are here because both are always available: a Moment can be a photograph, or words alone
/// (M-04), and which one the user is making is not known until they press something. Keeping them
/// out of the scroll view means neither can be pushed out of reach by a banner, a long caption or
/// a preview, which is exactly what happened when they lived at the end of one.
class _ActionBar extends StatelessWidget {
  const _ActionBar({required this.state, required this.controller});

  final MomentCaptureState state;
  final MomentCaptureController controller;

  @override
  Widget build(BuildContext context) {
    final theme = Theme.of(context);

    return Container(
      padding: const EdgeInsets.all(Spacing.md),
      decoration: BoxDecoration(
        color: theme.colorScheme.surfaceContainerLow,
        border: Border(top: BorderSide(color: theme.colorScheme.outlineVariant)),
      ),
      child: Column(
        mainAxisSize: MainAxisSize.min,
        children: [
          // Only while there is still a choice to make. Once something has been captured the
          // mode is a fact rather than a setting, and a toggle that silently did nothing would
          // be worse than no toggle.
          if (!state.hasMedia && state.hasCamera) ...[
            _ModeToggle(state: state, controller: controller),
            const SizedBox(height: Spacing.sm),
          ],
          Row(
            children: [
              if (state.hasCamera) ...[
                Expanded(
                  child: _CameraAction(state: state, controller: controller),
                ),
                const SizedBox(width: Spacing.sm),
              ],
              Expanded(
                child: _SaveButton(state: state, controller: controller),
              ),
            ],
          ),
        ],
      ),
    );
  }
}

/// Take, record, stop, or take again - whichever the stage allows.
class _CameraAction extends StatelessWidget {
  const _CameraAction({required this.state, required this.controller});

  final MomentCaptureState state;
  final MomentCaptureController controller;

  @override
  Widget build(BuildContext context) {
    if (state.hasMedia) {
      final isPhoto = state.capture!.kind == MomentMediaKind.photo;

      return OutlinedButton.icon(
        key: const Key('retake'),
        onPressed: controller.retake,
        icon: const Icon(Icons.replay),
        label: Text(isPhoto ? 'Retake' : 'Record again'),
      );
    }

    return _Shutter(state: state, controller: controller);
  }
}

/// Where this Moment will be recorded, and how certain that is.
///
/// Shown rather than assumed, because the place is the one thing a Moment cannot be saved without,
/// and because accuracy decides whether the Moment can be edited afterwards (D-52): a fix vaguer
/// than 100 m will not establish that the user is still here.
class _PlaceBanner extends StatelessWidget {
  const _PlaceBanner({required this.state});

  final MomentCaptureState state;

  @override
  Widget build(BuildContext context) {
    final theme = Theme.of(context);
    final fix = state.fix;

    if (fix == null) {
      return NoticeBanner(
        icon: Icons.location_disabled,
        tone: NoticeTone.warning,
        title: 'Waiting for your place',
        body:
            'A Moment records where it happened, so it cannot be saved until this device '
            'knows where you are.',
      );
    }

    final accuracy = fix.accuracyMeters.round();
    final isVague = fix.accuracyMeters > MomentLimits.sameLocationRadiusMeters;

    return NoticeBanner(
      icon: isVague ? Icons.my_location_outlined : Icons.my_location,
      tone: isVague ? NoticeTone.warning : NoticeTone.neutral,
      title: isVague
          ? 'Your place is only known to about $accuracy m'
          : 'Your place is known to about $accuracy m',
      // The consequence, not the number. A user has no reason to care about a radius until it
      // costs them the ability to fix a typo.
      body: isVague
          ? 'The Moment will be saved here, but you may not be able to edit it afterwards until '
                'the signal improves.'
          : null,
      titleStyle: theme.textTheme.bodySmall,
    );
  }
}

/// What a photo or video here would cost (D-49).
///
/// Asked before the shutter, because the worst moment to learn that an upload needs an ad is once
/// the photograph has been taken. It is advice and says so when it does not know: the server
/// re-decides every limit on the request that would spend it.
class _AllowanceBanner extends StatelessWidget {
  const _AllowanceBanner({required this.state});

  final MomentCaptureState state;

  @override
  Widget build(BuildContext context) {
    if (!state.isAllowanceKnown) {
      return NoticeBanner(
        key: const Key('allowance-unknown'),
        icon: Icons.cloud_off_outlined,
        tone: NoticeTone.neutral,
        title: 'Free uploads here are not confirmed yet',
        body:
            'Capture anyway. The server checks the allowance when this Moment reaches it, and '
            'will say if a rewarded ad is needed.',
      );
    }

    final allowance = state.allowance;

    if (state.isPlaceFull) {
      return NoticeBanner(
        key: const Key('allowance-full'),
        icon: Icons.block,
        tone: NoticeTone.warning,
        title: 'This place is full',
        body:
            'It already holds ${MomentLimits.maxStoredMediaPerLocation} files, which is the '
            'maximum. Remove one to add another - no ad lifts this. You can still write a '
            'Moment here.',
      );
    }

    if (state.needsAd) {
      return NoticeBanner(
        key: const Key('allowance-ad'),
        icon: Icons.ondemand_video_outlined,
        tone: NoticeTone.warning,
        title: 'A rewarded ad is needed for a file here',
        // Honest about I-12: there is no ad provider yet, so this upload will be refused. Saying
        // "watch an ad" with no ad to watch would be worse than saying nothing.
        body:
            'Both free uploads at this place are used. Rewarded ads are not available in this '
            'build yet, so a photo or video here will be refused - a written Moment will not.',
      );
    }

    final remaining = allowance.freeUploadsRemaining;

    return NoticeBanner(
      key: const Key('allowance-free'),
      icon: Icons.check_circle_outline,
      tone: NoticeTone.good,
      title: remaining == 1
          ? '1 free upload left at this place'
          : '$remaining free uploads left at this place',
      body:
          'The free uploads at a place are spent once and do not come back, even if you delete '
          'what you uploaded.',
    );
  }
}

/// The preview, the shutter, and what was captured.
class _CaptureSurface extends StatelessWidget {
  const _CaptureSurface({required this.state, required this.controller});

  final MomentCaptureState state;
  final MomentCaptureController controller;

  @override
  Widget build(BuildContext context) {
    if (state.hasMedia) {
      return _CaptureReview(state: state);
    }

    if (state.cameraFailure case final failure?) {
      return Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          NoticeBanner(
            key: const Key('camera-unavailable'),
            icon: Icons.no_photography_outlined,
            tone: NoticeTone.warning,
            title: 'No camera',
            body: failure.userMessage,
          ),
          // A refused permission is not fixed by asking the same question again - Android does
          // not ask twice - so this one leads to the only place it can be granted.
          if (failure.problem == CameraProblem.permissionDenied) ...[
            const SizedBox(height: Spacing.sm),
            OutlinedButton.icon(
              key: const Key('open-app-settings'),
              onPressed: () => controller.openAppSettings(),
              icon: const Icon(Icons.settings_outlined),
              label: const Text('Open app settings'),
            ),
          ],

          // Offered only where trying again can work. A device with no camera will not grow one.
          if (failure.problem == CameraProblem.failed) ...[
            const SizedBox(height: Spacing.sm),
            OutlinedButton.icon(
              key: const Key('retry-camera'),
              onPressed: controller.retryCamera,
              icon: const Icon(Icons.refresh),
              label: const Text('Try the camera again'),
            ),
          ],
        ],
      );
    }

    return _Preview(state: state, controller: controller);
  }
}

/// How tall a preview or a review image may be.
///
/// A ceiling rather than an aspect ratio alone. A 3:4 preview given a phone's full width is
/// taller than the screen, which is how the shutter ended up below the fold; bounding the height
/// keeps the caption and the sharing choice visible at the same time as the picture, which is
/// what the user is deciding about.
const double _previewMaxHeight = 340;

class _Preview extends StatelessWidget {
  const _Preview({required this.state, required this.controller});

  final MomentCaptureState state;
  final MomentCaptureController controller;

  @override
  Widget build(BuildContext context) {
    final camera = controller.camera;

    return Center(
      child: ConstrainedBox(
        constraints: const BoxConstraints(maxHeight: _previewMaxHeight),
        child: ClipRRect(
          borderRadius: Radii.cardRadius,
          child: AspectRatio(
            aspectRatio: 3 / 4,
            child: Stack(
              fit: StackFit.expand,
              children: [
                ColoredBox(
                  color: Theme.of(context).colorScheme.surfaceContainerHighest,
                  child: camera != null && camera.isReady
                      ? camera.buildPreview()
                      : const Center(child: CircularProgressIndicator()),
                ),
                if (state.stage == CaptureStage.recording)
                  Positioned(
                    top: Spacing.sm,
                    right: Spacing.sm,
                    child: _RecordingCountdown(state: state),
                  ),
              ],
            ),
          ),
        ),
      ),
    );
  }
}

/// The countdown to the 15-second limit.
///
/// A countdown rather than a stopwatch, on purpose: the limit is the thing the user needs to plan
/// around, and the app stops the recording itself at zero rather than letting somebody run past it
/// and refusing the clip afterwards. A moment recorded and then thrown away cannot be re-recorded.
class _RecordingCountdown extends StatelessWidget {
  const _RecordingCountdown({required this.state});

  final MomentCaptureState state;

  @override
  Widget build(BuildContext context) {
    final seconds = (state.recordingRemaining.inMilliseconds / 1000).ceil();

    return Container(
      key: const Key('recording-countdown'),
      padding: const EdgeInsets.symmetric(horizontal: Spacing.sm, vertical: Spacing.xs),
      decoration: BoxDecoration(
        color: Colors.black54,
        borderRadius: BorderRadius.circular(Radii.sm),
      ),
      child: Row(
        mainAxisSize: MainAxisSize.min,
        children: [
          const Icon(Icons.fiber_manual_record, color: Colors.redAccent, size: Sizes.iconSm),
          const SizedBox(width: Spacing.xs),
          Text('${seconds}s left', style: const TextStyle(color: Colors.white)),
        ],
      ),
    );
  }
}

class _ModeToggle extends StatelessWidget {
  const _ModeToggle({required this.state, required this.controller});

  final MomentCaptureState state;
  final MomentCaptureController controller;

  @override
  Widget build(BuildContext context) {
    return SegmentedButton<MomentMediaKind>(
      key: const Key('capture-mode'),
      segments: const [
        ButtonSegment(
          value: MomentMediaKind.photo,
          icon: Icon(Icons.photo_camera_outlined),
          label: Text('Photo'),
        ),
        ButtonSegment(
          value: MomentMediaKind.video,
          icon: Icon(Icons.videocam_outlined),
          label: Text('Video, 15s'),
        ),
      ],
      selected: {state.mode},
      onSelectionChanged: state.stage == CaptureStage.recording
          ? null
          : (selected) => controller.setMode(selected.first),
    );
  }
}

class _Shutter extends StatelessWidget {
  const _Shutter({required this.state, required this.controller});

  final MomentCaptureState state;
  final MomentCaptureController controller;

  @override
  Widget build(BuildContext context) {
    if (state.mode == MomentMediaKind.video) {
      final isRecording = state.stage == CaptureStage.recording;

      return FilledButton.icon(
        key: const Key('shutter-video'),
        onPressed: isRecording ? controller.stopRecording : controller.startRecording,
        icon: Icon(isRecording ? Icons.stop : Icons.videocam),
        label: Text(isRecording ? 'Stop' : 'Record'),
      );
    }

    return FilledButton.icon(
      key: const Key('shutter-photo'),
      onPressed: controller.takePhoto,
      icon: const Icon(Icons.photo_camera),
      label: const Text('Take photo'),
    );
  }
}

/// What was captured, with the chance to keep it or take it again.
class _CaptureReview extends StatelessWidget {
  const _CaptureReview({required this.state});

  final MomentCaptureState state;

  @override
  Widget build(BuildContext context) {
    final capture = state.capture!;
    final theme = Theme.of(context);
    final isPhoto = capture.kind == MomentMediaKind.photo;

    return Center(
      child: ConstrainedBox(
        constraints: const BoxConstraints(maxHeight: _previewMaxHeight),
        child: ClipRRect(
          borderRadius: Radii.cardRadius,
          child: AspectRatio(
            aspectRatio: 3 / 4,
            child: isPhoto
                ? Image.file(
                    File(capture.path),
                    key: const Key('capture-preview-photo'),
                    fit: BoxFit.cover,
                    // A file the camera wrote a moment ago, which can still fail to decode on a
                    // device under pressure. Saying so beats a red error box over the photograph.
                    errorBuilder: (context, error, stackTrace) =>
                        const Center(child: Text('This photo could not be shown.')),
                  )
                : ColoredBox(
                    key: const Key('capture-preview-video'),
                    color: theme.colorScheme.surfaceContainerHighest,
                    child: Center(
                      child: Column(
                        mainAxisSize: MainAxisSize.min,
                        children: [
                          const Icon(Icons.videocam, size: Sizes.iconLg),
                          const SizedBox(height: Spacing.sm),
                          Text(_describe(capture.duration)),
                        ],
                      ),
                    ),
                  ),
          ),
        ),
      ),
    );
  }

  /// The clip's length as the app measured it.
  ///
  /// Hedged wording, because this is the app's own stopwatch and the server reads the real length
  /// out of the file. The two will differ by a fraction, and the server's is the one the limit is
  /// applied to.
  static String _describe(Duration? duration) {
    if (duration == null) {
      return 'Video recorded';
    }

    final seconds = (duration.inMilliseconds / 1000).toStringAsFixed(1);

    return 'About $seconds seconds';
  }
}

/// The caption, with the count the limit is actually expressed in.
class _CaptionField extends StatelessWidget {
  const _CaptionField({required this.state, required this.controller});

  final MomentCaptureState state;
  final MomentCaptureController controller;

  @override
  Widget build(BuildContext context) {
    final theme = Theme.of(context);
    final remaining = state.graphemesRemaining;

    return Column(
      crossAxisAlignment: CrossAxisAlignment.stretch,
      children: [
        TextField(
          key: const Key('caption'),
          maxLines: 6,
          minLines: 3,
          onChanged: controller.setText,
          // No maxLength, deliberately. Flutter's counter counts UTF-16 code units, which would
          // tell a Bengali user they had used three characters for one, and its enforcement would
          // truncate mid-conjunct. The count below is the product's unit (D-51).
          decoration: const InputDecoration(
            labelText: 'Say something about this place',
            hintText: 'Optional. A photo on its own is a Moment too.',
            border: OutlineInputBorder(),
          ),
        ),
        const SizedBox(height: Spacing.xs),
        Align(
          alignment: Alignment.centerRight,
          child: Text(
            key: const Key('caption-counter'),
            remaining >= 0 ? '$remaining characters left' : '${-remaining} characters over',
            style: theme.textTheme.bodySmall?.copyWith(
              color: remaining < 0 ? theme.colorScheme.error : null,
            ),
          ),
        ),
      ],
    );
  }
}

/// Who may see this Moment, and the question that must be asked before the answer is "everybody".
///
/// **Stateful for one reason: the question is asked once per capture.** Agreeing and then toggling
/// through the three levels while writing a caption must not re-ask, because a question repeated
/// after it has been answered is the thing D-81 refused to do - it trains the user to dismiss the
/// one that mattered. The agreement belongs to this screen's visit rather than to the Moment, so it
/// lives here and not in the capture state, and it dies with the screen.
class _VisibilityPicker extends ConsumerStatefulWidget {
  const _VisibilityPicker({required this.state, required this.controller});

  final MomentCaptureState state;
  final MomentCaptureController controller;

  @override
  ConsumerState<_VisibilityPicker> createState() => _VisibilityPickerState();
}

class _VisibilityPickerState extends ConsumerState<_VisibilityPicker> {
  bool _hasAgreedToPublish = false;

  @override
  Widget build(BuildContext context) {
    final theme = Theme.of(context);
    final state = widget.state;

    // **Watched here and handed to the callback, rather than read when the user taps.** A stream
    // provider nothing is listening to has no value to read, so a `ref.read` at tap time would
    // answer "no places" every time and ask about every place - correct in the safe direction, and
    // useless. Watching is what makes the subscription exist; passing the list on makes the
    // dependency visible to anybody who might otherwise remove a watch whose result is unused.
    final places = ref.watch(capturedPlacesProvider).value ?? const <CapturedPlace>[];

    return Column(
      crossAxisAlignment: CrossAxisAlignment.start,
      children: [
        Text('Who can see this', style: theme.textTheme.labelLarge),
        const SizedBox(height: Spacing.sm),
        SegmentedButton<MomentVisibility>(
          key: const Key('visibility'),
          segments: [
            const ButtonSegment(
              value: MomentVisibility.onlyMe,
              icon: Icon(Icons.lock_outline),
              label: Text('Only me'),
            ),
            const ButtonSegment(
              value: MomentVisibility.earthMate,
              icon: Icon(Icons.people_outline),
              label: Text('Earth Mates'),
            ),
            ButtonSegment(
              value: MomentVisibility.public,
              icon: const Icon(Icons.public),
              label: const Text('Public'),

              // Withheld while the switch below is on, so the screen cannot assemble the one pair
              // the server refuses outright: public *and* marking its place (D-84, option B).
              enabled: !state.placeNeverPublic,
            ),
          ],
          selected: {state.visibility},
          onSelectionChanged: (selected) => _choose(selected.first, places),
        ),
        const SizedBox(height: Spacing.xs),
        Text(
          // **One of these two sentences used to be false.** Until Globe shipped, neither shared
          // level had a surface and this note said so for both. Globe is now a tab, so a public
          // Moment is seen by everybody the moment it is saved - and the screen was still telling
          // its user that it was "still only visible to you", directly above the control that
          // publishes it. Earth Mate is the half that is still true (E-02).
          switch (state.visibility) {
            MomentVisibility.public =>
              'Public Moments appear on Globe, at an approximated point up to '
                  '${PublishedCoordinate.approximateBound} from where you really were - '
                  'never your exact position. That point is created once and never moves '
                  'or goes away.',
            MomentVisibility.earthMate =>
              'Earth Mate sharing arrives in a later phase. Until then this Moment is '
                  'stored with that setting but is still only visible to you.',

            // **"and on any other you sign in to" used to be here, and was false.** Written in
            // part 10 while correcting the public line above it, which is the embarrassing part:
            // the refresh counts a Moment captured on another device and deliberately does not
            // insert it (I-40, D-80), so the app does not show it there. The claim was true of the
            // *account* and false of the product. It says less now, and what it says is true.
            MomentVisibility.onlyMe => 'Only you can see this Moment.',
          },
          style: theme.textTheme.bodySmall,
        ),
        const SizedBox(height: Spacing.xs),
        SwitchListTile(
          key: const Key('capture-never-public'),
          contentPadding: EdgeInsets.zero,
          value: state.placeNeverPublic,

          // **Pre-set from the place this capture would join, so the switch reports rather than
          // asks.** A place the user marked last week must not appear unmarked here, and the
          // matching is the same radius rule the server anchors with (D-49). A position matching
          // no place leaves it off, which is correct: there is nothing marked yet.
          onChanged: (wanted) => _mark(wanted, places),
          title: const Text('Keep this place off Globe'),
          subtitle: Text(
            state.placeNeverPublic
                ? 'Nothing captured here can be made public while this is on.'
                : 'Applies to every Moment at this place, not just this one.',
            style: theme.textTheme.bodySmall,
          ),
        ),
      ],
    );
  }

  /// Applies the switch, asking first only when it would change something already shared.
  ///
  /// **The question is asked of the place, not of this capture**, because there is no capture yet
  /// - so what it can warn about is what the device knows of the place it would join: whether
  /// anything there is public now, and whether it has published. A position matching no place has
  /// neither, and is marked with no question at all, which is right: there is nothing to undo.
  Future<void> _mark(bool wanted, List<CapturedPlace> places) async {
    if (!wanted) {
      widget.controller.setPlaceNeverPublic(false);

      return;
    }

    final fix = widget.state.fix;

    final place = fix == null
        ? null
        : PublishedDisclosure.nearestPlaceTo(
            fix.latitude,
            fix.longitude,
            places,
          );

    if (place != null && (place.isPublic || place.publicPoint != null)) {
      if (!await confirmNeverPublic(
        context,
        hasPublicMoments: place.isPublic,
        hasPublishedPoint: place.publicPoint != null,
      )) {
        return;
      }

      if (!mounted) {
        return;
      }
    }

    widget.controller.setPlaceNeverPublic(true);
  }

  /// Applies a choice, asking first if it would publish a place for the first time.
  ///
  /// **The question the viewer asks of a row, asked here of a position.** There is no row yet, so
  /// "has this place already published" cannot be read off `publicLatitude` (D-81); it is answered
  /// from the places this device already holds, by the radius rule the map groups with and the
  /// server anchors with (D-49). Every uncertainty in that answer points the same way - a fix that
  /// has not arrived, places that have not loaded, a place another phone published at (I-40) - and
  /// that way is to ask. Over-warning costs a tap; under-warning costs a disclosure that cannot be
  /// taken back.
  Future<void> _choose(
    MomentVisibility chosen,
    List<CapturedPlace> places,
  ) async {
    if (chosen != MomentVisibility.public || _hasAgreedToPublish) {
      widget.controller.setVisibility(chosen);

      return;
    }

    final fix = widget.state.fix;

    final wouldPublish = fix == null ||
        PublishedDisclosure.wouldPublishForTheFirstTimeAt(
          fix.latitude,
          fix.longitude,
          places,
        );

    if (wouldPublish && !await confirmFirstPublish(context)) {
      // Declining is the absence of a choice, not a choice of "only me": the selector springs back
      // to whatever the draft already said and nothing is changed.
      return;
    }

    if (!mounted) {
      return;
    }

    setState(() => _hasAgreedToPublish = true);
    widget.controller.setVisibility(chosen);
  }
}

class _ProblemBanner extends StatelessWidget {
  const _ProblemBanner({required this.state});

  final MomentCaptureState state;

  @override
  Widget build(BuildContext context) {
    final message = state.saveFailureMessage ?? _describe(state.draftProblem!);

    return NoticeBanner(
      key: const Key('capture-problem'),
      icon: Icons.error_outline,
      tone: NoticeTone.error,
      title: 'Not saved',
      body: message,
    );
  }

  static String _describe(MomentDraftProblem problem) => switch (problem) {
    MomentDraftProblem.nothingToSave =>
      'Write something or take a photo first - a Moment needs one of the two.',
    MomentDraftProblem.textTooLong =>
      'The caption is longer than ${MomentLimits.maxTextGraphemes} characters.',
    MomentDraftProblem.locationUnknown =>
      'This device does not know where you are yet, and a Moment records where it happened.',
    MomentDraftProblem.mediaMissing =>
      'The photo is no longer where the camera left it. Take it again.',
    MomentDraftProblem.mediaTooLarge =>
      'That file is larger than this product stores. Take it again.',
    MomentDraftProblem.videoTooLong =>
      'A video may run up to ${MomentLimits.maxVideoDuration.inSeconds} seconds.',
  };
}

class _SaveButton extends ConsumerWidget {
  const _SaveButton({required this.state, required this.controller});

  final MomentCaptureState state;
  final MomentCaptureController controller;

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final isSaving = state.stage == CaptureStage.saving;

    return FilledButton.icon(
      key: const Key('save-moment'),
      onPressed: state.canSave
          ? () async {
              final saved = await controller.save();

              if (saved && context.mounted) {
                Navigator.of(context).maybePop();
              }
            }
          : null,
      icon: isSaving
          ? const SizedBox(
              width: Sizes.iconSm,
              height: Sizes.iconSm,
              child: CircularProgressIndicator(strokeWidth: 2),
            )
          : const Icon(Icons.save_outlined),
      // "Save on this device" rather than "Save", because that is what the button does. The
      // upload happens when it can, and the list says what is still waiting (M-08).
      label: Text(isSaving ? 'Saving' : 'Save on this device'),
    );
  }
}
