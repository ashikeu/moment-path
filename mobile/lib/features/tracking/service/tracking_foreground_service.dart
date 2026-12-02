import 'dart:async';
import 'dart:io';

import 'package:flutter_foreground_task/flutter_foreground_task.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../../data/local/app_database.dart';
import '../../../data/local/dao/outbox_dao.dart';
import '../data/tracking_dao.dart';
import '../domain/tracking_profile.dart';
import '../domain/tracking_snapshot.dart';
import 'location_source.dart';
import 'tracking_recorder.dart';

/// Keeps the recording process alive while the app is in the background.
///
/// An interface so that the rest of the app can ask for background recording without depending
/// on Android, and so that tests and the desktop analyzer target never touch a platform channel.
abstract interface class TrackingServiceHost {
  Future<bool> start({required String title, required String text});

  Future<void> update({required String title, required String text});

  Future<void> stop();

  Future<bool> isRunning();

  /// Whether this app is exempt from battery optimisation.
  ///
  /// The single biggest practical lever on whether a long recording survives. Without the
  /// exemption the system is free to kill the service in deep Doze, and on several
  /// manufacturers' builds it will.
  Future<bool> isExemptFromBatteryOptimisation();

  /// Shows the system dialog asking for the battery-optimisation exemption.
  Future<bool> requestBatteryOptimisationExemption();

  /// Opens the battery-optimisation settings screen, for when the dialog is refused.
  Future<bool> openBatteryOptimisationSettings();

  /// Whether the tracking notification can be shown.
  ///
  /// On Android 13 and higher the notification is suppressed without this, and the notification
  /// is the user's only proof that recording is on.
  Future<bool> canShowNotification();

  Future<bool> requestNotificationPermission();
}

/// Everything that decides whether recording survives in the background.
///
/// Reported as four separate facts rather than one boolean, because each has a different fix and
/// three of them need the user to act. The approved rules forbid presenting best-effort tracking
/// as continuous; this is the machinery that lets the app say exactly how good its chances are.
class BackgroundReadiness {
  const BackgroundReadiness({
    required this.serviceRunning,
    required this.batteryExempt,
    required this.notificationsAllowed,
  });

  const BackgroundReadiness.unknown()
      : serviceRunning = false,
        batteryExempt = false,
        notificationsAllowed = false;

  final bool serviceRunning;
  final bool batteryExempt;
  final bool notificationsAllowed;

  /// True when nothing further can be done from inside the app.
  ///
  /// Deliberately not called "guaranteed". Even with all of this in place, a manufacturer's
  /// battery manager can stop the service, and a force-stop from app settings prevents the app
  /// from ever hearing that the device rebooted.
  bool get isAsGoodAsItGets => batteryExempt && notificationsAllowed;
}

/// The name of the command the user interface sends into the service isolate.
abstract final class TrackingServiceCommands {
  static const String flushNow = 'momentpath.flush';
  static const String stopRecording = 'momentpath.stop';
}

/// The Android foreground service, via `flutter_foreground_task`.
///
/// **How hard this tries, and where the limits are.** The configuration below is everything the
/// platform allows an app to do to keep a recording alive: the service restarts after a reboot
/// and after an app update, holds a wake lock, survives the task being swiped away, and asks to
/// be restarted if the system kills it. Three things remain outside any app's control, and are
/// stated here because the product rules forbid implying otherwise:
///
/// * **A force stop from app settings.** Android then withholds `BOOT_COMPLETED` from the app
///   until the user launches it manually. There is no API that changes this.
/// * **Manufacturer autostart managers.** Xiaomi, Oppo, Vivo, Huawei and some Samsung builds
///   require autostart to be enabled in their own settings, and expose no interface for asking.
/// * **The device being switched off.** Nothing is recorded while it is off, and that stretch is
///   a gap because that is what it is.
///
/// Everything above [LocationSource] is covered by tests that need no device. This class is the
/// opposite: it cannot be meaningfully tested off-device, so the reboot and swipe-away behaviour
/// are confirmed by running it on a real phone (I-23, I-24).
class ForegroundTrackingServiceHost implements TrackingServiceHost {
  ForegroundTrackingServiceHost();

  static const int _serviceId = 4701;
  static const String _channelId = 'momentpath_tracking';

  bool _initialised = false;

  /// True on the only platform where this is implemented.
  ///
  /// iOS is explicitly out of scope for this phase, and a silent no-op there is better than a
  /// platform exception from a screen that cannot do anything about it.
  bool get isSupported => Platform.isAndroid;

