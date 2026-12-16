import 'dart:io';

import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../../core/formatting/app_formats.dart';
import '../../../core/privacy/published_coordinate.dart';
import '../../../data/local/app_database.dart';
import '../../../design_system/components/notice_banner.dart';
import '../../../design_system/components/state_views.dart';
import '../../../design_system/tokens.dart';
import '../data/captured_moment_media.dart';
import '../domain/moment.dart';
import '../domain/moment_editability.dart';
import '../domain/moment_limits.dart';
import '../domain/moment_place.dart';
import '../domain/moment_text.dart';
import '../domain/published_disclosure.dart';
import '../state/moment_providers.dart';
import 'first_publish_dialog.dart';
import 'never_public_dialog.dart';
import '../state/moment_viewer_controller.dart';

/// One Moment: what was captured, where it stands, and what may still be changed.
///
/// **The screen's main job is to make D-52 legible.** Editing a Moment is a function of being at
/// the place it records, which is a rule no other app has, so the screen states where the user is
/// relative to the Moment, what that permits, and why - before they reach for a button. A greyed
/// control with no explanation would read as a bug.
class MomentViewerScreen extends ConsumerWidget {
  const MomentViewerScreen({super.key, required this.clientMomentId});

  final String clientMomentId;

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final row = ref.watch(capturedMomentProvider(clientMomentId));

    return Scaffold(
      appBar: AppBar(title: const Text('Moment')),
      body: row.when(
        loading: () => const LoadingView(),
        error: (error, stackTrace) => const ErrorView(
          title: 'This Moment could not be read',
          body: 'It could not be loaded from this device.',
        ),
        data: (moment) => moment == null
            ? const EmptyView(
                icon: Icons.delete_outline,
                title: 'This Moment is gone',
                body: 'It has been deleted from this device and from your account.',
              )
            : _Body(moment: moment, clientMomentId: clientMomentId),
      ),
    );
  }
}

class _Body extends ConsumerWidget {
  const _Body({required this.moment, required this.clientMomentId});

  final CapturedMoment moment;
  final String clientMomentId;

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final state = ref.watch(momentViewerControllerProvider(clientMomentId));
    final controller =
        ref.read(momentViewerControllerProvider(clientMomentId).notifier);

    if (state.isCameraOpen) {
      return _ReplacementCamera(state: state, controller: controller);
    }

    return SafeArea(
      child: ListView(
        padding: const EdgeInsets.all(Spacing.md),
        children: [
          _Media(moment: moment, state: state, controller: controller),
          const SizedBox(height: Spacing.md),
          _EditabilityBanner(state: state, controller: controller),
          const SizedBox(height: Spacing.md),
          if (state.message case final message?) ...[
            NoticeBanner(
              key: const Key('viewer-message'),
              icon: state.isMessageAProblem
                  ? Icons.error_outline
                  : Icons.check_circle_outline,
              tone: state.isMessageAProblem ? NoticeTone.error : NoticeTone.good,
              title: state.isMessageAProblem ? 'Not changed' : 'Changed',
              body: message,
            ),
            const SizedBox(height: Spacing.md),
          ],
          _Caption(moment: moment, state: state, controller: controller),
          const SizedBox(height: Spacing.md),
          _Visibility(moment: moment, state: state, controller: controller),
          const SizedBox(height: Spacing.md),
          _Published(moment: moment),
          _Facts(moment: moment),
          const SizedBox(height: Spacing.lg),
          _DeleteButton(clientMomentId: clientMomentId, controller: controller),
        ],
      ),
    );
  }
}

/// The photo or video, from this device if it still has it and from the server if it does not.
class _Media extends StatelessWidget {
  const _Media({
    required this.moment,
    required this.state,
    required this.controller,
  });

  final CapturedMoment moment;
  final MomentViewerState state;
  final MomentViewerController controller;

