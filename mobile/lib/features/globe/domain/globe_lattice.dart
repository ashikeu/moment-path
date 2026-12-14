import 'dart:math' as math;

import 'globe_area.dart';

/// The app's copy of the server's cluster lattice, used to choose a zoom it will accept.
///
/// **A second definition of one lattice, which is a real cost and is paid on purpose.** The server
/// owns the grid; it decides which cell a Moment falls in and where that cell is. But *somebody* has
/// to choose the zoom, and the only party that knows how big the screen is is this one. The
/// alternative - ask at a guess and coarsen when refused - makes a map that throws an error because
/// the user panned, which is not a map.
///
/// So the numbers below are a **budget, not an authority**. The server's refusal is still the
/// authority, and `GlobeScreen` renders it as a message rather than as a crash. What these let the
/// app do is never provoke one in the first place.
///
/// Three constants are copied from the server and each has a check behind it:
///
/// * [maxZoom] and [maxCellsPerView] bound the question. A test asserts that no viewport the map
///   can produce chooses a zoom whose cell count exceeds the cap.
/// * [pointQueryMaxMoments] predicts whether the Moment query can answer completely. The prediction
///   is *verified* by the response's own `truncated` flag, so if this number is ever wrong the map
///   falls back to counts rather than drawing a partial view - see `globe_providers.dart`.
class GlobeLattice {
  const GlobeLattice._();

  /// The coarsest grid the server offers: the world in four cells.
  static const int minZoom = 0;

  /// The finest grid the server offers.
  ///
  /// Derived there from the published coordinate's precision rather than chosen: below it a cell is
  /// narrower than the step between two published points, so it cannot group anything. 17 is a cell
  /// of about 152 m.
  static const int maxZoom = 17;

  /// The most cells one cluster request may cover.
  static const int maxCellsPerView = 1024;

  /// The most Moments the server's Moment query will return in one response.
  static const int pointQueryMaxMoments = 100;

  /// Roughly how many cells the app wants across the longer axis of the view.
  ///
  /// Not a server constant - a cartographic one. Markers want to be a few of their own widths
  /// apart: fewer cells than this and a city is one bubble, more and the map is a field of small
  /// numbers that is harder to read than the Moments themselves would be. Sixteen across the longer
  /// axis keeps the count under [maxCellsPerView] at every aspect ratio by a wide margin, which is
  /// the property the test holds it to.
  static const int targetCellsAcross = 16;

  /// The size of a cell at a zoom level, in degrees.
  static double cellSizeAt(int zoom) => 180 / math.pow(2, zoom);

  static int columnsAt(int zoom) => (360 / cellSizeAt(zoom)).round();

  static int rowsAt(int zoom) => (180 / cellSizeAt(zoom)).round();

  static int _columnOf(double longitude, int zoom) =>
      ((longitude + 180) / cellSizeAt(zoom)).floor().clamp(0, columnsAt(zoom) - 1);

  static int _rowOf(double latitude, int zoom) =>
      ((latitude + 90) / cellSizeAt(zoom)).floor().clamp(0, rowsAt(zoom) - 1);

  /// How many cells of this grid an area touches, by the same arithmetic the server uses.
  static int cellsWithin(GlobeArea area, int zoom) {
    final rows = _rowOf(area.north, zoom) - _rowOf(area.south, zoom) + 1;

    final columns = area.crossesAntimeridian
        ? columnsAt(zoom) - _columnOf(area.west, zoom) + _columnOf(area.east, zoom) + 1
        : _columnOf(area.east, zoom) - _columnOf(area.west, zoom) + 1;

    return rows * math.min(columns, columnsAt(zoom));
  }

  /// The zoom to ask for, given what the camera can see.
  ///
  /// Picks the finest lattice whose cells are no smaller than the cartographic target, then
  /// coarsens while the cell count exceeds the server's cap. The second step should never run -
  /// the test asserts it does not - and it is here anyway, because the first step is arithmetic on
  /// a camera and a camera is an input from outside.
  static int zoomForArea(GlobeArea area) {
    final widest = math.max(area.latitudeSpan, area.longitudeSpan);

    if (widest <= 0) {
      return minZoom;
    }

    // cellSize == widest / targetCellsAcross  =>  2^zoom == 180 * target / widest.
    // Floored, so the cells are the target size or larger - never finer than asked for.
    final ideal = (math.log(180 * targetCellsAcross / widest) / math.ln2).floor();

    var zoom = ideal.clamp(minZoom, maxZoom);

    while (zoom > minZoom && cellsWithin(area, zoom) > maxCellsPerView) {
      zoom--;
    }

    return zoom;
  }
}
