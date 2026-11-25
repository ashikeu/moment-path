import 'package:dio/dio.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../app/config/app_config.dart';
import '../diagnostics/api_call_log.dart';
import 'api_environment.dart';
import 'api_failure.dart';

/// Resolves the base URL for every request from [apiEnvironmentProvider].
///
/// Done per request rather than once on the Dio instance so that pasting a new ngrok URL in
/// developer settings takes effect immediately, with no client rebuild and no stale instance
/// still pointing at the old tunnel.
class _BaseUrlInterceptor extends Interceptor {
  _BaseUrlInterceptor(this._ref);

  final Ref _ref;

  @override
  void onRequest(RequestOptions options, RequestInterceptorHandler handler) {
    final environment = _ref.read(apiEnvironmentProvider);

    if (!environment.isConfigured) {
      handler.reject(
        DioException(
          requestOptions: options,
          type: DioExceptionType.unknown,
          error: const ApiFailure(
            kind: ApiFailureKind.notConfigured,
            code: 'client_not_configured',
            message: 'No API base URL is configured on this build or device.',
          ),
        ),
      );
      return;
    }

    options.baseUrl = environment.baseUrl;

    handler.next(options);
  }
}

/// Records each call for the in-app diagnostics screen.
class _DiagnosticsInterceptor extends Interceptor {
  _DiagnosticsInterceptor(this._ref);

  static const String _startedAtKey = 'momentpath_started_at';

  final Ref _ref;

  @override
  void onRequest(RequestOptions options, RequestInterceptorHandler handler) {
    options.extra[_startedAtKey] = DateTime.now();
    handler.next(options);
  }

  @override
  void onResponse(Response<dynamic> response, ResponseInterceptorHandler handler) {
    _record(
      response.requestOptions,
      statusCode: response.statusCode,
      traceId: null,
    );
    handler.next(response);
  }

  @override
  void onError(DioException error, ErrorInterceptorHandler handler) {
    final failure = error.error is ApiFailure
        ? error.error as ApiFailure
        : ApiFailure.fromDioException(error);

    _record(
      error.requestOptions,
      statusCode: error.response?.statusCode,
      failureCode: failure.code,
      traceId: failure.traceId,
    );

    handler.next(error);
  }

  void _record(
    RequestOptions options, {
    int? statusCode,
    String? failureCode,
    String? traceId,
  }) {
    final startedAt = options.extra[_startedAtKey];
    final duration = startedAt is DateTime
        ? DateTime.now().difference(startedAt).inMilliseconds
        : 0;

    _ref.read(apiCallLogProvider.notifier).record(
          ApiCallRecord(
            at: DateTime.now(),
            method: options.method,
            // Path only. The query string carries coordinates in this product and the
            // diagnostics screen is visible, screenshot-able content.
            path: options.path,
            durationMs: duration,
            statusCode: statusCode,
            failureCode: failureCode,
            traceId: traceId,
          ),
        );
  }
}

/// Converts Dio's exception model into [ApiFailure] at the edge, so no feature code ever has to
/// know that Dio is the HTTP client.
class _FailureMappingInterceptor extends Interceptor {
  @override
  void onError(DioException error, ErrorInterceptorHandler handler) {
    if (error.error is ApiFailure) {
      handler.next(error);
      return;
    }

    handler.next(
      DioException(
        requestOptions: error.requestOptions,
        response: error.response,
        type: error.type,
        error: ApiFailure.fromDioException(error),
        stackTrace: error.stackTrace,
      ),
    );
  }
}

/// Builds an API client with the standard interceptor chain.
///
/// Shared so that the unauthenticated and authenticated clients cannot drift apart in base URL
/// handling, timeouts, failure mapping or diagnostics. [additional] interceptors are appended
/// last, which means the diagnostics log records the original failure as well as any retry a
/// later interceptor performs.
Dio buildApiDio(Ref ref, {List<Interceptor> additional = const []}) {
  final dio = Dio(
    BaseOptions(
      connectTimeout: AppConfig.apiConnectTimeout,
      receiveTimeout: AppConfig.apiReceiveTimeout,
      sendTimeout: AppConfig.apiReceiveTimeout,
      responseType: ResponseType.json,
      headers: {
        'Accept': 'application/json',
        // ngrok shows a browser interstitial to anything that looks like a browser. A native
        // client should not trip it, but sending this makes that certain rather than likely.
        'ngrok-skip-browser-warning': 'true',
      },
    ),
  );

  dio.interceptors.addAll([
    _BaseUrlInterceptor(ref),
    _FailureMappingInterceptor(),
    _DiagnosticsInterceptor(ref),
    ...additional,
  ]);

  ref.onDispose(dio.close);

  return dio;
}

/// The unauthenticated client: health checks, and the authentication endpoints themselves.
final dioProvider = Provider<Dio>((ref) => buildApiDio(ref));

/// Unwraps a Dio call into either a value or a thrown [ApiFailure].
///
/// Every repository goes through this, which is what keeps error handling uniform rather than
/// each feature inventing its own try/catch shape.
Future<T> runApiCall<T>(Future<T> Function() call) async {
  try {
    return await call();
  } on DioException catch (exception) {
    throw exception.error is ApiFailure
        ? exception.error as ApiFailure
        : ApiFailure.fromDioException(exception);
  }
}
