import 'package:drift/native.dart';
import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:moment_path/data/local/app_database.dart';
import 'package:moment_path/data/local/dao/outbox_dao.dart';
import 'package:moment_path/data/local/providers.dart';
import 'package:moment_path/features/tracking/data/tracking_dao.dart';
import 'package:moment_path/features/tracking/domain/location_fix.dart';
import 'package:moment_path/features/tracking/domain/tracking_profile.dart';
import 'package:moment_path/features/tracking/domain/tracking_snapshot.dart';
import 'package:moment_path/features/tracking/presentation/path_panel.dart';
import 'package:moment_path/features/tracking/service/location_permissions.dart';
import 'package:moment_path/features/tracking/service/tracking_foreground_service.dart';
import 'package:moment_path/features/tracking/service/tracking_recorder.dart';

import '../../support/auth_test_doubles.dart';
import '../../support/tracking_test_doubles.dart';

/// Tests for surviving in the background: a restart, the app being closed, and the system
/// stopping the service.
///
/// The requirement is that recording is interrupted only by the user — by stopping it, or by
/// switching location off. Android cannot guarantee that, and no app can, so what is asserted
/// here is the two halves that *are* ours: the app does everything the platform allows, and it
/// tells the truth about the parts it cannot control.
void main() {
  late AppDatabase database;

  final startedAt = DateTime.utc(2026, 11, 26, 9);

  /// Pumps a bounded number of frames.
  ///
  /// `pumpAndSettle` cannot be used once a journey is recording: the controller runs a heartbeat
  /// while one is open, so the tree never reaches a settled state. That is correct behaviour,
  /// not a test problem, so the test advances a fixed number of frames instead.
  Future<void> settle(WidgetTester tester) async {
    for (var frame = 0; frame < 20; frame++) {
      await tester.pump(const Duration(milliseconds: 50));
    }
  }

  setUp(() {
    database = AppDatabase(NativeDatabase.memory());
  });

  tearDown(() async {
    await database.close();
  });

  group('resuming after a restart', () {
    test('a service started with no open journey stops instead of recording', () async {
      // The guard that keeps a reboot from recording a journey the user never asked for. The
      // package's own receiver already refuses to restart a service that was stopped
      // deliberately; this is the second check, against what is actually in the database.
      expect(
        TrackingTaskHandler.shouldStopImmediately(const TrackingSnapshot.idle()),
        isTrue,
      );
    });

    test('a service started with an open journey keeps running', () async {
      const recording = TrackingSnapshot(
        status: TrackingStatus.recording,
        profile: TrackingProfile.balanced,
        clientJourneyId: 'j1',
      );

      expect(TrackingTaskHandler.shouldStopImmediately(recording), isFalse);
    });

    test('a journey open across a restart resumes, with the lost time kept as a gap', () async {
      // What a reboot looks like from the database's point of view: an open journey, a last fix
      // some time ago, and a fresh recorder process. Nothing was recorded while the phone was
      // off, so that stretch has to appear as a gap rather than be bridged.
      final tracking = TrackingDao(database);
      final outbox = OutboxDao(database);
      final source = SilentLocationSource();

      var now = startedAt;

      final before = TrackingRecorder(tracking, outbox, source, clock: () => now);

      final started = await before.start();

      await before.handleFix(
        LocationFix(
          recordedAt: now,
          latitude: 23.8103,
          longitude: 90.4125,
          accuracyMeters: 8,
        ),
      );

      await before.dispose();

      // The device is off for half an hour.
      now = now.add(const Duration(minutes: 30));

      final after = TrackingRecorder(tracking, outbox, source, clock: () => now);
      final resumed = await after.adoptOpenJourney();

      expect(resumed.clientJourneyId, started.clientJourneyId);
      expect(resumed.status, TrackingStatus.recording);
      expect(resumed.openGapReason, TrackingGapReason.appRestarted);

      // Recording continues into the same journey rather than starting a second one.
      expect((await tracking.recentJourneys()).length, 1);

      // And the gap closes when fixes come back, at the fix's own time.
      await after.handleFix(
        LocationFix(
          recordedAt: now,
          latitude: 23.8113,
          longitude: 90.4125,
          accuracyMeters: 8,
        ),
      );

      final gap = (await tracking.gapsForJourney(started.clientJourneyId!)).single;

      expect(gap.endedAt, now);
      expect(gap.startedAt, startedAt);

      await after.dispose();
      await source.close();
    });

    test('a journey the user stopped is never resumed', () async {
      // Pressing Stop has to mean stopped. The reboot receiver refuses to restart a service
      // that was stopped deliberately, and even if it did, there is no open journey to adopt.
      final tracking = TrackingDao(database);
      final outbox = OutboxDao(database);
      final source = SilentLocationSource();

      final before = TrackingRecorder(tracking, outbox, source, clock: () => startedAt);

      await before.start();
      await before.stop();
      await before.dispose();

      final after = TrackingRecorder(tracking, outbox, source, clock: () => startedAt);
      final snapshot = await after.adoptOpenJourney();

      expect(snapshot.status, TrackingStatus.idle);
      expect(TrackingTaskHandler.shouldStopImmediately(snapshot), isTrue);

      await after.dispose();
      await source.close();
    });
  });

  group('readiness', () {
    Future<FakeTrackingServiceHost> pumpPanel(
      WidgetTester tester, {
      bool batteryExempt = false,
      bool notificationsAllowed = false,
      LocationAuthorization authorization = LocationAuthorization.always,
    }) async {
      final host = FakeTrackingServiceHost(
        batteryExempt: batteryExempt,
        notificationsAllowed: notificationsAllowed,
      );

      await tester.pumpWidget(
        ProviderScope(
          overrides: [
            databaseProvider.overrideWithValue(database),
            initialApiBaseUrlOverrideProvider.overrideWithValue(null),
            outboxCountsProvider.overrideWith(
              (ref) => Stream.value(
                const OutboxCounts(pending: 0, inFlight: 0, terminal: 0),
              ),
            ),
            signedInAuthOverride,
            ...trackingTestOverrides(
              permissions: FakeLocationPermissions(authorization: authorization),
              host: host,
            ),
          ],
          child: const MaterialApp(home: Scaffold(body: PathPanel())),
        ),
      );

      await tester.pumpAndSettle();

      return host;
    }

    testWidgets('says plainly that background recording will be interrupted', (tester) async {
      await pumpPanel(tester);

      expect(
        find.text('Recording will be interrupted in the background'),
        findsOneWidget,
      );

      // Named as the biggest cause, because it is.
      expect(
        find.textContaining('biggest cause of a journey ending early'),
        findsOneWidget,
      );
    });

    testWidgets('confirms the setup only when every condition is met', (tester) async {
      await pumpPanel(tester, batteryExempt: true, notificationsAllowed: true);

      expect(
        find.text('Set up to keep recording in the background'),
        findsOneWidget,
      );
    });

    testWidgets('is not satisfied by foreground-only location permission', (tester) async {
      await pumpPanel(
        tester,
        batteryExempt: true,
        notificationsAllowed: true,
        authorization: LocationAuthorization.whileInUse,
      );

      expect(
        find.text('Recording will be interrupted in the background'),
        findsOneWidget,
      );
    });

    testWidgets('states the limits even when everything is in place', (tester) async {
      // The one thing this card must never do is imply a guarantee. A force stop and a
      // manufacturer autostart manager are outside any app's control, and a phone that is off
      // records nothing.
      await pumpPanel(tester, batteryExempt: true, notificationsAllowed: true);

      expect(find.textContaining('force-stopping'), findsOneWidget);
      expect(find.textContaining('autostart manager'), findsOneWidget);
      expect(find.textContaining('kept as a gap rather than filled in'), findsOneWidget);
    });

    testWidgets('asking for the battery exemption updates the checklist', (tester) async {
      final host = await pumpPanel(tester, notificationsAllowed: true);

      await tester.tap(find.widgetWithText(TextButton, 'Allow').first);
      await tester.pumpAndSettle();

      expect(host.exemptionRequestCount, 1);
      expect(
        find.text('Set up to keep recording in the background'),
        findsOneWidget,
      );
    });

    testWidgets('falls back to the settings screen when the dialog is refused',
        (tester) async {
      // Several Android builds only offer the dialog once. Leaving the user with a button that
      // appears to do nothing would be worse than sending them to the settings screen.
      final host = FakeTrackingServiceHost(
        notificationsAllowed: true,
        exemptionRequestSucceeds: false,
      );

      await tester.pumpWidget(
        ProviderScope(
          overrides: [
            databaseProvider.overrideWithValue(database),
            initialApiBaseUrlOverrideProvider.overrideWithValue(null),
            outboxCountsProvider.overrideWith(
              (ref) => Stream.value(
                const OutboxCounts(pending: 0, inFlight: 0, terminal: 0),
              ),
            ),
            signedInAuthOverride,
            ...trackingTestOverrides(host: host),
          ],
          child: const MaterialApp(home: Scaffold(body: PathPanel())),
        ),
      );

      await tester.pumpAndSettle();

      await tester.tap(find.widgetWithText(TextButton, 'Allow').first);
      await tester.pumpAndSettle();

      expect(host.exemptionRequestCount, 1);
      expect(host.settingsOpenCount, 1);
    });

    testWidgets('starting a journey asks for the notification permission first',
        (tester) async {
      // The notification is the only way the user can tell from their phone that recording is
      // on, and on Android 13 and higher it is suppressed without this.
      final host = await pumpPanel(tester, batteryExempt: true);

      await tester.tap(find.text('Start recording'));
      await tester.pumpAndSettle();

      expect(host.notificationRequestCount, 1);
      expect(host.startCount, 1);
    });

    testWidgets('a service that refuses to start is reported, not hidden', (tester) async {
      final host = FakeTrackingServiceHost(
        startSucceeds: false,
        batteryExempt: true,
        notificationsAllowed: true,
      );

      await tester.pumpWidget(
        ProviderScope(
          overrides: [
            databaseProvider.overrideWithValue(database),
            initialApiBaseUrlOverrideProvider.overrideWithValue(null),
            outboxCountsProvider.overrideWith(
              (ref) => Stream.value(
                const OutboxCounts(pending: 0, inFlight: 0, terminal: 0),
              ),
            ),
            signedInAuthOverride,
            ...trackingTestOverrides(host: host),
          ],
          child: const MaterialApp(home: Scaffold(body: PathPanel())),
        ),
      );

      await tester.pumpAndSettle();

      await tester.tap(find.text('Start recording'));
      await settle(tester);

      expect(
        find.textContaining('background recording service is not running'),
        findsOneWidget,
      );
      expect(find.text('Recording'), findsOneWidget);

      // Tearing the tree down here is deliberate, not tidiness. The controller runs a heartbeat
      // while a journey is open, so disposing the scope is what proves the timer is cancelled
      // with it: a leaked periodic timer fails this test. That is the same mistake that made
      // every app-level widget test hang earlier in this phase.
      await tester.pumpWidget(const SizedBox.shrink());
      await tester.pump();
    });
  });
}
