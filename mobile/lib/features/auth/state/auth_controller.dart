import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../../app/config/app_config.dart';
import '../../../core/network/api_client.dart';
import '../../../core/network/api_failure.dart';
import '../data/auth_api.dart';
import '../data/auth_tokens.dart';
import '../data/google_sign_in_service.dart';

enum AuthStatus {
  /// Stored tokens are still being read. The UI must wait rather than briefly showing the
  /// sign-in screen to a user who is already signed in.
  initializing,

  signedOut,
  signedIn,
}

class AuthState {
  const AuthState({
    required this.status,
    this.profile,
    this.isBusy = false,
    this.failureMessage,
  });

  const AuthState.initializing() : this(status: AuthStatus.initializing);

  final AuthStatus status;
  final UserProfile? profile;

  /// True while an interactive sign-in or sign-out is running.
  final bool isBusy;

  /// Set when the last attempt failed, for display. Cleared on the next attempt.
  final String? failureMessage;

  bool get isSignedIn => status == AuthStatus.signedIn;

  AuthState copyWith({
    AuthStatus? status,
    UserProfile? profile,
    bool? isBusy,
    String? failureMessage,
    bool clearProfile = false,
    bool clearFailure = false,
  }) =>
      AuthState(
        status: status ?? this.status,
        profile: clearProfile ? null : (profile ?? this.profile),
        isBusy: isBusy ?? this.isBusy,
        failureMessage: clearFailure ? null : (failureMessage ?? this.failureMessage),
      );
}

/// Owns the signed-in state and the session tokens.
///
/// Deliberately the single place that reads or writes tokens. Features ask for an authenticated
/// HTTP client; nothing else touches storage, so there is one code path to audit.
class AuthController extends Notifier<AuthState> {
  Future<AuthTokens?>? _refreshInFlight;
  AuthTokens? _tokens;

  @override
  AuthState build() {
    // Fire and forget: the status stays `initializing` until this completes, and the router
    // shows a splash route meanwhile.
    Future.microtask(_restoreSession);

    return const AuthState.initializing();
  }

  /// The tokens currently held in memory. Exposed for diagnostics only, never the values.
  bool get hasRefreshToken => _tokens != null;

  Future<void> _restoreSession() async {
    final store = ref.read(tokenStoreProvider);

    final tokens = await store.readTokens();
    final profile = await store.readProfile();
    final now = DateTime.now();

    if (tokens == null || !tokens.refreshTokenIsUsableAt(now)) {
      // No session, or the refresh token itself has expired. Nothing can be recovered.
      if (tokens != null) {
        await store.clear();
      }

      state = const AuthState(status: AuthStatus.signedOut);
      return;
    }

    _tokens = tokens;

    state = AuthState(status: AuthStatus.signedIn, profile: profile);

    // If the access token is already stale, renew it now rather than letting the first real
    // request pay for it.
    if (!tokens.accessTokenIsUsableAt(now)) {
      await forceRefresh();
    }
  }

  Future<void> signInWithGoogle() async {
    state = state.copyWith(isBusy: true, clearFailure: true);

    try {
      final idToken = await ref.read(googleSignInServiceProvider).authenticate();

      final session = await ref.read(authApiProvider).signInWithGoogle(
            idToken: idToken,
            deviceLabel: AppConfig.deviceLabel,
          );

      await _persist(session);

      state = AuthState(status: AuthStatus.signedIn, profile: session.profile);
    } on GoogleSignInFailure catch (failure) {
      // A cancellation is a normal user choice, not an error to report.
      state = state.copyWith(
        isBusy: false,
        status: AuthStatus.signedOut,
        failureMessage: failure.outcome == GoogleSignInOutcome.cancelled
            ? null
            : failure.userMessage,
      );
    } on ApiFailure catch (failure) {
      state = state.copyWith(
        isBusy: false,
        status: AuthStatus.signedOut,
        failureMessage: failure.userMessage,
      );
    }
  }

  Future<void> signOut() async {
    state = state.copyWith(isBusy: true, clearFailure: true);

    final tokens = _tokens;

    if (tokens != null) {
      // Best effort: revoke server-side so the refresh token cannot be reused.
      await ref.read(authApiProvider).signOut(tokens.refreshToken);
    }

    await _clearSession();
    await ref.read(googleSignInServiceProvider).signOut();

    state = const AuthState(status: AuthStatus.signedOut);
  }

  /// Returns usable tokens, refreshing first if the access token has expired.
  Future<AuthTokens?> ensureAccessToken() async {
    final tokens = _tokens;

    if (tokens == null) {
      return null;
    }

    if (tokens.accessTokenIsUsableAt(DateTime.now())) {
      return tokens;
    }

    return forceRefresh();
  }

  /// Rotates the refresh token, at most once at a time.
  ///
  /// Single-flight matters more here than usual: the server rotates on every refresh and treats
  /// a reused token as theft. Two concurrent refreshes would send the same token twice and
  /// revoke every session for the user.
  Future<AuthTokens?> forceRefresh() {
    return _refreshInFlight ??= _performRefresh().whenComplete(() {
      _refreshInFlight = null;
    });
  }

  Future<AuthTokens?> _performRefresh() async {
    final tokens = _tokens;

    if (tokens == null || !tokens.refreshTokenIsUsableAt(DateTime.now())) {
      await _signOutLocally();
      return null;
    }

    try {
      final session = await ref.read(authApiProvider).refresh(tokens.refreshToken);

      await _persist(session);

      state = state.copyWith(
        status: AuthStatus.signedIn,
        profile: session.profile,
      );

      return session.tokens;
    } on ApiFailure catch (failure) {
      // A refusal means the session is gone for good: expired, revoked, or the token was
      // replayed. Retrying cannot help, so sign out locally instead of looping.
      if (failure.kind == ApiFailureKind.unauthenticated ||
          failure.kind == ApiFailureKind.forbidden) {
        await _signOutLocally();
        return null;
      }

      // A network or server problem leaves the session intact: keep it and let the caller fail
      // this one request.
      return null;
    }
  }

  Future<void> _persist(AuthSession session) async {
    _tokens = session.tokens;

    final store = ref.read(tokenStoreProvider);

    await store.writeTokens(session.tokens);
    await store.writeProfile(session.profile);
  }

  Future<void> _clearSession() async {
    _tokens = null;
    await ref.read(tokenStoreProvider).clear();
  }

  Future<void> _signOutLocally() async {
    await _clearSession();
    state = const AuthState(status: AuthStatus.signedOut);
  }
}

final tokenStoreProvider = Provider<TokenStore>((ref) => TokenStore());

final googleSignInServiceProvider = Provider<GoogleSignInService>(
  (ref) => GoogleSignInService(serverClientId: AppConfig.googleServerClientId),
);

final authApiProvider = Provider<AuthApi>(
  // The unauthenticated client on purpose: these endpoints take no bearer token, and using the
  // authenticated one would make a 401 on refresh trigger another refresh.
  (ref) => AuthApi(ref.watch(dioProvider)),
);

final authControllerProvider =
    NotifierProvider<AuthController, AuthState>(AuthController.new);
