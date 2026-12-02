import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';

import '../../../app/router/routes.dart';
import '../../../data/local/app_database.dart';
import '../../../design_system/components/state_views.dart';
import '../../../design_system/tokens.dart';
import '../domain/location_fix.dart';
import '../domain/tracking_profile.dart';
import '../domain/tracking_snapshot.dart';
import '../service/location_permissions.dart';
import '../state/tracking_controller.dart';
import '../state/tracking_providers.dart';
import 'tracking_formats.dart';

/// Your Path: start, pause, resume and stop recording, and what has been recorded so far.
///
/// The screen is built around telling the truth about tracking rather than around a single
/// Start button. Three things are visible that an app of this kind usually hides: whether the
/// background service is actually running, whether a gap is open right now, and how much of
/// what was recorded has reached the server. The approved product rules forbid presenting
/// best-effort tracking as continuous, and these are what make that promise observable.
class PathPanel extends ConsumerWidget {
  const PathPanel({super.key});

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final state = ref.watch(trackingControllerProvider);
    final controller = ref.read(trackingControllerProvider.notifier);
    final permission = state.permission;

    if (permission == null) {
      return const LoadingView(message: 'Checking location permission');
    }

    if (permission.authorization == LocationAuthorization.unavailable) {
      return const ErrorView(
        title: 'Location is not available on this device',
        body: 'Moment Path could not reach the location service at all, so no journey can be '
            'recorded here. Nothing has been lost, and nothing has been recorded.',
      );
    }

    if (!permission.servicesEnabled) {
      return PermissionDeniedView(
        title: 'Location is switched off',
        body: 'Moment Path records the journey you choose to record, and it cannot record '
            'anything while location is off for the whole device. Nothing has been lost.',
        onOpenSettings: controller.openLocationSettings,
        onRetry: controller.refreshPermission,
      );
    }

    if (!permission.canRecord) {
      return PermissionDeniedView(
        title: 'Location permission is needed',
        body: permission.canRequest
            ? 'Your Path records where you have been, so it needs location access. Nothing is '
                'recorded until you explicitly start a journey.'
            : 'Location access was declined for this app, so the system will not ask again. '
                'It can be granted from app settings.',
        onOpenSettings: permission.canRequest ? null : controller.openAppSettings,
        onRetry: permission.canRequest
            ? controller.requestPermission
            : controller.refreshPermission,
      );
    }

    return ListView(
      padding: const EdgeInsets.all(Spacing.md),
      children: [
        if (state.failureMessage != null)
          _Notice(
            icon: Icons.error_outline,
            tone: _NoticeTone.error,
            message: state.failureMessage!,
          ),
        if (state.isRecording && !state.backgroundServiceRunning)
          const _Notice(
            icon: Icons.info_outline,
            tone: _NoticeTone.warning,
            message: 'The background recording service is not running on this device, so '
                'recording may stop when the app is not open.',
          ),
        _TrackingCard(state: state),
        const SizedBox(height: Spacing.md),
        _BackgroundReadinessCard(state: state),
        const SizedBox(height: Spacing.md),
        if (!state.isRecording) const _ProfilePicker(),
        const SizedBox(height: Spacing.md),
        const _JourneyHistory(),
      ],
    );
  }
}

/// The live state of recording, and the controls.
class _TrackingCard extends ConsumerWidget {
  const _TrackingCard({required this.state});

  final TrackingUiState state;

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final theme = Theme.of(context);
    final controller = ref.read(trackingControllerProvider.notifier);
    final snapshot = state.snapshot;

