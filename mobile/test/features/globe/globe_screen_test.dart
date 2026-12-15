import 'dart:async';

import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:moment_path/core/network/api_failure.dart';
import 'package:moment_path/features/globe/data/globe_api.dart';
import 'package:moment_path/features/globe/domain/globe_area.dart';
import 'package:moment_path/features/globe/domain/globe_filter.dart';
import 'package:moment_path/features/globe/domain/globe_lattice.dart';
import 'package:moment_path/features/globe/domain/globe_models.dart';
import 'package:moment_path/features/globe/presentation/globe_screen.dart';
import 'package:moment_path/features/globe/presentation/public_place_sheet.dart';
import 'package:moment_path/features/globe/state/globe_providers.dart';

import '../../support/globe_test_doubles.dart';

/// Tests for what Globe tells the user it is showing.
///
/// **The strip along the bottom carries two different things, and the second is the point.** The
/// first is the state of the request, which is ordinary. The second is what the figures *mean*: a
/// count on a map is read as a fact about a place, and on this surface it is a fact about a
/// kilometre-wide area. These tests hold the screen to saying so in every state it can be in,
/// because a notice that appears in some states and not others is a notice nobody can rely on.
void main() {
  const narrow = GlobeArea(south: 23.7, north: 23.9, west: 90.3, east: 90.5);

  /// Builds the screen opened at an area, and lets it answer.
  ///
  /// [at] is passed to the screen rather than pushed into the provider, because the map publishes
  /// its own camera as soon as it has laid out and would overwrite anything set beforehand. Opening
  /// the screen at an area is the real path and the one a future link into Globe would take.
  ///
  late ProviderContainer container;

  Future<void> pumpScreen(
    WidgetTester tester,
    FakeGlobeApi api, {
    GlobeArea at = narrow,
    GlobeFilter filter = GlobeFilter.none,
  }) async {
    container = ProviderContainer(
      overrides: [globeApiProvider.overrideWithValue(api)],
    );

    addTearDown(container.dispose);

    // Set before the first frame, so the view's first fetch is the filtered one: a filter applied
    // afterwards would test the refetch path instead, which has its own test in the providers.
    if (!filter.isUnfiltered) {
      container.read(globeFilterProvider.notifier)
        ..window(filter.window)
        ..media(filter.media);
    }

    await tester.pumpWidget(
      UncontrolledProviderScope(
        container: container,
        child: MaterialApp(home: GlobeScreen(initialArea: at)),
      ),
    );

    // Two more frames: one for the cluster request to resolve, one for the Moment request that
    // follows it. The two-step decision is visible even here.
    await tester.pump();
    await tester.pump();

    // Then past the settle delay, so the screen is in the state it reaches once the camera has
    // stopped reporting rather than part-way through a debounce - and so the test does not end
    // with a timer pending, which is a real timer doing its job rather than a leak.
    await tester.pump(globeCameraSettleDelay);
    await tester.pump();
    await tester.pump();
  }

  group('what the strip says', () {
    testWidgets('a sparse view counts the Moments and the places apart', (tester) async {
      // Two figures rather than one, because they answer different questions and the difference is
      // the whole of D-72 at the surface: three Moments at one place is one circle, and a user who
      // was told only "three Moments" would wonder where the other two were.
      final api = FakeGlobeApi()
        ..clusters = clustersOf(3)
        ..moments = momentsAtOnePlace(3);

      await pumpScreen(tester, api);

      expect(find.textContaining('3 public Moments'), findsOneWidget);
      expect(find.textContaining('1 place'), findsOneWidget);
    });

    testWidgets('a sparse view says what the circles mean', (tester) async {
      final api = FakeGlobeApi()
        ..clusters = clustersOf(1)
        ..moments = momentsAtOnePlace(1);

      await pumpScreen(tester, api);

      expect(find.textContaining('within about a kilometre'), findsOneWidget);
    });

    testWidgets('a wide view says to zoom in and why the numbers are wide', (tester) async {
      final api = FakeGlobeApi()..clusters = clustersOf(4210);

      await pumpScreen(tester, api, at: GlobeArea.world);

      expect(find.textContaining('4210 public Moments in view'), findsOneWidget);
      expect(find.textContaining('counts a wide area'), findsOneWidget);
    });

    testWidgets('a busy narrow view says to zoom in on a number', (tester) async {
      // A different instruction from the wide case, because the user's way out differs: "too wide"
      // is fixed by zooming in anywhere, "too many" by zooming in *here*.
      final api = FakeGlobeApi()
        ..clusters = clustersOf(GlobeLattice.pointQueryMaxMoments + 50);

      await pumpScreen(tester, api);

      expect(find.textContaining('Zoom in on a number'), findsOneWidget);
    });

    testWidgets('an empty sparse view says to zoom out rather than looking broken', (tester) async {
      final api = FakeGlobeApi()
        ..clusters = GlobeClusters.empty
        ..moments = GlobeMoments.empty;

      await pumpScreen(tester, api);

      expect(find.textContaining('No public Moments here'), findsOneWidget);
      expect(find.textContaining('Zoom out'), findsOneWidget);
    });

    testWidgets('while the first answer is on its way it says the locations are approximate',
        (tester) async {
      // The state the screen is in on arrival, and the one in which a user forms their idea of what
      // this map is. It is the first thing it says, before any figure it will later show.
      final gate = Completer<void>();

      addTearDown(() {
        if (!gate.isCompleted) {
          gate.complete();
        }
      });

      final api = FakeGlobeApi()..clusterGate = gate;

      await pumpScreen(tester, api);

      expect(find.textContaining('Looking for public Moments'), findsOneWidget);
      expect(
        find.textContaining('always approximated, never exact'),
        findsOneWidget,
      );
    });
  });

  group('the filter chips', () {
    testWidgets('they say what is being asked for, including when nothing is', (tester) async {
      // **The chips are what let the filter live in a provider that outlives this screen.** The
      // rule is not that state must not outlive its screen but that state the user cannot see must
      // not, and this is the seeing - so an unfiltered map says "Any time" rather than nothing.
      final api = FakeGlobeApi()
        ..clusters = clustersOf(3)
        ..moments = momentsAtOnePlace(3);

      await pumpScreen(tester, api);

      expect(find.text('Any time'), findsOneWidget);
      expect(find.text('Anything'), findsOneWidget);
    });

    testWidgets('choosing a window asks the server again with it', (tester) async {
      final api = FakeGlobeApi()
        ..clusters = clustersOf(3)
        ..moments = momentsAtOnePlace(3);

      await pumpScreen(tester, api);

      expect(api.clusterCalls.single.filter.capturedAfter, isNull);

      await tester.tap(find.text('Any time'));
      await tester.pumpAndSettle();

      await tester.tap(find.text('Past week').last);
      await tester.pumpAndSettle();

      expect(find.text('Past week'), findsOneWidget);
      expect(api.clusterCalls.last.filter.capturedAfter, isNotNull);
    });

    testWidgets('choosing a kind of media asks the server again with it', (tester) async {
      final api = FakeGlobeApi()
        ..clusters = clustersOf(3)
        ..moments = momentsAtOnePlace(3);

      await pumpScreen(tester, api);

      await tester.tap(find.text('Anything'));
      await tester.pumpAndSettle();

      await tester.tap(find.text('Videos').last);
      await tester.pumpAndSettle();

      expect(api.clusterCalls.last.filter.media, GlobeMediaChoice.videos);
      expect(api.momentCalls.last.filter.media, GlobeMediaChoice.videos);
    });

    testWidgets('there is nothing to clear until something is filtered', (tester) async {
      // A permanent clear button on an unfiltered map is a control that does nothing, which is
      // worse than no control at all.
      //
      // One screen per test, here and below. Pumping a second GlobeScreen over the first leaves a
      // Riverpod dispose timer pending at the end of the test, which is a real timer doing its job
      // rather than a leak - the same trap part 6 hit with the drift stream's close timer.
      final api = FakeGlobeApi()
        ..clusters = clustersOf(3)
        ..moments = momentsAtOnePlace(3);

      await pumpScreen(tester, api);

      expect(find.byIcon(Icons.filter_alt_off_outlined), findsNothing);
    });

    testWidgets('clearing puts the map back to everything, in one tap', (tester) async {
      final api = FakeGlobeApi()
        ..clusters = clustersOf(3)
        ..moments = momentsAtOnePlace(3);

      await pumpScreen(
        tester,
        api,
        filter: const GlobeFilter(
          window: GlobeWindow.pastDay,
          media: GlobeMediaChoice.photos,
        ),
      );

      expect(find.byIcon(Icons.filter_alt_off_outlined), findsOneWidget);

      await tester.tap(find.byIcon(Icons.filter_alt_off_outlined));
      await tester.pumpAndSettle();

      // Both halves at once: two chips to put back one at a time is the reason this control exists.
      expect(container.read(globeFilterProvider), GlobeFilter.none);
      expect(find.text('Any time'), findsOneWidget);
      expect(find.text('Anything'), findsOneWidget);
      expect(api.clusterCalls.last.filter.queryParameters, isEmpty);
    });

    testWidgets('with no connection there are no chips either', (tester) async {
      // The one state where they would control nothing: no tiles, no Moments, nothing to filter.
      final api = FakeGlobeApi()
        ..clusterFailure = const ApiFailure(
          kind: ApiFailureKind.network,
          code: 'network',
          message: 'no route',
        );

      await pumpScreen(tester, api);

      expect(find.text('Any time'), findsNothing);
    });
  });

  group('what an empty view is allowed to claim', () {
    testWidgets('an empty filtered view says nothing matches, not that nothing is here',
        (tester) async {
      // **The honesty rule of this part.** "No public Moments here" is a claim about the world, and
      // it is false the instant anything is being filtered out - somebody may well have shared
      // something here last year. The way out differs too: the filter, not the zoom.
      final api = FakeGlobeApi()
        ..clusters = GlobeClusters.empty
        ..moments = GlobeMoments.empty;

      await pumpScreen(
        tester,
        api,
        filter: const GlobeFilter(window: GlobeWindow.pastWeek),
      );

      expect(find.textContaining('match'), findsOneWidget);
      expect(find.textContaining('past week'), findsOneWidget);
      expect(find.textContaining('Change the filters'), findsOneWidget);

      // And it must not tell the user to zoom out, which would send them looking for Moments that
      // the filter would hide wherever they went.
      expect(find.textContaining('Zoom out'), findsNothing);
    });

    testWidgets('an empty filtered wide view names the filter rather than the world',
        (tester) async {
      final api = FakeGlobeApi()..clusters = GlobeClusters.empty;

      await pumpScreen(
        tester,
        api,
        at: GlobeArea.world,
        filter: const GlobeFilter(media: GlobeMediaChoice.videos),
      );

      expect(find.textContaining('match'), findsOneWidget);
      expect(find.textContaining('videos'), findsOneWidget);

      // The unfiltered sentence is a claim nothing in a filtered view can support.
      expect(
        find.textContaining('shared publicly in this part of the world yet'),
        findsNothing,
      );
    });

    testWidgets('a filtered view that found something says the figures are filtered',
        (tester) async {
      // So a count a user screenshots or quotes carries the condition it was counted under.
      final api = FakeGlobeApi()
        ..clusters = clustersOf(3)
        ..moments = momentsAtOnePlace(3);

      await pumpScreen(
        tester,
        api,
        filter: const GlobeFilter(window: GlobeWindow.pastMonth),
      );

      expect(find.textContaining('filtered'), findsOneWidget);
    });

    testWidgets('an unfiltered empty view still says what it always said', (tester) async {
      // The regression guard on the pair above: the original sentence is right when nothing is
      // being left out, and these two cases have to stay distinguishable.
      final api = FakeGlobeApi()
        ..clusters = GlobeClusters.empty
        ..moments = GlobeMoments.empty;

      await pumpScreen(tester, api);

      expect(find.textContaining('No public Moments here'), findsOneWidget);
      expect(find.textContaining('Zoom out'), findsOneWidget);
      expect(find.textContaining('match'), findsNothing);
    });
  });

  group('when the request fails', () {
    testWidgets('the map stays and the strip offers a retry', (tester) async {
      // Panning is itself the way out of most states this screen can be in, so replacing the map
      // with a message would take away the control that resolves the message.
      final api = FakeGlobeApi()
        ..clusterFailure = const ApiFailure(
          kind: ApiFailureKind.server,
          code: 'server_error',
          message: 'boom',
        );

      await pumpScreen(tester, api);

      expect(find.textContaining('could not be loaded'), findsOneWidget);
      expect(find.text('Retry'), findsOneWidget);
      expect(find.textContaining('Move the map'), findsOneWidget);
    });

    testWidgets('offline replaces the map, because there is nothing to draw over', (tester) async {
      // The one exception to the rule above: with no connection there are no tiles either.
      final api = FakeGlobeApi()
        ..clusterFailure = const ApiFailure(
          kind: ApiFailureKind.network,
          code: 'network',
          message: 'no route',
        );

      await pumpScreen(tester, api);

      expect(find.textContaining('needs an internet connection'), findsOneWidget);

      // And no status strip over it, which would be two messages about one problem.
      expect(find.text('Retry'), findsNothing);
    });
  });

  group('opening a place', () {
    testWidgets('the sheet states the approximation before it lists anything', (tester) async {
      final api = FakeGlobeApi()
        ..clusters = clustersOf(2)
        ..moments = momentsAtOnePlace(2);

      await pumpScreen(tester, api);

      await tester.tap(find.text('2'));
      await tester.pumpAndSettle();

      expect(find.byType(PublicPlaceSheet), findsOneWidget);
      expect(
        find.textContaining('up to about a kilometre'),
        findsOneWidget,
      );
    });

    testWidgets('the sheet lists the Moments and offers no photograph', (tester) async {
      final api = FakeGlobeApi()
        ..clusters = clustersOf(1)
        ..moments = GlobeMoments.fromJson({
          'truncated': false,
          'moments': [
            {
              'id': 'moment-1',
              'capturedAt': '2026-12-14T09:00:00Z',
              'latitude': 23.8,
              'longitude': 90.4,
              'text': 'a quiet afternoon',
              'hasMedia': true,
              'mediaKind': 'photo',
            },
          ],
        });

      await pumpScreen(tester, api);

      // A place with one Moment that has a file shows a camera, which is the marker itself.
      await tester.tap(find.byIcon(Icons.photo_camera_outlined));
      await tester.pumpAndSettle();

      expect(find.text('a quiet afternoon'), findsOneWidget);

      // Says a photograph exists, offers no way to open it, and says why - because a blank space
      // where a photograph should be invites a bug report, and this is not a bug (I-14).
      expect(find.textContaining('not shown yet'), findsOneWidget);
    });

    testWidgets('the sheet names no author, because the contract has none', (tester) async {
      final api = FakeGlobeApi()
        ..clusters = clustersOf(1)
        ..moments = momentsAtOnePlace(1);

      await pumpScreen(tester, api);

      await tester.tap(find.byIcon(Icons.place_outlined));
      await tester.pumpAndSettle();

      for (final word in ['by ', 'Posted', 'Author', '@']) {
        expect(
          find.textContaining(word),
          findsNothing,
          reason: 'the sheet suggested there is a person behind a public Moment',
        );
      }
    });
  });
}
