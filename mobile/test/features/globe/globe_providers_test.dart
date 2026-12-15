import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:moment_path/features/globe/data/globe_api.dart';
import 'package:moment_path/features/globe/domain/globe_area.dart';
import 'package:moment_path/features/globe/domain/globe_filter.dart';
import 'package:moment_path/features/globe/domain/globe_lattice.dart';
import 'package:moment_path/features/globe/domain/globe_models.dart';
import 'package:moment_path/features/globe/state/globe_providers.dart';

import '../../support/globe_test_doubles.dart';

/// Tests for which question Globe asks, and when.
///
/// **The rule being held to: Globe never draws a partial map.** The cluster view is complete by the
/// server's own contract, and the Moment view is only asked for when the counts say it will be
/// complete too. These tests check both halves, including the half that is a safety net for the
/// app's own arithmetic - if the Moment response comes back truncated anyway, the counts are drawn
/// instead of a map that is missing Moments and looks finished.
void main() {
  /// A box the Moment query would accept: well inside the span limit.
  const narrow = GlobeArea(south: 23.7, north: 23.9, west: 90.3, east: 90.5);

  ProviderContainer containerWith(FakeGlobeApi api, {DateTime Function()? clock}) {
    final container = ProviderContainer(
      overrides: [
        globeApiProvider.overrideWithValue(api),
        if (clock != null) globeClockProvider.overrideWithValue(clock),
      ],
    );

    addTearDown(container.dispose);

    return container;
  }

  /// A clock that moves an hour every time it is read.
  ///
  /// **Deliberately dishonest, and that is what makes it a test.** The property being held is that
  /// the window is resolved *once* per fetch; with a real clock the two resolutions would differ by
  /// microseconds and the assertion would pass by luck on a fast machine. An hour apart, a second
  /// reading cannot hide.
  DateTime Function() ticking() {
    var reads = 0;

    return () => DateTime.utc(2026, 12, 15, 9).add(Duration(hours: reads++));
  }

  group('before the map has reported a camera', () {
    test('nothing is asked, because there is no area to ask about', () async {
      // There is deliberately no invented default area. The server would answer a made-up
      // rectangle perfectly well, and a map of somewhere nobody is looking is worse than a map
      // that waits one frame.
      final api = FakeGlobeApi();
      final container = containerWith(api);

      final view = await container.read(globeViewProvider.future);

      expect(view, isNull);
      expect(api.clusterCalls, isEmpty);
      expect(api.momentCalls, isEmpty);
    });
  });

  group('counts first, always', () {
    test('a wide view asks only for counts', () async {
      // The world is the view the Moment query refuses outright, so asking it would be a round
      // trip spent on a refusal.
      final api = FakeGlobeApi()..clusters = clustersOf(5);
      final container = containerWith(api);

      container.read(globeAreaProvider.notifier).cameraSettled(GlobeArea.world);

      final view = await container.read(globeViewProvider.future);

      expect(view, isA<GlobeCountsView>());
      expect((view! as GlobeCountsView).reason, GlobeCountsReason.areaTooWide);
      expect(api.momentCalls, isEmpty);
    });

    test('the zoom asked for is the one the lattice chose', () async {
      final api = FakeGlobeApi()..clusters = clustersOf(5);
      final container = containerWith(api);

      container.read(globeAreaProvider.notifier).cameraSettled(narrow);

      await container.read(globeViewProvider.future);

      expect(api.clusterCalls.single.zoom, GlobeLattice.zoomForArea(narrow));
      expect(api.clusterCalls.single.area, narrow);
    });

    test('a busy view asks only for counts, however small the box', () async {
      // **The reason the decision is made on the counts and not on the zoom.** A city block at
      // street zoom can hold four hundred Moments; a zoom-based rule would have asked for them and
      // been given a hundred with a flag saying so.
      final api = FakeGlobeApi()
        ..clusters = clustersOf(GlobeLattice.pointQueryMaxMoments + 1);

      final container = containerWith(api);

      container.read(globeAreaProvider.notifier).cameraSettled(narrow);

      final view = await container.read(globeViewProvider.future);

      expect((view! as GlobeCountsView).reason, GlobeCountsReason.tooManyMoments);
      expect(api.momentCalls, isEmpty);
    });

    test('exactly a full response is still asked for', () async {
      // The boundary belongs to the Moment query: a view holding exactly the cap is a complete
      // answer, and refusing to ask for it would leave the user on counts for no reason.
      final api = FakeGlobeApi()
        ..clusters = clustersOf(GlobeLattice.pointQueryMaxMoments)
        ..moments = momentsAtOnePlace(GlobeLattice.pointQueryMaxMoments);

      final container = containerWith(api);

      container.read(globeAreaProvider.notifier).cameraSettled(narrow);

      final view = await container.read(globeViewProvider.future);

      expect(view, isA<GlobePlacesView>());
      expect(api.momentCalls, hasLength(1));
    });
  });

  group('Moments once the counts say the answer will be complete', () {
    test('a sparse narrow view asks for the Moments and groups them into places', () async {
      final api = FakeGlobeApi()
        ..clusters = clustersOf(3)
        ..moments = momentsAtOnePlace(3);

      final container = containerWith(api);

      container.read(globeAreaProvider.notifier).cameraSettled(narrow);

      final view = await container.read(globeViewProvider.future);

      final places = view! as GlobePlacesView;

      // Three Moments at one published point: one place, three Moments. Drawn Moment by Moment
      // this would be three identical circles on top of each other.
      expect(places.places, hasLength(1));
      expect(places.momentCount, 3);
    });

    test('an empty area is an empty place view rather than a failure', () async {
      final api = FakeGlobeApi()
        ..clusters = GlobeClusters.empty
        ..moments = momentsAtOnePlace(0);

      final container = containerWith(api);

      container.read(globeAreaProvider.notifier).cameraSettled(narrow);

      final view = await container.read(globeViewProvider.future);

      expect((view! as GlobePlacesView).isEmpty, isTrue);
    });
  });

  group('the safety net under the app own arithmetic', () {
    test('a truncated Moment response falls back to the counts', () async {
      // **This should not happen**: the counts said the answer would fit. If it does, the app's
      // copy of the server's cap is wrong - and the right behaviour is to draw the complete thing
      // rather than the incomplete one that looks finished.
      final api = FakeGlobeApi()
        ..clusters = clustersOf(3)
        ..moments = momentsAtOnePlace(3, truncated: true);

      final container = containerWith(api);

      container.read(globeAreaProvider.notifier).cameraSettled(narrow);

      final view = await container.read(globeViewProvider.future);

      expect(view, isA<GlobeCountsView>());
      expect(
        (view! as GlobeCountsView).reason,
        GlobeCountsReason.answerWasTruncated,
      );
    });
  });

  group('the filter travels with the question', () {
    test('an unfiltered view sends no filter parameters at all', () async {
      // The view Globe opens on. Every parameter being absent is what keeps the ordinary request
      // identical to the one this surface sent before filters existed.
      final api = FakeGlobeApi()
        ..clusters = clustersOf(3)
        ..moments = momentsAtOnePlace(3);

      final container = containerWith(api);

      container.read(globeAreaProvider.notifier).cameraSettled(narrow);

      await container.read(globeViewProvider.future);

      expect(api.clusterCalls.single.filter.queryParameters, isEmpty);
      expect(api.momentCalls.single.filter.queryParameters, isEmpty);
    });

    test('the count and the list are asked with one and the same filter', () async {
      // **The hinge of the whole protocol.** The app decides whether an answer will be complete
      // from the counts and then asks for the Moments; a filter on one request and not the other
      // would make it decide from one set of Moments and draw another. The server applies one
      // predicate to both queries - this is the other end of that promise.
      final api = FakeGlobeApi()
        ..clusters = clustersOf(3)
        ..moments = momentsAtOnePlace(3);

      final container = containerWith(api, clock: ticking());

      container.read(globeFilterProvider.notifier).window(GlobeWindow.pastWeek);
      container.read(globeFilterProvider.notifier).media(GlobeMediaChoice.photos);
      container.read(globeAreaProvider.notifier).cameraSettled(narrow);

      await container.read(globeViewProvider.future);

      expect(api.clusterCalls.single.filter, api.momentCalls.single.filter);
      expect(api.momentCalls.single.filter.media, GlobeMediaChoice.photos);

      // Resolved once: a clock that moves an hour per read would otherwise put the two floors an
      // hour apart, with every Moment captured in between falling through the gap.
      expect(
        api.momentCalls.single.filter.capturedAfter,
        api.clusterCalls.single.filter.capturedAfter,
      );
    });

    test('the window is resolved per fetch, not once when it was chosen', () async {
      // So a map left open does not go stale: panning after an hour asks about the hour that just
      // ended, rather than the one that had just ended when the chip was tapped.
      final api = FakeGlobeApi()..clusters = clustersOf(200);
      final container = containerWith(api, clock: ticking());

      container.read(globeFilterProvider.notifier).window(GlobeWindow.pastDay);
      container.read(globeAreaProvider.notifier).cameraSettled(narrow);

      await container.read(globeViewProvider.future);

      container.read(globeAreaProvider.notifier).cameraSettled(
            const GlobeArea(south: 20, north: 21, west: 80, east: 81),
          );

      await container.read(globeViewProvider.future);

      expect(api.clusterCalls, hasLength(2));
      expect(
        api.clusterCalls.last.filter.capturedAfter!
            .isAfter(api.clusterCalls.first.filter.capturedAfter!),
        isTrue,
      );
    });

    test('changing the filter asks again for the same area', () async {
      // The area has not moved, so without the view watching the filter the map would keep showing
      // the answer to the previous question under chips naming the new one.
      final api = FakeGlobeApi()
        ..clusters = clustersOf(3)
        ..moments = momentsAtOnePlace(3);

      final container = containerWith(api);

      container.read(globeAreaProvider.notifier).cameraSettled(narrow);

      await container.read(globeViewProvider.future);

      expect(api.clusterCalls, hasLength(1));

      container.read(globeFilterProvider.notifier).media(GlobeMediaChoice.videos);

      await container.read(globeViewProvider.future);

      expect(api.clusterCalls, hasLength(2));
      expect(api.clusterCalls.last.area, narrow);
      expect(api.clusterCalls.last.filter.media, GlobeMediaChoice.videos);
    });

    test('setting the filter to what it already is asks nothing again', () async {
      // Riverpod rebuilds on a changed value, so this is really a test of GlobeFilter's equality -
      // and of the cost of not having it, which is a refetch of a public endpoint per tap on the
      // option already chosen.
      final api = FakeGlobeApi()
        ..clusters = clustersOf(3)
        ..moments = momentsAtOnePlace(3);

      final container = containerWith(api);

      container.read(globeAreaProvider.notifier).cameraSettled(narrow);

      await container.read(globeViewProvider.future);

      container.read(globeFilterProvider.notifier).window(GlobeWindow.anyTime);
      container.read(globeFilterProvider.notifier).media(GlobeMediaChoice.any);

      await container.read(globeViewProvider.future);

      expect(api.clusterCalls, hasLength(1));
    });

    test('the view carries the filter it was an answer to', () async {
      // Not the one set now. An empty result has to be explained by the question it answered, and
      // on this surface the difference is between "nothing is here" and "nothing here matches" -
      // only one of which is a claim about the world.
      final api = FakeGlobeApi()
        ..clusters = GlobeClusters.empty
        ..moments = momentsAtOnePlace(0);

      final container = containerWith(api);

      container.read(globeFilterProvider.notifier).window(GlobeWindow.pastDay);
      container.read(globeAreaProvider.notifier).cameraSettled(narrow);

      final view = await container.read(globeViewProvider.future);

      expect(view!.filter.window, GlobeWindow.pastDay);
      expect(view.filter.isUnfiltered, isFalse);
    });

    test('clearing the filter restores the unfiltered view', () async {
      final api = FakeGlobeApi()
        ..clusters = clustersOf(3)
        ..moments = momentsAtOnePlace(3);

      final container = containerWith(api);

      container.read(globeFilterProvider.notifier).window(GlobeWindow.pastMonth);
      container.read(globeFilterProvider.notifier).media(GlobeMediaChoice.videos);
      container.read(globeFilterProvider.notifier).clear();

      expect(container.read(globeFilterProvider), GlobeFilter.none);

      container.read(globeAreaProvider.notifier).cameraSettled(narrow);

      await container.read(globeViewProvider.future);

      expect(api.clusterCalls.single.filter.queryParameters, isEmpty);
    });

    test('a filter alone asks nothing until there is a camera', () async {
      // The same rule the area has: there is no invented default rectangle, so choosing a filter
      // before the map has reported a camera is a choice with nothing to apply it to yet.
      final api = FakeGlobeApi()..clusters = clustersOf(3);
      final container = containerWith(api);

      container.read(globeFilterProvider.notifier).window(GlobeWindow.pastWeek);

      final view = await container.read(globeViewProvider.future);

      expect(view, isNull);
      expect(api.clusterCalls, isEmpty);
    });
  });

  group('the camera settling', () {
    test('a moved camera is not published until it stops', () async {
      final api = FakeGlobeApi()..clusters = clustersOf(1);
      final container = containerWith(api);

      container.read(globeAreaProvider.notifier).cameraMoved(narrow);

      // Nothing yet: a pan emits a camera per frame, and asking per frame at an endpoint that
      // reads other people's data is the behaviour a rate limit exists to stop.
      expect(container.read(globeAreaProvider), isNull);

      await Future<void>.delayed(globeCameraSettleDelay * 2);

      expect(container.read(globeAreaProvider), narrow);
    });

    test('a deliberate move is published at once', () async {
      // A tap on a cluster is a final movement - there is nothing to coalesce behind it - so
      // making the user wait out the settle delay would be a delay with nothing behind it.
      final container = containerWith(FakeGlobeApi());

      container.read(globeAreaProvider.notifier).cameraSettled(narrow);

      expect(container.read(globeAreaProvider), narrow);
    });

    test('the tail of a fling does not restart the clock', () async {
      final container = containerWith(FakeGlobeApi());

      container.read(globeAreaProvider.notifier).cameraSettled(narrow);

      // A camera a hair away, as inertia produces for a second afterwards.
      container.read(globeAreaProvider.notifier).cameraMoved(
            const GlobeArea(
              south: 23.7001,
              north: 23.9001,
              west: 90.3001,
              east: 90.5001,
            ),
          );

      await Future<void>.delayed(globeCameraSettleDelay * 2);

      // Still the first one: the near-identical camera was dropped outright rather than queued.
      expect(container.read(globeAreaProvider), narrow);
    });

    test('a camera with no extent is ignored', () async {
      final container = containerWith(FakeGlobeApi());

      container.read(globeAreaProvider.notifier).cameraSettled(
            const GlobeArea(south: 5, north: 5, west: 5, east: 5),
          );

      expect(container.read(globeAreaProvider), isNull);
    });
  });
}
