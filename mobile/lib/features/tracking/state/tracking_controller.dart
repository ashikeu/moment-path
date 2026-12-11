import 'dart:async';

import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../auth/state/auth_controller.dart';
import '../../../services/sync/outbox_providers.dart';
import '../domain/location_fix.dart';
import '../domain/tracking_profile.dart';
import '../domain/tracking_snapshot.dart';
import '../service/location_permissions.dart';
import '../service/tracking_foreground_service.dart';
import 'tracking_providers.dart';

/// What the user interface knows about recording.
class TrackingUiState {
  const TrackingUiState({
    required this.snapshot,
    required this.permission,
    this.isBusy = false,
    this.failureMessage,
    this.backgroundServiceRunning = false,
    this.readiness = const BackgroundReadiness.unknown(),
  });

  const TrackingUiState.initial()
      : snapshot = const TrackingSnapshot.idle(),
        permission = null,
        isBusy = false,
        failureMessage = null,
        backgroundServiceRunning = false,
        readiness = const BackgroundReadiness.unknown();

  final TrackingSnapshot snapshot;

  /// Null until the first permission check has completed.
  final LocationPermissionStatus? permission;

  final bool isBusy;
  final String? failureMessage;

  /// Whether the foreground service is actually running.
  ///
  /// Reported rather than assumed. If the service did not start, recording still works while
  /// the app is open and stops being reliable when it is not, and the user is told which of
  /// those they have. The approved rules forbid presenting best-effort tracking as continuous.
  final bool backgroundServiceRunning;

  /// The conditions that decide whether a long recording survives.
  final BackgroundReadiness readiness;

  bool get isRecording => snapshot.status != TrackingStatus.idle;

  /// True when every condition inside the app's control is met **and** background location is
  /// granted. Still not a guarantee: see [BackgroundReadiness.isAsGoodAsItGets].
  bool get isSetUpForBackgroundRecording =>
      (permission?.canRecordInBackground ?? false) && readiness.isAsGoodAsItGets;

  TrackingUiState copyWith({
    TrackingSnapshot? snapshot,
    LocationPermissionStatus? permission,
    bool? isBusy,
    String? failureMessage,
    bool? backgroundServiceRunning,
    BackgroundReadiness? readiness,
    bool clearFailure = false,
  }) =>
      TrackingUiState(
        snapshot: snapshot ?? this.snapshot,
        permission: permission ?? this.permission,
        isBusy: isBusy ?? this.isBusy,
        failureMessage: clearFailure ? null : (failureMessage ?? this.failureMessage),
        backgroundServiceRunning:
            backgroundServiceRunning ?? this.backgroundServiceRunning,
        readiness: readiness ?? this.readiness,
      );
}

/// Drives recording from the user interface, and keeps the queue moving.
///
/// The recorder has no timers of its own on purpose, so something has to deliver time to it.
/// In the background that is the foreground service's repeating event; while the app is open it
/// is the heartbeat here. The same [TrackingRecorder.tick] runs either way, so there is one set
/// of batching and gap rules rather than two that can disagree.
///
/// The heartbeat exists only while a journey is open. A timer that fires forever on a screen
/// where nothing is being recorded would burn battery for nothing — and, just as importantly,
/// would mean the app never reaches a settled state, which is both a smell and something no
/// widget test could wait for.
class TrackingController extends Notifier<TrackingUiState> {
  /// How often the app nudges the recorder and drains the queue while it is open.
  static const Duration heartbeat = Duration(seconds: 20);

  Timer? _timer;
  StreamSubscription<TrackingSnapshot>? _snapshots;
  StreamSubscription<bool>? _serviceStatus;

