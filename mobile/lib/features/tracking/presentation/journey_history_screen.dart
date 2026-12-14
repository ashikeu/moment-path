import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';

import '../../../app/router/routes.dart';
import '../../../core/diagnostics/map_tile_error_log.dart';
import '../../../core/map/map_chrome.dart';
import '../../../design_system/components/state_views.dart';
import '../../../design_system/tokens.dart';
import '../domain/journey_filter.dart';
import '../domain/journey_route.dart';
import '../state/journey_history_providers.dart';
import 'journey_map.dart';
import '../../../core/map/map_tiles.dart';
import '../../../core/formatting/app_formats.dart';

/// Your Path history: every recorded journey, on one map and in a list.
///
/// Server-backed rather than reading the device's own store, because the authoritative geometry
/// and the gap-aware statistics are computed there. The consequence is stated on screen rather
/// than hidden: a journey still waiting in the outbox has not reached the server yet, so it is
/// not here. The Path panel's own list is the device's view and shows those immediately.
class JourneyHistoryScreen extends ConsumerWidget {
  const JourneyHistoryScreen({super.key});

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final journeys = ref.watch(journeyHistoryProvider);

    return Scaffold(
      appBar: AppBar(
        title: const Text('Journey history'),
        actions: [
          IconButton(
            tooltip: 'Refresh',
            icon: const Icon(Icons.refresh),
            onPressed: () => ref.invalidate(journeyHistoryProvider),
          ),
        ],
      ),
      body: Column(
        children: [
          const _FilterBar(),
          Expanded(
            child: switch (journeys) {
              AsyncData(:final value) when value.isEmpty => _EmptyHistory(
                  isFiltered: ref.watch(journeyFilterProvider).isFiltered,
                  onClearFilter: () =>
                      ref.read(journeyFilterProvider.notifier).clear(),
                ),
              AsyncData(:final value) => _HistoryBody(journeys: value),
              AsyncError(:final error) when isOfflineFailure(error) => OfflineView(
                  onRetry: () => ref.invalidate(journeyHistoryProvider),
                ),
              AsyncError(:final error) => ErrorView(
                  title: 'History could not be loaded',
                  body: '$error',
                  onRetry: () => ref.invalidate(journeyHistoryProvider),
                ),
              _ => const LoadingView(message: 'Reading your journeys'),
            },
          ),
        ],
      ),
    );
  }
}

/// The date filters, plus the line-mode switch.
class _FilterBar extends ConsumerWidget {
  const _FilterBar();

  Future<void> _pickCustomRange(BuildContext context, WidgetRef ref) async {
    final now = DateTime.now();

    final picked = await showDateRangePicker(
      context: context,
      // Recording began with this project; there is nothing before it to select. The upper bound
      // is today, because a journey cannot have been recorded in the future.
      firstDate: DateTime(2026),
      lastDate: DateTime(now.year, now.month, now.day),
      helpText: 'Journeys between',
    );

    if (picked != null) {
      ref
          .read(journeyFilterProvider.notifier)
          .selectCustomRange(picked.start, picked.end);
    }
  }

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final theme = Theme.of(context);
    final filter = ref.watch(journeyFilterProvider);
    final mode = ref.watch(journeyLineModeProvider);

