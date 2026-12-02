import 'dart:async';

import 'package:geolocator/geolocator.dart' as geo;

import '../domain/location_fix.dart';
import '../domain/tracking_profile.dart';

/// Why a location stream stopped producing fixes.
enum LocationStreamFault {
  /// Location permission was revoked or downgraded while the stream was running.
  permissionRevoked,

  /// Device location services were switched off.
  servicesDisabled,

  /// The platform channel failed for some other reason.
  unknown,
}

class LocationStreamException implements Exception {
  const LocationStreamException(this.fault, [this.message]);

  final LocationStreamFault fault;
  final String? message;

  TrackingGapReason get gapReason => switch (fault) {
        LocationStreamFault.permissionRevoked => TrackingGapReason.permissionRevoked,
        LocationStreamFault.servicesDisabled => TrackingGapReason.locationServicesDisabled,
        LocationStreamFault.unknown => TrackingGapReason.unknown,
      };

  @override
  String toString() => 'LocationStreamException(${fault.name}, $message)';
}

/// Where location fixes come from.
///
/// An interface for one specific reason, and it is not test convenience alone. The background
/// fixes that matter are collected inside the Android foreground-service isolate, and whether
/// `geolocator` registers reliably there is a recorded open risk (R-12) that only a real device
/// can settle. Everything above this interface — the quality pipeline, the recorder, the local
/// store, the outbox, the whole user interface — is written against it, so if the answer turns
/// out to be no, the replacement is one implementation of one interface rather than a rewrite
/// of the tracking pipeline.
///
/// It also means every rule in that pipeline is testable without a GPS, which is the only way
/// the rules get tested at all.
abstract interface class LocationSource {
  /// True when the operating system is prepared to deliver fixes right now.
  Future<bool> isAvailable();

  /// A single fix, for the moment recording starts.
  Future<LocationFix?> currentFix(TrackingProfile profile);

  /// Fixes as they arrive, until the subscription is cancelled.
  ///
  /// Errors are surfaced as [LocationStreamException] so the recorder can open a gap with an
  /// honest reason rather than simply going quiet.
  Stream<LocationFix> watchFixes(TrackingProfile profile);
}

/// The production source: `geolocator`, which calls Android's fused location provider.
///
/// Per-fix accuracy is set by the platform provider, the requested priority and the distance and
/// interval filters — not by this wrapper. That is the whole reason the free package was chosen
/// over the paid one (D-29): they ask the same Android API the same questions.
class GeolocatorLocationSource implements LocationSource {
  const GeolocatorLocationSource();

  @override
  Future<bool> isAvailable() async {
    if (!await geo.Geolocator.isLocationServiceEnabled()) {
      return false;
    }

    final permission = await geo.Geolocator.checkPermission();

    return permission == geo.LocationPermission.whileInUse ||
        permission == geo.LocationPermission.always;
  }

  @override
  Future<LocationFix?> currentFix(TrackingProfile profile) async {
    try {
      final position = await geo.Geolocator.getCurrentPosition(
        locationSettings: _settings(profile),
      );

      return _toFix(position);
    } on geo.PermissionDeniedException {
      return null;
    } on geo.LocationServiceDisabledException {
      return null;
    } on TimeoutException {
      // No fix yet is a normal outdoor reality, not an error worth propagating.
      return null;
    }
  }

  @override
  Stream<LocationFix> watchFixes(TrackingProfile profile) {
    return geo.Geolocator.getPositionStream(locationSettings: _settings(profile))
        .map(_toFix)
        .handleError(
      (Object error) {
        throw _translate(error);
      },
    );
  }

  /// Builds the Android request from the profile.
  ///
  /// `forceLocationManager` is deliberately left false so the fused provider is used when Play
  /// Services is present, which is what makes the accuracy equal to the paid alternative's. No
  /// `foregroundNotificationConfig` is set here: the foreground service is owned by
  /// `flutter_foreground_task`, and two packages each posting their own notification would show
  /// the user two.
  geo.LocationSettings _settings(TrackingProfile profile) => geo.AndroidSettings(
        accuracy: profile.accuracy,
        distanceFilter: profile.distanceFilterMeters,
        intervalDuration: profile.interval,
      );

  static LocationFix _toFix(geo.Position position) => LocationFix(
        recordedAt: position.timestamp,
        latitude: position.latitude,
        longitude: position.longitude,
        accuracyMeters: position.accuracy,

        // The platform reports zero for a field it does not have, so the `has*` flags are what
        // distinguish "no altitude" from "at sea level" and "stationary" from "no speed
        // estimate". Storing the zero would quietly invent data.
        altitudeMeters: position.hasAltitude ? position.altitude : null,
        speedMetersPerSecond: position.hasSpeed ? position.speed : null,
        headingDegrees: position.hasHeading ? position.heading : null,
        isMocked: position.isMocked,
      );

  static LocationStreamException _translate(Object error) {
    if (error is geo.PermissionDeniedException) {
      return const LocationStreamException(LocationStreamFault.permissionRevoked);
    }

    if (error is geo.LocationServiceDisabledException) {
      return const LocationStreamException(LocationStreamFault.servicesDisabled);
    }

    if (error is LocationStreamException) {
      return error;
    }

    return LocationStreamException(LocationStreamFault.unknown, error.toString());
  }
}