  void _ensureInitialised() {
    if (_initialised) {
      return;
    }

    FlutterForegroundTask.init(
      androidNotificationOptions: AndroidNotificationOptions(
        channelId: _channelId,
        channelName: 'Journey recording',
        channelDescription:
            'Shown while Moment Path is recording a journey. Recording never starts on its '
            'own; this notification is how you can tell that it is on.',

        // Low importance and no sound: the notification is proof that recording is happening,
        // not an alert. Android requires it to exist, and it must not be a nuisance.
        channelImportance: NotificationChannelImportance.LOW,
        priority: NotificationPriority.LOW,
        enableVibration: false,
        playSound: false,
        showWhen: true,
      ),
      iosNotificationOptions: const IOSNotificationOptions(),
      foregroundTaskOptions: ForegroundTaskOptions(
        // The service wakes the recorder on this interval, which is what drives batching and
        // gap detection. Thirty seconds is well inside the shortest gap threshold.
        eventAction: ForegroundTaskEventAction.repeat(30 * 1000),

        // Recording resumes after a reboot and after an app update.
        //
        // This is safe to turn on without recording anything the user did not ask for, because
        // of how the package's reboot receiver behaves: it refuses to restart a service that was
        // stopped deliberately through `stopService`. So pressing Stop means a reboot resumes
        // nothing, while the device going down with a journey open means it resumes. The handler
        // below adds a second check against the database, so a journey must be open as well.
        //
        // The time the device was off is still a gap, and is recorded as one. Nothing can
        // observe a position while the phone is powered down, and pretending otherwise is the
        // one thing this product will not do.
        autoRunOnBoot: true,
        autoRunOnMyPackageReplaced: true,

        // Sampling must continue while the device dozes.
        allowWakeLock: true,

        // Recording survives the app being swiped away, and asks to be restarted if the system
        // kills the service anyway.
        stopWithTask: false,
        allowAutoRestart: true,
      ),
    );

    _initialised = true;
  }

  @override
  Future<bool> start({required String title, required String text}) async {
    if (!isSupported) {
      return false;
    }

    _ensureInitialised();

    if (await FlutterForegroundTask.isRunningService) {
      await update(title: title, text: text);

      return true;
    }

    final result = await FlutterForegroundTask.startService(
      serviceId: _serviceId,
      serviceTypes: [ForegroundServiceTypes.location],
      notificationTitle: title,
      notificationText: text,
      callback: startTrackingTask,
    );

    return result is ServiceRequestSuccess;
  }

  @override
  Future<void> update({required String title, required String text}) async {
    if (!isSupported || !await FlutterForegroundTask.isRunningService) {
      return;
    }

    await FlutterForegroundTask.updateService(
      notificationTitle: title,
      notificationText: text,
    );
  }

  @override
  Future<void> stop() async {
    if (!isSupported || !await FlutterForegroundTask.isRunningService) {
      return;
    }

    await FlutterForegroundTask.stopService();
  }

  @override
  Future<bool> isRunning() async {
    if (!isSupported) {
      return false;
    }

    return FlutterForegroundTask.isRunningService;
  }

  @override
  Future<bool> isExemptFromBatteryOptimisation() async {
    if (!isSupported) {
      return false;
    }

    try {
      return await FlutterForegroundTask.isIgnoringBatteryOptimizations;
    } catch (_) {
      // Not knowing is reported as not exempt. Over-reporting readiness is the one error that
      // would make the app lie about its own reliability.
      return false;
    }
  }

  @override
  Future<bool> requestBatteryOptimisationExemption() async {
    if (!isSupported) {
      return false;
    }

    try {
      return await FlutterForegroundTask.requestIgnoreBatteryOptimization();
    } catch (_) {
      return false;
    }
  }

  @override
  Future<bool> openBatteryOptimisationSettings() async {
    if (!isSupported) {
      return false;
    }

    try {
      return await FlutterForegroundTask.openIgnoreBatteryOptimizationSettings();
    } catch (_) {
      return false;
    }
  }

  @override
  Future<bool> canShowNotification() async {
    if (!isSupported) {
      return false;
    }

    try {
      final permission = await FlutterForegroundTask.checkNotificationPermission();

      return permission == NotificationPermission.granted;
    } catch (_) {
      return false;
    }
  }

  @override
  Future<bool> requestNotificationPermission() async {
    if (!isSupported) {
      return false;
    }

    try {
      final permission = await FlutterForegroundTask.requestNotificationPermission();

      return permission == NotificationPermission.granted;
    } catch (_) {
      return false;
    }
  }
}

/// A host that does nothing, for platforms and tests without a foreground service.
///
/// Recording still works in the foreground through the same recorder; what is absent is the
/// service that keeps the process alive. Reporting that plainly is better than pretending.
class NoOpTrackingServiceHost implements TrackingServiceHost {
  const NoOpTrackingServiceHost();

