import 'dart:math' as math;

/// Geographic arithmetic for on-device route measurement.
///
/// The same haversine formula and the same Earth radius as the backend uses, so the distance the
/// phone shows while walking and the distance the server accumulates cannot drift apart for
/// arithmetic reasons. If they ever disagree it will be because of which fixes each one saw,
/// which is a question worth asking, rather than because two formulas were used.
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
