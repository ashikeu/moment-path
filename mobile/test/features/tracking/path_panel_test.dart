import 'package:drift/native.dart';
import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:moment_path/data/local/app_database.dart';
import 'package:moment_path/data/local/dao/outbox_dao.dart';
import 'package:moment_path/data/local/providers.dart';
import 'package:moment_path/features/tracking/presentation/path_panel.dart';
import 'package:moment_path/features/tracking/service/location_permissions.dart';

import '../../support/auth_test_doubles.dart';
import '../../support/tracking_test_doubles.dart';

/// Tests for the Your Path screen.
///
/// The assertions are mostly about honesty rather than layout. The approved product rules forbid
/// presenting best-effort tracking as continuous and require that nothing is recorded without an
/// explicit start, so what this screen says in each permission state is a requirement, not a
/// presentation detail.
void main() {
  late AppDatabase database;

  setUp(() {
    database = AppDatabase(NativeDatabase.memory());
  });

  tearDown(() async {
    await database.close();
  });

  /// Scrolls the panel until [finder] is on screen.
  ///
  /// Your Path is a ListView, so anything below the viewport is not built at all and a finder
  /// for it legitimately returns nothing. Scrolling is what a user would do, and asserting
  /// without it would be asserting against a widget tree the user never sees either.
  Future<void> scrollTo(WidgetTester tester, Finder finder) async {
    await tester.scrollUntilVisible(finder, 200, maxScrolls: 20);
    await tester.pumpAndSettle();
  }

  Future<FakeLocationPermissions> pumpPanel(
    WidgetTester tester, {
    LocationAuthorization authorization = LocationAuthorization.always,
    bool servicesEnabled = true,
  }) async {
    final permissions = FakeLocationPermissions(
      authorization: authorization,
      servicesEnabled: servicesEnabled,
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
          ...trackingTestOverrides(permissions: permissions),
        ],
        child: const MaterialApp(home: Scaffold(body: PathPanel())),
      ),
    );

    await tester.pumpAndSettle();

    return permissions;
  }

  testWidgets('opens not recording, with nothing recorded', (tester) async {
    await pumpPanel(tester);

    expect(find.text('Not recording'), findsOneWidget);
    expect(find.text('Start recording'), findsOneWidget);

    // The promise the product makes, said out loud on the screen that makes it.
    expect(
      find.textContaining('Nothing is recorded until you start a journey'),
      findsOneWidget,
    );
  });

  testWidgets('offers the three recording profiles while idle', (tester) async {
    await pumpPanel(tester);
    await scrollTo(tester, find.text('Battery first'));

    expect(find.text('Battery first'), findsOneWidget);
    expect(find.text('Balanced'), findsOneWidget);
    expect(find.text('Accuracy first'), findsOneWidget);
  });

  testWidgets('says location is off rather than blaming the user', (tester) async {
    // Asking for permission while location is switched off produces a refusal that looks like
    // the user declined. The screen has to name the real cause.
    await pumpPanel(
      tester,
      authorization: LocationAuthorization.servicesDisabled,
      servicesEnabled: false,
    );

    expect(find.text('Location is switched off'), findsOneWidget);
    expect(find.text('Open settings'), findsOneWidget);
    expect(find.text('Start recording'), findsNothing);
  });

  testWidgets('offers the permission dialog when the system will still show it',
      (tester) async {
    final permissions = await pumpPanel(
      tester,
      authorization: LocationAuthorization.notGranted,
    );

    expect(find.text('Location permission is needed'), findsOneWidget);

    await tester.tap(find.text('Check again'));
    await tester.pumpAndSettle();

    expect(permissions.requestCount, 1);
  });

  testWidgets('sends the user to app settings once permission is permanently refused',
      (tester) async {
    final permissions = await pumpPanel(
      tester,
      authorization: LocationAuthorization.deniedForever,
    );

    expect(
      find.textContaining('the system will not ask again'),
      findsOneWidget,
    );

    await tester.tap(find.text('Open settings'));
    await tester.pumpAndSettle();

    expect(permissions.openAppSettingsCount, 1);
  });

  testWidgets('warns that foreground-only permission will produce gaps', (tester) async {
    // Recording works while the app is open and stops being reliable when it is not. Saying so
    // is what keeps the product from presenting best-effort tracking as continuous.
    await pumpPanel(tester, authorization: LocationAuthorization.whileInUse);

    expect(
      find.text('Recording will be interrupted in the background'),
      findsOneWidget,
    );
    expect(
      find.textContaining('recording stops whenever the app is not open'),
      findsOneWidget,
    );

    // Still recordable, so the control is offered rather than withheld.
    expect(find.text('Start recording'), findsOneWidget);
  });

  testWidgets('reports a device with no location support as unavailable', (tester) async {
    await pumpPanel(
      tester,
      authorization: LocationAuthorization.unavailable,
      servicesEnabled: false,
    );

    expect(find.text('Location is not available on this device'), findsOneWidget);
    expect(find.text('Start recording'), findsNothing);
  });

  testWidgets('shows no journeys until one has been recorded', (tester) async {
    await pumpPanel(tester);
    await scrollTo(tester, find.text('No journeys recorded yet'));

    expect(find.text('No journeys recorded yet'), findsOneWidget);
    expect(
      find.textContaining('History is never reconstructed'),
      findsOneWidget,
    );
  });
}
