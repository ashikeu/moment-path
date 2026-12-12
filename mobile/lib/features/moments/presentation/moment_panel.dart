import 'dart:io';

import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../../data/local/app_database.dart';
import '../../../design_system/components/state_views.dart';
import '../../../design_system/tokens.dart';
import '../data/moments_api.dart';
import '../domain/moment.dart';
import '../state/moment_providers.dart';

/// Your Moment: what this device has captured.
///
/// Deliberately a list of **this device's** captures rather than a feed from the server. The
/// Moments a user made are theirs whether or not the upload has happened, and a screen that
/// listed only what the server had confirmed would make a Moment captured on a train disappear
/// until the train reached a city.
///
/// Which means each row has to say where it stands, honestly (M-08). Three states exist and all
/// three are shown: on this device and confirmed, on this device and waiting, and refused with a
/// reason the user can act on.
class MomentPanel extends ConsumerWidget {
  const MomentPanel({super.key, this.onCapture, this.onOpen});

  /// Opens the capture screen. Passed in rather than navigated to from here, because this panel
  /// is one half of a shell branch and the route it pushes belongs to the branch, not the panel.
  final VoidCallback? onCapture;

  /// Opens one Moment, by its device identifier. Passed in for the same reason.
  final void Function(String clientMomentId)? onOpen;

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final moments = ref.watch(capturedMomentsProvider);

    return Column(
      children: [
        Padding(
          padding: const EdgeInsets.all(Spacing.md),
          child: SizedBox(
            width: double.infinity,
            child: FilledButton.icon(
              key: const Key('open-capture'),
              onPressed: onCapture,
              icon: const Icon(Icons.camera_alt_outlined),
              label: const Text('Capture a Moment'),
            ),
          ),
        ),
        Expanded(
          child: moments.when(
            loading: () => const LoadingView(),
            error: (error, stackTrace) => const ErrorView(
              title: 'Your Moments could not be read',
              body: 'The Moments on this device could not be loaded. Capturing still works.',
            ),
            data: (rows) => rows.isEmpty
                ? const EmptyView(
                    icon: Icons.camera_alt_outlined,
                    title: 'No Moments captured yet',
                    body:
                        'A Moment is a photo, a 15-second video or a few words, recorded where '
                        'you are. Capture one and it is stored on this device straight away.',
                  )
                : ListView.separated(
                    padding: const EdgeInsets.fromLTRB(Spacing.md, 0, Spacing.md, Spacing.md),
                    itemCount: rows.length,
                    separatorBuilder: (context, index) => const SizedBox(height: Spacing.sm),
                    itemBuilder: (context, index) =>
                        _MomentTile(moment: rows[index], onOpen: onOpen),
                  ),
          ),
        ),
      ],
    );
  }
}

class _MomentTile extends ConsumerWidget {
  const _MomentTile({required this.moment, this.onOpen});

  final CapturedMoment moment;
  final void Function(String clientMomentId)? onOpen;

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final theme = Theme.of(context);
    final status = _MomentStatus.of(moment);

    return Card(
      margin: EdgeInsets.zero,
      child: InkWell(
        key: Key('open-${moment.clientMomentId}'),
        borderRadius: Radii.cardRadius,
        onTap: onOpen == null ? null : () => onOpen!(moment.clientMomentId),
        child: Padding(
          padding: const EdgeInsets.all(Spacing.md),
          child: Row(
            crossAxisAlignment: CrossAxisAlignment.start,
            children: [
              _Thumbnail(moment: moment),
              const SizedBox(width: Spacing.md),
              Expanded(
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.start,
                  children: [
                    Text(
                      _caption(moment),
                      style: theme.textTheme.bodyMedium,
                      maxLines: 2,
                      overflow: TextOverflow.ellipsis,
                    ),
                    const SizedBox(height: Spacing.xs),
                    Text(_when(moment.capturedAt), style: theme.textTheme.bodySmall),
                    const SizedBox(height: Spacing.sm),
                    _StatusChip(status: status),
                    if (status.detail != null) ...[
                      const SizedBox(height: Spacing.xs),
                      Text(
                        status.detail!,
                        style: theme.textTheme.bodySmall?.copyWith(color: theme.colorScheme.error),
                      ),
                    ],
                  ],
                ),
              ),
              IconButton(
                key: Key('delete-${moment.clientMomentId}'),
                icon: const Icon(Icons.delete_outline),
                tooltip: 'Delete this Moment',
                onPressed: () => _confirmDelete(context, ref),
              ),
            ],
          ),
        ),
      ),
    );
  }

  /// Asks first, because a Moment is not recoverable.
  ///
  /// Deletion is the one operation the rules allow from anywhere at any time, which makes it the
  /// one operation a mis-tap can complete. A dialog is cheap; the photograph is not.
  Future<void> _confirmDelete(BuildContext context, WidgetRef ref) async {
    final confirmed = await showDialog<bool>(
      context: context,
      builder: (context) => AlertDialog(
        title: const Text('Delete this Moment?'),
        content: const Text(
          'It will be removed from this device and from your account. This cannot be undone.',
        ),
        actions: [
          TextButton(onPressed: () => Navigator.of(context).pop(false), child: const Text('Keep')),
          FilledButton(
            key: const Key('confirm-delete'),
            onPressed: () => Navigator.of(context).pop(true),
            child: const Text('Delete'),
          ),
        ],
      ),
    );

    if (confirmed ?? false) {
      await ref.read(momentCaptureServiceProvider).delete(moment.clientMomentId);
    }
  }

  static String _caption(CapturedMoment moment) {
    final text = moment.momentText;

    if (text != null && text.trim().isNotEmpty) {
      return text;
    }

    return switch (moment.mediaKind) {
      MomentMediaKind.photo => 'A photo of this place',
      MomentMediaKind.video => 'A video of this place',
      null => 'A Moment here',
    };
  }

  /// A plain, local description of when this happened.
  ///
  /// Not a relative time ("3 minutes ago"), because nothing on this list rebuilds on a clock and
  /// a stale relative time is a small lie. The stored value keeps its offset (D-37), and it is
  /// shown in local time because that is where the person was standing.
  static String _when(DateTime capturedAt) {
    final local = capturedAt.toLocal();

    String two(int value) => value.toString().padLeft(2, '0');

    return '${local.year}-${two(local.month)}-${two(local.day)} '
        '${two(local.hour)}:${two(local.minute)}';
  }
}

