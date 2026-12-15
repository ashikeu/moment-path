import 'package:flutter/material.dart';
import 'package:flutter_map/flutter_map.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:moment_path/core/map/map_chrome.dart';
import 'package:moment_path/features/globe/domain/globe_area.dart';
import 'package:moment_path/features/globe/domain/globe_filter.dart';
import 'package:moment_path/features/globe/domain/globe_models.dart';
import 'package:moment_path/features/globe/presentation/globe_map.dart';
import 'package:moment_path/features/globe/state/globe_providers.dart';

import '../../support/globe_test_doubles.dart';

/// Tests for drawing the public map.
///
/// **The central assertion is that nothing on this surface is drawn as a point.** Every coordinate
/// here is an approximation - a place's published point, up to a kilometre from where anything
/// happened, or a centroid of several such points, which is not a location at all. A pin asserts a
/// position, so a place is drawn as the area it could be in and the circle that says so is measured
/// in metres on the ground rather than in pixels on the screen.
///
/// The mistake those tests forbid is an easy and tempting one, the same shape as the journey map's:
/// a marker is simpler to draw than a marker plus a circle, and it looks tidier.
void main() {
  PublicPlace placeOf(int count, {bool hasMedia = false}) => PublicPlace.group(
        momentsAtOnePlace(count).moments,
      ).single;

  const area = GlobeArea(south: 23.7, north: 23.9, west: 90.3, east: 90.5);

  Future<void> pumpMap(
    WidgetTester tester, {
    GlobeView? view,
    bool isOffline = false,
    void Function(PublicPlace place)? onPlaceTapped,
    List<GlobeArea>? settled,
  }) async {
    await tester.pumpWidget(
      MaterialApp(
        home: Scaffold(
          body: SizedBox(
            width: 400,
            height: 600,
            child: GlobeMap(
              view: view,
              isOffline: isOffline,
              interactive: false,
              onCameraMoved: (_) {},
              onCameraSettled: (moved) => settled?.add(moved),
              onPlaceTapped: onPlaceTapped,
            ),
          ),
        ),
      ),
    );

    // Tiles are never fetched in a test, so settling is not possible; one pump is enough for the
    // layers to be built, which is what is being asserted.
    await tester.pump();
  }

  List<CircleMarker<Object>> circlesOf(WidgetTester tester) => [
        for (final layer
            in tester.widgetList<CircleLayer<Object>>(find.byType(CircleLayer<Object>)))
          ...layer.circles,
      ];

  group('a place is drawn as the area it could be in', () {
    testWidgets('one place is one circle, measured on the ground', (tester) async {
      await pumpMap(
        tester,
        view: GlobePlacesView(
          area: area,
          filter: GlobeFilter.none,
          places: [placeOf(1)]),
      );

      final circle = circlesOf(tester).single;

      // **The assertion that matters.** In pixels the circle would shrink as the user zoomed in,
      // which is the opposite of what it has to say: the uncertainty is a kilometre on the ground
      // whatever the zoom, and it becomes visible precisely when the user has zoomed in far enough
      // to mistake the marker for the real thing.
      expect(circle.useRadiusInMeter, isTrue);
      expect(circle.radius, PublicPlace.publishedErrorMeters);
    });

    test('the radius is the published error, not the offset alone', () {
      // A kilometre of offset plus the slack that rounding to three decimal places adds. Drawing
      // only the kilometre would understate it, and the error is a maximum rather than an average.
      expect(PublicPlace.publishedErrorMeters, greaterThan(1000));
    });

    testWidgets('forty Moments at one place are one circle and one marker', (tester) async {
      // D-72 at the rendering layer: every Moment at a place shares one published point, so forty
      // of them drawn individually would be forty identical circles stacked exactly on top of each
      // other - a map that looks like one Moment and cannot be tapped apart.
      await pumpMap(
        tester,
        view: GlobePlacesView(
          area: area,
          filter: GlobeFilter.none,
          places: [placeOf(40)]),
      );

      expect(circlesOf(tester), hasLength(1));
      expect(find.text('40'), findsOneWidget);
    });

    testWidgets('two places are two circles', (tester) async {
      await pumpMap(
        tester,
        view: GlobePlacesView(
          area: area,
          filter: GlobeFilter.none,
          places: PublicPlace.group([
            ...momentsAtOnePlace(2, latitude: 23.750).moments,
            ...momentsAtOnePlace(1, latitude: 23.850).moments,
          ]),
        ),
      );

      expect(circlesOf(tester), hasLength(2));
    });

    testWidgets('tapping a place reports the place rather than a coordinate', (tester) async {
      final tapped = <PublicPlace>[];

      await pumpMap(
        tester,
        view: GlobePlacesView(
          area: area,
          filter: GlobeFilter.none,
          places: [placeOf(3)]),
        onPlaceTapped: tapped.add,
      );

      await tester.tap(find.text('3'));
      await tester.pump();

      // The whole place, with its Moments: there is nothing at this coordinate that is one Moment.
      expect(tapped.single.count, 3);
    });
  });

  group('a cluster is a count, not a place', () {
    testWidgets('a count view draws a bubble per cluster and no circles', (tester) async {
      // No circles, because a centroid has no radius that would mean anything - it is the mean of
      // several approximations, each already a kilometre wide.
      await pumpMap(
        tester,
        view: GlobeCountsView(
          area: GlobeArea.world,
          filter: GlobeFilter.none,
          clusters: clustersOf(42),
          reason: GlobeCountsReason.areaTooWide,
        ),
      );

      expect(find.text('42'), findsOneWidget);
      expect(circlesOf(tester), isEmpty);
    });

    testWidgets('tapping a cluster moves the camera to its own cell', (tester) async {
      // The one movement that answers the question a count raises - "what is in there?" - without
      // pretending to know where in there anything is.
      final settled = <GlobeArea>[];

      await pumpMap(
        tester,
        view: GlobeCountsView(
          area: GlobeArea.world,
          filter: GlobeFilter.none,
          clusters: clustersOf(42),
          reason: GlobeCountsReason.areaTooWide,
        ),
        settled: settled,
      );

      final before = settled.length;

      await tester.tap(find.text('42'));
      await tester.pump();

      // Reported as settled rather than moved: a tap is deliberate and final, so there is nothing
      // to coalesce and no reason to make the user wait out the settle delay.
      expect(settled.length, greaterThan(before));
    });

    test('a count is banded, not scaled', () {
      // A radius proportional to the count would claim a precision the eye cannot read - nobody
      // tells 60 from 70 by area - and would make a popular city a circle covering the screen.
      expect(GlobeMap.bubbleDiameterFor(1), lessThan(GlobeMap.bubbleDiameterFor(50)));
      expect(GlobeMap.bubbleDiameterFor(50), lessThan(GlobeMap.bubbleDiameterFor(500)));
      expect(GlobeMap.bubbleDiameterFor(500), lessThan(GlobeMap.bubbleDiameterFor(5000)));

      // And within a band it does not grow at all, which is what makes it a band.
      expect(GlobeMap.bubbleDiameterFor(11), GlobeMap.bubbleDiameterFor(98));
    });

    test('a large count is rounded to a magnitude it can display', () {
      expect(GlobeMap.bubbleLabelFor(7), '7');
      expect(GlobeMap.bubbleLabelFor(999), '999');
      expect(GlobeMap.bubbleLabelFor(1200), '1k+');
      expect(GlobeMap.bubbleLabelFor(42000), '42k+');
    });
  });

  group('what the map does when it cannot be drawn', () {
    testWidgets('offline draws no map at all, and says why', (tester) async {
      // Tiles come from the network and nothing is cached (D-54, I-31), so with no connection
      // there is no map - only a grid of grey holes with markers floating on it, which reads as a
      // broken screen rather than an absent one.
      await pumpMap(tester, isOffline: true);

      expect(find.byType(FlutterMap), findsNothing);
      expect(find.byType(MapUnavailableOffline), findsOneWidget);
      expect(find.textContaining('needs an internet connection'), findsOneWidget);
    });

    testWidgets('no answer yet draws the backdrop rather than a spinner', (tester) async {
      // The map itself is useful while the counts are on their way, and replacing it with a
      // spinner would make every pan flash.
      await pumpMap(tester, view: null);

      expect(find.byType(FlutterMap), findsOneWidget);
      expect(circlesOf(tester), isEmpty);
    });

    testWidgets('the attribution is on the map, not on the screen', (tester) async {
      // Required by the OpenStreetMap data licence, and on the widget so no screen can omit it.
      await pumpMap(
        tester,
        view: GlobePlacesView(
          area: area,
          filter: GlobeFilter.none,
          places: [placeOf(1)]),
      );

      expect(find.byType(MapAttributionBadge), findsOneWidget);
    });
  });
}
