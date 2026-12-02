import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../../core/diagnostics/api_call_log.dart';
import '../../../core/diagnostics/map_tile_error_log.dart';
import '../../../core/network/api_environment.dart';
import '../../../core/network/api_failure.dart';
import '../../../data/local/providers.dart';
import '../../../data/remote/diagnostics_api.dart';
import '../../../design_system/components/state_views.dart';
import '../../../design_system/tokens.dart';
import '../../tracking/presentation/tracking_formats.dart';
import '../../tracking/state/tracking_controller.dart';

/// In-app diagnostics.
///
/// A release APK has no debugger, no console and no hot reload. Without this screen, working out
/// why a phone cannot reach the API through the tunnel means guessing. It answers four
/// questions: which address am I calling, is the API alive, can the API reach SQL Server, what
/// is recording doing, and what happened on the last few calls.
class DiagnosticsScreen extends ConsumerWidget {
  const DiagnosticsScreen({super.key});

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final environment = ref.watch(apiEnvironmentProvider);
    final health = ref.watch(backendReachabilityProvider);
    final ping = ref.watch(pingProvider);
    final outbox = ref.watch(outboxCountsProvider);
    final calls = ref.watch(apiCallLogProvider);
    final tileErrors = ref.watch(mapTileErrorLogProvider);
    final tracking = ref.watch(trackingControllerProvider);

    // Failures are not rethrown here: they are already rendered by the sections below, and an
    // unhandled error would only tear down the pull-to-refresh gesture.
    Future<void> refresh() async {
      ref.invalidate(backendReachabilityProvider);
      ref.invalidate(pingProvider);

      await Future.wait<Object>([
        ref.read(backendReachabilityProvider.future),
        ref.read(pingProvider.future),
      ]).catchError((Object _) => <Object>[]);
    }