    return Padding(
      padding: const EdgeInsets.fromLTRB(Spacing.md, Spacing.sm, Spacing.md, 0),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          SingleChildScrollView(
            scrollDirection: Axis.horizontal,
            child: Row(
              children: [
                for (final range in JourneyDateRange.values)
                  Padding(
                    padding: const EdgeInsets.only(right: Spacing.sm),
                    child: ChoiceChip(
                      label: Text(range.label),
                      selected: filter.range == range,
                      onSelected: (_) {
                        if (range == JourneyDateRange.custom) {
                          _pickCustomRange(context, ref);
                        } else {
                          ref
                              .read(journeyFilterProvider.notifier)
                              .selectPreset(range);
                        }
                      },
                    ),
                  ),
              ],
            ),
          ),
          if (filter.range == JourneyDateRange.custom && filter.hasWindow)
            Padding(
              padding: const EdgeInsets.only(top: Spacing.xs),
              child: Text(
                // The stored end is the start of the day after the last chosen one, so the label
                // steps back a day to show the range the user actually picked.
                '${AppFormats.date(filter.from!)} to '
                '${AppFormats.date(filter.to!.subtract(const Duration(days: 1)))}',
                style: theme.textTheme.bodySmall,
              ),
            ),
          Padding(
            padding: const EdgeInsets.only(top: Spacing.sm),
            child: Row(
              children: [
                Expanded(
                  child: SegmentedButton<JourneyLineMode>(
                    segments: const [
                      ButtonSegment(
                        value: JourneyLineMode.perJourney,
                        icon: Icon(Icons.palette_outlined),
                        label: Text('Per journey'),
                      ),
                      ButtonSegment(
                        value: JourneyLineMode.singleLine,
                        icon: Icon(Icons.timeline),
                        label: Text('Single line'),
                      ),
                    ],
                    selected: {mode},
                    onSelectionChanged: (selection) => ref
                        .read(journeyLineModeProvider.notifier)
                        .select(selection.first),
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

class _EmptyHistory extends StatelessWidget {
  const _EmptyHistory({required this.isFiltered, required this.onClearFilter});

  final bool isFiltered;
  final VoidCallback onClearFilter;

  @override
  Widget build(BuildContext context) {
    // The two cases are worth distinguishing. "Nothing in this window" invites widening it;
    // "nothing at all" would be wrong to say when a filter is hiding everything.
    if (isFiltered) {
      return EmptyView(
        icon: Icons.filter_alt_off_outlined,
        title: 'No journeys in this period',
        body: 'Nothing was recorded in the dates you selected. Journeys still waiting to '
            'sync have not reached the server yet and will appear once they do.',
        actionLabel: 'Show all time',
        onAction: onClearFilter,
      );
    }

    return const EmptyView(
      icon: Icons.route_outlined,
      title: 'No journeys yet',
      body: 'Start recording from Your Path and your journeys will appear here. History is '
          'never reconstructed from anything else.',
    );
  }
}

class _HistoryBody extends ConsumerWidget {
  const _HistoryBody({required this.journeys});

  final List<JourneySummary> journeys;

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final theme = Theme.of(context);
    final routes = ref.watch(journeyMapRoutesProvider);
    final mode = ref.watch(journeyLineModeProvider);

    return ListView(
      padding: const EdgeInsets.all(Spacing.md),
      children: [
        SizedBox(
          height: 280,
          child: ClipRRect(
            borderRadius: Radii.cardRadius,
            child: switch (routes) {
              AsyncData(:final value) when value.isEmpty => const EmptyView(
                  icon: Icons.map_outlined,
                  title: 'Nothing to draw',
                  body: 'These journeys have no recorded positions yet.',
                ),
              AsyncData(:final value) => JourneyMap(
                  mode: mode,
                  onTileError: (record) =>
                      ref.read(mapTileErrorLogProvider.notifier).record(record),
                  lines: [
                    for (final (index, route) in value.indexed)
                      JourneyLine(
                        route: route,
                        colour: JourneyPalette.forIndex(index),
                      ),
                  ],
                ),
              AsyncError(:final error) when isOfflineFailure(error) =>
                const JourneyMap(lines: [], isOffline: true),
              AsyncError(:final error) => ErrorView(
                  title: 'The map could not be drawn',
                  body: '$error',
                  onRetry: () => ref.invalidate(journeyMapRoutesProvider),
                ),
              _ => const LoadingView(message: 'Drawing your journeys'),
            },
          ),
        ),

        // Stated whenever the map is showing less than the list. A map that silently drew the
        // first twelve of forty journeys would be read as all of them.
        if (journeys.length > maxJourneysOnMap)
          Padding(
            padding: const EdgeInsets.only(top: Spacing.sm),
            child: Text(
              'The map shows the $maxJourneysOnMap most recent journeys. '
              'All ${journeys.length} are listed below.',
              style: theme.textTheme.bodySmall,
            ),
          ),

        if (!MapTileSource.current.isProductionReady)
          Padding(
            padding: const EdgeInsets.only(top: Spacing.sm),
            child: Text(
              'Map tiles come from a development source and are not suitable for release.',
              style: theme.textTheme.bodySmall?.copyWith(
                color: theme.colorScheme.onSurfaceVariant,
              ),
            ),
          ),

        Padding(
          padding: const EdgeInsets.only(top: Spacing.lg, bottom: Spacing.sm),
          child: Text(
            AppFormats.count(journeys.length, 'journey'),
            style: theme.textTheme.titleMedium,
          ),
        ),

        for (final (index, journey) in journeys.indexed)
          _HistoryTile(
            journey: journey,
            colour: index < maxJourneysOnMap
                ? JourneyPalette.forIndex(index)
                : null,
          ),
      ],
    );
  }
}

class _HistoryTile extends StatelessWidget {
  const _HistoryTile({required this.journey, this.colour});

  final JourneySummary journey;

  /// The colour this journey is drawn in, or null when it is not on the map.
  final Color? colour;

  @override
  Widget build(BuildContext context) {
    final theme = Theme.of(context);
    final endedAt = journey.endedAt;

    final subtitle = [
      // Qualified, because this is the server's running total and not the authoritative figure.
      // The detail screen shows the gap-aware distance, where there is room to explain it.
      '~${AppFormats.distance(journey.distanceMeters)}',
      if (endedAt != null)
        AppFormats.duration(endedAt.difference(journey.startedAt)),
      AppFormats.count(journey.acceptedPointCount, 'point'),
      if (journey.hasGaps) AppFormats.count(journey.gapCount, 'gap'),
    ].join(' · ');

    return Card(
      margin: const EdgeInsets.only(bottom: Spacing.sm),
      child: ListTile(
        leading: _JourneyLeading(state: journey.state, colour: colour),
        title: Text(
          '${AppFormats.date(journey.startedAt)} at '
          '${AppFormats.timeOfDay(journey.startedAt)}',
        ),
        subtitle: Text(subtitle, style: theme.textTheme.bodySmall),
        trailing: const Icon(Icons.chevron_right),
        onTap: () => context.go(Routes.journeyDetailPath(journey.clientJourneyId)),
      ),
    );
  }
}

/// The journey's map colour, or its state when it is not drawn.
class _JourneyLeading extends StatelessWidget {
  const _JourneyLeading({required this.state, required this.colour});

  final JourneyState state;
  final Color? colour;

  @override
  Widget build(BuildContext context) {
    final theme = Theme.of(context);

    if (colour == null) {
      return Icon(
        state.isOpen ? Icons.fiber_manual_record : Icons.check_circle_outline,
        color: state.isOpen
            ? AppColors.trackingActive
            : theme.colorScheme.onSurfaceVariant,
      );
    }

    // A colour swatch, so a line on the map can be matched to a row in the list. The recording
    // dot is kept on top of it, because which journey is live still matters more than its colour.
    return SizedBox(
      width: Sizes.iconMd,
      height: Sizes.iconMd,
      child: Stack(
        alignment: Alignment.center,
        children: [
          DecoratedBox(
            decoration: BoxDecoration(shape: BoxShape.circle, color: colour),
            child: const SizedBox(width: Sizes.iconMd, height: Sizes.iconMd),
          ),
          if (state.isOpen)
            const Icon(
              Icons.fiber_manual_record,
              size: 10,
              color: Colors.white,
            ),
        ],
      ),
    );
  }
}
