import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../../core/diagnostics/map_tile_error_log.dart';
import '../../../design_system/components/state_views.dart';
import '../../../design_system/tokens.dart';
import '../domain/journey_route.dart';
import '../state/journey_history_providers.dart';
import 'journey_map.dart';
import 'tracking_formats.dart';

/// One journey: its route, its gaps, and what can honestly be said about it.
class JourneyDetailScreen extends ConsumerWidget {
  const JourneyDetailScreen({super.key, required this.clientJourneyId});

  final String clientJourneyId;

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final route = ref.watch(journeyRouteProvider(clientJourneyId));

    return Scaffold(
      appBar: AppBar(
        title: const Text('Journey'),
        actions: [
          IconButton(
            tooltip: 'Refresh',
            icon: const Icon(Icons.refresh),
            onPressed: () =>
                ref.invalidate(journeyRouteProvider(clientJourneyId)),
          ),
        ],
      ),
      body: switch (route) {
        AsyncData(:final value) => _JourneyDetail(
            route: value,
            onTileError: (record) =>
                ref.read(mapTileErrorLogProvider.notifier).record(record),
          ),
        AsyncError(:final error) when isOfflineFailure(error) => OfflineView(
            onRetry: () => ref.invalidate(journeyRouteProvider(clientJourneyId)),
          ),
        AsyncError(:final error) => ErrorView(
            title: 'This journey could not be loaded',
            body: '$error',
            onRetry: () =>
                ref.invalidate(journeyRouteProvider(clientJourneyId)),
          ),
        _ => const LoadingView(message: 'Reading the journey'),
      },
    );
  }
}

class _JourneyDetail extends StatelessWidget {
  const _JourneyDetail({required this.route, required this.onTileError});

  final JourneyRoute route;
  final void Function(MapTileErrorRecord record) onTileError;

  @override
  Widget build(BuildContext context) {
    final theme = Theme.of(context);

    return ListView(
      padding: const EdgeInsets.all(Spacing.md),
      children: [
        Text(
          '${TrackingFormats.date(route.startedAt)} at '
          '${TrackingFormats.timeOfDay(route.startedAt)}',
          style: theme.textTheme.titleLarge,
        ),
        Padding(
          padding: const EdgeInsets.only(top: Spacing.xs),
          child: Text(
            _subtitle(route),
            style: theme.textTheme.bodySmall?.copyWith(
              color: theme.colorScheme.onSurfaceVariant,
            ),
          ),
        ),
        Padding(
          padding: const EdgeInsets.only(top: Spacing.md),
          child: SizedBox(
            height: 300,
            child: ClipRRect(
              borderRadius: Radii.cardRadius,
              child: route.hasGeometry
                  ? JourneyMap(
                      onTileError: onTileError,
                      lines: [
                        JourneyLine(route: route, colour: JourneyPalette.single),
                      ],
                    )
                  : const EmptyView(
                      icon: Icons.location_disabled_outlined,
                      title: 'No positions were recorded',
                      body: 'This journey exists, but no usable location was ever found for '
                          'it. Nothing is drawn, because there is nothing to draw.',
                    ),
            ),
          ),
        ),
        Padding(
          padding: const EdgeInsets.only(top: Spacing.lg),
          child: JourneyStatisticsCard(route: route),
        ),
        _GapList(gaps: route.gaps),
      ],
    );
  }

  static String _subtitle(JourneyRoute route) {
    final parts = [
      switch (route.state) {
        JourneyState.recording => 'Still recording',
        JourneyState.paused => 'Paused',
        JourneyState.completed => 'Completed',
      },
      '${route.profileName} profile',
      if (route.endedAt != null)
        'ended ${TrackingFormats.timeOfDay(route.endedAt!)}',
    ];

    return parts.join(' · ');
  }
}

/// The authoritative figures for a journey, with the caveats attached to the ones that need them.
///
/// Every number here is recomputed by the server from the whole stored set with the gaps known.
/// This is the figure P-10 reserves for this phase, and it is deliberately not the running total
/// shown while recording: that one accumulates as batches arrive and bridges gaps, so it reads
/// higher.
class JourneyStatisticsCard extends StatelessWidget {
  const JourneyStatisticsCard({super.key, required this.route});

  final JourneyRoute route;

