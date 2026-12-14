import '../../../core/geo/geo.dart';
import 'location_fix.dart';
import 'tracking_profile.dart';

/// The quality pipeline that sits between the platform and the route.
///
/// This is the only place that decides whether a fix counts towards route geometry, and it is
/// deliberately pure: no clock, no database, no plugin. That makes every rule here testable with
/// ordinary values, which matters because these rules are what stand between a believable route
/// and a map covered in impossible straight lines across town.
///
/// It never discards anything. Each fix is stored either way; the decision travels with it as a
/// [LocationExclusionReason], so a route that looks wrong can be explained afterwards instead of
/// having quietly lost the evidence.
class LocationFilter {
  const LocationFilter({required this.profile});

  final TrackingProfile profile;

  /// The fastest a fix may imply before it is treated as a provider artefact rather than travel.
  ///
  /// 60 m/s is 216 km/h: faster than road traffic and well under a passenger aircraft, which is
  /// the right place to draw the line for a product about journeys on the ground. The real cause
  /// of a breach is almost always the provider switching between a cell-tower estimate and a
  /// satellite fix.
  static const double maxPlausibleSpeedMetersPerSecond = 60;

  /// Decides whether [fix] is usable, given the last fix that was accepted.
  ///
  /// Returns null when the fix is good. The order of the checks matters: a fix with impossible
  /// coordinates must not be measured against anything, and a fix that arrived out of order
  /// cannot have a meaningful speed computed for it.
  LocationExclusionReason? evaluate(LocationFix fix, {LocationFix? previousAccepted}) {
    if (!fix.hasValidCoordinates) {
      return LocationExclusionReason.invalidCoordinate;
    }

    if (fix.isMocked) {
      // Kept and synchronised, but never counted. A journey built from a mock provider has to be
      // identifiable as such rather than silently indistinguishable from a real walk.
      return LocationExclusionReason.mockLocation;
    }

    if (previousAccepted != null &&
        !fix.recordedAt.isAfter(previousAccepted.recordedAt)) {
      return LocationExclusionReason.outOfOrderTimestamp;
    }

    if (fix.accuracyMeters > profile.maxAcceptableAccuracyMeters) {
      return LocationExclusionReason.lowAccuracy;
    }

    if (previousAccepted != null) {
      final seconds =
          fix.recordedAt.difference(previousAccepted.recordedAt).inMilliseconds / 1000;

      if (seconds > 0) {
        final distance = Geo.distanceMeters(
          previousAccepted.latitude,
          previousAccepted.longitude,
          fix.latitude,
          fix.longitude,
        );

        final impliedSpeed = distance / seconds;

        // The combined accuracy radii are subtracted from the judgement rather than ignored. Two
        // fixes that are each uncertain by 50 m can sit 100 m apart without anyone having moved,
        // and calling that a teleport would throw away usable data in exactly the conditions
        // where data is scarcest.
        final uncertainty = previousAccepted.accuracyMeters + fix.accuracyMeters;

        if (impliedSpeed > maxPlausibleSpeedMetersPerSecond && distance > uncertainty) {
          return LocationExclusionReason.implausibleSpeed;
        }
      }
    }

    return null;
  }
}