  @override
  TrackingUiState build() {
    final recorder = ref.watch(trackingRecorderProvider);

    _snapshots = recorder.snapshots.listen((snapshot) {
      state = state.copyWith(snapshot: snapshot);
      _syncHeartbeat(snapshot.status);
    });

    // The device's location switch can be turned off while a journey is recording, and the
    // recorder needs to hear about it to record the gap rather than simply going quiet.
    _serviceStatus = ref.read(locationPermissionsProvider).watchServiceStatus().listen(
      (enabled) {
        refreshPermission();

        if (!enabled) {
          recorder.reportUnavailable(TrackingGapReason.locationServicesDisabled);
        }
      },
    );

    ref.onDispose(() {
      _timer?.cancel();
      _snapshots?.cancel();
      _serviceStatus?.cancel();
    });

    // Fire and forget: the first frame shows the idle state and is corrected as soon as the
    // database and the permission check answer.
    Future.microtask(() async {
      try {
        await _restore();
      } catch (error) {
        _reportRestoreFailure(error);
      }
    });

    return const TrackingUiState.initial();
  }

  /// Picks up a journey left open by a previous run, and records the time that was missed.
  Future<void> _restore() async {
    await refreshPermission();

    final recorder = ref.read(trackingRecorderProvider);
    final snapshot = await recorder.adoptOpenJourney();

    state = state.copyWith(snapshot: snapshot);

    await refreshReadiness();

    _syncHeartbeat(snapshot.status);

    await _drainQueue();
  }

  /// Runs the heartbeat while a journey is open, and not otherwise.
  void _syncHeartbeat(TrackingStatus status) {
    final shouldRun = status != TrackingStatus.idle;

    if (shouldRun && _timer == null) {
      _timer = Timer.periodic(heartbeat, (_) => _heartbeat());

      return;
    }

    if (!shouldRun) {
      _timer?.cancel();
      _timer = null;
    }
  }

  Future<void> refreshPermission() async {
    final permission = await ref.read(locationPermissionsProvider).check();

    state = state.copyWith(permission: permission);

    await refreshReadiness();
  }

  /// Re-reads the conditions that decide whether a long recording survives.
  Future<void> refreshReadiness() async {
    final host = ref.read(trackingServiceHostProvider);

    final readiness = BackgroundReadiness(
      serviceRunning: await host.isRunning(),
      batteryExempt: await host.isExemptFromBatteryOptimisation(),
      notificationsAllowed: await host.canShowNotification(),
    );

    state = state.copyWith(
      readiness: readiness,
      backgroundServiceRunning: readiness.serviceRunning,
    );
  }

  /// Asks the system for the battery-optimisation exemption.
  ///
  /// This is the one setting inside the app's reach that most decides whether a long recording
  /// survives: without it the system may kill the service in deep Doze, and on several
  /// manufacturers' builds it will.
  Future<void> requestBatteryExemption() async {
    state = state.copyWith(isBusy: true, clearFailure: true);

    final host = ref.read(trackingServiceHostProvider);

    if (!await host.requestBatteryOptimisationExemption()) {
      // The dialog is only offered once on some builds, so fall back to the settings screen
      // rather than leaving the user with a button that appears to do nothing.
      await host.openBatteryOptimisationSettings();
    }

    state = state.copyWith(isBusy: false);

    await refreshReadiness();
  }

  Future<void> requestNotificationPermission() async {
    state = state.copyWith(isBusy: true, clearFailure: true);

    await ref.read(trackingServiceHostProvider).requestNotificationPermission();

    state = state.copyWith(isBusy: false);

    await refreshReadiness();
  }

  /// Reports a failure rather than leaving the screen on a spinner.
  ///
  /// Whatever goes wrong while restoring, the user has to end up looking at something they can
  /// act on. An indefinite loading indicator is the one outcome that tells them nothing and
  /// offers them nothing.
  void _reportRestoreFailure(Object error) {
    state = state.copyWith(
      permission: state.permission ??
          const LocationPermissionStatus(
            authorization: LocationAuthorization.unavailable,
            servicesEnabled: false,
          ),
      failureMessage: 'Recording state could not be restored: $error',
    );
  }

  /// Asks for location permission, and reports what the user actually granted.
  Future<void> requestPermission() async {
    state = state.copyWith(isBusy: true, clearFailure: true);

    final permission = await ref.read(locationPermissionsProvider).request();

    state = state.copyWith(isBusy: false, permission: permission);
  }

  Future<void> openAppSettings() =>
      ref.read(locationPermissionsProvider).openAppSettings();