    return Card(
      child: Padding(
        padding: const EdgeInsets.all(Spacing.md),
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.stretch,
          children: [
            Row(
              children: [
                _StatusDot(status: snapshot.status),
                const SizedBox(width: Spacing.sm),
                Expanded(
                  child: Text(
                    _statusTitle(snapshot.status),
                    style: theme.textTheme.titleMedium,
                  ),
                ),
                if (state.isBusy)
                  const SizedBox(
                    width: Sizes.iconMd,
                    height: Sizes.iconMd,
                    child: CircularProgressIndicator(strokeWidth: 2),
                  ),
              ],
            ),
            const SizedBox(height: Spacing.sm),
            Text(
              _statusExplanation(snapshot),
              style: theme.textTheme.bodySmall?.copyWith(
                color: theme.colorScheme.onSurfaceVariant,
              ),
            ),
            if (snapshot.isRecordingJourney) ...[
              const SizedBox(height: Spacing.md),
              _LiveStats(snapshot: snapshot),
            ],
            if (snapshot.hasOpenGap) ...[
              const SizedBox(height: Spacing.md),
              _OpenGapNotice(snapshot: snapshot),
            ],
            if (snapshot.lastExclusionReason != null && !snapshot.hasOpenGap) ...[
              const SizedBox(height: Spacing.sm),
              Text(
                'The last fix was not used: ${snapshot.lastExclusionReason!.label.toLowerCase()}.',
                style: theme.textTheme.bodySmall?.copyWith(
                  color: theme.colorScheme.onSurfaceVariant,
                ),
              ),
            ],
            const SizedBox(height: Spacing.md),
            _Controls(state: state, controller: controller),
          ],
        ),
      ),
    );
  }

  static String _statusTitle(TrackingStatus status) => switch (status) {
        TrackingStatus.idle => 'Not recording',
        TrackingStatus.recording => 'Recording',
        TrackingStatus.paused => 'Paused',
        TrackingStatus.interrupted => 'Recording interrupted',
      };

  static String _statusExplanation(TrackingSnapshot snapshot) => switch (snapshot.status) {
        TrackingStatus.idle =>
          'Nothing is recorded until you start a journey. Your Path never fills itself in.',
        TrackingStatus.recording =>
          'Your journey is being recorded, and recording continues when the app is closed. '
              'Android still does not guarantee it, so any interruption is recorded as a gap '
              'rather than smoothed over.',
        TrackingStatus.paused =>
          'Recording is paused. The pause is kept as a gap in the journey, not removed from it.',
        TrackingStatus.interrupted =>
          'The journey is still open, but no locations are arriving. The time this is taking is '
              'being recorded as a gap.',
      };
}

class _StatusDot extends StatelessWidget {
  const _StatusDot({required this.status});

  final TrackingStatus status;

  @override
  Widget build(BuildContext context) {
    final color = switch (status) {
      TrackingStatus.idle => AppColors.trackingGap,
      TrackingStatus.recording => AppColors.trackingActive,
      TrackingStatus.paused => AppColors.trackingPaused,
      TrackingStatus.interrupted => Theme.of(context).colorScheme.error,
    };

    return Container(
      width: Spacing.sm + Spacing.xs,
      height: Spacing.sm + Spacing.xs,
      decoration: BoxDecoration(color: color, shape: BoxShape.circle),
    );
  }
}

class _LiveStats extends StatelessWidget {
  const _LiveStats({required this.snapshot});

  final TrackingSnapshot snapshot;

  @override
  Widget build(BuildContext context) {
    final startedAt = snapshot.startedAt;
    final elapsed = startedAt == null
        ? Duration.zero
        : DateTime.now().difference(startedAt);

    return Wrap(
      spacing: Spacing.lg,
      runSpacing: Spacing.sm,
      children: [
        _Stat(label: 'Elapsed', value: TrackingFormats.duration(elapsed)),
        _Stat(
          label: 'Distance',
          value: TrackingFormats.distance(snapshot.distanceMeters),

          // Labelled approximate because it is: it accumulates from fixes that arrived in
          // order, and a journey still syncing reports less than its final length.
          hint: 'approximate',
        ),
        _Stat(label: 'Points used', value: '${snapshot.acceptedPointCount}'),
        if (snapshot.excludedPointCount > 0)
          _Stat(
            label: 'Points set aside',
            value: '${snapshot.excludedPointCount}',
            hint: 'kept, not counted',
          ),
        if (snapshot.gapCount > 0)
          _Stat(label: 'Gaps', value: '${snapshot.gapCount}'),
        if (snapshot.pendingUploadCount > 0)
          _Stat(
            label: 'Waiting to sync',
            value: '${snapshot.pendingUploadCount}',
            hint: 'stored on this device',
          ),
        if (snapshot.serverRejectedCount > 0)
          _Stat(
            label: 'Server refused',
            value: '${snapshot.serverRejectedCount}',
            hint: 'still on this device',
          ),
      ],
    );
  }
}

