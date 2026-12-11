import 'dart:async';
import 'dart:io';

import 'package:moment_path/features/moments/state/moment_providers.dart';
import 'package:moment_path/features/tracking/domain/location_fix.dart';
import 'package:moment_path/features/tracking/domain/tracking_profile.dart';
import 'package:moment_path/features/tracking/service/location_permissions.dart';
import 'package:moment_path/features/tracking/service/location_source.dart';
import 'package:moment_path/data/local/providers.dart';
import 'package:moment_path/features/tracking/service/tracking_foreground_service.dart';
import 'package:moment_path/features/tracking/state/tracking_providers.dart';
import 'package:moment_path/services/sync/outbox_providers.dart';
import 'package:moment_path/services/sync/outbox_worker.dart';

/// A permission check that answers instantly, without a platform channel.
///
/// This is not only convenience. A `geolocator` call inside the widget-test harness does not
/// resolve while the test is pumping frames — it completes only after the test body ends — so a
/// screen that waits for one would sit on a loading indicator forever and no widget test of it
/// could ever settle. Injecting the check is what makes those screens testable.
class FakeLocationPermissions extends LocationPermissions {
  FakeLocationPermissions({
    this.authorization = LocationAuthorization.always,
    this.servicesEnabled = true,
  });

  LocationAuthorization authorization;
  bool servicesEnabled;

  int requestCount = 0;
  int openAppSettingsCount = 0;
  int openLocationSettingsCount = 0;

  @override
  Future<LocationPermissionStatus> check() async => _status;

  @override
  Future<LocationPermissionStatus> request() async {
    requestCount++;

    return _status;
  }

  @override
  Future<bool> openAppSettings() async {
    openAppSettingsCount++;

    return true;
  }

  @override
  Future<bool> openLocationSettings() async {
    openLocationSettingsCount++;

    return true;
  }

  @override
  Stream<bool> watchServiceStatus() => const Stream<bool>.empty();

  LocationPermissionStatus get _status => LocationPermissionStatus(
        authorization: authorization,
        servicesEnabled: servicesEnabled,
      );
}

/// A location source that is available but silent unless a test emits a fix.
class SilentLocationSource implements LocationSource {
  final StreamController<LocationFix> _controller =
      StreamController<LocationFix>.broadcast();

  bool available = true;

  @override
  Future<bool> isAvailable() async => available;

  @override
  Future<LocationFix?> currentFix(TrackingProfile profile) async => null;

  @override
  Stream<LocationFix> watchFixes(TrackingProfile profile) => _controller.stream;

  void emit(LocationFix fix) => _controller.add(fix);

  Future<void> close() => _controller.close();
}

/// A service host whose answers the test chooses, and which records what was asked of it.
class FakeTrackingServiceHost implements TrackingServiceHost {
  FakeTrackingServiceHost({
    this.startSucceeds = true,
    this.batteryExempt = false,
    this.notificationsAllowed = false,
    this.exemptionRequestSucceeds = true,
  });

  bool startSucceeds;
  bool batteryExempt;
  bool notificationsAllowed;

  /// False simulates the system refusing to show the dialog, which several builds do after the
  /// first refusal.
  bool exemptionRequestSucceeds;

  bool running = false;

  int startCount = 0;
  int stopCount = 0;
  int exemptionRequestCount = 0;
  int settingsOpenCount = 0;
  int notificationRequestCount = 0;
  final List<String> notificationTitles = [];

  @override
  Future<bool> start({required String title, required String text}) async {
    startCount++;
    notificationTitles.add(title);
    running = startSucceeds;

    return startSucceeds;
  }

  @override
  Future<void> update({required String title, required String text}) async {
    notificationTitles.add(title);
  }

  @override
  Future<void> stop() async {
    stopCount++;
    running = false;
  }

  @override
  Future<bool> isRunning() async => running;

  @override
  Future<bool> isExemptFromBatteryOptimisation() async => batteryExempt;

  @override
  Future<bool> requestBatteryOptimisationExemption() async {
    exemptionRequestCount++;

    if (exemptionRequestSucceeds) {
      batteryExempt = true;
    }

    return exemptionRequestSucceeds;
  }

  @override
  Future<bool> openBatteryOptimisationSettings() async {
    settingsOpenCount++;

    return true;
  }

  @override
  Future<bool> canShowNotification() async => notificationsAllowed;

  @override
  Future<bool> requestNotificationPermission() async {
    notificationRequestCount++;
    notificationsAllowed = true;

    return true;
  }
}

/// An outbox worker that sends nothing.
///
/// Widget tests must not perform delivery. Dio work started inside the test harness does not
/// complete while the test is pumping frames, so a screen that triggers a sync would never
/// settle - and delivery has its own tests, which assert far more about it than a widget test
/// could.
class NoOpOutboxWorker extends OutboxWorker {
  NoOpOutboxWorker(super.dao) : super(handlers: const []);

  int drainCount = 0;

  @override
  Future<OutboxRunSummary> drain({int maxEntries = 50}) async {
    drainCount++;

    return const OutboxRunSummary();
  }
}

/// The provider overrides a widget test needs to render the tracking screens.
///
/// `recordedJourneysProvider` is replaced with a fixed stream for the same reason the outbox
/// counts are in the navigation tests: a live drift query keeps a cleanup timer alive past the
/// end of a widget test. The data access has its own tests.
/// Declared with an inferred return type, because flutter_riverpod does not export the
/// `Override` type — the same reason `signedInAuthOverride` is written the way it is.
// ignore: prefer_function_declarations_over_variables
final trackingTestOverrides = ({
  FakeLocationPermissions? permissions,
  LocationSource? source,
  TrackingServiceHost? host,
}) =>
    [
      locationPermissionsProvider.overrideWithValue(
        permissions ?? FakeLocationPermissions(),
      ),
      locationSourceProvider.overrideWithValue(source ?? SilentLocationSource()),
      recordedJourneysProvider.overrideWith((ref) => Stream.value(const [])),
      trackingServiceHostProvider.overrideWithValue(
        host ?? const NoOpTrackingServiceHost(),
      ),
      outboxWorkerProvider.overrideWith(
        (ref) => NoOpOutboxWorker(ref.watch(outboxDaoProvider)),
      ),

      // Captured media would otherwise have nowhere to go: the real directory is resolved in
      // `main` and the provider throws rather than defaulting, so that a missing override is a
      // loud failure in a test instead of a user's queued photo landing somewhere the system
      // may empty.
      momentMediaDirectoryProvider.overrideWithValue(
        Directory.systemTemp.createTempSync('moment_path_widget_test_media'),
      ),
    ];