  @override
  Widget build(BuildContext context) {
    final theme = Theme.of(context);

    if (moment.mediaKind == null) {
      return NoticeBanner(
        key: const Key('viewer-no-media'),
        icon: Icons.notes_outlined,
        tone: NoticeTone.neutral,
        title: 'A Moment of words',
        body: 'Nothing was photographed here. You can add a photo while you are at the place.',
        trailing: state.action == ViewerAction.savingMedia
            ? null
            : OutlinedButton.icon(
                key: const Key('add-media'),
                onPressed: controller.verdict.isPermitted ? controller.openCamera : null,
                icon: const Icon(Icons.photo_camera_outlined),
                label: const Text('Add a photo'),
              ),
      );
    }

    return Column(
      crossAxisAlignment: CrossAxisAlignment.stretch,
      children: [
        ClipRRect(
          borderRadius: Radii.cardRadius,
          child: AspectRatio(
            aspectRatio: 3 / 4,
            child: _MediaSurface(
              moment: moment,
              state: state,
              controller: controller,
            ),
          ),
        ),
        const SizedBox(height: Spacing.sm),
        if (moment.mediaDurationMs case final ms?)
          Text(
            // The server's measurement, not the app's stopwatch: this is the number the
            // 15-second rule was applied to (D-60).
            'Video, ${(ms / 1000).toStringAsFixed(1)} seconds',
            style: theme.textTheme.bodySmall,
          ),
        const SizedBox(height: Spacing.sm),
        Row(
          children: [
            Expanded(
              child: OutlinedButton.icon(
                key: const Key('replace-media'),
                onPressed: controller.verdict.isPermitted && !state.isBusy
                    ? controller.openCamera
                    : null,
                icon: const Icon(Icons.photo_camera_outlined),
                label: const Text('Replace'),
              ),
            ),
            const SizedBox(width: Spacing.sm),
            Expanded(
              child: OutlinedButton.icon(
                key: const Key('remove-media'),
                // Deliberately **not** gated on the verdict. Removing is not rewriting, so it is
                // allowed from anywhere (D-52) - and a user who regrets a photograph must not have
                // to travel to delete it.
                onPressed: state.isBusy ? null : () => _confirmRemoval(context),
                icon: const Icon(Icons.hide_image_outlined),
                label: const Text('Remove'),
              ),
            ),
          ],
        ),
      ],
    );
  }

  /// Asks first, because the file is not recoverable and the free upload it spent is not refunded.
  Future<void> _confirmRemoval(BuildContext context) async {
    final confirmed = await showDialog<bool>(
      context: context,
      builder: (context) => AlertDialog(
        title: const Text('Remove this file?'),
        content: const Text(
          'The photo or video is deleted from your account and from this device. It frees a '
          'storage slot at this place, but it does not give back a free upload.',
        ),
        actions: [
          TextButton(
            onPressed: () => Navigator.of(context).pop(false),
            child: const Text('Keep'),
          ),
          FilledButton(
            key: const Key('confirm-remove-media'),
            onPressed: () => Navigator.of(context).pop(true),
            child: const Text('Remove'),
          ),
        ],
      ),
    );

    if (confirmed ?? false) {
      await controller.removeMedia();
    }
  }
}

class _MediaSurface extends StatelessWidget {
  const _MediaSurface({
    required this.moment,
    required this.state,
    required this.controller,
  });

  final CapturedMoment moment;
  final MomentViewerState state;
  final MomentViewerController controller;

