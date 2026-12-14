import 'dart:ui' as ui;

import 'package:flutter_map/flutter_map.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:latlong2/latlong.dart';
import 'package:moment_path/features/globe/domain/globe_area.dart';

/// Tests for the rectangle Globe asks about.
///
/// Two things here are not cosmetic. A camera can report a box that is not a question the server
/// will accept - past the poles, or several turns around the world - and turning that into a
/// refusal the user caused by panning would be the app's fault, not theirs. And the antimeridian
/// must survive the trip: a box whose west edge is east of its east edge is an ordinary view, and
/// normalising it away would silently ask about the other 358 degrees.
void main() {
  group('from a camera', () {
    test('a view past the pole asks about the part of the world that exists', () {
      // flutter_map reports latitudes beyond the poles when the viewport is taller than the
      // projection at that zoom. -97 is not a latitude.
      final area = GlobeArea.fromCamera(
        MapCamera(
          crs: const Epsg3857(),
          center: const LatLng(0, 0),
          zoom: 0,
          rotation: 0,
          nonRotatedSize: const ui.Size(400, 4000),
        ),
      );

      expect(area.south, greaterThanOrEqualTo(-90));
      expect(area.north, lessThanOrEqualTo(90));
    });

    test('a longitude past the world wraps rather than being clamped', () {
      // 190 east is 170 west. Clamping it to 180 would move the box rather than describe it, and
      // the box would then be asked about the wrong part of the world.
      final area = GlobeArea.fromCamera(
        MapCamera(
          crs: const Epsg3857(),
          center: const LatLng(0, 190),
          zoom: 6,
          rotation: 0,
          nonRotatedSize: const ui.Size(400, 400),
        ),
      );

      expect(area.west, inInclusiveRange(-180, 180));
      expect(area.east, inInclusiveRange(-180, 180));
    });
  });

  group('the shape of a box', () {
    test('a box crossing the antimeridian is measured the way it runs', () {
      const crossing = GlobeArea(south: 0, north: 1, west: 179, east: -179);

      expect(crossing.crossesAntimeridian, isTrue);
      expect(crossing.longitudeSpan, closeTo(2, 1e-9));
      expect(crossing.latitudeSpan, closeTo(1, 1e-9));
    });

    test('an ordinary box is measured the obvious way', () {
      const box = GlobeArea(south: 23.7, north: 23.9, west: 90.3, east: 90.5);

      expect(box.crossesAntimeridian, isFalse);
      expect(box.longitudeSpan, closeTo(0.2, 1e-9));
    });

    test('a line is not worth asking about', () {
      // One frame during layout. Asking the server about a zero-height box is a wasted round trip
      // rather than an error, so it is dropped before it becomes one.
      expect(
        const GlobeArea(south: 5, north: 5, west: 1, east: 2).isDrawable,
        isFalse,
      );

      expect(
        const GlobeArea(south: 1, north: 2, west: 5, east: 5).isDrawable,
        isFalse,
      );
    });
  });

  group('which query the box is eligible for', () {
    test('a box within the span limit on both axes fits the Moment query', () {
      expect(
        const GlobeArea(south: 0, north: 10, west: 0, east: 10).fitsPointQuery,
        isTrue,
      );
    });

    test('a box over the limit on one axis does not', () {
      // Only the server refuses; this is the app knowing in advance so it never provokes one.
      expect(
        const GlobeArea(south: 0, north: 10.5, west: 0, east: 1).fitsPointQuery,
        isFalse,
      );

      expect(
        const GlobeArea(south: 0, north: 1, west: 0, east: 10.5).fitsPointQuery,
        isFalse,
      );
    });

    test('the world does not', () {
      expect(GlobeArea.world.fitsPointQuery, isFalse);
    });
  });

  group('suppressing the tail of a pan', () {
    test('a camera a hair from the published one is the same question', () {
      // The inertia at the end of a fling emits a long tail of near-identical cameras. Without
      // this the map would keep deciding it had moved.
      const published = GlobeArea(south: 23.7, north: 23.9, west: 90.3, east: 90.5);
      const nudged = GlobeArea(south: 23.7001, north: 23.9001, west: 90.3001, east: 90.5001);

      expect(nudged.isCloseTo(published), isTrue);
    });

    test('the tolerance scales with the view', () {
      // A hundredth of a degree is a different amount of movement at street level than at
      // continent level, so a fixed tolerance would be either useless or deaf.
      const street = GlobeArea(south: 23.800, north: 23.802, west: 90.400, east: 90.402);
      const streetMoved = GlobeArea(south: 23.801, north: 23.803, west: 90.401, east: 90.403);

      expect(streetMoved.isCloseTo(street), isFalse);

      const continent = GlobeArea(south: 0, north: 40, west: 0, east: 40);
      const continentNudged = GlobeArea(south: 0.1, north: 40.1, west: 0.1, east: 40.1);

      expect(continentNudged.isCloseTo(continent), isTrue);
    });
  });
}