class _Stat extends StatelessWidget {
  const _Stat({required this.label, required this.value, this.hint});

  final String label;
  final String value;
  final String? hint;

  @override
  Widget build(BuildContext context) {
    final theme = Theme.of(context);

    return Column(
      crossAxisAlignment: CrossAxisAlignment.start,
      children: [
        Text(value, style: theme.textTheme.titleLarge),
        Text(
          label,
          style: theme.textTheme.labelSmall?.copyWith(
            color: theme.colorScheme.onSurfaceVariant,
          ),
        ),
        if (hint != null)
          Text(
            hint!,
            style: theme.textTheme.labelSmall?.copyWith(
              color: theme.colorScheme.onSurfaceVariant,
              fontStyle: FontStyle.italic,
            ),
          ),
      ],
    );
  }
}

class _OpenGapNotice extends StatelessWidget {
  const _OpenGapNotice({required this.snapshot});

  final TrackingSnapshot snapshot;

  @override
  Widget build(BuildContext context) {
    final theme = Theme.of(context);
    final since = snapshot.openGapSince;
    final reason = snapshot.openGapReason ?? TrackingGapReason.unknown;

    return Container(
      padding: const EdgeInsets.all(Spacing.sm),
      decoration: BoxDecoration(
        color: theme.colorScheme.surfaceContainerHighest,
        borderRadius: Radii.cardRadius,
        border: Border.all(color: AppColors.trackingGap),
      ),
      child: Row(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          const Icon(Icons.link_off, size: Sizes.iconSm, color: AppColors.trackingGap),
          const SizedBox(width: Spacing.sm),
          Expanded(
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.start,
              children: [
                Text(
                  since == null
                      ? 'A gap is open'
                      : 'A gap has been open since ${TrackingFormats.timeOfDay(since)}',
                  style: theme.textTheme.labelLarge,
                ),
                Text(
                  reason.description,
                  style: theme.textTheme.bodySmall?.copyWith(
                    color: theme.colorScheme.onSurfaceVariant,
                  ),
                ),
              ],
            ),
          ),
        ],
      ),
    );
  }
}

class _Controls extends StatelessWidget {
  const _Controls({required this.state, required this.controller});

  final TrackingUiState state;
  final TrackingController controller;

  @override
  Widget build(BuildContext context) {
    final busy = state.isBusy;
    final status = state.snapshot.status;

    if (status == TrackingStatus.idle) {
      return FilledButton.icon(
        onPressed: busy ? null : controller.start,
        icon: const Icon(Icons.play_arrow),
        label: const Text('Start recording'),
      );
    }

    return Row(
      children: [
        Expanded(
          child: status == TrackingStatus.paused
              ? FilledButton.icon(
                  onPressed: busy ? null : controller.resume,
                  icon: const Icon(Icons.play_arrow),
                  label: const Text('Resume'),
                )
              : FilledButton.tonalIcon(
                  onPressed: busy ? null : controller.pause,
                  icon: const Icon(Icons.pause),
                  label: const Text('Pause'),
                ),
        ),
        const SizedBox(width: Spacing.sm),
        Expanded(
          child: OutlinedButton.icon(
            onPressed: busy ? null : () => _confirmStop(context),
            icon: const Icon(Icons.stop),
            label: const Text('Stop'),
          ),
        ),
      ],
    );
  }

