import 'package:google_sign_in/google_sign_in.dart';

/// Why a Google sign-in attempt did not produce a token.
enum GoogleSignInOutcome {
  /// The user dismissed the sheet. Not an error: show nothing.
  cancelled,

  /// Interrupted mid-flow, or no network. Retrying is reasonable.
  interrupted,

  /// The app's own OAuth configuration is wrong: package name, SHA-1 fingerprint or client ID.
  /// The user can do nothing about it, so it must be reported as a setup problem, not as
  /// "sign-in failed".
  configurationError,

  /// Google returned an account but no ID token, so there is nothing to send to the backend.
  noIdToken,

  unknown,
}

class GoogleSignInFailure implements Exception {
  const GoogleSignInFailure(this.outcome, this.detail);

  final GoogleSignInOutcome outcome;
  final String detail;

  String get userMessage => switch (outcome) {
        GoogleSignInOutcome.cancelled => 'Sign-in was cancelled.',
        GoogleSignInOutcome.interrupted =>
          'Sign-in was interrupted. Check your connection and try again.',
        GoogleSignInOutcome.configurationError =>
          'This build is not configured for Google Sign-In. The app signing fingerprint or '
              'client ID does not match the Google Cloud configuration.',
        GoogleSignInOutcome.noIdToken =>
          'Google did not return an identity token. Try again.',
        GoogleSignInOutcome.unknown => 'Sign-in failed. Please try again.',
      };

  @override
  String toString() => 'GoogleSignInFailure(${outcome.name}): $detail';
}

/// Wraps the Google Sign-In plugin.
///
/// Exists so that the rest of the app never imports `google_sign_in` directly: the plugin's API
/// changed completely between major versions, and the failure codes it reports are worth
/// translating into something the UI can act on. In particular a configuration error must not
/// look like a user mistake.
class GoogleSignInService {
  GoogleSignInService({required this.serverClientId});

  /// The OAuth **web** client ID. Passing it makes Google issue an ID token whose audience is
  /// the backend, which is what the backend verifies. Without it the token is addressed to the
  /// app and the backend will correctly refuse it.
  final String serverClientId;

  bool _initialized = false;

  Future<void> initialize() async {
    if (_initialized) {
      return;
    }

    await GoogleSignIn.instance.initialize(serverClientId: serverClientId);
    _initialized = true;
  }

  /// Runs the interactive sign-in flow and returns the Google ID token.
  Future<String> authenticate() async {
    await initialize();

    if (!GoogleSignIn.instance.supportsAuthenticate()) {
      // Android and iOS both support it. This would only happen on a platform this app does not
      // target, and silently returning nothing would be worse than saying so.
      throw const GoogleSignInFailure(
        GoogleSignInOutcome.configurationError,
        'This platform does not support interactive Google authentication.',
      );
    }

    GoogleSignInAccount account;

    try {
      account = await GoogleSignIn.instance.authenticate();
    } on GoogleSignInException catch (exception) {
      throw GoogleSignInFailure(
        _mapCode(exception.code),
        '${exception.code.name}: ${exception.description ?? 'no detail'}',
      );
    }

    final idToken = account.authentication.idToken;

    if (idToken == null || idToken.isEmpty) {
      throw const GoogleSignInFailure(
        GoogleSignInOutcome.noIdToken,
        'The account carried no ID token.',
      );
    }

    return idToken;
  }

  /// Signs out of Google locally. Does not revoke the Moment Path session; the caller does that.
  Future<void> signOut() async {
    if (!_initialized) {
      return;
    }

    await GoogleSignIn.instance.signOut();
  }

  static GoogleSignInOutcome _mapCode(GoogleSignInExceptionCode code) => switch (code) {
        GoogleSignInExceptionCode.canceled => GoogleSignInOutcome.cancelled,
        GoogleSignInExceptionCode.interrupted => GoogleSignInOutcome.interrupted,
        GoogleSignInExceptionCode.clientConfigurationError ||
        GoogleSignInExceptionCode.providerConfigurationError =>
          GoogleSignInOutcome.configurationError,
        GoogleSignInExceptionCode.uiUnavailable => GoogleSignInOutcome.interrupted,
        GoogleSignInExceptionCode.userMismatch => GoogleSignInOutcome.unknown,
        _ => GoogleSignInOutcome.unknown,
      };
}
