import 'package:geolocator/geolocator.dart';

/// How aggressively journeys are sampled.
///
/// User-selectable, by decision. Accuracy on Android is set by the requested provider priority
/// and the distance and interval filters, so these three profiles are the real control surface:
/// the package choice does not affect per-fix accuracy.
enum TrackingProfile {
  /// Longest battery life, visibly coarser routes with corners cut.
  batteryFirst,

  /// The default. Good route detail at moderate battery cost.
  balanced,

  /// Finest route detail, heaviest drain.
  accuracyFirst;

  static const TrackingProfile defaultProfile = TrackingProfile.balanced;

  String get label => switch (this) {
        TrackingProfile.batteryFirst => 'Battery first',
        TrackingProfile.balanced => 'Balanced',
        TrackingProfile.accuracyFirst => 'Accuracy first',
      };

  String get description => switch (this) {
        TrackingProfile.batteryFirst =>
          'Records a point roughly every 75 m. Longest battery life, and corners may be cut.',
        TrackingProfile.balanced =>
          'Records a point roughly every 25 m. A good balance for everyday journeys.',
        TrackingProfile.accuracyFirst =>
          'Records a point roughly every 10 m. The most detailed route, and the heaviest on '
              'battery.',
      };

  /// The provider priority requested from Android.
  LocationAccuracy get accuracy => switch (this) {
        TrackingProfile.batteryFirst => LocationAccuracy.medium,
        TrackingProfile.balanced => LocationAccuracy.high,
        TrackingProfile.accuracyFirst => LocationAccuracy.best,
      };

  /// Minimum movement before a new fix is emitted, in metres.
  ///
  /// This is the main battery lever: the OS suppresses updates below it, so a stationary device
  /// costs almost nothing regardless of the interval.
  int get distanceFilterMeters => switch (this) {
        TrackingProfile.batteryFirst => 75,
        TrackingProfile.balanced => 25,
        TrackingProfile.accuracyFirst => 10,
      };

  /// Requested interval between fixes. An upper bound on sampling rate, not a guarantee: the
  /// distance filter and the OS both override it.
  Duration get interval => switch (this) {
        TrackingProfile.batteryFirst => const Duration(seconds: 60),
        TrackingProfile.balanced => const Duration(seconds: 20),
        TrackingProfile.accuracyFirst => const Duration(seconds: 7),
      };

  /// Fixes worse than this are rejected by the validation pipeline.
  ///
  /// Scaled per profile: rejecting a 60 m fix makes sense when asking for 10 m precision, and
  /// would throw away most of the data on the battery-first profile.
  double get maxAcceptableAccuracyMeters => switch (this) {
        TrackingProfile.batteryFirst => 150,
        TrackingProfile.balanced => 75,
        TrackingProfile.accuracyFirst => 40,
      };

  static TrackingProfile fromName(String? name) => TrackingProfile.values.firstWhere(
        (profile) => profile.name == name,
        orElse: () => defaultProfile,
      );
}