    return Scaffold(
      appBar: AppBar(
        title: const Text('Diagnostics'),
        actions: [
          IconButton(
            tooltip: 'Run checks again',
            icon: const Icon(Icons.refresh),
            onPressed: refresh,
          ),
        ],
      ),
      body: RefreshIndicator(
        onRefresh: refresh,
        child: ListView(
          padding: const EdgeInsets.all(Spacing.md),
          children: [
            _Section(
              title: 'Configuration',
              child: Column(
                children: [
                  _Row(
                    label: 'API address',
                    value: environment.isConfigured
                        ? environment.baseUrl
                        : 'Not configured',
                  ),
                  _Row(
                    label: 'Address source',
                    value: switch (environment.source) {
                      ApiBaseUrlSource.runtimeOverride => 'Saved on device',
                      ApiBaseUrlSource.compileTime => 'Built into APK',
                    },
                  ),
                ],
              ),
            ),
            _Section(
              title: 'Backend and database',
              child: health.when(
                loading: () => const Padding(
                  padding: EdgeInsets.symmetric(vertical: Spacing.lg),
                  child: LoadingView(message: 'Checking the API and database'),
                ),
                error: (error, _) => _FailureDetail(error: error, onRetry: refresh),
                data: (result) => Column(
                  children: [
                    _Row(
                      label: 'Overall',
                      value: result.status,
                      good: result.isHealthy,
                    ),
                    _Row(label: 'Environment', value: result.environment),
                    _Row(
                      label: 'Check duration',
                      value: '${result.totalDurationMs.toStringAsFixed(1)} ms',
                    ),
                    for (final check in result.checks)
                      _Row(
                        label: check.name,
                        value:
                            '${check.status} (${check.durationMs.toStringAsFixed(1)} ms)',
                        good: check.isHealthy,
                      ),
                  ],
                ),
              ),
            ),
            _Section(
              title: 'Clock',
              child: ping.when(
                loading: () => const Padding(
                  padding: EdgeInsets.symmetric(vertical: Spacing.md),
                  child: LinearProgressIndicator(),
                ),
                error: (error, _) => _FailureDetail(error: error, onRetry: refresh),
                data: (result) {
                  final skew = result.skewFrom(DateTime.now());
                  final skewSeconds = skew.inSeconds.abs();

                  return Column(
                    children: [
                      _Row(label: 'API version', value: result.apiVersion),
                      _Row(
                        label: 'Server time',
                        value: result.serverTime.toUtc().toIso8601String(),
                      ),
                      _Row(
                        label: 'Device clock offset',
                        value: '${skew.inSeconds} s',
                        // Capture timestamps are treated as evidence of when something
                        // happened, so a badly skewed device clock is a data-integrity concern.
                        good: skewSeconds <= 60,
                      ),
                    ],
                  );
                },
              ),
            ),
            _Section(
              title: 'Journey recording',
              child: Column(
                children: [
                  _Row(label: 'Recorder', value: tracking.snapshot.status.name),
                  _Row(
                    label: 'Background service',
                    value: tracking.backgroundServiceRunning ? 'running' : 'not running',

                    // Not a failure on its own: recording still works while the app is open.
                    // It is reported because it decides whether recording survives the app
                    // going into the background, which the user is entitled to know.
                    good: tracking.backgroundServiceRunning,
                  ),
                  _Row(
                    label: 'Location permission',
                    value: tracking.permission?.authorization.name ?? 'checking',
                    good: tracking.permission?.canRecordInBackground,
                  ),
                  if (tracking.snapshot.isRecordingJourney) ...[
                    _Row(
                      label: 'Journey',
                      value: tracking.snapshot.clientJourneyId ?? '-',
                    ),
                    _Row(
                      label: 'Points used / stored',
                      value: '${tracking.snapshot.acceptedPointCount} / '
                          '${tracking.snapshot.pointCount}',
                    ),
                    _Row(
                      label: 'Distance (approximate)',
                      value: TrackingFormats.distance(tracking.snapshot.distanceMeters),
                    ),
                    _Row(
                      label: 'Gaps',
                      value: '${tracking.snapshot.gapCount}',
                    ),
                    _Row(
                      label: 'Not yet queued',
                      value: '${tracking.snapshot.pendingUploadCount}',
                    ),
                    _Row(
                      label: 'Refused by server',
                      value: '${tracking.snapshot.serverRejectedCount}',
                      good: tracking.snapshot.serverRejectedCount == 0,
                    ),
                  ],
                ],
              ),
            ),
            _Section(
              title: 'Sync queue',
              trailing: TextButton(
                onPressed: () =>
                    ref.read(trackingControllerProvider.notifier).syncNow(),
                child: const Text('Sync now'),
              ),
              child: outbox.when(
                loading: () => const Padding(
                  padding: EdgeInsets.symmetric(vertical: Spacing.md),
                  child: LinearProgressIndicator(),
                ),
                error: (error, _) => Text('Could not read the queue: $error'),
                data: (counts) => Column(
                  children: [
                    _Row(label: 'Waiting', value: '${counts.pending}'),
                    _Row(label: 'Sending', value: '${counts.inFlight}'),
                    _Row(
                      label: 'Permanently failed',
                      value: '${counts.terminal}',
                      good: counts.terminal == 0,
                    ),
                  ],
                ),
              ),
            ),
            _Section(
              title: 'Recent API calls',
              trailing: TextButton(
                onPressed: () => ref.read(apiCallLogProvider.notifier).clear(),
                child: const Text('Clear'),
              ),
              child: calls.isEmpty
                  ? const Padding(
                      padding: EdgeInsets.symmetric(vertical: Spacing.md),
                      child: Text('No calls recorded yet.'),
                    )
                  : Column(
                      children: [
                        for (final call in calls) _CallRow(call: call),
                      ],
                    ),
            ),
            _Section(
              title: 'Map tile failures',
              trailing: TextButton(
                onPressed: () =>
                    ref.read(mapTileErrorLogProvider.notifier).clear(),
                child: const Text('Clear'),
              ),
              child: tileErrors.isEmpty
                  ? const Padding(
                      padding: EdgeInsets.symmetric(vertical: Spacing.md),
                      child: Text('No tile failures recorded.'),
                    )
                  : Column(
                      children: [
                        for (final failure in tileErrors)
                          _TileErrorRow(failure: failure),
                      ],
                    ),
            ),
            const SizedBox(height: Spacing.xl),
          ],
        ),
      ),
    );
  }
}

/// One map tile failure.
///
/// Shows the stable code rather than prose, because that is the part worth quoting in a report,
/// and the zoom rather than the tile coordinates - `x` and `y` would say where the user was
/// looking, and this screen is something a user may screenshot and send on.
class _TileErrorRow extends StatelessWidget {
  const _TileErrorRow({required this.failure});

  final MapTileErrorRecord failure;

  @override
  Widget build(BuildContext context) {
    final theme = Theme.of(context);

    final detail = [
      failure.code,
      if (failure.statusCode != null) 'HTTP ${failure.statusCode}',
      if (failure.zoom != null) 'zoom ${failure.zoom}',
    ].join(' · ');

    return Padding(
      padding: const EdgeInsets.symmetric(vertical: Spacing.xs),
      child: Row(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          Icon(
            Icons.broken_image_outlined,
            size: Sizes.iconSm,
            color: theme.colorScheme.error,
          ),
          const SizedBox(width: Spacing.sm),
          Expanded(
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.start,
              children: [
                Text(failure.kind.userMessage, style: theme.textTheme.bodySmall),
                Text(
                  detail,
                  style: theme.textTheme.labelSmall?.copyWith(
                    color: theme.colorScheme.onSurfaceVariant,
                  ),
                ),
              ],
            ),
          ),
          Text(
            TrackingFormats.timeOfDay(failure.at),
            style: theme.textTheme.labelSmall,
          ),
        ],
      ),
    );
  }
}