  @override
  Widget build(BuildContext context) {
    final theme = Theme.of(context);
    final path = moment.mediaPath;

    Widget surface(Widget child) => ColoredBox(
          color: theme.colorScheme.surfaceContainerHighest,
          child: Center(child: child),
        );

    if (state.serverMedia case final bytes?) {
      // Turned here, because the file cannot say which way up it is any more. The server destroys
      // a photograph's metadata as it arrives (M-06), and the EXIF orientation tag goes with the
      // coordinate it sat beside - so these bytes are the pixels in the order the sensor recorded
      // them, and a phone held upright records them on their side. The server reports the
      // orientation instead, and this is where it is spent.
      //
      // The locally captured file below needs none of this: it is the camera's own file with its
      // EXIF intact, which `Image.file` reads for itself.
      return _Oriented(
        orientation: moment.orientation,
        child: Image.memory(
          bytes,
          key: const Key('viewer-media-downloaded'),
          fit: BoxFit.cover,
        ),
      );
    }

    if (moment.mediaKind == MomentMediaKind.video) {
      // No player yet: the Image Viewer and Video Player arrive with the feed in Phase 10, and a
      // half-built player here would be a worse answer than saying what is stored.
      return surface(
        Column(
          mainAxisSize: MainAxisSize.min,
          children: [
            const Icon(Icons.videocam, size: Sizes.iconLg),
            const SizedBox(height: Spacing.sm),
            Padding(
              padding: const EdgeInsets.symmetric(horizontal: Spacing.md),
              child: Text(
                'Playback arrives with the Moments feed. The clip is stored.',
                textAlign: TextAlign.center,
                style: theme.textTheme.bodySmall,
              ),
            ),
          ],
        ),
      );
    }

    if (path != null) {
      return Image.file(
        File(path),
        key: const Key('viewer-media-local'),
        fit: BoxFit.cover,
        errorBuilder: (context, error, stackTrace) =>
            surface(_Download(state: state, controller: controller)),
      );
    }

    return surface(_Download(state: state, controller: controller));
  }
}

/// Offers to fetch the file, for a row that has outlived its local copy.
class _Download extends StatelessWidget {
  const _Download({required this.state, required this.controller});

  final MomentViewerState state;
  final MomentViewerController controller;

  @override
  Widget build(BuildContext context) {
    if (state.isFetchingMedia) {
      return const CircularProgressIndicator();
    }

    return Column(
      mainAxisSize: MainAxisSize.min,
      children: [
        const Icon(Icons.cloud_download_outlined, size: Sizes.iconLg),
        const SizedBox(height: Spacing.sm),
        Padding(
          padding: const EdgeInsets.symmetric(horizontal: Spacing.md),
          child: Text(
            // Said precisely, because "missing" would be wrong: the file is on the server and
            // this device simply no longer has it.
            'This device no longer has the file. It is still in your account.',
            textAlign: TextAlign.center,
            style: Theme.of(context).textTheme.bodySmall,
          ),
        ),
        const SizedBox(height: Spacing.sm),
        OutlinedButton.icon(
          key: const Key('download-media'),
          onPressed: controller.fetchMediaFromServer,
          icon: const Icon(Icons.download),
          label: const Text('Download it'),
        ),
      ],
    );
  }
}

/// Where the user is, relative to the Moment, and what that allows (D-52).
class _EditabilityBanner extends StatelessWidget {
  const _EditabilityBanner({required this.state, required this.controller});

  final MomentViewerState state;
  final MomentViewerController controller;

  @override
  Widget build(BuildContext context) {
    if (state.isLocating) {
      return const NoticeBanner(
        key: Key('verdict-locating'),
        icon: Icons.my_location,
        tone: NoticeTone.neutral,
        title: 'Finding where you are',
        body: 'This Moment can be changed while you are at the place it records.',
      );
    }

    final verdict = controller.verdict;
    final distance = controller.distanceMeters;

    final retake = OutlinedButton.icon(
      key: const Key('refresh-location'),
      onPressed: controller.refreshLocation,
      icon: const Icon(Icons.refresh),
      label: const Text('Check again'),
    );

    return NoticeBanner(
      key: Key('verdict-${verdict.name}'),
      icon: verdict.isPermitted ? Icons.edit_location_alt : Icons.edit_off_outlined,
      tone: verdict.isPermitted ? NoticeTone.good : NoticeTone.warning,
      title: verdict.isPermitted
          ? 'You are still here'
          : switch (verdict) {
              MomentEditVerdict.outsideRadius => distance == null
                  ? 'You have left this place'
                  : 'You are about ${_distance(distance)} away',
              MomentEditVerdict.fixTooInaccurate => 'Your location is too rough to be sure',
              _ => 'Where you are is not known yet',
            },
      body: verdict.explanation,

      // Offered on every refusal except having walked away, where a better fix changes nothing
      // and a button suggesting otherwise would be a small lie.
      trailing: verdict == MomentEditVerdict.outsideRadius ? null : retake,
    );
  }

