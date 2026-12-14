import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:moment_path/features/globe/data/globe_api.dart';
import 'package:moment_path/features/globe/domain/globe_area.dart';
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

  ProviderContainer containerWith(FakeGlobeApi api) {
    final container = ProviderContainer(
      overrides: [globeApiProvider.overrideWithValue(api)],
    );

    addTearDown(container.dispose);

    return container;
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