class _Section extends StatelessWidget {
  const _Section({required this.title, required this.child, this.trailing});

  final String title;
  final Widget child;
  final Widget? trailing;

  @override
  Widget build(BuildContext context) {
    final theme = Theme.of(context);

    return Padding(
      padding: const EdgeInsets.only(bottom: Spacing.md),
      child: Card(
        child: Padding(
          padding: const EdgeInsets.all(Spacing.md),
          child: Column(
            crossAxisAlignment: CrossAxisAlignment.start,
            children: [
              Row(
                children: [
                  Expanded(
                    child: Text(
                      title.toUpperCase(),
                      style: theme.textTheme.labelSmall?.copyWith(
                        color: theme.colorScheme.primary,
                        letterSpacing: 0.8,
                      ),
                    ),
                  ),
                  ?trailing,
                ],
              ),
              const SizedBox(height: Spacing.sm),
              child,
            ],
          ),
        ),
      ),
    );
  }
}

class _Row extends StatelessWidget {
  const _Row({required this.label, required this.value, this.good});

  final String label;
  final String value;
  final bool? good;

  @override
  Widget build(BuildContext context) {
    final theme = Theme.of(context);

    final color = switch (good) {
      true => AppColors.trackingActive,
      false => theme.colorScheme.error,
      null => null,
    };

    return Padding(
      padding: const EdgeInsets.symmetric(vertical: Spacing.xs),
      child: Row(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          SizedBox(
            width: 140,
            child: Text(
              label,
              style: theme.textTheme.bodySmall?.copyWith(
                color: theme.colorScheme.onSurfaceVariant,
              ),
            ),
          ),
          Expanded(
            child: SelectableText(
              value,
              style: theme.textTheme.bodyMedium?.copyWith(color: color),
            ),
          ),
        ],
      ),
    );
  }
}

class _CallRow extends StatelessWidget {
  const _CallRow({required this.call});

  final ApiCallRecord call;

  @override
  Widget build(BuildContext context) {
    final theme = Theme.of(context);
    final time = call.at.toLocal().toIso8601String().substring(11, 19);

    return Padding(
      padding: const EdgeInsets.symmetric(vertical: Spacing.xs),
      child: Row(
        children: [
          Icon(
            call.succeeded ? Icons.check_circle_outline : Icons.error_outline,
            size: Sizes.iconSm,
            color: call.succeeded
                ? AppColors.trackingActive
                : theme.colorScheme.error,
          ),
          const SizedBox(width: Spacing.sm),
          Expanded(
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.start,
              children: [
                Text(
                  '$time  ${call.method} ${call.path}',
                  style: theme.textTheme.bodySmall,
                ),
                Text(
                  [
                    if (call.statusCode != null) 'HTTP ${call.statusCode}',
                    '${call.durationMs} ms',
                    ?call.failureCode,
                    if (call.traceId != null) 'trace ${call.traceId}',
                  ].join('  ·  '),
                  style: theme.textTheme.labelSmall?.copyWith(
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

class _FailureDetail extends StatelessWidget {
  const _FailureDetail({required this.error, required this.onRetry});

  final Object error;
  final VoidCallback onRetry;

  @override
  Widget build(BuildContext context) {
    if (error is! ApiFailure) {
      return ErrorView(
        title: 'Check failed',
        body: error.toString(),
        onRetry: onRetry,
      );
    }

    final failure = error as ApiFailure;

    return Column(
      crossAxisAlignment: CrossAxisAlignment.start,
      children: [
        _Row(label: 'Result', value: failure.kind.name, good: false),
        _Row(label: 'Code', value: failure.code),
        if (failure.statusCode != null)
          _Row(label: 'HTTP status', value: '${failure.statusCode}'),
        if (failure.traceId != null)
          _Row(label: 'Server trace', value: failure.traceId!),
        _Row(label: 'Detail', value: failure.message),
        const SizedBox(height: Spacing.sm),
        FilledButton.icon(
          onPressed: onRetry,
          icon: const Icon(Icons.refresh),
          label: const Text('Try again'),
        ),
      ],
    );
  }
}