  /// Rounded the way a person would say it, because the exact metre is not the point.
  static String _distance(double meters) => meters >= 1000
      ? '${(meters / 1000).toStringAsFixed(1)} km'
      : '${meters.round()} m';
}

/// The caption, and the two things that can be done to it.
class _Caption extends StatelessWidget {
  const _Caption({
    required this.moment,
    required this.state,
    required this.controller,
  });

  final CapturedMoment moment;
  final MomentViewerState state;
  final MomentViewerController controller;

  @override
  Widget build(BuildContext context) {
    final theme = Theme.of(context);

    if (state.isEditingCaption) {
      final remaining = MomentLimits.maxTextGraphemes -
          MomentText.countGraphemes(state.caption);

      return Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          _CaptionField(
            initialText: moment.momentText ?? '',
            onChanged: controller.setCaption,
          ),
          const SizedBox(height: Spacing.xs),
          Align(
            alignment: Alignment.centerRight,
            child: Text(
              key: const Key('viewer-caption-counter'),
              remaining >= 0
                  ? '$remaining characters left'
                  : '${-remaining} characters over',
              style: theme.textTheme.bodySmall?.copyWith(
                color: remaining < 0 ? theme.colorScheme.error : null,
              ),
            ),
          ),
          const SizedBox(height: Spacing.sm),
          Row(
            children: [
              Expanded(
                child: TextButton(
                  key: const Key('cancel-caption'),
                  onPressed: controller.cancelEditingCaption,
                  child: const Text('Cancel'),
                ),
              ),
              const SizedBox(width: Spacing.sm),
              Expanded(
                child: FilledButton(
                  key: const Key('save-caption'),
                  onPressed: remaining < 0 || state.isBusy
                      ? null
                      : controller.saveCaption,
                  child: Text(
                    state.action == ViewerAction.savingText ? 'Saving' : 'Save words',
                  ),
                ),
              ),
            ],
          ),
        ],
      );
    }

    final text = moment.momentText;
    final hasText = text != null && text.trim().isNotEmpty;

    return Column(
      crossAxisAlignment: CrossAxisAlignment.stretch,
      children: [
        Text(
          hasText ? text : 'No words were written here.',
          key: const Key('viewer-caption'),
          style: hasText
              ? theme.textTheme.bodyLarge
              : theme.textTheme.bodyMedium
                  ?.copyWith(color: theme.colorScheme.onSurfaceVariant),
        ),
        const SizedBox(height: Spacing.sm),
        Row(
          children: [
            Expanded(
              child: OutlinedButton.icon(
                key: const Key('edit-caption'),
                // The one control on this screen that D-52 actually freezes, along with
                // replacing the file. Everything else stays available from anywhere.
                onPressed: controller.verdict.isPermitted && !state.isBusy
                    ? controller.beginEditingCaption
                    : null,
                icon: const Icon(Icons.edit_outlined),
                label: Text(hasText ? 'Change the words' : 'Add words'),
              ),
            ),
            if (hasText) ...[
              const SizedBox(width: Spacing.sm),
              Expanded(
                child: OutlinedButton.icon(
                  key: const Key('remove-caption'),
                  onPressed: state.isBusy ? null : controller.removeCaption,
                  icon: const Icon(Icons.format_clear),
                  label: const Text('Remove'),
                ),
              ),
            ],
          ],
        ),
      ],
    );
  }
}

/// Turns and mirrors a downloaded photograph into the way up it was taken.
///
/// Quarter turns rather than an arbitrary angle, because EXIF only ever states quarter turns, and
/// `RotatedBox` turns during layout - so a portrait photograph is laid out as a portrait rather
/// than as a landscape rotated inside a landscape-shaped hole, which is what `Transform` would
/// give.
///
/// The four mirrored orientations are honoured too. They come from a front camera with its mirror
/// setting on, and flattening them to a plain rotation would show somebody's selfie reversed.
class _Oriented extends StatelessWidget {
  const _Oriented({required this.orientation, required this.child});

  final MediaOrientation orientation;
  final Widget child;

