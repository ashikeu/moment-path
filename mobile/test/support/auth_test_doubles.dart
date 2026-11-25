import 'dart:async';

import 'package:dio/dio.dart';
import 'package:moment_path/core/network/api_failure.dart';
import 'package:moment_path/features/auth/data/auth_api.dart';
import 'package:moment_path/features/auth/data/auth_tokens.dart';
import 'package:moment_path/features/auth/data/google_sign_in_service.dart';
import 'package:moment_path/features/auth/state/auth_controller.dart';

UserProfile testProfile({String id = 'user-1', String name = 'Test User'}) => UserProfile(
      id: id,
      displayName: name,
      email: 'test@example.com',
      avatarUrl: null,
      createdAt: DateTime.utc(2026, 1, 1),
    );

AuthTokens testTokens({
  Duration accessIn = const Duration(minutes: 15),
  Duration refreshIn = const Duration(days: 30),
  String access = 'access-token',
  String refresh = 'refresh-token',
}) {
  final now = DateTime.now();

  return AuthTokens(
    accessToken: access,
    accessTokenExpiresAt: now.add(accessIn),
    refreshToken: refresh,
    refreshTokenExpiresAt: now.add(refreshIn),
  );
}

/// An in-memory token store. Subclasses the real one so no interface has to exist purely for
/// tests, and the platform secure storage is never touched.
class FakeTokenStore extends TokenStore {
  FakeTokenStore({this.tokens, this.profile});

  AuthTokens? tokens;
  UserProfile? profile;
  int clearCount = 0;

  @override
  Future<AuthTokens?> readTokens() async => tokens;

  @override
  Future<UserProfile?> readProfile() async => profile;

  @override
  Future<void> writeTokens(AuthTokens value) async => tokens = value;

  @override
  Future<void> writeProfile(UserProfile value) async => profile = value;

  @override
  Future<void> clear() async {
    clearCount++;
    tokens = null;
    profile = null;
  }
}

class FakeAuthApi extends AuthApi {
  FakeAuthApi() : super(Dio());

  int signInCallCount = 0;
  int refreshCallCount = 0;
  int signOutCallCount = 0;
  String? lastRefreshTokenSent;

  AuthSession? signInResult;
  ApiFailure? signInFailure;

  AuthSession? refreshResult;
  ApiFailure? refreshFailure;

  /// Completed by the test to control when a refresh finishes, for single-flight assertions.
  Completer<void>? refreshGate;

  @override
  Future<AuthSession> signInWithGoogle({
    required String idToken,
    String? deviceLabel,
  }) async {
    signInCallCount++;

    if (signInFailure != null) {
      throw signInFailure!;
    }

    return signInResult!;
  }

  @override
  Future<AuthSession> refresh(String refreshToken) async {
    refreshCallCount++;
    lastRefreshTokenSent = refreshToken;

    if (refreshGate != null) {
      await refreshGate!.future;
    }

    if (refreshFailure != null) {
      throw refreshFailure!;
    }

    return refreshResult!;
  }

  @override
  Future<void> signOut(String refreshToken) async {
    signOutCallCount++;
  }
}

class FakeGoogleSignInService extends GoogleSignInService {
  FakeGoogleSignInService() : super(serverClientId: 'test-client-id');

  String idToken = 'google-id-token';
  GoogleSignInFailure? failure;
  int signOutCallCount = 0;

  @override
  Future<void> initialize() async {}

  @override
  Future<String> authenticate() async {
    if (failure != null) {
      throw failure!;
    }

    return idToken;
  }

  @override
  Future<void> signOut() async => signOutCallCount++;
}

AuthSession fakeSession({
  UserProfile? profile,
  AuthTokens? tokens,
  bool isNewAccount = false,
}) =>
    AuthSession(
      tokens: tokens ?? testTokens(),
      profile: profile ?? testProfile(),
      isNewAccount: isNewAccount,
    );

/// An [AuthController] that reports a signed-in session without reading storage.
///
/// Used by widget tests whose subject is navigation rather than authentication: without it the
/// router would redirect every one of them to the sign-in screen.
class SignedInAuthController extends AuthController {
  @override
  AuthState build() => AuthState(status: AuthStatus.signedIn, profile: testProfile());
}

/// An [AuthController] fixed in the signed-out state.
class SignedOutAuthController extends AuthController {
  @override
  AuthState build() => const AuthState(status: AuthStatus.signedOut);
}

/// Override for widget tests that need a signed-in session. The type is inferred, because the
/// `Override` type itself is not exported by flutter_riverpod.
final signedInAuthOverride =
    authControllerProvider.overrideWith(SignedInAuthController.new);