  /// Stopping is confirmed because it cannot be undone: a stopped journey never reopens, and
  /// resuming a walk means starting a second journey.
  Future<void> _confirmStop(BuildContext context) async {
    final confirmed = await showDialog<bool>(
      context: context,
      builder: (dialogContext) => AlertDialog(
        title: const Text('Stop recording?'),
        content: const Text(
          'This finishes the journey for good. Everything recorded so far is kept, and '
          'recording again starts a new journey.',
        ),
        actions: [
          TextButton(
            onPressed: () => Navigator.of(dialogContext).pop(false),
            child: const Text('Keep recording'),
          ),
          FilledButton(
            onPressed: () => Navigator.of(dialogContext).pop(true),
            child: const Text('Stop'),
          ),
        ],
      ),
    );

    if (confirmed == true) {
      await controller.stop();
    }
  }
}

/// What decides whether a recording survives the app closing, the system killing it, or the
/// device restarting.
///
/// Shown as a checklist rather than a single reassuring line, because each item has a different
/// fix and the user has to perform three of them. The last paragraph states the limits plainly:
/// the approved product rules require tracking to be presented as best-effort, and a checklist
/// of green ticks with no caveat would be exactly the overclaim they forbid.
class _BackgroundReadinessCard extends ConsumerWidget {
  const _BackgroundReadinessCard({required this.state});

  final TrackingUiState state;

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final theme = Theme.of(context);
    final controller = ref.read(trackingControllerProvider.notifier);
    final permission = state.permission;
    final readiness = state.readiness;

    final backgroundLocation = permission?.canRecordInBackground ?? false;
    final allSet = state.isSetUpForBackgroundRecording;

    return Card(
      child: Padding(
        padding: const EdgeInsets.all(Spacing.md),
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.start,
          children: [
            Row(
              children: [
                Icon(
                  allSet ? Icons.verified_outlined : Icons.warning_amber_outlined,
                  size: Sizes.iconMd,
                  color: allSet
                      ? AppColors.trackingActive
                      : AppColors.trackingPaused,
                ),
                const SizedBox(width: Spacing.sm),
                Expanded(
                  child: Text(
                    allSet
                        ? 'Set up to keep recording in the background'
                        : 'Recording will be interrupted in the background',
                    style: theme.textTheme.titleMedium,
                  ),
                ),
              ],
            ),
            const SizedBox(height: Spacing.sm),
            _ReadinessRow(
              label: 'Location allowed all the time',
              detail: backgroundLocation
                  ? 'Recording can continue while the app is closed.'
                  : 'Without this, recording stops whenever the app is not open.',
              satisfied: backgroundLocation,
              actionLabel: 'Open settings',
              onAction: controller.openAppSettings,
            ),
            _ReadinessRow(
              label: 'Battery optimisation turned off for Moment Path',
              detail: readiness.batteryExempt
                  ? 'Android will not put the recording service to sleep.'
                  : 'Android may stop recording to save battery. This is the single biggest '
                      'cause of a journey ending early.',
              satisfied: readiness.batteryExempt,
              actionLabel: 'Allow',
              onAction: state.isBusy ? null : controller.requestBatteryExemption,
            ),
            _ReadinessRow(
              label: 'Recording notification allowed',
              detail: readiness.notificationsAllowed
                  ? 'You will be able to see when recording is on.'
                  : 'Without it you cannot tell from your phone whether recording is running.',
              satisfied: readiness.notificationsAllowed,
              actionLabel: 'Allow',
              onAction: state.isBusy ? null : controller.requestNotificationPermission,
            ),
            const SizedBox(height: Spacing.sm),
            Text(
              'With all three in place, recording resumes by itself after a restart and keeps '
              'going when the app is closed or swiped away. Two things are still outside any '
              'app\'s control: force-stopping Moment Path from Android settings, and the '
              'autostart manager some manufacturers add. And while the phone is switched off '
              'nothing can be recorded, so that time is kept as a gap rather than filled in.',
              style: theme.textTheme.bodySmall?.copyWith(
                color: theme.colorScheme.onSurfaceVariant,
              ),
            ),
            Align(
              alignment: Alignment.centerRight,
              child: TextButton(
                onPressed: controller.refreshReadiness,
                child: const Text('Check again'),
              ),
            ),
          ],
        ),
      ),
    );
  }
}

