import 'package:drift/native.dart';
import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:moment_path/app/app.dart';
import 'package:moment_path/data/local/app_database.dart';
import 'package:moment_path/data/local/dao/outbox_dao.dart';
import 'package:moment_path/data/local/providers.dart';
import 'package:moment_path/features/auth/state/auth_controller.dart';

import '../support/auth_test_doubles.dart';
import '../support/tracking_test_doubles.dart';

/// Tests the authentication gate in the router.
void main() {
  late AppDatabase database;

  setUp(() => database = AppDatabase(NativeDatabase.memory()));

  tearDown(() async => database.close());

  // Takes the controller factory rather than an override, because the `Override` type is not
  // exported by flutter_riverpod.
  Future<void> pumpApp(
    WidgetTester tester, {
    required AuthController Function() auth,
  }) async {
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
          authControllerProvider.overrideWith(auth),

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

  testWidgets('a signed-out user is sent to the sign-in screen', (tester) async {
    await pumpApp(tester, auth: SignedOutAuthController.new);

    expect(find.text('Continue with Google'), findsOneWidget);

    // No product areas are reachable, so the navigation bar must not be present.
    expect(find.byType(NavigationBar), findsNothing);
  });

  testWidgets('the sign-in screen offers only Google', (tester) async {
    await pumpApp(tester, auth: SignedOutAuthController.new);

    expect(find.text('Continue with Google'), findsOneWidget);

    // Google Sign-In is the only approved method, so none of these may ever appear.
    for (final forbidden in [
      'Password',
      'password',
      'Forgot password',
      'Create account',
      'Sign up',
      'Email',
    ]) {
      expect(
        find.text(forbidden),
        findsNothing,
        reason: '"$forbidden" must not exist anywhere in this product',
      );
    }

    expect(find.byType(TextField), findsNothing);
  });

  testWidgets('connection diagnostics are reachable before signing in', (tester) async {
    // If the API is unreachable, sign-in is exactly what fails. Gating the screen that fixes
    // the server address behind a successful sign-in would be a deadlock.
    await pumpApp(tester, auth: SignedOutAuthController.new);

    expect(find.text('Connection diagnostics'), findsOneWidget);

    await tester.tap(find.text('Connection diagnostics'));
    await tester.pumpAndSettle();

    expect(find.text('Diagnostics'), findsOneWidget);

    // A row label rather than the section header, which the design system uppercases.
    expect(find.text('API address'), findsOneWidget);
  });

  testWidgets('a signed-in user lands in the product experience', (tester) async {
    await pumpApp(tester, auth: SignedInAuthController.new);

    expect(find.text('Your Moment & Path'), findsOneWidget);
    expect(find.byType(NavigationBar), findsOneWidget);
    expect(find.text('Continue with Google'), findsNothing);
  });

  testWidgets('the profile screen shows the signed-in account', (tester) async {
    await pumpApp(tester, auth: SignedInAuthController.new);

    await tester.tap(
      find.descendant(
        of: find.byType(NavigationBar),
        matching: find.text('Profile'),
      ),
    );
    await tester.pumpAndSettle();

    expect(find.text('Test User'), findsOneWidget);
    expect(find.text('test@example.com'), findsOneWidget);
    expect(find.text('Sign out'), findsOneWidget);
    expect(find.text('Not signed in'), findsNothing);
  });

  testWidgets('signing out asks for confirmation first', (tester) async {
    await pumpApp(tester, auth: SignedInAuthController.new);

    await tester.tap(
      find.descendant(
        of: find.byType(NavigationBar),
        matching: find.text('Profile'),
      ),
    );
    await tester.pumpAndSettle();

    await tester.tap(find.text('Sign out'));
    await tester.pumpAndSettle();

    expect(find.text('Sign out?'), findsOneWidget);
    expect(find.textContaining('until they have synced'), findsOneWidget);

    await tester.tap(find.text('Cancel'));
    await tester.pumpAndSettle();

    // Cancelling leaves the user signed in.
    expect(find.text('Test User'), findsOneWidget);
  });
}