  @override
  Widget build(BuildContext context) {
    if (orientation == MediaOrientation.normal) {
      return child;
    }

    final turned = RotatedBox(quarterTurns: orientation.quarterTurns, child: child);

    if (!orientation.isMirrored) {
      return turned;
    }

    return Transform(
      alignment: Alignment.center,
      transform: Matrix4.identity()..scaleByDouble(-1.0, 1.0, 1.0, 1.0),
      child: turned,
    );
  }
}

/// The text field itself, stateful so the cursor stays where the user put it.
///
/// A `TextEditingController` built in `build` from the controller's state would be a new
/// controller on every keystroke, and setting its selection to the end each time means **the
/// cursor jumps to the end of the text whenever anybody edits the middle of a sentence**. The
/// field owns its controller; the state owns the value the counter and the save button read.
class _CaptionField extends StatefulWidget {
  const _CaptionField({required this.initialText, required this.onChanged});

  final String initialText;
  final ValueChanged<String> onChanged;

  @override
  State<_CaptionField> createState() => _CaptionFieldState();
}

class _CaptionFieldState extends State<_CaptionField> {
  late final TextEditingController _controller =
      TextEditingController(text: widget.initialText);

  @override
  void dispose() {
    _controller.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    return TextField(
      key: const Key('viewer-caption-field'),
      autofocus: true,
      minLines: 3,
      maxLines: 8,
      controller: _controller,
      onChanged: widget.onChanged,
      decoration: const InputDecoration(
        labelText: 'What happened here',
        border: OutlineInputBorder(),
      ),
    );
  }
}

class _Visibility extends StatelessWidget {
  const _Visibility({
    required this.moment,
    required this.state,
    required this.controller,
  });

  final CapturedMoment moment;
  final MomentViewerState state;
  final MomentViewerController controller;

  @override
  Widget build(BuildContext context) {
    final theme = Theme.of(context);

    return Column(
      crossAxisAlignment: CrossAxisAlignment.start,
      children: [
        Text('Who can see this', style: theme.textTheme.labelLarge),
        const SizedBox(height: Spacing.sm),
        SegmentedButton<MomentVisibility>(
          key: const Key('viewer-visibility'),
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

              // **Withheld rather than offered-and-refused** (D-84, option B). The server refuses
              // it either way and says why, so this is about not putting a control in front of
              // somebody that their own standing decision forbids - the switch below is the one
              // that governs it, and it is a finger's width away.
              enabled: !moment.placeNeverPublic,
            ),
          ],
          selected: {moment.visibility},
          // Never gated on the verdict, which is a reading of D-52 and is flagged as one (I-34):
          // the rule protects the record from being rewritten, and a user who cannot unshare from
          // where they are is trapped with a published Moment they regret.
          onSelectionChanged: state.isBusy
              ? null
              : (selected) => _choose(context, selected.first),
        ),
        const SizedBox(height: Spacing.sm),
        _NeverPublic(moment: moment, state: state, controller: controller),
      ],
    );
  }

  /// Applies a choice, asking first if it is the one that cannot be undone.
  ///
  /// **Only the first public Moment at a place is asked about.** A place acquires its approximated
  /// point the first time something at it becomes public and never loses it (D-73): the first
  /// share is a permanent disclosure about a location, and the second discloses nothing that is
  /// not already disclosed. Asking every time would train the user to dismiss the one that
  /// mattered, and asking when unsharing would be asking permission to undo something - which
  /// I-34 says must never be in the way.
  Future<void> _choose(BuildContext context, MomentVisibility chosen) async {
    final isFirstPublish = chosen == MomentVisibility.public &&
        PublishedDisclosure.wouldPublishForTheFirstTime(moment);

    if (isFirstPublish && !await confirmFirstPublish(context)) {
      // Declining is not a choice of "only me" - it is the absence of a choice, so the control
      // springs back to what the Moment already was and nothing is sent.
      return;
    }

    await controller.setVisibility(chosen);
  }

}