class _ReadinessRow extends StatelessWidget {
  const _ReadinessRow({
    required this.label,
    required this.detail,
    required this.satisfied,
    required this.actionLabel,
    required this.onAction,
  });

  final String label;
  final String detail;
  final bool satisfied;
  final String actionLabel;
  final VoidCallback? onAction;

  @override
  Widget build(BuildContext context) {
    final theme = Theme.of(context);

    return Padding(
      padding: const EdgeInsets.symmetric(vertical: Spacing.xs),
      child: Row(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          Icon(
            satisfied ? Icons.check_circle_outline : Icons.radio_button_unchecked,
            size: Sizes.iconSm,
            color: satisfied
                ? AppColors.trackingActive
                : theme.colorScheme.onSurfaceVariant,
          ),
          const SizedBox(width: Spacing.sm),
          Expanded(
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.start,
              children: [
                Text(label, style: theme.textTheme.labelLarge),
                Text(
                  detail,
                  style: theme.textTheme.bodySmall?.copyWith(
                    color: theme.colorScheme.onSurfaceVariant,
                  ),
                ),
              ],
            ),
          ),
          if (!satisfied)
            TextButton(onPressed: onAction, child: Text(actionLabel)),
        ],
      ),
    );
  }
}

class _ProfilePicker extends ConsumerWidget {
  const _ProfilePicker();

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final theme = Theme.of(context);
    final selected = ref.watch(trackingProfileProvider);

    return Card(
      child: Padding(
        padding: const EdgeInsets.all(Spacing.md),
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.start,
          children: [
            Text('Recording detail', style: theme.textTheme.titleMedium),
            const SizedBox(height: Spacing.xs),
            Text(
              'How often a location is recorded. This is the real trade-off between route '
              'detail and battery life.',
              style: theme.textTheme.bodySmall?.copyWith(
                color: theme.colorScheme.onSurfaceVariant,
              ),
            ),
            const SizedBox(height: Spacing.sm),
            switch (selected) {
              AsyncData(:final value) => RadioGroup<TrackingProfile>(
                  groupValue: value,
                  onChanged: (chosen) {
                    if (chosen != null) {
                      ref.read(trackingControllerProvider.notifier).selectProfile(chosen);
                    }
                  },
                  child: Column(
                    children: [
                      for (final profile in TrackingProfile.values)
                        RadioListTile<TrackingProfile>(
                          value: profile,
                          title: Text(profile.label),
                          subtitle: Text(profile.description),
                          contentPadding: EdgeInsets.zero,
                        ),
                    ],
                  ),
                ),
              AsyncError() => const Text('The saved profile could not be read.'),
              _ => const Padding(
                  padding: EdgeInsets.all(Spacing.md),
                  child: Center(child: CircularProgressIndicator()),
                ),
            },
          ],
        ),
      ),
    );
  }
}

/// Journeys recorded on this device.
///
/// A plain list on purpose. The map and the full history are Phase 4; what this phase needs to
/// show is that a journey exists, how much of it was recorded, and where it has gaps.
class _JourneyHistory extends ConsumerWidget {
  const _JourneyHistory();

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final theme = Theme.of(context);
    final journeys = ref.watch(recordedJourneysProvider);

