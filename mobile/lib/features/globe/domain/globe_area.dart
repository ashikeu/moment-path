import 'dart:math' as math;

import 'package:flutter_map/flutter_map.dart';
import 'package:latlong2/latlong.dart';

/// The rectangle of the world Globe is being asked about.
///
/// Mirrors the server's `GlobeBounds`, and mirrors it rather than wrapping `LatLngBounds` because
/// the two differ on the one case that matters: a box crossing the antimeridian has its west edge
/// east of its east edge, which is an ordinary box a map centred on Fiji produces, and
/// `LatLngBounds` normalises that away. The query has to be able to express it, so the type the
/// query is built from has to be able to hold it.
class GlobeArea {
  const GlobeArea({
    required this.south,
    required this.north,
    required this.west,
    required this.east,
  });

  /// The area a camera is currently looking at.
  ///
  /// Clamped to the world on both axes: `flutter_map` reports a camera that can see past the poles
  /// when the viewport is taller than the projection at that zoom, and a latitude of -97 is not a
  /// question the server will accept. Clamping asks about the part of the view that exists.
  factory GlobeArea.fromCamera(MapCamera camera) {
    final bounds = camera.visibleBounds;

    return GlobeArea(
      south: bounds.south.clamp(-90, 90).toDouble(),
      north: bounds.north.clamp(-90, 90).toDouble(),
      west: _wrapLongitude(bounds.west),
      east: _wrapLongitude(bounds.east),
    );
  }

  /// The view Globe opens on.
  ///
  /// **The whole world, which is the view part 4 built clustering to make possible.** A discovery
  /// surface that opens by asking for your location has asked the wrong thing first: the user's own
  /// Moments are on their own tab, and this one is about everybody else's. See
  /// `globe_providers.dart` for why there is no invented default anywhere else.
  static const GlobeArea world = GlobeArea(south: -85, north: 85, west: -180, east: 180);

  final double south;
  final double north;
  final double west;
  final double east;

  /// Whether this box straddles the antimeridian.
  bool get crossesAntimeridian => west > east;

  double get latitudeSpan => north - south;

  /// The width of the box measured the way the box actually runs.
  double get longitudeSpan =>
      crossesAntimeridian ? east - west + 360 : east - west;

  /// The widest span the server's Moment query will accept on either axis.
  ///
  /// A copy of the server's `GlobeBounds.MaxPointQuerySpanDegrees`, held here so the app can decide
  /// which of the two queries to ask rather than discovering the limit from a refusal. A map that
  /// returns an error because the user panned is a broken map.
  static const double maxPointQuerySpanDegrees = 10;

  /// Whether the Moment query would accept this box at all.
  ///
  /// Necessary but not sufficient - see `GlobeLattice.pointQueryMaxMoments`. A box can be small
  /// enough to ask about and still hold more Moments than one response can carry.
  bool get fitsPointQuery =>
      latitudeSpan <= maxPointQuerySpanDegrees &&
      longitudeSpan <= maxPointQuerySpanDegrees;

  /// Whether this box is worth asking about at all.
  ///
  /// A zero-height or zero-width camera happens for one frame during layout, and asking the server
  /// about a line is a wasted round trip rather than an error.
  bool get isDrawable => latitudeSpan > 0 && longitudeSpan > 0;

  /// The four edges as the API spells them.
  Map<String, dynamic> get queryParameters => {
        'south': south,
        'north': north,
        'west': west,
        'east': east,
      };

  /// Whether two areas are close enough that re-querying would return the same thing.
  ///
  /// Used to suppress the stream of near-identical cameras a pan produces after it has settled.
  /// The tolerance is relative to the box's own size, because a hundredth of a degree is a
  /// different amount of movement at street level than at continent level.
  bool isCloseTo(GlobeArea other) {
    final tolerance = math.max(latitudeSpan, longitudeSpan) * 0.02;

    return (south - other.south).abs() <= tolerance &&
        (north - other.north).abs() <= tolerance &&
        (west - other.west).abs() <= tolerance &&
        (east - other.east).abs() <= tolerance;
  }

  LatLngBounds toLatLngBounds() => LatLngBounds(
        LatLng(south, west),
        LatLng(north, crossesAntimeridian ? east + 360 : east),
      );

  @override
  bool operator ==(Object other) =>
      other is GlobeArea &&
      other.south == south &&
      other.north == north &&
      other.west == west &&
      other.east == east;

  @override
  int get hashCode => Object.hash(south, north, west, east);

  @override
  String toString() => 'GlobeArea($south, $north, $west, $east)';

  /// Brings a longitude back into -180..180, which is where the contract lives.
  ///
  /// A `flutter_map` camera panned twice around the world reports longitudes well outside that
  /// range. Wrapped rather than clamped: 190 degrees east is 170 west, and clamping it to 180 would
  /// move the box rather than describe it.
  static double _wrapLongitude(double longitude) {
    if (longitude >= -180 && longitude <= 180) {
      return longitude;
    }

    final wrapped = (longitude + 180) % 360;

    return (wrapped < 0 ? wrapped + 360 : wrapped) - 180;
  }
}