  @override
  Future<bool> start({required String title, required String text}) async => false;

  @override
  Future<void> update({required String title, required String text}) async {}

  @override
  Future<void> stop() async {}

  @override
  Future<bool> isRunning() async => false;

  @override
  Future<bool> isExemptFromBatteryOptimisation() async => false;

  @override
  Future<bool> requestBatteryOptimisationExemption() async => false;

  @override
  Future<bool> openBatteryOptimisationSettings() async => false;

  @override
  Future<bool> canShowNotification() async => false;

  @override
  Future<bool> requestNotificationPermission() async => false;
}

/// The service isolate's entry point. Must stay top-level.
@pragma('vm:entry-point')
void startTrackingTask() {
  FlutterForegroundTask.setTaskHandler(TrackingTaskHandler());
}

/// Runs the recorder inside the foreground service isolate.
///
/// This isolate has no access to the user interface's providers, so it builds its own database
/// connection, data access and recorder. It records and queues; it deliberately does not try to
/// send. Delivery needs the session tokens and the HTTP stack, and the outbox is durable, so the
/// queue is drained by the app when it is next alive rather than duplicating the whole network
/// layer in a second isolate.
class TrackingTaskHandler extends TaskHandler {
  AppDatabase? _database;
  TrackingRecorder? _recorder;

  /// Whether a service that has just started has nothing to do and should stop.
  ///
  /// Pulled out as a function so the rule can be tested: it is the guard that keeps a reboot from
  /// recording a journey the user never asked for. The package's own receiver already refuses to
  /// restart a service that was stopped deliberately; this checks the database as well, so both
  /// the service's intent and the recorded state have to agree that a journey is open.
  static bool shouldStopImmediately(TrackingSnapshot snapshot) =>
      snapshot.status == TrackingStatus.idle;

  @override
  Future<void> onStart(DateTime timestamp, TaskStarter starter) async {
    final database = AppDatabase();
    final recorder = TrackingRecorder(
      TrackingDao(database),
      OutboxDao(database),
      const GeolocatorLocationSource(),
    );

    _database = database;
    _recorder = recorder;

    // Adopting an open journey also records the time that was missed as a gap. After a reboot
    // that is the whole time the device was off, which is exactly what should appear there.
    final snapshot = await recorder.adoptOpenJourney();

    if (shouldStopImmediately(snapshot)) {
      // Started by the system with no journey open. Nothing to record, so the service stops
      // rather than sitting in the notification shade implying that it is recording.
      await recorder.dispose();
      await database.close();

      _recorder = null;
      _database = null;

      await FlutterForegroundTask.stopService();

      return;
    }

    if (starter == TaskStarter.system) {
      // The user did not press anything; the system brought this back after a reboot, an update
      // or a kill. Say so in the notification rather than letting it look like a fresh start.
      await FlutterForegroundTask.updateService(
        notificationTitle: 'Recording resumed',
        notificationText: 'Your journey is recording again. The time in between is kept as a '
            'gap, because nothing could be recorded then.',
      );
    }

    FlutterForegroundTask.sendDataToMain(snapshot.status.name);
  }

  @override
  void onRepeatEvent(DateTime timestamp) {
    // Drives batching and gap detection. The recorder has no timers of its own, which is what
    // makes those rules testable; the cost is that time has to be delivered, and this is where
    // it comes from in production.
    _recorder?.tick();
  }

  @override
  void onReceiveData(Object data) {
    if (data == TrackingServiceCommands.flushNow) {
      _recorder?.flush();
    }

    if (data == TrackingServiceCommands.stopRecording) {
      _recorder?.stop();
    }
  }

  @override
  Future<void> onDestroy(DateTime timestamp, bool isTimeout) async {
    final recorder = _recorder;

    if (recorder != null) {
      // Queue whatever was recorded before this isolate goes away. If the service was stopped
      // by the system rather than by the user, the journey stays open and the restart check
      // will record the gap.
      await recorder.flush();
      await recorder.dispose();
    }

    await _database?.close();

    _recorder = null;
    _database = null;
  }
}

/// The host used by the app.
final trackingServiceHostProvider = Provider<TrackingServiceHost>((ref) {
  final host = ForegroundTrackingServiceHost();

  return host.isSupported ? host : const NoOpTrackingServiceHost();
});

/// A short line for the tracking notification, which is the user's proof that recording is on.
String trackingNotificationText(TrackingProfile profile) =>
    'Recording your journey on the ${profile.label.toLowerCase()} profile.';