  @override
  Widget build(BuildContext context) {
    final theme = Theme.of(context);
    final stats = route.statistics;

    return Card(
      child: Padding(
        padding: const EdgeInsets.all(Spacing.md),
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.start,
          children: [
            Text('Journey detail', style: theme.textTheme.titleMedium),
            const SizedBox(height: Spacing.sm),
            _StatRow(
              label: 'Distance recorded',
              value: TrackingFormats.distance(stats.distanceMeters),
            ),
            _StatRow(
              label: 'Time recording',
              value: TrackingFormats.duration(stats.recordedDuration),
            ),
            _StatRow(
              label: 'Total elapsed',
              value: TrackingFormats.duration(stats.observedDuration),
            ),
            if (stats.closedGapDuration > Duration.zero)
              _StatRow(
                label: 'Time not recorded',
                value: TrackingFormats.duration(stats.closedGapDuration),
              ),
            _StatRow(
              label: 'Average while recording',
              // Absent rather than zero when there is nothing to divide. A speed of "0.0 m/s"
              // would be read as standing still, which is a different claim from not knowing.
              value: stats.averageSpeedMetersPerSecond == null
                  ? 'Not enough data'
                  : '${stats.averageSpeedMetersPerSecond!.toStringAsFixed(1)} m/s',
            ),
            if (stats.maxReportedSpeedMetersPerSecond != null)
              _StatRow(
                label: 'Fastest reported',
                value: '${stats.maxReportedSpeedMetersPerSecond!.toStringAsFixed(1)} m/s',
              ),
            _StatRow(
              label: 'Positions used',
              value: TrackingFormats.count(stats.acceptedPointCount, 'position'),
            ),
            if (stats.excludedPointCount > 0)
              _StatRow(
                label: 'Positions set aside',
                value: TrackingFormats.count(stats.excludedPointCount, 'position'),
              ),
            _StatRow(
              label: 'Unbroken stretches',
              value: TrackingFormats.count(stats.segmentCount, 'stretch', 'stretches'),
            ),
            const SizedBox(height: Spacing.sm),
            Text(
              _caveat(route),
              style: theme.textTheme.bodySmall?.copyWith(
                color: theme.colorScheme.onSurfaceVariant,
              ),
            ),
          ],
        ),
      ),
    );
  }

  /// What the numbers above do and do not mean.
  ///
  /// Always shown. The distance is a sum of straight lines between recorded positions, which is
  /// below the true path length, and that is a property of sampling rather than a fault to be
  /// disclosed only when it is large.
  static String _caveat(JourneyRoute route) {
    final stats = route.statistics;

    final parts = <String>[
      'Distance is measured between recorded positions, so it is slightly short of the path '
          'actually walked.',
    ];

    if (stats.segmentCount > 1) {
      parts.add(
        'This journey has ${stats.segmentCount} separate stretches. The distance excludes the '
        'ground between them, because nothing was recorded there.',
      );
    }

    if (stats.openGapCount > 0) {
      parts.add(
        'One or more interruptions have not ended yet, so their length is unknown and is not '
        'counted.',
      );
    }

    if (stats.excludedPointCount > 0) {
      parts.add(
        'Positions set aside failed a quality check and shape no part of the route. They are '
        'kept, not deleted.',
      );
    }

    if (route.isThinned) {
      parts.add(
        'The drawn line is simplified for display. The figures above come from every recorded '
        'position, not from the simplified line.',
      );
    }

    return parts.join(' ');
  }
}

class _StatRow extends StatelessWidget {
  const _StatRow({required this.label, required this.value});

  final String label;
  final String value;

  @override
  Widget build(BuildContext context) {
    final theme = Theme.of(context);

    return Padding(
      padding: const EdgeInsets.symmetric(vertical: Spacing.xs),
      child: Row(
        mainAxisAlignment: MainAxisAlignment.spaceBetween,
        children: [
          Expanded(child: Text(label, style: theme.textTheme.bodyMedium)),
          Text(
            value,
            style: theme.textTheme.bodyMedium?.copyWith(
              fontWeight: FontWeight.w600,
            ),
          ),
        ],
      ),
    );
  }
}

/// Every recorded interruption, with its reason.
///
/// Listed rather than summarised. A gap is the one thing about a journey the app cannot make up
/// for, and the approved rules require showing it as a gap; a count alone would satisfy the
/// letter of that and not the point.
class _GapList extends StatelessWidget {
  const _GapList({required this.gaps});

  final List<RouteGap> gaps;

  @override
  Widget build(BuildContext context) {
    if (gaps.isEmpty) {
      return const SizedBox.shrink();
    }

    final theme = Theme.of(context);

    return Padding(
      padding: const EdgeInsets.only(top: Spacing.lg),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          Text(
            TrackingFormats.count(gaps.length, 'interruption'),
            style: theme.textTheme.titleMedium,
          ),
          const SizedBox(height: Spacing.sm),
          for (final gap in gaps)
            Card(
              margin: const EdgeInsets.only(bottom: Spacing.sm),
              child: ListTile(
                leading: const Icon(
                  Icons.link_off,
                  color: AppColors.trackingGap,
                ),
                title: Text(gap.reason.description),
                subtitle: Text(
                  _window(gap),
                  style: theme.textTheme.bodySmall,
                ),
              ),
            ),
        ],
      ),
    );
  }

  /// When the gap ran, and for how long.
  ///
  /// An open gap says so instead of showing a duration measured against the current time, which
  /// would be a number the data does not support.
  static String _window(RouteGap gap) {
    final from = TrackingFormats.timeOfDay(gap.startedAt);
    final duration = gap.duration;

    if (duration == null) {
      return 'From $from, still unresolved';
    }

    return '$from for ${TrackingFormats.duration(duration)}';
  }
}