class _Thumbnail extends StatelessWidget {
  const _Thumbnail({required this.moment});

  final CapturedMoment moment;

  @override
  Widget build(BuildContext context) {
    final theme = Theme.of(context);
    final path = moment.mediaPath;

    const size = 64.0;

    Widget placeholder(IconData icon) => Container(
      width: size,
      height: size,
      decoration: BoxDecoration(
        color: theme.colorScheme.surfaceContainerHighest,
        borderRadius: BorderRadius.circular(Radii.sm),
      ),
      child: Icon(icon, color: theme.colorScheme.onSurfaceVariant),
    );

    if (path == null) {
      return placeholder(Icons.notes_outlined);
    }

    if (moment.mediaKind == MomentMediaKind.video) {
      return placeholder(Icons.videocam_outlined);
    }

    return ClipRRect(
      borderRadius: BorderRadius.circular(Radii.sm),
      child: Image.file(
        File(path),
        width: size,
        height: size,
        fit: BoxFit.cover,
        // The file can be gone: a user can clear the app's storage, and a restore from a backup
        // brings rows back without the files. A tile that says so beats a broken image, and the
        // row is still a real Moment on the server.
        errorBuilder: (context, error, stackTrace) =>
            placeholder(Icons.image_not_supported_outlined),
      ),
    );
  }
}

/// Where a captured Moment stands, in the three states that actually exist.
class _MomentStatus {
  const _MomentStatus({required this.label, required this.icon, required this.tone, this.detail});

  final String label;
  final IconData icon;
  final _StatusTone tone;

  /// What the user has to do, when there is something.
  final String? detail;

  static _MomentStatus of(CapturedMoment moment) {
    if (moment.syncedAt != null) {
      return const _MomentStatus(
        label: 'Saved to your account',
        icon: Icons.cloud_done_outlined,
        tone: _StatusTone.good,
      );
    }

    final refusal = moment.serverRefusalCode;

    if (refusal != null) {
      return _MomentStatus(
        label: 'Not accepted',
        icon: Icons.error_outline,
        tone: _StatusTone.error,
        detail: _explain(refusal),
      );
    }

    return const _MomentStatus(
      label: 'On this device, waiting to upload',
      icon: Icons.cloud_upload_outlined,
      tone: _StatusTone.pending,
    );
  }

  /// The stored code turned into something a person can act on.
  ///
  /// The code is what was persisted, never a message from the server, so this mapping is the only
  /// place the wording lives and it can be corrected without a migration. An unrecognised code
  /// gets an honest fallback rather than being hidden: a Moment that did not upload and cannot say
  /// why is still something the user is entitled to see.
  static String _explain(String code) {
    final refusal = MomentRefusal.values.firstWhere(
      (candidate) => candidate.code == code,
      orElse: () => MomentRefusal.other,
    );

    return switch (refusal) {
      MomentRefusal.rewardedAdRequired =>
        'Both free uploads at this place are used. Rewarded ads are not available in this build '
            'yet, so this file cannot be uploaded - the words were saved.',
      MomentRefusal.mediaLimitReached =>
        'This place already holds the maximum number of files. Remove one of them and capture '
            'again.',
      MomentRefusal.outsideMomentRadius =>
        'This change needs you to be at the place the Moment records.',
      MomentRefusal.currentLocationUnknown =>
        'Your place could not be established accurately enough to accept this.',
      MomentRefusal.unsupportedMediaType => 'That file is not a kind this product stores.',
      MomentRefusal.mediaTooLarge => 'That file is larger than this product stores.',
      MomentRefusal.mediaUnreadable =>
        'The file could not be read as the kind it was sent as. Capture it again.',
      MomentRefusal.videoTooLong => 'That video is longer than 15 seconds.',
      MomentRefusal.duplicateCapture => 'A Moment already exists at this place at that exact time.',
      MomentRefusal.other => 'The server did not accept this Moment, and gave the reason "$code".',
    };
  }
}

enum _StatusTone { good, pending, error }

class _StatusChip extends StatelessWidget {
  const _StatusChip({required this.status});

  final _MomentStatus status;

  @override
  Widget build(BuildContext context) {
    final theme = Theme.of(context);

    final colour = switch (status.tone) {
      _StatusTone.good => AppColors.trackingActive,
      _StatusTone.pending => AppColors.syncPending,
      _StatusTone.error => theme.colorScheme.error,
    };

    return Row(
      mainAxisSize: MainAxisSize.min,
      children: [
        Icon(status.icon, size: Sizes.iconSm, color: colour),
        const SizedBox(width: Spacing.xs),
        Flexible(
          child: Text(status.label, style: theme.textTheme.labelMedium?.copyWith(color: colour)),
        ),
      ],
    );
  }
}
