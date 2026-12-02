import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:moment_path/features/tracking/data/journey_history_api.dart';
import 'package:moment_path/features/tracking/presentation/journey_detail_screen.dart';
import 'package:moment_path/features/tracking/presentation/journey_map.dart';

import '../../support/journey_test_doubles.dart';

/// Tests for the journey detail screen.
///
/// Almost every assertion here is an honesty rule rather than a layout one. The statistics on
/// this screen are the authoritative figures P-10 reserves for this phase, and what makes them
/// honest is the qualifications shown beside them: that distance is measured between samples,
/// that ground between stretches is excluded, that an unresolved interruption has no length, and
/// that a simplified line is not what was measured.
void main() {
  late FakeJourneyHistoryApi api;

  setUp(() {
    api = FakeJourneyHistoryApi();
  });

  Future<void> pumpDetail(
    WidgetTester tester, {
    String clientJourneyId = 'journey-1',
  }) async {
    final container = ProviderContainer(
      overrides: [journeyHistoryApiProvider.overrideWithValue(api)],
    );

    addTearDown(container.dispose);

    await tester.pumpWidget(
      UncontrolledProviderScope(
        container: container,
        child: MaterialApp(
          home: JourneyDetailScreen(clientJourneyId: clientJourneyId),
        ),
      ),
    );

    await tester.pump();
    await tester.pump();
  }

  /// Scrolls the detail list until [finder] is built.
  ///
  /// The screen is a ListView, so anything below the viewport is not in the tree at all and a
  /// finder for it legitimately finds nothing. Scrolling is what a user does to read the
  /// interruptions, and asserting without it would assert against a tree they never see either.
  ///
  /// Dragged from a point below the map rather than with `scrollUntilVisible`. The map sits in
  /// the middle of the list and swallows a gesture that starts on it, so a drag aimed at the
  /// list's centre moves nothing and the interruptions below stay unbuilt.
  Future<void> scrollTo(WidgetTester tester, Finder finder) async {
    for (var attempt = 0; attempt < 10 && finder.evaluate().isEmpty; attempt++) {
      await tester.dragFrom(const Offset(200, 580), const Offset(0, -300));
      await tester.pump();
    }
  }

  group('statistics', () {
    testWidgets('shows the authoritative distance and recorded time',
        (tester) async {
      api.routes = {
        'journey-1': JourneyFixtures.route(
          stats: JourneyFixtures.statistics(
            distanceMeters: 2500,
            recordedDurationSeconds: 1800,
          ),
        ),
      };

      await pumpDetail(tester);

      expect(find.text('Distance recorded'), findsOneWidget);
      expect(find.text('2.50 km'), findsOneWidget);
      expect(find.text('Time recording'), findsOneWidget);
      expect(find.text('30m'), findsOneWidget);
    });

    testWidgets('always says distance is measured between recorded positions',
        (tester) async {
      // A polyline between samples is shorter than the path walked. That is a property of
      // sampling, not a fault to disclose only when it happens to be large, so it is always said.
      api.routes = {'journey-1': JourneyFixtures.route()};

      await pumpDetail(tester);

      expect(
        find.textContaining('slightly short of the path actually walked'),
        findsOneWidget,
      );
    });

    testWidgets('an unknown average speed says so rather than showing zero',
        (tester) async {
      // "0.0 m/s" reads as standing still, which is a different claim from not knowing.
      api.routes = {
        'journey-1': JourneyFixtures.route(
          stats: JourneyFixtures.statistics(
            averageSpeedMetersPerSecond: null,
          ),
        ),
      };

      await pumpDetail(tester);

      expect(find.text('Not enough data'), findsOneWidget);
    });

    testWidgets('a device-reported top speed is shown when there is one',
        (tester) async {
      api.routes = {
        'journey-1': JourneyFixtures.route(
          stats: JourneyFixtures.statistics(
            maxReportedSpeedMetersPerSecond: 4.2,
          ),
        ),
      };

      await pumpDetail(tester);

      expect(find.text('Fastest reported'), findsOneWidget);
      expect(find.text('4.2 m/s'), findsOneWidget);
    });

    testWidgets('no top speed row at all when the platform never reported one',
        (tester) async {
      api.routes = {'journey-1': JourneyFixtures.route()};

      await pumpDetail(tester);

      expect(find.text('Fastest reported'), findsNothing);
    });

    testWidgets('explains that ground between stretches is excluded',
        (tester) async {
      api.routes = {'journey-1': JourneyFixtures.routeWithGap()};

      await pumpDetail(tester);

      expect(find.textContaining('2 separate stretches'), findsOneWidget);
      expect(
        find.textContaining('excludes the ground between them'),
        findsOneWidget,
      );
    });

    testWidgets('an unresolved interruption is declared as unmeasured',
        (tester) async {
      api.routes = {
        'journey-1': JourneyFixtures.route(
          gaps: [JourneyFixtures.gap(endedAt: null, reason: 'noFixAvailable')],
          stats: JourneyFixtures.statistics(openGapCount: 1),
        ),
      };

      await pumpDetail(tester);

      expect(
        find.textContaining('length is unknown and is not counted'),
        findsOneWidget,
      );
    });

    testWidgets('fixes set aside are reported as kept, not deleted',
        (tester) async {
      // P-07 at the surface. A sparse route is explained by the fixes that were rejected rather
      // than looking like data that went missing.
      api.routes = {
        'journey-1': JourneyFixtures.route(
          stats: JourneyFixtures.statistics(excludedPointCount: 4),
        ),
      };

      await pumpDetail(tester);

      expect(find.text('Positions set aside'), findsOneWidget);
      expect(find.text('4 positions'), findsOneWidget);
      expect(find.textContaining('kept, not deleted'), findsOneWidget);
    });

    testWidgets('no set-aside row when every fix was used', (tester) async {
      api.routes = {'journey-1': JourneyFixtures.route()};

      await pumpDetail(tester);

      expect(find.text('Positions set aside'), findsNothing);
    });

    testWidgets('a thinned line says the figures come from every position',
        (tester) async {
      // The one thing a user could reasonably misread about a simplified route: that the numbers
      // describe the line they can see. They describe what was recorded.
      api.routes = {
        'journey-1': JourneyFixtures.route(simplifyToleranceMeters: 8),
      };

      await pumpDetail(tester);

      expect(find.textContaining('simplified for display'), findsOneWidget);
      expect(
        find.textContaining('not from the simplified line'),
        findsOneWidget,
      );
    });

    testWidgets('time not recorded appears only when a gap has a known length',
        (tester) async {
      api.routes = {'journey-1': JourneyFixtures.route()};

      await pumpDetail(tester);

      expect(find.text('Time not recorded'), findsNothing);
    });

    testWidgets('time not recorded is shown when a gap closed', (tester) async {
      api.routes = {'journey-1': JourneyFixtures.routeWithGap()};

      await pumpDetail(tester);
      await scrollTo(tester, find.text('Time not recorded'));

      expect(find.text('Time not recorded'), findsOneWidget);
      expect(find.text('10m'), findsOneWidget);
    });
  });

  group('interruptions', () {
    testWidgets('each gap is listed with its own reason', (tester) async {
      // Listed rather than counted. A gap is the one thing the app cannot make up for, and a
      // bare count would meet the letter of showing it while losing the point.
      api.routes = {
        'journey-1': JourneyFixtures.route(
          gaps: [
            JourneyFixtures.gap(clientGapId: 'g1', reason: 'userPaused'),
            JourneyFixtures.gap(
              clientGapId: 'g2',
              reason: 'permissionRevoked',
              startedAt: '2026-12-01T09:30:00Z',
              endedAt: '2026-12-01T09:40:00Z',
            ),
          ],
          stats: JourneyFixtures.statistics(segmentCount: 3),
        ),
      };

      await pumpDetail(tester);
      await scrollTo(tester, find.text('2 interruptions'));

      expect(find.text('2 interruptions'), findsOneWidget);
      expect(find.textContaining('You paused recording'), findsOneWidget);
      expect(
        find.textContaining('Location permission was withdrawn'),
        findsOneWidget,
      );
    });

    testWidgets('an open gap is shown as unresolved, with no invented duration',
        (tester) async {
      api.routes = {
        'journey-1': JourneyFixtures.route(
          gaps: [JourneyFixtures.gap(endedAt: null)],
          stats: JourneyFixtures.statistics(openGapCount: 1),
        ),
      };

      await pumpDetail(tester);
      await scrollTo(tester, find.textContaining('still unresolved'));

      expect(find.textContaining('still unresolved'), findsOneWidget);
    });

    testWidgets('a journey without gaps shows no interruptions section',
        (tester) async {
      api.routes = {'journey-1': JourneyFixtures.route()};

      await pumpDetail(tester);

      expect(find.textContaining('interruption'), findsNothing);
    });
  });

  group('the map', () {
    testWidgets('draws the journey when it has positions', (tester) async {
      api.routes = {'journey-1': JourneyFixtures.route()};

      await pumpDetail(tester);

      expect(find.byType(JourneyMap), findsOneWidget);
    });

    testWidgets('a journey with no positions says there is nothing to draw',
        (tester) async {
      // A real state: a journey started indoors that never got a fix. It exists, and drawing
      // nothing with an explanation is the honest rendering.
      api.routes = {'journey-1': JourneyFixtures.route(segments: const [])};

      await pumpDetail(tester);

      expect(find.byType(JourneyMap), findsNothing);
      expect(find.text('No positions were recorded'), findsOneWidget);
      expect(find.textContaining('nothing to draw'), findsOneWidget);
    });
  });

  group('header', () {
    testWidgets('shows the state and profile the journey was recorded with',
        (tester) async {
      api.routes = {
        'journey-1': JourneyFixtures.route(state: 'recording'),
      };

      await pumpDetail(tester);

      expect(find.textContaining('Still recording'), findsOneWidget);
      expect(find.textContaining('balanced profile'), findsOneWidget);
    });
  });

  group('failure', () {
    testWidgets('a failed load offers a retry', (tester) async {
      api.failingRoutes = {'journey-1'};

      await pumpDetail(tester);

      expect(find.text('This journey could not be loaded'), findsOneWidget);
      expect(find.text('Try again'), findsOneWidget);
    });

    testWidgets('retrying asks the server again', (tester) async {
      api.failingRoutes = {'journey-1'};

      await pumpDetail(tester);

      api.failingRoutes = {};
      api.routes = {'journey-1': JourneyFixtures.route()};

      await tester.tap(find.text('Try again'));
      await tester.pump();
      await tester.pump();

      expect(api.routeCalls.length, greaterThan(1));
      expect(find.text('Distance recorded'), findsOneWidget);
    });
  });
}
