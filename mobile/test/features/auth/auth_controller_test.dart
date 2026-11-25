import 'dart:async';

import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:moment_path/core/network/api_failure.dart';
import 'package:moment_path/features/auth/data/google_sign_in_service.dart';
import 'package:moment_path/features/auth/state/auth_controller.dart';

import '../../support/auth_test_doubles.dart';

void main() {
  late FakeTokenStore store;
  late FakeAuthApi api;
  late FakeGoogleSignInService google;
  late ProviderContainer container;

  setUp(() {
    store = FakeTokenStore();
    api = FakeAuthApi();
    google = FakeGoogleSignInService();

    container = ProviderContainer(
      overrides: [
        tokenStoreProvider.overrideWithValue(store),
        authApiProvider.overrideWithValue(api),
        googleSignInServiceProvider.overrideWithValue(google),
      ],
    );

    addTearDown(container.dispose);
  });

  AuthController controller() => container.read(authControllerProvider.notifier);

  AuthState currentState() => container.read(authControllerProvider);

  /// The controller restores asynchronously from `build`, so settle before asserting.
  Future<void> settle() => Future<void>.delayed(Duration.zero);

  group('session restore on launch', () {
    test('reports signed out when nothing is stored', () async {
      controller();
      await settle();

      expect(currentState().status, AuthStatus.signedOut);
    });

    test('restores a stored session without a network call', () async {
      store.tokens = testTokens();
      store.profile = testProfile(name: 'Restored User');

      controller();
      await settle();

      expect(currentState().status, AuthStatus.signedIn);
      expect(currentState().profile?.displayName, 'Restored User');
      expect(api.refreshCallCount, 0);
    });

    test('discards a session whose refresh token has expired', () async {
      // Nothing can be recovered from an expired refresh token, so the stored copy is cleared
      // rather than left behind to fail on the first request.
      store.tokens = testTokens(refreshIn: const Duration(days: -1));
      store.profile = testProfile();

      controller();
      await settle();

      expect(currentState().status, AuthStatus.signedOut);
      expect(store.tokens, isNull);
      expect(store.clearCount, 1);
    });

    test('renews a stale access token at launch rather than on the first request', () async {
      store.tokens = testTokens(accessIn: const Duration(seconds: -1));
      store.profile = testProfile();
      api.refreshResult = fakeSession();

      controller();
      await settle();

      expect(api.refreshCallCount, 1);
      expect(currentState().status, AuthStatus.signedIn);
    });
  });

  group('sign in', () {
    test('stores the session and reports signed in', () async {
      controller();
      await settle();

      api.signInResult = fakeSession(
        profile: testProfile(name: 'New User'),
        isNewAccount: true,
      );

      await controller().signInWithGoogle();

      expect(currentState().status, AuthStatus.signedIn);
      expect(currentState().profile?.displayName, 'New User');
      expect(store.tokens, isNotNull);
      expect(store.profile?.displayName, 'New User');
      expect(api.signInCallCount, 1);
    });

    test('treats cancellation as a normal choice, with no error shown', () async {
      controller();
      await settle();

      google.failure = const GoogleSignInFailure(
        GoogleSignInOutcome.cancelled,
        'user dismissed',
      );

      await controller().signInWithGoogle();

      expect(currentState().status, AuthStatus.signedOut);
      expect(currentState().failureMessage, isNull);
      expect(currentState().isBusy, isFalse);
      expect(api.signInCallCount, 0);
    });

    test('reports a misconfigured build as a setup problem, not a failed sign-in', () async {
      // The user can do nothing about a wrong SHA-1 fingerprint or client ID, so the message
      // must say what is actually wrong.
      controller();
      await settle();

      google.failure = const GoogleSignInFailure(
        GoogleSignInOutcome.configurationError,
        'fingerprint mismatch',
      );

      await controller().signInWithGoogle();

      expect(currentState().failureMessage, contains('not configured'));
      expect(currentState().status, AuthStatus.signedOut);
    });

    test('surfaces a server refusal', () async {
      controller();
      await settle();

      api.signInFailure = const ApiFailure(
        kind: ApiFailureKind.unauthenticated,
        code: 'unauthenticated',
        message: 'Authentication failed.',
      );

      await controller().signInWithGoogle();

      expect(currentState().status, AuthStatus.signedOut);
      expect(currentState().failureMessage, isNotNull);
      expect(store.tokens, isNull);
    });

    test('never leaves the busy flag set after a failure', () async {
      controller();
      await settle();

      api.signInFailure = const ApiFailure(
        kind: ApiFailureKind.network,
        code: 'client_network_unreachable',
        message: 'unreachable',
      );

      await controller().signInWithGoogle();

      expect(currentState().isBusy, isFalse);
    });
  });

  group('sign out', () {
    test('revokes server-side, clears storage and signs out of Google', () async {
      store.tokens = testTokens();
      store.profile = testProfile();
      controller();
      await settle();

      await controller().signOut();

      expect(api.signOutCallCount, 1);
      expect(google.signOutCallCount, 1);
      expect(store.tokens, isNull);
      expect(currentState().status, AuthStatus.signedOut);
    });
  });

  group('access token renewal', () {
    test('returns the existing token while it is still usable', () async {
      store.tokens = testTokens();
      controller();
      await settle();

      final tokens = await controller().ensureAccessToken();

      expect(tokens, isNotNull);
      expect(api.refreshCallCount, 0);
    });

    test('renews when the access token has expired', () async {
      store.tokens = testTokens(accessIn: const Duration(seconds: -1));

      // The renewed token is itself already stale, so the next ensureAccessToken must renew
      // again. That is what isolates this behaviour from the launch-time renewal.
      api.refreshResult = fakeSession(
        tokens: testTokens(
          accessIn: const Duration(seconds: -1),
          access: 'renewed-access',
        ),
      );

      controller();
      await settle();

      final before = api.refreshCallCount;

      final tokens = await controller().ensureAccessToken();

      expect(tokens?.accessToken, 'renewed-access');
      expect(api.refreshCallCount, before + 1);
    });

    test('concurrent renewals send the refresh token exactly once', () async {
      // This is the important one. The server rotates the refresh token on every use and treats
      // a reused one as theft, so two parallel refreshes would revoke every session the user
      // has. Renewal must be single-flight.
      // Starts with a usable access token on purpose: a stale one would make the controller
      // renew during launch, and these three calls would then join *that* in-flight refresh,
      // which proves nothing about the ones under test.
      store.tokens = testTokens();
      api.refreshGate = Completer<void>();
      api.refreshResult = fakeSession(tokens: testTokens(access: 'renewed'));

      controller();
      await settle();

      expect(api.refreshCallCount, 0);

      final futures = [
        controller().forceRefresh(),
        controller().forceRefresh(),
        controller().forceRefresh(),
      ];

      api.refreshGate!.complete();
      await Future.wait(futures);

      expect(api.refreshCallCount, 1);
    });

    test('a refused refresh signs out locally instead of retrying forever', () async {
      store.tokens = testTokens();
      store.profile = testProfile();
      controller();
      await settle();

      api.refreshFailure = const ApiFailure(
        kind: ApiFailureKind.unauthenticated,
        code: 'session_revoked',
        message: 'The session is no longer valid.',
      );

      final tokens = await controller().forceRefresh();

      expect(tokens, isNull);
      expect(currentState().status, AuthStatus.signedOut);
      expect(store.tokens, isNull);
    });

    test('a network failure during refresh keeps the session', () async {
      // The session is probably still valid; only this attempt failed. Signing the user out on
      // a dropped connection would be wrong.
      store.tokens = testTokens();
      store.profile = testProfile();
      controller();
      await settle();

      api.refreshFailure = const ApiFailure(
        kind: ApiFailureKind.network,
        code: 'client_network_unreachable',
        message: 'unreachable',
      );

      final tokens = await controller().forceRefresh();

      expect(tokens, isNull);
      expect(currentState().status, AuthStatus.signedIn);
      expect(store.tokens, isNotNull);
    });
  });
}
