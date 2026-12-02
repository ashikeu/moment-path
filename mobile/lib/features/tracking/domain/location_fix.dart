/// Where a journey stands.
///
/// The names match the API contract exactly, which is why they are spelled in camel case: the
/// server sends and accepts `recording`, `paused` and `completed`, so the enum name is the wire
/// value and no translation table can drift out of step with it.
enum JourneyRecordingState {
  recording,
  paused,
  completed;

  static JourneyRecordingState fromName(String? name) =>
      JourneyRecordingState.values.firstWhere(
        (state) => state.name == name,
        orElse: () => JourneyRecordingState.completed,
      );

  bool get isOpen =>
      this == JourneyRecordingState.recording || this == JourneyRecordingState.paused;
}

/// Why a stretch of a journey has no location data.
///
/// The reason is kept because the honest message to the user differs sharply between them. A
/// revoked permission is something they can fix; the system stopping the service is not.
enum TrackingGapReason {
  unknown,

  /// The user paused recording. A deliberate gap, and not a fault.
  userPaused,

  /// Location permission was revoked or downgraded while recording.
  permissionRevoked,

  /// Device location services were switched off.
  locationServicesDisabled,

  /// The foreground service stopped without the user asking it to.
  serviceStopped,

  /// Recording was on, the app process restarted, and the time in between has no fixes.
  appRestarted,

  /// No fix arrived for long enough that the absence is worth recording. Typically indoors,
  /// underground, or with no view of the sky.
  noFixAvailable;

  static TrackingGapReason fromName(String? name) => TrackingGapReason.values.firstWhere(
        (reason) => reason.name == name,
        orElse: () => TrackingGapReason.unknown,
      );

  /// What to tell the user about this gap. Never claims anything was recorded.
  String get description => switch (this) {
        TrackingGapReason.unknown => 'Recording stopped for a while, for an unknown reason.',
        TrackingGapReason.userPaused => 'You paused recording.',
        TrackingGapReason.permissionRevoked =>
          'Location permission was withdrawn, so nothing could be recorded.',
        TrackingGapReason.locationServicesDisabled =>
          'Location was switched off on this device.',
        TrackingGapReason.serviceStopped =>
          'Android stopped the recording service. This can happen under battery saving.',
        TrackingGapReason.appRestarted =>
          'The app restarted, and this stretch of time was not recorded.',
        TrackingGapReason.noFixAvailable =>
          'No location could be found — often indoors or underground.',
      };
}

/// Why the quality pipeline judged a fix unusable for route geometry.
///
/// A fix with a reason is still stored and still synchronised, with its original coordinates.
/// This records a judgement; it is not a deletion.
enum LocationExclusionReason {
  lowAccuracy,
  implausibleSpeed,
  outOfOrderTimestamp,
  mockLocation,
  invalidCoordinate;

  static LocationExclusionReason? fromName(String? name) {
    if (name == null) {
      return null;
    }

    for (final reason in LocationExclusionReason.values) {
      if (reason.name == name) {
        return reason;
      }
    }

    return null;
  }

  String get label => switch (this) {
        LocationExclusionReason.lowAccuracy => 'Accuracy too poor',
        LocationExclusionReason.implausibleSpeed => 'Impossible jump',
        LocationExclusionReason.outOfOrderTimestamp => 'Out of order',
        LocationExclusionReason.mockLocation => 'Mock location',
        LocationExclusionReason.invalidCoordinate => 'Invalid coordinate',
      };
}

/// One location fix, exactly as the platform reported it.
///
/// Immutable, and never adjusted. The quality pipeline decides whether a fix counts towards the
/// route, and that decision travels beside the fix rather than modifying it: the approved
/// location model declares the raw tier append-only and exact, and smoothing a coordinate here
/// would break that promise at the only place it can still be broken.
class LocationFix {
  const LocationFix({
    required this.recordedAt,
    required this.latitude,
    required this.longitude,
    required this.accuracyMeters,
    this.altitudeMeters,
    this.speedMetersPerSecond,
    this.headingDegrees,
    this.isMocked = false,
  });

  /// When the platform says the fix was taken, not when this code saw it.
  final DateTime recordedAt;

  final double latitude;
  final double longitude;

  /// Horizontal accuracy radius in metres. Smaller is better.
  final double accuracyMeters;

  final double? altitudeMeters;
  final double? speedMetersPerSecond;
  final double? headingDegrees;

  /// True when the platform reported the fix as coming from a mock provider.
  final bool isMocked;

  bool get hasValidCoordinates =>
      latitude >= -90 &&
      latitude <= 90 &&
      longitude >= -180 &&
      longitude <= 180 &&
      !latitude.isNaN &&
      !longitude.isNaN &&
      accuracyMeters >= 0 &&
      !accuracyMeters.isNaN;
}