  Future<void> openLocationSettings() =>
      ref.read(locationPermissionsProvider).openLocationSettings();

  /// Starts recording a journey.
  ///
  /// Refuses rather than pretending when location is unavailable: a journey that records
  /// nothing is worse than a clear refusal, because the user walks away believing it worked.
  Future<void> start() async {
    final permission = state.permission ?? await _checkedPermission();

    if (!permission.canRecord) {
      state = state.copyWith(
        permission: permission,
        failureMessage: permission.servicesEnabled
            ? 'Moment Path needs location permission before it can record a journey.'
            : 'Location is switched off on this device, so nothing can be recorded.',
      );

      return;
    }

    state = state.copyWith(isBusy: true, clearFailure: true);

    final profile = await ref.read(trackingProfileProvider.future);
    final recorder = ref.read(trackingRecorderProvider);

    // Asked for before the service starts, because the notification is the user's only proof
    // that recording is on, and on Android 13 and higher it is suppressed without this.
    if (!state.readiness.notificationsAllowed) {
      await ref.read(trackingServiceHostProvider).requestNotificationPermission();
    }

    final snapshot = await recorder.start(profile: profile);

    // The service is asked for after the journey exists, so a journey is never lost because
    // the service failed to start.
    final started = await ref.read(trackingServiceHostProvider).start(
          title: 'Recording your journey',
          text: trackingNotificationText(profile),
        );

    state = state.copyWith(
      isBusy: false,
      snapshot: snapshot,
      backgroundServiceRunning: started,
    );

    await refreshReadiness();
    await _drainQueue();
  }

  Future<void> pause() async {
    state = state.copyWith(isBusy: true, clearFailure: true);

    final snapshot = await ref.read(trackingRecorderProvider).pause();

    await ref.read(trackingServiceHostProvider).update(
          title: 'Journey paused',
          text: 'Nothing is being recorded until you resume.',
        );

    state = state.copyWith(isBusy: false, snapshot: snapshot);

    await _drainQueue();
  }

  Future<void> resume() async {
    state = state.copyWith(isBusy: true, clearFailure: true);

    final recorder = ref.read(trackingRecorderProvider);
    final snapshot = await recorder.resume();

    await ref.read(trackingServiceHostProvider).update(
          title: 'Recording your journey',
          text: trackingNotificationText(snapshot.profile),
        );

    state = state.copyWith(isBusy: false, snapshot: snapshot);
  }

  Future<void> stop() async {
    state = state.copyWith(isBusy: true, clearFailure: true);

    final snapshot = await ref.read(trackingRecorderProvider).stop();

    await ref.read(trackingServiceHostProvider).stop();

    state = state.copyWith(
      isBusy: false,
      snapshot: snapshot,
      backgroundServiceRunning: false,
    );

    await _drainQueue();
  }

  /// Changes the profile for the next journey.
  Future<void> selectProfile(TrackingProfile profile) async {
    await ref.read(trackingProfileProvider.notifier).select(profile);

    if (!state.isRecording) {
      state = state.copyWith(snapshot: state.snapshot.copyWith(profile: profile));
    }
  }

  /// Sends whatever is queued now, rather than at the next heartbeat.
  Future<void> syncNow() => _drainQueue();

  Future<void> _heartbeat() async {
    await ref.read(trackingRecorderProvider).tick();
    await _drainQueue();
  }

  /// Drains the outbox, but only when there is a session to drain it with.
  ///
  /// Running it while signed out would spend the queue's retry budget on requests that cannot
  /// succeed, and an entry that exhausts its attempts is reported to the user as a permanent
  /// failure. The data simply waits instead.
  Future<void> _drainQueue() async {
    if (!ref.read(authControllerProvider).isSignedIn) {
      return;
    }

    await ref.read(outboxWorkerProvider).drain();
  }

  Future<LocationPermissionStatus> _checkedPermission() async {
    final permission = await ref.read(locationPermissionsProvider).check();

    state = state.copyWith(permission: permission);

    return permission;
  }
}

final trackingControllerProvider =
    NotifierProvider<TrackingController, TrackingUiState>(TrackingController.new);
