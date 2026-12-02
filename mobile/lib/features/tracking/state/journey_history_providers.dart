import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../data/journey_history_api.dart';
import '../domain/journey_filter.dart';
import '../domain/journey_route.dart';
import '../presentation/journey_map.dart';

/// The date window the history screen is showing.
///
/// A plain notifier rather than auto-dispose state, so the filter survives opening a journey and
/// coming back. Losing the filter on the way back from a detail screen is the sort of small
/// forgetfulness that makes a history screen tiring to use, and the same requirement is already
/// recorded for the Moments feed.
class JourneyFilterSelection extends Notifier<JourneyFilter> {
  @override
  JourneyFilter build() => const JourneyFilter();

  /// Applies a preset, resolved against the current clock.
  ///
  /// [now] is injectable so tests can pin the boundaries; production passes nothing.
  void selectPreset(JourneyDateRange range, {DateTime? now}) {
    state = JourneyFilter.preset(range, now ?? DateTime.now());
  }

  void selectCustomRange(DateTime first, DateTime second) {
    state = JourneyFilter.customRange(first, second);
  }

  void clear() => state = const JourneyFilter();
}

final journeyFilterProvider =
    NotifierProvider<JourneyFilterSelection, JourneyFilter>(
  JourneyFilterSelection.new,
);

/// The journey list for the current filter.
///
/// Keyed on the filter, so switching back to a window already loaded is instant and switching to
/// a new one refetches. Auto-disposed: a history list is a snapshot of the server, and holding
/// every window a user ever selected would mean showing stale journeys after new ones were
/// recorded.
final journeyHistoryProvider = FutureProvider.autoDispose<List<JourneySummary>>(
  (ref) async {
    final filter = ref.watch(journeyFilterProvider);
    final api = ref.watch(journeyHistoryApiProvider);

    return api.listJourneys(from: filter.from, to: filter.to);
  },
);

/// How finely a route is drawn.
///
/// A tolerance in metres, sent to the server, which thins the geometry for drawing and leaves
/// every figure alone. 8 m is below the accuracy of a good urban fix, so it removes the points
/// that only repeat the shape and keeps the ones that carry it.
const double defaultSimplifyToleranceMeters = 8;

/// One journey's route, for the detail screen.
final journeyRouteProvider =
    FutureProvider.autoDispose.family<JourneyRoute, String>(
  (ref, clientJourneyId) async {
    final api = ref.watch(journeyHistoryApiProvider);

    return api.getRoute(
      clientJourneyId: clientJourneyId,
      simplifyToleranceMeters: defaultSimplifyToleranceMeters,
    );
  },
);

/// Whether the history map draws each journey in its own colour or all of them in one.
class JourneyLineModeSelection extends Notifier<JourneyLineMode> {
  @override
  JourneyLineMode build() => JourneyLineMode.perJourney;

  void select(JourneyLineMode mode) => state = mode;

  void toggle() => state = state == JourneyLineMode.perJourney
      ? JourneyLineMode.singleLine
      : JourneyLineMode.perJourney;
}

final journeyLineModeProvider =
    NotifierProvider<JourneyLineModeSelection, JourneyLineMode>(
  JourneyLineModeSelection.new,
);

/// How many journeys the history map will draw at once.
///
/// A ceiling, not a preference. Each journey is a separate route request, and a user with a year
/// of recording who selects "All time" would otherwise fire hundreds of them at once and then try
/// to draw the result. The list is unaffected and still shows everything; only the map is capped,
/// and the screen says so rather than quietly drawing a subset.
const int maxJourneysOnMap = 12;

/// The routes for the journeys currently listed, for drawing them together.
///
/// Fetched per journey because that is what the API offers, and the requests are issued together
/// rather than in sequence: twelve round trips one after another over a tunnelled connection is
/// the difference between a map that appears and one that crawls in.
///
/// A journey whose route fails to load is dropped from the map rather than failing the whole
/// screen. One unreachable journey should not blank out the other eleven.
final journeyMapRoutesProvider = FutureProvider.autoDispose<List<JourneyRoute>>(
  (ref) async {
    final journeys = await ref.watch(journeyHistoryProvider.future);
    final api = ref.watch(journeyHistoryApiProvider);

    final drawable = journeys.take(maxJourneysOnMap).toList();

    final results = await Future.wait(
      drawable.map((journey) async {
        try {
          return await api.getRoute(
            clientJourneyId: journey.clientJourneyId,
            simplifyToleranceMeters: defaultSimplifyToleranceMeters,
          );
        } on Object {
          return null;
        }
      }),
    );

    return [for (final route in results) ?route];
  },
);