    return switch (journeys) {
      AsyncData(:final value) when value.isEmpty => const EmptyView(
          icon: Icons.route_outlined,
          title: 'No journeys recorded yet',
          body: 'Start recording and your journey will appear here. History is never '
              'reconstructed from anything else.',
        ),
      AsyncData(:final value) => Column(
          crossAxisAlignment: CrossAxisAlignment.start,
          children: [
            Padding(
              padding: const EdgeInsets.only(bottom: Spacing.sm),
              child: Row(
                children: [
                  Expanded(
                    child: Text(
                      'Recorded journeys',
                      style: theme.textTheme.titleMedium,
                    ),
                  ),
                  // The list above is this device's own, which is what makes it available
                  // offline. The map and the gap-aware figures are computed on the server, so
                  // they live behind this.
                  TextButton.icon(
                    onPressed: () => context.go(Routes.journeyHistoryPath),
                    icon: const Icon(Icons.map_outlined, size: Sizes.iconSm),
                    label: const Text('Map & history'),
                  ),
                ],
              ),
            ),
            for (final journey in value) _JourneyTile(journey: journey),
          ],
        ),
      AsyncError(:final error) => ErrorView(
          title: 'Journeys could not be read',
          body: '$error',
        ),
      _ => const LoadingView(),
    };
  }
}

class _JourneyTile extends StatelessWidget {
  const _JourneyTile({required this.journey});

  final Journey journey;

  @override
  Widget build(BuildContext context) {
    final theme = Theme.of(context);

    final endedAt = journey.endedAt;
    final duration = (endedAt ?? DateTime.now()).difference(journey.startedAt);

    final subtitle = [
      TrackingFormats.distance(journey.distanceMeters),
      TrackingFormats.duration(duration),
      TrackingFormats.count(journey.acceptedPointCount, 'point'),
      if (journey.gapCount > 0) TrackingFormats.count(journey.gapCount, 'gap'),
    ].join(' · ');

    return Card(
      margin: const EdgeInsets.only(bottom: Spacing.sm),
      child: ListTile(
        leading: Icon(
          journey.state == JourneyRecordingState.completed
              ? Icons.check_circle_outline
              : Icons.fiber_manual_record,
          color: journey.state == JourneyRecordingState.completed
              ? theme.colorScheme.onSurfaceVariant
              : AppColors.trackingActive,
        ),
        title: Text(
          '${TrackingFormats.date(journey.startedAt)} at '
          '${TrackingFormats.timeOfDay(journey.startedAt)}',
        ),
        subtitle: Column(
          crossAxisAlignment: CrossAxisAlignment.start,
          children: [
            Text(subtitle),
            if (journey.acceptedPointCount == 0)
              Text(
                'No usable locations were recorded for this journey.',
                style: theme.textTheme.bodySmall?.copyWith(
                  color: theme.colorScheme.error,
                ),
              ),
          ],
        ),
        trailing: Text(
          journey.profileName == TrackingProfile.defaultProfile.name
              ? ''
              : TrackingProfile.fromName(journey.profileName).label,
          style: theme.textTheme.labelSmall,
        ),
      ),
    );
  }
}

enum _NoticeTone { warning, error }

class _Notice extends StatelessWidget {
  const _Notice({
    required this.icon,
    required this.tone,
    required this.message,
  });

  final IconData icon;
  final _NoticeTone tone;
  final String message;

  @override
  Widget build(BuildContext context) {
    final theme = Theme.of(context);

    final background = tone == _NoticeTone.error
        ? theme.colorScheme.errorContainer
        : theme.colorScheme.secondaryContainer;

    final foreground = tone == _NoticeTone.error
        ? theme.colorScheme.onErrorContainer
        : theme.colorScheme.onSecondaryContainer;

    return Container(
      margin: const EdgeInsets.only(bottom: Spacing.md),
      padding: const EdgeInsets.all(Spacing.sm),
      decoration: BoxDecoration(color: background, borderRadius: Radii.cardRadius),
      child: Row(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          Icon(icon, size: Sizes.iconSm, color: foreground),
          const SizedBox(width: Spacing.sm),
          Expanded(
            child: Text(
              message,
              style: theme.textTheme.bodySmall?.copyWith(color: foreground),
            ),
          ),
        ],
      ),
    );
  }
}
