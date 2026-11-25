import 'package:dio/dio.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../features/auth/state/auth_controller.dart';
import 'api_client.dart';
import 'api_failure.dart';

/// Attaches the access token, and renews it once when the server says it is no longer valid.
///
/// Two deliberate choices:
///
/// * A request is retried at most once. The `_retriedKey` marker is what stops a persistent 401
///   from becoming an endless refresh-and-retry loop.
/// * Renewal goes through [AuthController.forceRefresh], which is single-flight. Several
///   requests failing at once therefore trigger one refresh, not several. That matters because
///   the server rotates the refresh token on every use and treats a reused one as theft: two
///   concurrent refreshes would revoke every session the user has.
class AuthInterceptor extends Interceptor {
  AuthInterceptor(this._ref);

  static const String _retriedKey = 'momentpath_auth_retried';

  final Ref _ref;

  @override
  Future<void> onRequest(
    RequestOptions options,
    RequestInterceptorHandler handler,
  ) async {
    final tokens = await _ref.read(authControllerProvider.notifier).ensureAccessToken();

    if (tokens == null) {
      // No session. Failing here is better than sending an unauthenticated request and letting
      // the caller interpret a 401 that has nothing to do with the server.
      handler.reject(
        DioException(
          requestOptions: options,
          type: DioExceptionType.unknown,
          error: const ApiFailure(
            kind: ApiFailureKind.unauthenticated,
            code: 'client_no_session',
            message: 'No signed-in session is available for this request.',
          ),
        ),
      );
      return;
    }

    options.headers['Authorization'] = 'Bearer ${tokens.accessToken}';

    handler.next(options);
  }

  @override
  Future<void> onError(
    DioException err,
    ErrorInterceptorHandler handler,
  ) async {
    final alreadyRetried = err.requestOptions.extra[_retriedKey] == true;

    if (err.response?.statusCode != 401 || alreadyRetried) {
      handler.next(err);
      return;
    }

    final tokens = await _ref.read(authControllerProvider.notifier).forceRefresh();

    if (tokens == null) {
      // The session could not be renewed. AuthController has already signed out locally if the
      // refusal was final, so the router will move the user to the sign-in screen.
      handler.next(err);
      return;
    }

    final retryOptions = err.requestOptions;
    retryOptions.extra[_retriedKey] = true;
    retryOptions.headers['Authorization'] = 'Bearer ${tokens.accessToken}';

    try {
      final response = await _ref.read(dioProvider).fetch<dynamic>(retryOptions);

      handler.resolve(response);
    } on DioException catch (retryError) {
      handler.next(retryError);
    }
  }
}

/// The HTTP client for endpoints that require a signed-in session.
///
/// Separate from [dioProvider], which stays unauthenticated and is used by the health checks and
/// by the authentication endpoints themselves. Keeping them apart is what prevents a 401 on
/// refresh from triggering another refresh.
final authenticatedDioProvider = Provider<Dio>(
  (ref) => buildApiDio(ref, additional: [AuthInterceptor(ref)]),
);