/// The standing answer to the publish question, for this Moment's **place** (D-84, option B).
///
/// **A switch rather than a button, because it is a setting and not an act.** It says what is
/// true of the place and can be turned either way; the control above it says what is true of this
/// one Moment. Keeping them adjacent is deliberate - the mark is the reason the Public segment is
/// unavailable, and a disabled control whose explanation is on another screen explains nothing.
///
/// It is worded about the place throughout, including in the confirmation, because marking affects
/// every Moment here - including ones captured on another phone that this device has never seen.
class _NeverPublic extends StatelessWidget {
  const _NeverPublic({
    required this.moment,
    required this.state,
    required this.controller,
  });

  final CapturedMoment moment;
  final MomentViewerState state;
  final MomentViewerController controller;

  @override
  Widget build(BuildContext context) {
    final theme = Theme.of(context);

    return SwitchListTile(
      key: const Key('viewer-never-public'),
      contentPadding: EdgeInsets.zero,
      value: moment.placeNeverPublic,
      onChanged: state.isBusy ? null : (wanted) => _set(context, wanted),
      title: const Text('Keep this place off Globe'),
      subtitle: Text(
        moment.placeNeverPublic
            ? 'Nothing captured here can be made public while this is on.'
            : 'Applies to every Moment you capture at this place, not just this one.',
        style: theme.textTheme.bodySmall,
      ),
    );
  }

  /// Applies the switch, asking first only when marking would change something already shared.
  ///
  /// Withdrawing asks nothing: it publishes nothing and makes nothing public, so there is nothing
  /// to warn about. Marking asks when this place has public Moments or has already published,
  /// which are the two things the flag cannot simply undo.
  Future<void> _set(BuildContext context, bool wanted) async {
    if (wanted) {
      final hasPublishedPoint = moment.publicLatitude != null;

      // **Asked of this row, which is all this screen can see.** A sibling Moment here that is
      // public does not reach this widget, so the dialog can understate what will change - it
      // names this Moment's own state. The service is what actually makes them all private, and
      // the message it reports afterwards says so in the plural.
      final hasPublicMoments = moment.visibility == MomentVisibility.public;

      // **Asked only when one of them is true.** Neither means nothing is being undone: nothing
      // here is public, this place has never published, and the mark itself comes off in a tap.
      // A question asked anyway is the one D-81 refused to ask - it would teach the user to
      // dismiss the dialog that does matter.
      if ((hasPublicMoments || hasPublishedPoint) &&
          !await confirmNeverPublic(
            context,
            hasPublicMoments: hasPublicMoments,
            hasPublishedPoint: hasPublishedPoint,
          )) {
        return;
      }
    }

    await controller.setPlaceNeverPublic(wanted);
  }
}

/// What Globe has published about this Moment's place, when there is anything to say.
///
/// **Here because this is where the decision is made.** D-78 gave the owner the published point so
/// they could judge whether to publish again; part 6 drew it on the map and part 7 put it in the
/// place sheet, both of which a user who never opens a map never sees - and the control that
/// publishes is on this screen, a finger's width above. The place sheet answers "what does Globe
/// show about this place"; this answers "what did *this* do".
class _Published extends StatelessWidget {
  const _Published({required this.moment});

  final CapturedMoment moment;

