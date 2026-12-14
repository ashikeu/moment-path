import 'dart:math' as math;

import 'package:flutter_test/flutter_test.dart';
import 'package:moment_path/features/globe/domain/globe_area.dart';
import 'package:moment_path/features/globe/domain/globe_lattice.dart';

/// Tests for the app's copy of the server's cluster lattice (G-01, D-75).
///
/// **The test to read first is "no viewport the map can produce asks a question the server will
/// refuse."** That is the entire reason this duplication of the server's arithmetic exists: the app
/// has to choose a zoom, the server has a cap, and a map that returns an error because the user
/// panned is not a map. If this file has one job it is that one.
void main() {
  /// A box of the given size centred on the equator, clamped to the world.
  GlobeArea square(double span) {
    final half = math.min(span, 180) / 2;
    final west = math.max(-180.0, -math.min(span, 360) / 2);

    return GlobeArea(
      south: -half,
      north: half,
      west: west,
      east: west + math.min(span, 360),
    );
  }

  group('the zoom the app asks for', () {
    test('no viewport asks a question the server will refuse', () {
      // Spans from a street to the whole world, at several aspect ratios, including the extremely
      // elongated ones a short wide phone in landscape produces.
      final spans = [
        0.0005, 0.002, 0.01, 0.05, 0.2, 1.0, 3.0, 9.9, 10.0, 11.0, 45.0, 120.0, 180.0, 360.0,
      ];

      for (final latitudeSpan in spans) {
        for (final longitudeSpan in spans) {
          final area = GlobeArea(
            south: -math.min(latitudeSpan, 180) / 2,
            north: math.min(latitudeSpan, 180) / 2,
            west: math.max(-180, -math.min(longitudeSpan, 360) / 2),
            east: math.max(-180, -math.min(longitudeSpan, 360) / 2) +
                math.min(longitudeSpan, 360),
          );

          final zoom = GlobeLattice.zoomForArea(area);
          final cells = GlobeLattice.cellsWithin(area, zoom);

          expect(
            cells,
            lessThanOrEqualTo(GlobeLattice.maxCellsPerView),
            reason: 'a ${latitudeSpan}x$longitudeSpan degree view chose zoom $zoom, '
                'which covers $cells cells',
          );

          expect(zoom, inInclusiveRange(GlobeLattice.minZoom, GlobeLattice.maxZoom));
        }
      }
    });

    test('a box crossing the antimeridian is no exception', () {
      // The wrap is where a cell count goes wrong in the direction that matters - counted naively,
      // a two-degree box here is 358 degrees wide and would be refused for a view the user can
      // perfectly well see.
      const crossing = GlobeArea(south: -1, north: 1, west: 179, east: -179);

      final zoom = GlobeLattice.zoomForArea(crossing);

      expect(crossing.crossesAntimeridian, isTrue);
      expect(
        GlobeLattice.cellsWithin(crossing, zoom),
        lessThanOrEqualTo(GlobeLattice.maxCellsPerView),
      );
    });

    test('the whole world is a coarse lattice, not a refusal', () {
      // The view Globe opens on, and the one the Moment query refuses outright.
      final zoom = GlobeLattice.zoomForArea(square(360));

      expect(zoom, lessThanOrEqualTo(5));
      expect(
        GlobeLattice.cellsWithin(square(360), zoom),
        lessThanOrEqualTo(GlobeLattice.maxCellsPerView),
      );
    });

    test('a street-level view is pinned to the finest grid the data supports', () {
      // Below the finest zoom a cell is narrower than the step between two published points, so
      // the server refuses it - and refusing is right, because such a cell could not group
      // anything. The app stops there rather than asking.
      expect(GlobeLattice.zoomForArea(square(0.0002)), GlobeLattice.maxZoom);
    });

    test('a degenerate camera asks the coarsest question rather than dividing by zero', () {
      // One frame during layout has a zero-height viewport.
      expect(
        GlobeLattice.zoomForArea(const GlobeArea(south: 5, north: 5, west: 5, east: 5)),
        GlobeLattice.minZoom,
      );
    });

    test('zooming in never chooses a coarser lattice', () {
      // Monotonicity, which is what makes the map feel like a map: a tighter view must not produce
      // bigger cells than the view it came from.
      var previous = GlobeLattice.minZoom - 1;

      for (final span in [360.0, 180.0, 90.0, 45.0, 20.0, 10.0, 5.0, 1.0, 0.1, 0.01, 0.001]) {
        final zoom = GlobeLattice.zoomForArea(square(span));

        expect(zoom, greaterThanOrEqualTo(previous));

        previous = zoom;
      }
    });
  });

  group('the lattice arithmetic matches the server', () {
    test('a cell halves with each zoom and the world always fits', () {
      for (var zoom = GlobeLattice.minZoom; zoom < GlobeLattice.maxZoom; zoom++) {
        expect(
          GlobeLattice.cellSizeAt(zoom + 1),
          closeTo(GlobeLattice.cellSizeAt(zoom) / 2, 1e-12),
        );

        expect(
          GlobeLattice.columnsAt(zoom) * GlobeLattice.cellSizeAt(zoom),
          closeTo(360, 1e-9),
        );

        expect(
          GlobeLattice.rowsAt(zoom) * GlobeLattice.cellSizeAt(zoom),
          closeTo(180, 1e-9),
        );
      }
    });

    test('the coarsest grid is the world in four cells', () {
      // Two of longitude and, because latitude spans half as far, one of latitude.
      expect(GlobeLattice.cellSizeAt(0), 180);
      expect(GlobeLattice.columnsAt(0), 2);
      expect(GlobeLattice.rowsAt(0), 1);
    });

    test('the finest cell is still wider than the step between two published points', () {
      // The derivation the server computes rather than writes down. 0.001 degrees is the step
      // between two published coordinates at three decimal places.
      expect(GlobeLattice.cellSizeAt(GlobeLattice.maxZoom), greaterThanOrEqualTo(0.001));
      expect(GlobeLattice.cellSizeAt(GlobeLattice.maxZoom + 1), lessThan(0.001));
    });
  });
}
