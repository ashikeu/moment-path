import 'package:dio/dio.dart';

import '../../../core/network/api_client.dart';
import '../../../core/network/api_failure.dart';
import 'auth_tokens.dart';

class AuthSession {
  const AuthSession({
    required this.tokens,
    required this.profile,
    required this.isNewAccount,
  });

  final AuthTokens tokens;
  final UserProfile profile;
  final bool isNewAccount;
}

/// Calls the authentication endpoints.
///
/// Uses the **unauthenticated** Dio instance: none of these endpoints takes a bearer token, and
/// using the authenticated client would make refresh recursive — a 401 on refresh would trigger
/// a refresh.
class AuthApi {
  AuthApi(this._dio);

  final Dio _dio;

  /// Exchanges a Google ID token for a Moment Path session.
  ///
  /// The ID token is the only thing sent. Profile fields are read from it by the server after
  /// verification, so nothing the client could tamper with influences identity.
  Future<AuthSession> signInWithGoogle({
    required String idToken,
    String? deviceLabel,
  }) {
    return runApiCall(() async {
      final response = await _dio.post<Map<String, dynamic>>(
        '/api/v1/auth/google',
        data: {
          'idToken': idToken,
          'deviceLabel': ?deviceLabel,
        },
      );

      return _readSession(response.data);
    });
  }

  Future<AuthSession> refresh(String refreshToken) {
    return runApiCall(() async {
      final response = await _dio.post<Map<String, dynamic>>(
        '/api/v1/auth/refresh',
        data: {'refreshToken': refreshToken},
      );

      return _readSession(response.data);
    });
  }

  /// Revokes the session server-side.
  ///
  /// Failures are not surfaced: local sign-out must succeed even with no network, otherwise the
  /// user would be stuck signed in on a device they want to clear.
  Future<void> signOut(String refreshToken) async {
    try {
      await _dio.post<void>(
        '/api/v1/auth/signout',
        data: {'refreshToken': refreshToken},
      );
    } on DioException {
      // Intentionally swallowed. The refresh token is discarded locally regardless, and the
      // session expires server-side on its own.
    }
  }

  Future<UserProfile> fetchCurrentUser(String accessToken) {
    return runApiCall(() async {
      final response = await _dio.get<Map<String, dynamic>>(
        '/api/v1/users/me',
        options: Options(headers: {'Authorization': 'Bearer $accessToken'}),
      );

      return UserProfile.fromJson(response.data ?? const {});
    });
  }

  AuthSession _readSession(Map<String, dynamic>? data) {
    if (data == null ||
        data['accessToken'] is! String ||
        data['refreshToken'] is! String ||
        data['user'] is! Map) {
      throw const ApiFailure(
        kind: ApiFailureKind.unexpectedResponse,
        code: 'client_contract_mismatch',
        message: 'The session response did not match the expected contract.',
      );
    }

    return AuthSession(
      tokens: AuthTokens.fromJson(data),
      profile: UserProfile.fromJson(
        (data['user'] as Map).cast<String, dynamic>(),
      ),
      isNewAccount: data['isNewAccount'] == true,
    );
  }
}