  @override
  Widget build(BuildContext context) {
    final disclosure = PublishedDisclosure.of(moment);

    if (disclosure == PublishedDisclosure.neverPublished) {
      // Most Moments. The thing worth saying about a private Moment is what publishing would do,
      // and that is said by the dialog, at the moment it would happen.
      return const SizedBox.shrink();
    }

    final offset = PublishedDisclosure.offsetMeters(moment);
    final distance = offset == null ? null : AppFormats.distance(offset);
    final publishedAt = moment.publicPublishedAt;

    final body = switch (disclosure) {
      PublishedDisclosure.publicAwaitingPoint => CapturedPlace.whatGlobeShows,
      PublishedDisclosure.published =>
        'Globe shows this place as a point '
            '${distance ?? 'up to ${PublishedCoordinate.approximateBound}'} from where '
            'you really were, inside a circle ${PublishedCoordinate.approximateBound} '
            'wide. It is the same point for every Moment you capture here, and it never '
            'moves.',
      PublishedDisclosure.publishedButPrivate =>
        'This Moment is not public now, but this place was published once and Globe '
            'still shows it${distance == null ? '' : ', $distance from where you really were'}. '
            'A published point never moves and never goes away.',
      PublishedDisclosure.neverPublished => '',
    };

    // The gap belongs to the banner rather than to the list, so that the ordinary case - a private
    // Moment with nothing to say - leaves no hole between the control and the facts.
    return Padding(
      padding: const EdgeInsets.only(bottom: Spacing.md),
      child: NoticeBanner(
        key: const Key('viewer-published'),
        icon: Icons.public,
        tone: NoticeTone.neutral,
        title: disclosure == PublishedDisclosure.publishedButPrivate
            ? 'This place is still on Globe'
            : 'What Globe shows',
        body: publishedAt == null
            ? body
            : '$body Published ${AppFormats.date(publishedAt)}.',
      ),
    );
  }
}

/// When, where, and whether the server has it.
class _Facts extends StatelessWidget {
  const _Facts({required this.moment});

  final CapturedMoment moment;

  @override
  Widget build(BuildContext context) {
    final theme = Theme.of(context);
    final local = moment.capturedAt.toLocal();

    String two(int value) => value.toString().padLeft(2, '0');

    final rows = <(String, String)>[
      (
        'Captured',
        '${local.year}-${two(local.month)}-${two(local.day)} '
            '${two(local.hour)}:${two(local.minute)}',
      ),
      ('Accurate to', '${moment.accuracyMeters.round()} m'),
      (
        'In your account',
        moment.syncedAt != null
            ? 'Yes'
            : moment.serverRefusalCode != null
                ? 'No - it was not accepted'
                : 'Not yet - waiting to upload',
      ),
    ];

    return Column(
      crossAxisAlignment: CrossAxisAlignment.start,
      children: [
        for (final (label, value) in rows)
          Padding(
            padding: const EdgeInsets.only(bottom: Spacing.xs),
            child: Row(
              children: [
                SizedBox(
                  width: 130,
                  child: Text(label, style: theme.textTheme.bodySmall),
                ),
                Expanded(
                  child: Text(value, style: theme.textTheme.bodyMedium),
                ),
              ],
            ),
          ),

        // The coordinates themselves are deliberately not shown as numbers. They are the most
        // sensitive thing on the row (A-01), a screenshot of this screen is a share, and nothing
        // a user can do with six decimal places here is worth that.
        Text(
          'Where this happened is stored with the Moment and is never shown to anybody else '
          'at this precision.',
          style: theme.textTheme.bodySmall,
        ),
      ],
    );
  }
}

class _DeleteButton extends StatelessWidget {
  const _DeleteButton({required this.clientMomentId, required this.controller});

  final String clientMomentId;
  final MomentViewerController controller;

  @override
  Widget build(BuildContext context) {
    return OutlinedButton.icon(
      key: const Key('delete-moment'),
      onPressed: () => _confirm(context),
      icon: const Icon(Icons.delete_outline),
      label: const Text('Delete this Moment'),
      style: OutlinedButton.styleFrom(
        foregroundColor: Theme.of(context).colorScheme.error,
      ),
    );
  }

  Future<void> _confirm(BuildContext context) async {
    final navigator = Navigator.of(context);

    final confirmed = await showDialog<bool>(
      context: context,
      builder: (context) => AlertDialog(
        title: const Text('Delete this Moment?'),
        content: const Text(
          'It will be removed from this device and from your account. This cannot be undone. '
          'Deleting works even with no connection - it is queued and sent when there is one.',
        ),
        actions: [
          TextButton(
            onPressed: () => Navigator.of(context).pop(false),
            child: const Text('Keep'),
          ),
          FilledButton(
            key: const Key('confirm-delete-moment'),
            onPressed: () => Navigator.of(context).pop(true),
            child: const Text('Delete'),
          ),
        ],
      ),
    );

    if (confirmed ?? false) {
      await controller.delete();

      // Back to the list, which shows it as being deleted until the server confirms. Staying here
      // would mean watching a Moment the user has already said goodbye to.
      if (navigator.canPop()) {
        navigator.pop();
      }
    }
  }
}

