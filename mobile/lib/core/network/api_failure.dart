import 'dart:io';

import 'package:dio/dio.dart';

/// The categories of failure the UI actually needs to distinguish.
///
/// Screens branch on this rather than on HTTP status codes, so that "show the offline view" is
/// one check instead of a list of socket and timeout cases repeated per feature.
enum ApiFailureKind {
  /// No usable network path: DNS, socket, or the tunnel being down.
  network,

  /// A connection existed but the request did not complete in time.
  timeout,

  /// No API base URL has been configured on this build or device.
  notConfigured,

  unauthenticated,
  forbidden,
  notFound,
  conflict,
  rateLimited,
  validation,

  /// The server answered with a 5xx.
  server,

  /// Something answered, but not with the contract we expect. Usually a tunnel error page or
  /// an interception proxy rather than the API.
  unexpectedResponse,
}

class ApiFieldError {
  const ApiFieldError({required this.field, required this.message});

  final String field;
  final String message;
}

/// A failure from an API call, already mapped out of Dio's exception model.
class ApiFailure implements Exception {
  const ApiFailure({
    required this.kind,
    required this.code,
    required this.message,
    this.traceId,
    this.statusCode,
    this.details = const [],
  });

  final ApiFailureKind kind;

  /// The server's stable error code when it supplied one, otherwise a local code.
  final String code;

  /// Diagnostic text. Shown only on the diagnostics screen and in logs, never presented to a
  /// user as-is, because server messages are written for developers.
  final String message;

  /// Correlates with the server log entry. Surfaced in error views so a failure on a device can
  /// be matched to its log line.
  final String? traceId;

  final int? statusCode;
  final List<ApiFieldError> details;

  /// Text that is safe and useful to show a user.
  String get userMessage => switch (kind) {
        ApiFailureKind.network =>
          'No connection to Moment Path. Check your network and try again.',
        ApiFailureKind.timeout => 'The server took too long to respond.',
        ApiFailureKind.notConfigured =>
          'No server address is configured for this build.',
        ApiFailureKind.unauthenticated => 'Please sign in again.',
        ApiFailureKind.forbidden => 'You do not have access to that.',
        ApiFailureKind.notFound => 'That item no longer exists.',
        ApiFailureKind.conflict => 'That action conflicts with the current state.',
        ApiFailureKind.rateLimited => 'Too many requests. Please wait a moment.',
        ApiFailureKind.validation => 'Some details were not accepted.',
        ApiFailureKind.server => 'Moment Path had a problem completing that.',
        ApiFailureKind.unexpectedResponse =>
          'The server replied in an unexpected format.',
      };

  /// True when retrying the same request unchanged could reasonably succeed.
  bool get isRetryable => switch (kind) {
        ApiFailureKind.network ||
        ApiFailureKind.timeout ||
        ApiFailureKind.server ||
        ApiFailureKind.rateLimited =>
          true,
        _ => false,
      };

  /// Maps a Dio exception onto this model, reading the API error envelope when one is present.
  factory ApiFailure.fromDioException(DioException exception) {
    switch (exception.type) {
      case DioExceptionType.connectionTimeout:
      case DioExceptionType.sendTimeout:
      case DioExceptionType.receiveTimeout:
      case DioExceptionType.transformTimeout:
        return ApiFailure(
          kind: ApiFailureKind.timeout,
          code: 'client_timeout',
          message: 'Request timed out: ${exception.type.name}.',
        );

      case DioExceptionType.connectionError:
      case DioExceptionType.unknown:
        if (exception.error is SocketException || exception.type == DioExceptionType.connectionError) {
          return ApiFailure(
            kind: ApiFailureKind.network,
            code: 'client_network_unreachable',
            message: exception.message ?? 'The server could not be reached.',
          );
        }
        return ApiFailure(
          kind: ApiFailureKind.unexpectedResponse,
          code: 'client_unknown',
          message: exception.message ?? 'An unexpected client error occurred.',
        );

      case DioExceptionType.cancel:
        return const ApiFailure(
          kind: ApiFailureKind.network,
          code: 'client_cancelled',
          message: 'The request was cancelled.',
        );

      case DioExceptionType.badCertificate:
        return const ApiFailure(
          kind: ApiFailureKind.network,
          code: 'client_bad_certificate',
          message: 'The server certificate was rejected.',
        );

      case DioExceptionType.badResponse:
        return ApiFailure.fromResponse(exception.response);
    }
  }

  /// Maps a non-success response, preferring the server's own envelope when it is present.
  factory ApiFailure.fromResponse(Response<dynamic>? response) {
    final statusCode = response?.statusCode;
    final envelope = _readEnvelope(response?.data);

    final kind = switch (statusCode) {
      400 => envelope?.code == 'validation_failed'
          ? ApiFailureKind.validation
          : ApiFailureKind.unexpectedResponse,
      401 => ApiFailureKind.unauthenticated,
      403 => ApiFailureKind.forbidden,
      404 => ApiFailureKind.notFound,
      409 => ApiFailureKind.conflict,
      429 => ApiFailureKind.rateLimited,
      _ when statusCode != null && statusCode >= 500 => ApiFailureKind.server,
      _ => ApiFailureKind.unexpectedResponse,
    };

    // A missing envelope usually means something other than the API answered: an ngrok error
    // page, a captive portal, or a proxy. Saying so is more useful than reporting a bare code.
    if (envelope == null) {
      return ApiFailure(
        kind: kind,
        code: 'client_unrecognised_response',
        message: 'HTTP $statusCode with no Moment Path error envelope. '
            'The response may not have come from the API.',
        statusCode: statusCode,
      );
    }

    return ApiFailure(
      kind: kind,
      code: envelope.code,
      message: envelope.message,
      traceId: envelope.traceId,
      statusCode: statusCode,
      details: envelope.details,
    );
  }

  static _Envelope? _readEnvelope(dynamic data) {
    if (data is! Map) {
      return null;
    }

    final error = data['error'];

    if (error is! Map) {
      return null;
    }

    final code = error['code'];
    final message = error['message'];

    if (code is! String || message is! String) {
      return null;
    }

    final rawDetails = error['details'];
    final details = <ApiFieldError>[];

    if (rawDetails is List) {
      for (final entry in rawDetails) {
        if (entry is Map && entry['field'] is String && entry['message'] is String) {
          details.add(ApiFieldError(
            field: entry['field'] as String,
            message: entry['message'] as String,
          ));
        }
      }
    }

    return _Envelope(
      code: code,
      message: message,
      traceId: error['traceId'] is String ? error['traceId'] as String : null,
      details: details,
    );
  }

  @override
  String toString() => 'ApiFailure(${kind.name}, $code, status=$statusCode)';
}

class _Envelope {
  const _Envelope({
    required this.code,
    required this.message,
    required this.traceId,
    required this.details,
  });

  final String code;
  final String message;
  final String? traceId;
  final List<ApiFieldError> details;
}
