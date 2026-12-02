import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:moment_path/features/tracking/data/journey_history_api.dart';
import 'package:moment_path/features/tracking/domain/journey_filter.dart';
import 'package:moment_path/features/tracking/presentation/journey_history_screen.dart';
import 'package:moment_path/features/tracking/presentation/journey_map.dart';
import 'package:moment_path/features/tracking/state/journey_history_providers.dart';

import '../../support/journey_test_doubles.dart';

/// Tests for the journey history screen.
///
/// Two things are checked beyond the obvious rendering: that a filter chip actually narrows the
/// request rather than only changing colour, and that the screen says so whenever the map is
/// showing less than the list. A map that silently drew a subset would be read as the whole of
/// someone's history.
void main() {
  late FakeJourneyHistoryApi api;

  setUp(() {
    api = FakeJourneyHistoryApi();
  });

  Future<ProviderContainer> pumpHistory(WidgetTester tester) async {
    final container = ProviderContainer(
      overrides: [journeyHistoryApiProvider.overrideWithValue(api)],
    );

    addTearDown(container.dispose);

    await tester.pumpWidget(
      UncontrolledProviderScope(
        container: container,
        child: const MaterialApp(home: JourneyHistoryScreen()),
      ),
    );

    await tester.pump();

    return container;
  }

  group('empty states', () {
    testWidgets('says nothing is recorded yet when there is no filter',
        (tester) async {
      await pumpHistory(tester);
      await tester.pump();

      expect(find.text('No journeys yet'), findsOneWidget);

      // The promise that matters more than the empty state itself.
      expect(
        find.textContaining('never reconstructed'),
        findsOneWidget,
      );
    });

    testWidgets('distinguishes an empty window from an empty history',
        (tester) async {
      // "No journeys yet" would be wrong when a filter is hiding them, and it would send the
      // user looking for a bug in recording rather than widening the dates.
      final container = await pumpHistory(tester);

      container
          .read(journeyFilterProvider.notifier)
          .selectPreset(JourneyDateRange.today);

      await tester.pump();
      await tester.pump();

      expect(find.text('No journeys in this period'), findsOneWidget);
      expect(find.text('Show all time'), findsOneWidget);
    });

    testWidgets('clearing the filter from the empty state returns to all time',
        (tester) async {
      final container = await pumpHistory(tester);

      container
          .read(journeyFilterProvider.notifier)
          .selectPreset(JourneyDateRange.last7Days);

      await tester.pump();
      await tester.pump();

      await tester.tap(find.text('Show all time'));
      await tester.pump();

      expect(
        container.read(journeyFilterProvider).range,
        JourneyDateRange.all,
      );
    });
  });

  group('filters', () {
    testWidgets('a preset chip narrows the request sent to the server',
        (tester) async {
      // The assertion that the chip does something. A window never reaching the API is the
      // failure a colour change would hide.
      final container = await pumpHistory(tester);
      await tester.pump();

      expect(api.listCalls, hasLength(1));
      expect(api.listCalls.first.from, isNull);

      container
          .read(journeyFilterProvider.notifier)
          .selectPreset(JourneyDateRange.today);

      await tester.pump();
      await tester.pump();

      expect(api.listCalls, hasLength(2));
      expect(api.listCalls.last.from, isNotNull);
      expect(api.listCalls.last.to, isNotNull);
    });

    testWidgets('every preset is offered as a chip', (tester) async {
      await pumpHistory(tester);
      await tester.pump();

      for (final range in JourneyDateRange.values) {
        expect(
          find.text(range.label),
          findsOneWidget,
          reason: '${range.label} should be selectable',
        );
      }
    });

    testWidgets('the filter survives a rebuild of the screen', (tester) async {
      // The filter is held in a keep-alive provider for the same reason the Moments feed keeps
      // its own: coming back from a journey should not reset the dates.
      final container = await pumpHistory(tester);

      container
          .read(journeyFilterProvider.notifier)
          .selectPreset(JourneyDateRange.last30Days);

      await tester.pump();

      await tester.pumpWidget(
        UncontrolledProviderScope(
          container: container,
          child: const MaterialApp(home: SizedBox.shrink()),
        ),
      );

      await tester.pumpWidget(
        UncontrolledProviderScope(
          container: container,
          child: const MaterialApp(home: JourneyHistoryScreen()),
        ),
      );

      await tester.pump();

      expect(
        container.read(journeyFilterProvider).range,
        JourneyDateRange.last30Days,
      );
    });
  });

  group('the list', () {
    testWidgets('shows each journey with its date and counts', (tester) async {
      api.journeys = [
        JourneyFixtures.summary(clientJourneyId: 'journey-1', gapCount: 2),
      ];
      api.routes = {'journey-1': JourneyFixtures.routeWithGap()};

      await pumpHistory(tester);
      await tester.pump();
      await tester.pump();

      expect(find.textContaining('2026-12-01'), findsWidgets);
      expect(find.textContaining('2 gaps'), findsOneWidget);
    });

    testWidgets('the running distance is shown as approximate', (tester) async {
      // The list shows the server's running total, which bridges gaps and settles as batches
      // arrive. The tilde is the whole point: the authoritative figure is on the detail screen.
      api.journeys = [JourneyFixtures.summary(distanceMeters: 1500)];
      api.routes = {'journey-1': JourneyFixtures.route()};

      await pumpHistory(tester);
      await tester.pump();
      await tester.pump();

      expect(find.textContaining('~1.50 km'), findsOneWidget);
    });

    testWidgets('says how many journeys there are', (tester) async {
      api.journeys = [
        JourneyFixtures.summary(clientJourneyId: 'a'),
        JourneyFixtures.summary(clientJourneyId: 'b'),
      ];
      api.routes = {
        'a': JourneyFixtures.route(clientJourneyId: 'a'),
        'b': JourneyFixtures.route(clientJourneyId: 'b'),
      };

      await pumpHistory(tester);
      await tester.pump();
      await tester.pump();

      expect(find.text('2 journeys'), findsOneWidget);
    });
  });

  group('the map', () {
    testWidgets('draws the listed journeys', (tester) async {
      api.journeys = [JourneyFixtures.summary()];
      api.routes = {'journey-1': JourneyFixtures.route()};

      await pumpHistory(tester);
      await tester.pump();
      await tester.pump();

      expect(find.byType(JourneyMap), findsOneWidget);
      expect(api.routeCalls, contains('journey-1'));
    });

    testWidgets('states that it is showing fewer journeys than the list',
        (tester) async {
      // The honesty rule for the cap. Drawing twelve of twenty with nothing said would be read
      // as all twenty.
      api.journeys = [
        for (var i = 0; i < maxJourneysOnMap + 8; i++)
          JourneyFixtures.summary(clientJourneyId: 'journey-$i'),
      ];
      api.routes = {
        for (var i = 0; i < maxJourneysOnMap + 8; i++)
          'journey-$i': JourneyFixtures.route(clientJourneyId: 'journey-$i'),
      };

      await pumpHistory(tester);
      await tester.pump();
      await tester.pump();

      expect(
        find.textContaining('shows the $maxJourneysOnMap most recent'),
        findsOneWidget,
      );
      expect(find.textContaining('All 20 are listed'), findsOneWidget);
    });

    testWidgets('requests no more routes than the map will draw', (tester) async {
      api.journeys = [
        for (var i = 0; i < maxJourneysOnMap + 8; i++)
          JourneyFixtures.summary(clientJourneyId: 'journey-$i'),
      ];
      api.routes = {
        for (var i = 0; i < maxJourneysOnMap + 8; i++)
          'journey-$i': JourneyFixtures.route(clientJourneyId: 'journey-$i'),
      };

      await pumpHistory(tester);
      await tester.pump();
      await tester.pump();

      expect(api.routeCalls, hasLength(maxJourneysOnMap));
    });

    testWidgets('one unreachable journey does not blank out the others',
        (tester) async {
      api.journeys = [
        JourneyFixtures.summary(clientJourneyId: 'a'),
        JourneyFixtures.summary(clientJourneyId: 'b'),
      ];
      api.routes = {'b': JourneyFixtures.route(clientJourneyId: 'b')};
      api.failingRoutes = {'a'};

      await pumpHistory(tester);
      await tester.pump();
      await tester.pump();

      expect(find.byType(JourneyMap), findsOneWidget);
      expect(tester.takeException(), isNull);
    });

    testWidgets('says the tile source is not fit for release', (tester) async {
      // I-10 is open, and the development tile source is used knowingly. A build that quietly
      // relied on donated capacity is how that becomes a production dependency by accident.
      api.journeys = [JourneyFixtures.summary()];
      api.routes = {'journey-1': JourneyFixtures.route()};

      await pumpHistory(tester);
      await tester.pump();
      await tester.pump();

      expect(
        find.textContaining('not suitable for release'),
        findsOneWidget,
      );
    });

    testWidgets('offers per-journey and single-line modes', (tester) async {
      api.journeys = [JourneyFixtures.summary()];
      api.routes = {'journey-1': JourneyFixtures.route()};

      final container = await pumpHistory(tester);
      await tester.pump();
      await tester.pump();

      expect(find.text('Per journey'), findsOneWidget);
      expect(find.text('Single line'), findsOneWidget);

      await tester.tap(find.text('Single line'));
      await tester.pump();

      expect(
        container.read(journeyLineModeProvider),
        JourneyLineMode.singleLine,
      );
    });
  });

  group('failure', () {
    testWidgets('a failed list offers a retry rather than an empty screen',
        (tester) async {
      api.listFailure = StateError('the tunnel is down');

      await pumpHistory(tester);
      await tester.pump();

      expect(find.text('History could not be loaded'), findsOneWidget);
      expect(find.text('Try again'), findsOneWidget);
    });

    testWidgets('retrying asks the server again', (tester) async {
      api.listFailure = StateError('the tunnel is down');

      await pumpHistory(tester);
      await tester.pump();

      api.listFailure = null;
      api.journeys = [JourneyFixtures.summary()];
      api.routes = {'journey-1': JourneyFixtures.route()};

      await tester.tap(find.text('Try again'));
      await tester.pump();
      await tester.pump();

      expect(api.listCalls.length, greaterThan(1));
      expect(find.text('1 journey'), findsOneWidget);
    });
  });
}
