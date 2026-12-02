import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:geolocator/geolocator.dart' as geo;

/// What the device will currently allow.
///
/// Four distinct outcomes, not a boolean, because what the user should be told differs in each
/// case and three of them are things they can fix. Collapsing them into "no permission" is how
/// apps end up telling someone to grant a permission they have already granted.
enum LocationAuthorization {
  /// The platform could not be asked at all.
  ///
  /// A distinct state rather than a refusal, because it is not one. It happens on a build with
  /// no location implementation, and telling the user they declined a permission they were
  /// never offered would be a lie about their own device.
  unavailable,

  /// Location is switched off for the whole device, so no app can get a fix.
  servicesDisabled,

  /// Never asked, or asked and dismissed. The system dialog can still be shown.
  notGranted,

  /// Permanently refused. Only the app settings screen can change this now.
  deniedForever,

  /// Granted while the app is in the foreground only.
  ///
  /// Recording still works while the screen is on, and stops being reliable the moment it is
  /// not. The approved product rules forbid presenting best-effort tracking as continuous, so
  /// this state is shown to the user rather than silently treated as success.
  whileInUse,

  /// Granted at all times. What background recording actually needs.
  always,
}

class LocationPermissionStatus {
  const LocationPermissionStatus({
    required this.authorization,
    required this.servicesEnabled,
  });

  final LocationAuthorization authorization;
  final bool servicesEnabled;

  /// True when a journey can be recorded at all, in any form.
  bool get canRecord =>
      servicesEnabled &&
      (authorization == LocationAuthorization.whileInUse ||
          authorization == LocationAuthorization.always);

  /// True when recording can be expected to continue with the app in the background.
  ///
  /// Even then it is best-effort: a manufacturer's battery manager can still stop the service,
  /// which is why gaps are first-class and why nothing in this product claims uninterrupted
  /// recording.
  bool get canRecordInBackground =>
      servicesEnabled && authorization == LocationAuthorization.always;

  /// True when asking again can still change the answer.
  bool get canRequest => authorization == LocationAuthorization.notGranted;
}

/// Reads and requests location permission.
///
/// Wrapped rather than called directly from widgets so that the permission rules live in one
/// place and the screens stay declarative. The background permission in particular has a flow
/// the user cannot complete in a dialog, and that belongs here rather than in a button handler.
class LocationPermissions {
  const LocationPermissions();

  Future<LocationPermissionStatus> check() async {
    try {
      final servicesEnabled = await geo.Geolocator.isLocationServiceEnabled();
      final permission = await geo.Geolocator.checkPermission();

      return LocationPermissionStatus(
        authorization: _map(permission, servicesEnabled: servicesEnabled),
        servicesEnabled: servicesEnabled,
      );
    } catch (_) {
      // Deliberately broad. Every way this can fail — no plugin on this build, a channel that
      // answers with nothing, a platform that has no location support — means the same thing to
      // the user, and reporting it as "unavailable" is the honest answer. Narrowing it would
      // only turn an unanswerable question into a crash on the screen that cannot fix it.
      return _unavailable;
    }
  }

  /// Shows the system permission dialog, if the system will still show it.
  ///
  /// On Android 11 and higher the dialog offers "While using the app" and "Only this time" but
  /// not "Allow all the time": the all-the-time grant is only reachable from app settings. So
  /// this request is the first of two steps, and [openAppSettings] is the second. Pretending one
  /// dialog can produce background permission is what makes background tracking appear broken.
  Future<LocationPermissionStatus> request() async {
    final bool servicesEnabled;

    try {
      servicesEnabled = await geo.Geolocator.isLocationServiceEnabled();
    } catch (_) {
      // Deliberately broad. Every way this can fail — no plugin on this build, a channel that
      // answers with nothing, a platform that has no location support — means the same thing to
      // the user, and reporting it as "unavailable" is the honest answer. Narrowing it would
      // only turn an unanswerable question into a crash on the screen that cannot fix it.
      return _unavailable;
    }

    if (!servicesEnabled) {
      // Asking for permission while location is off produces a refusal that looks like the user
      // said no. Report the real cause instead.
      return const LocationPermissionStatus(
        authorization: LocationAuthorization.servicesDisabled,
        servicesEnabled: false,
      );
    }

    try {
      final permission = await geo.Geolocator.requestPermission();

      return LocationPermissionStatus(
        authorization: _map(permission, servicesEnabled: true),
        servicesEnabled: true,
      );
    } catch (_) {
      // Deliberately broad. Every way this can fail — no plugin on this build, a channel that
      // answers with nothing, a platform that has no location support — means the same thing to
      // the user, and reporting it as "unavailable" is the honest answer. Narrowing it would
      // only turn an unanswerable question into a crash on the screen that cannot fix it.
      return _unavailable;
    }
  }

  /// Opens this app's settings page, where the all-the-time grant lives.
  Future<bool> openAppSettings() async {
    try {
      return await geo.Geolocator.openAppSettings();
    } catch (_) {
      return false;
    }
  }

  /// Opens the device location settings, for when location itself is switched off.
  Future<bool> openLocationSettings() async {
    try {
      return await geo.Geolocator.openLocationSettings();
    } catch (_) {
      return false;
    }
  }

  /// Emits when the device's location services are switched on or off.
  ///
  /// A platform that cannot provide this simply never emits, rather than putting an error into
  /// a stream the caller listens to for the whole life of the app.
  Stream<bool> watchServiceStatus() {
    try {
      return geo.Geolocator.getServiceStatusStream()
          .map((status) => status == geo.ServiceStatus.enabled)
          .handleError((Object _) {});
    } catch (_) {
      return const Stream<bool>.empty();
    }
  }

  static const LocationPermissionStatus _unavailable = LocationPermissionStatus(
    authorization: LocationAuthorization.unavailable,
    servicesEnabled: false,
  );

  static LocationAuthorization _map(
    geo.LocationPermission permission, {
    required bool servicesEnabled,
  }) {
    if (!servicesEnabled) {
      return LocationAuthorization.servicesDisabled;
    }

    return switch (permission) {
      geo.LocationPermission.always => LocationAuthorization.always,
      geo.LocationPermission.whileInUse => LocationAuthorization.whileInUse,
      geo.LocationPermission.deniedForever => LocationAuthorization.deniedForever,

      // `unableToDetermine` is treated as not granted rather than as denied: the honest
      // response to not knowing is to ask, not to tell the user they refused.
      geo.LocationPermission.denied ||
      geo.LocationPermission.unableToDetermine =>
        LocationAuthorization.notGranted,
    };
  }
}

final locationPermissionsProvider = Provider<LocationPermissions>(
  (ref) => const LocationPermissions(),
);
