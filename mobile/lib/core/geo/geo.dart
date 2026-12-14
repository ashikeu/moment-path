import 'dart:math' as math;

/// Geographic arithmetic, shared by everything on the device that measures a distance.
///
/// The same haversine formula and the same Earth radius as the backend uses, so the distance the
/// phone shows while walking and the distance the server accumulates cannot drift apart for
/// arithmetic reasons. If they ever disagree it will be because of which fixes each one saw,
/// which is a question worth asking, rather than because two formulas were used.
///
/// In `core/` since 2026-12-14, because a second feature needed it: Your Moment uses it to decide
/// whether a caption may still be rewritten (D-52) and to group captures into places for its map,
/// and an import reaching into `features/tracking/domain/` for a haversine is the import that makes
/// the layering rule decorative for every import after it.
abstract final class Geo {
  /// Mean Earth radius in metres, matching the backend's `Geo.EarthRadiusMeters`.
  static const double earthRadiusMeters = 6371008.8;

  /// Great-circle distance between two points, in metres.
  static double distanceMeters(
    double fromLatitude,
    double fromLongitude,
    double toLatitude,
    double toLongitude,
  ) {
    final fromLatitudeRadians = _toRadians(fromLatitude);
    final toLatitudeRadians = _toRadians(toLatitude);
    final deltaLatitude = toLatitudeRadians - fromLatitudeRadians;
    final deltaLongitude = _toRadians(toLongitude - fromLongitude);

    final haversine = math.sin(deltaLatitude / 2) * math.sin(deltaLatitude / 2) +
        math.cos(fromLatitudeRadians) *
            math.cos(toLatitudeRadians) *
            math.sin(deltaLongitude / 2) *
            math.sin(deltaLongitude / 2);

    // Clamped because rounding can push this a hair above 1, where asin returns NaN and every
    // distance computed afterwards is silently poisoned.
    final centralAngle = 2 * math.asin(math.sqrt(haversine.clamp(0.0, 1.0)));

    return earthRadiusMeters * centralAngle;
  }

  static double _toRadians(double degrees) => degrees * math.pi / 180;
}