/// The camera, for replacing or adding a file without leaving the Moment.
class _ReplacementCamera extends StatelessWidget {
  const _ReplacementCamera({required this.state, required this.controller});

  final MomentViewerState state;
  final MomentViewerController controller;

  @override
  Widget build(BuildContext context) {
    final capture = state.capture;

    return SafeArea(
      child: Column(
        children: [
          Expanded(
            child: Padding(
              padding: const EdgeInsets.all(Spacing.md),
              child: Column(
                children: [
                  if (state.cameraFailure case final failure?)
                    NoticeBanner(
                      key: const Key('viewer-camera-unavailable'),
                      icon: Icons.no_photography_outlined,
                      tone: NoticeTone.warning,
                      title: 'No camera',
                      body: failure.userMessage,
                    )
                  else
                    Expanded(
                      child: ClipRRect(
                        borderRadius: Radii.cardRadius,
                        child: capture == null
                            ? _Live(controller: controller)
                            : Image.file(
                                File(capture.path),
                                key: const Key('viewer-replacement-preview'),
                                fit: BoxFit.contain,
                              ),
                      ),
                    ),
                ],
              ),
            ),
          ),
          _ReplacementActions(state: state, controller: controller),
        ],
      ),
    );
  }
}

class _Live extends StatelessWidget {
  const _Live({required this.controller});

  final MomentViewerController controller;

  @override
  Widget build(BuildContext context) {
    final camera = controller.camera;

    return ColoredBox(
      color: Theme.of(context).colorScheme.surfaceContainerHighest,
      child: camera != null && camera.isReady
          ? camera.buildPreview()
          : const Center(child: CircularProgressIndicator()),
    );
  }
}

class _ReplacementActions extends StatelessWidget {
  const _ReplacementActions({required this.state, required this.controller});

  final MomentViewerState state;
  final MomentViewerController controller;

  @override
  Widget build(BuildContext context) {
    final theme = Theme.of(context);
    final hasCapture = state.capture != null;
    final isSaving = state.action == ViewerAction.savingMedia;

    return Container(
      padding: const EdgeInsets.all(Spacing.md),
      decoration: BoxDecoration(
        color: theme.colorScheme.surfaceContainerLow,
        border: Border(top: BorderSide(color: theme.colorScheme.outlineVariant)),
      ),
      child: Column(
        mainAxisSize: MainAxisSize.min,
        children: [
          // Said before the shutter rather than after it, because a replacement is charged like
          // any other upload (I-33) and the free tier at a place is spent once.
          Text(
            'Replacing the file is charged like a new upload at this place.',
            style: theme.textTheme.bodySmall,
            textAlign: TextAlign.center,
          ),
          const SizedBox(height: Spacing.sm),
          Row(
            children: [
              Expanded(
                child: TextButton(
                  key: const Key('cancel-replacement'),
                  onPressed: isSaving ? null : controller.closeCamera,
                  child: const Text('Cancel'),
                ),
              ),
              const SizedBox(width: Spacing.sm),
              if (hasCapture) ...[
                Expanded(
                  child: OutlinedButton(
                    key: const Key('retake-replacement'),
                    onPressed: isSaving ? null : controller.discardReplacement,
                    child: const Text('Retake'),
                  ),
                ),
                const SizedBox(width: Spacing.sm),
                Expanded(
                  child: FilledButton(
                    key: const Key('keep-replacement'),
                    onPressed: isSaving ? null : controller.keepReplacement,
                    child: Text(isSaving ? 'Uploading' : 'Use this'),
                  ),
                ),
              ] else
                Expanded(
                  child: FilledButton.icon(
                    key: const Key('take-replacement'),
                    onPressed: state.cameraFailure != null
                        ? null
                        : controller.takeReplacement,
                    icon: const Icon(Icons.photo_camera),
                    label: const Text('Take photo'),
                  ),
                ),
            ],
          ),
        ],
      ),
    );
  }
}
