import 'package:drift/native.dart';
import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:moment_path/app/app.dart';
import 'package:moment_path/data/local/app_database.dart';
import 'package:moment_path/data/local/dao/outbox_dao.dart';
import 'package:moment_path/data/local/providers.dart';

import 'package:moment_path/features/moments/state/moment_providers.dart';

import '../support/auth_test_doubles.dart';
import '../support/tracking_test_doubles.dart';

/// Navigation and state-preservation tests.
///
/// The approved specification requires that switching between Your Moment and Your Path does not
/// lose context, and that navigating away from a product area and back does not reset it. Those
/// are the properties that `StatefulShellRoute` plus kept-alive providers are chosen to deliver,
/// so they are asserted here. The same mechanism is what the Moments feed will rely on in
/// Phase 10, which is why it is tested before any feature depends on it.
void main() {
  late AppDatabase database;

  setUp(() {
    database = AppDatabase(NativeDatabase.memory());
  });

  tearDown(() async {
    await database.close();
  });

  /// Pumps the real app with navigation as the only thing under test.
  ///
  /// The outbox counts and the captured Moments are overridden with fixed values. A navigation
  /// test has no business depending on the database, and a live drift query stream keeps a
  /// cleanup timer alive past the end of a widget test. Both DAOs have their own dedicated tests,
  /// and Your Moment's list has `moment_panel_test.dart`.
  Future<void> pumpApp(
    WidgetTester tester, {
    OutboxCounts counts = const OutboxCounts(pending: 0, inFlight: 0, terminal: 0),
  }) async {
    await tester.pumpWidget(
      ProviderScope(
        overrides: [
          databaseProvider.overrideWithValue(database),
          initialApiBaseUrlOverrideProvider.overrideWithValue(null),
          outboxCountsProvider.overrideWith((ref) => Stream.value(counts)),

          // Your Moment is half of the default screen, so these tests mount its list. Same
          // reason as above: it watches a drift query stream, and cancelling one posts a timer
          // that outlives the test.
          capturedMomentsProvider.overrideWith(
            (ref) => Stream.value(const <CapturedMoment>[]),
          ),

          // These tests are about navigation, so the session is fixed as signed in. Without
          // this the router would correctly redirect every one of them to the sign-in screen.
          signedInAuthOverride,

          // Your Path is the default screen, so every app-level test mounts it. The tracking
          // layer is replaced here because a platform-channel call does not resolve while a
          // widget test is pumping frames; it has its own tests.
          ...trackingTestOverrides(),
        ],
        child: const MomentPathApp(),
      ),
    );

    await tester.pumpAndSettle();
  }

  testWidgets('opens on the combined Moment and Path experience', (tester) async {
    await pumpApp(tester);

    expect(find.text('Your Moment & Path'), findsOneWidget);

    // Your Path is the default half of the combined experience, and it opens not recording:
    // nothing is ever recorded until the user explicitly starts a journey.
    expect(find.text('Not recording'), findsOneWidget);
    expect(find.text('Start recording'), findsOneWidget);
  });

  testWidgets('shows all five product areas', (tester) async {
    await pumpApp(tester);

    for (final label in ['Path', 'Moments', 'Globe', 'Mates', 'Profile']) {
      expect(
        find.descendant(
          of: find.byType(NavigationBar),
          matching: find.text(label),
        ),
        findsOneWidget,
        reason: 'missing destination: $label',
      );
    }
  });

  testWidgets('switches between Your Path and Your Moment in place', (tester) async {
    await pumpApp(tester);

    await tester.tap(find.text('Your Moment'));
    await tester.pumpAndSettle();

    expect(find.text('No Moments captured yet'), findsOneWidget);
    expect(find.text('Your Path is not recording yet'), findsNothing);

    // Still the same screen, not a pushed route.
    expect(find.text('Your Moment & Path'), findsOneWidget);
  });

  testWidgets(
    'keeps the Moment/Path selection after visiting another product area',
    (tester) async {
      await pumpApp(tester);

      await tester.tap(find.text('Your Moment'));
      await tester.pumpAndSettle();
      expect(find.text('No Moments captured yet'), findsOneWidget);

      // Leave the area entirely and come back.
      await tester.tap(
        find.descendant(
          of: find.byType(NavigationBar),
          matching: find.text('Globe'),
        ),
      );
      await tester.pumpAndSettle();

      // That the Moment/Path screen is gone, rather than anything Globe shows: Globe is a live map
      // now, and what it says depends on what its request did. This test is about the shell.
      expect(find.text('Your Moment & Path'), findsNothing);

      await tester.tap(
        find.descendant(
          of: find.byType(NavigationBar),
          matching: find.text('Path'),
        ),
      );
      await tester.pumpAndSettle();

      // The selection survived. Had this been widget-local state inside a disposed branch, it
      // would have reverted to Your Path.
      expect(find.text('No Moments captured yet'), findsOneWidget);
      expect(find.text('Your Path is not recording yet'), findsNothing);
    },
  );

  testWidgets('each product area keeps its own navigator', (tester) async {
    await pumpApp(tester);

    for (final destination in ['Moments', 'Globe', 'Mates', 'Profile']) {
      await tester.tap(
        find.descendant(
          of: find.byType(NavigationBar),
          matching: find.text(destination),
        ),
      );
      await tester.pumpAndSettle();

      // The shell frame stays mounted while branches change.
      expect(find.byType(NavigationBar), findsOneWidget);
    }

    // Signed in via the override, so the profile screen shows the account rather than a
    // not-signed-in state.
    expect(find.text('Test User'), findsOneWidget);
  });

  testWidgets('settings opens above the shell and hides the navigation bar',
      (tester) async {
    await pumpApp(tester);

    await tester.tap(find.byIcon(Icons.settings_outlined).first);
    await tester.pumpAndSettle();

    expect(find.text('Settings and privacy'), findsOneWidget);

    // Settings is not a sixth product area, so the bar must not be visible.
    expect(find.byType(NavigationBar), findsNothing);
  });

  testWidgets('developer settings reports the address actually in use',
      (tester) async {
    await pumpApp(tester);

    await tester.tap(find.byIcon(Icons.settings_outlined).first);
    await tester.pumpAndSettle();

    await tester.tap(find.text('Server address'));
    await tester.pumpAndSettle();

    expect(find.text('In use now'), findsOneWidget);

    // With no override stored, the compiled-in address is in use.
    expect(find.text('Source: built into this APK'), findsOneWidget);
  });

  testWidgets('shows no sync banner when the outbox is empty', (tester) async {
    await pumpApp(tester);

    expect(find.textContaining('waiting to sync'), findsNothing);
    expect(find.textContaining('could not be synced'), findsNothing);
  });

  testWidgets('reports queued work in the shell, not per screen', (tester) async {
    await pumpApp(
      tester,
      counts: const OutboxCounts(pending: 3, inFlight: 1, terminal: 0),
    );

    // Pending and in-flight are both work still owed to the server, so they are reported
    // together rather than as two numbers the user has to reconcile.
    expect(find.text('4 item(s) waiting to sync'), findsOneWidget);
  });

  testWidgets('reports permanent sync failures distinctly from pending work',
      (tester) async {
    await pumpApp(
      tester,
      counts: const OutboxCounts(pending: 2, inFlight: 0, terminal: 5),
    );

    // A permanent failure must not be hidden behind a benign "waiting" message: the
    // specification forbids losing pending data silently.
    expect(find.text('5 item(s) could not be synced'), findsOneWidget);
    expect(find.byIcon(Icons.sync_problem), findsOneWidget);
  });

  testWidgets('the sync banner persists across product areas', (tester) async {
    await pumpApp(
      tester,
      counts: const OutboxCounts(pending: 1, inFlight: 0, terminal: 0),
    );

    await tester.tap(
      find.descendant(
        of: find.byType(NavigationBar),
        matching: find.text('Globe'),
      ),
    );
    await tester.pumpAndSettle();

    expect(find.text('1 item(s) waiting to sync'), findsOneWidget);
  });

  testWidgets('returning from settings restores the product area underneath',
      (tester) async {
    await pumpApp(tester);

    await tester.tap(find.text('Your Moment'));
    await tester.pumpAndSettle();

    await tester.tap(find.byIcon(Icons.settings_outlined).first);
    await tester.pumpAndSettle();
    expect(find.text('Settings and privacy'), findsOneWidget);

    await tester.pageBack();
    await tester.pumpAndSettle();

    expect(find.text('No Moments captured yet'), findsOneWidget);
  });
}
