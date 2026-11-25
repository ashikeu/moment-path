import 'package:dio/dio.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:moment_path/core/network/api_failure.dart';

/// Verifies that the server error envelope is mapped faithfully, and that the app can tell the
/// difference between "the API refused this" and "something that is not the API answered".
/// The second case is common with a tunnel in the path, and misreporting it as a server error
/// sends debugging in the wrong direction.
void main() {
  final requestOptions = RequestOptions(path: '/api/v1/ping');

  DioException badResponse(int statusCode, Object? data) => DioException(
        requestOptions: requestOptions,
        type: DioExceptionType.badResponse,
        response: Response<dynamic>(
          requestOptions: requestOptions,
          statusCode: statusCode,
          data: data,
        ),
      );

  Map<String, dynamic> envelope(
    String code,
    String message, {
    String? traceId,
    List<Map<String, String>>? details,
  }) =>
      {
        'error': {
          'code': code,
          'message': message,
          'traceId': ?traceId,
          'details': ?details,
        },
      };

  group('transport failures', () {
    test('a connection timeout is a timeout, not a server error', () {
      final failure = ApiFailure.fromDioException(
        DioException(
          requestOptions: requestOptions,
          type: DioExceptionType.connectionTimeout,
        ),
      );

      expect(failure.kind, ApiFailureKind.timeout);
      expect(failure.isRetryable, isTrue);
    });

    test('a connection error is a network failure', () {
      final failure = ApiFailure.fromDioException(
        DioException(
          requestOptions: requestOptions,
          type: DioExceptionType.connectionError,
        ),
      );

      expect(failure.kind, ApiFailureKind.network);
      expect(failure.isRetryable, isTrue);
    });

    test('a rejected certificate is a network failure, not retried blindly as a server fault', () {
      final failure = ApiFailure.fromDioException(
        DioException(
          requestOptions: requestOptions,
          type: DioExceptionType.badCertificate,
        ),
      );

      expect(failure.kind, ApiFailureKind.network);
    });
  });

  group('server envelope', () {
    test('reads code, message and trace identifier', () {
      final failure = ApiFailure.fromDioException(badResponse(
        404,
        envelope('not_found', 'The requested resource does not exist.',
            traceId: 'trace-123'),
      ));

      expect(failure.kind, ApiFailureKind.notFound);
      expect(failure.code, 'not_found');
      expect(failure.traceId, 'trace-123');
      expect(failure.statusCode, 404);
      expect(failure.isRetryable, isFalse);
    });

    test('reads validation details field by field', () {
      final failure = ApiFailure.fromDioException(badResponse(
        400,
        envelope('validation_failed', 'The request contains invalid values.',
            details: [
              {'field': 'displayName', 'message': 'Required.'},
              {'field': 'privacy', 'message': 'Not a known value.'},
            ]),
      ));

      expect(failure.kind, ApiFailureKind.validation);
      expect(failure.details, hasLength(2));
      expect(failure.details.first.field, 'displayName');
      expect(failure.details.last.message, 'Not a known value.');
    });

    test('maps each handled status to its own kind', () {
      final expectations = <int, ApiFailureKind>{
        401: ApiFailureKind.unauthenticated,
        403: ApiFailureKind.forbidden,
        404: ApiFailureKind.notFound,
        409: ApiFailureKind.conflict,
        429: ApiFailureKind.rateLimited,
        500: ApiFailureKind.server,
        503: ApiFailureKind.server,
      };

      expectations.forEach((status, kind) {
        final failure = ApiFailure.fromDioException(
          badResponse(status, envelope('code_$status', 'message')),
        );

        expect(failure.kind, kind, reason: 'HTTP $status');
      });
    });

    test('a rate limit is retryable but a forbidden response is not', () {
      expect(
        ApiFailure.fromDioException(
          badResponse(429, envelope('rate_limited', 'Slow down.')),
        ).isRetryable,
        isTrue,
      );

      expect(
        ApiFailure.fromDioException(
          badResponse(403, envelope('forbidden', 'No.')),
        ).isRetryable,
        isFalse,
      );
    });

    test('ignores malformed detail entries rather than failing to parse at all', () {
      final failure = ApiFailure.fromDioException(badResponse(400, {
        'error': {
          'code': 'validation_failed',
          'message': 'Invalid.',
          'details': [
            {'field': 'ok', 'message': 'Kept.'},
            {'field': 123},
            'not an object',
          ],
        },
      }));

      expect(failure.details, hasLength(1));
      expect(failure.details.single.field, 'ok');
    });
  });

  group('responses that did not come from the API', () {
    test('an HTML error page is reported as an unrecognised response', () {
      final failure = ApiFailure.fromDioException(
        badResponse(502, '<html><body>Tunnel unavailable</body></html>'),
      );

      expect(failure.code, 'client_unrecognised_response');
      expect(failure.message, contains('may not have come from the API'));
    });

    test('a JSON body without the envelope is also unrecognised', () {
      final failure = ApiFailure.fromDioException(
        badResponse(500, {'message': 'something else entirely'}),
      );

      expect(failure.code, 'client_unrecognised_response');
      expect(failure.kind, ApiFailureKind.server);
    });

    test('a 400 without the validation code is not reported as validation', () {
      final failure = ApiFailure.fromDioException(
        badResponse(400, envelope('malformed_request', 'Bad input.')),
      );

      expect(failure.kind, ApiFailureKind.unexpectedResponse);
    });
  });

  group('user-facing text', () {
    test('every failure kind has a message safe to show a user', () {
      for (final kind in ApiFailureKind.values) {
        final failure = ApiFailure(
          kind: kind,
          code: 'code',
          message: 'Internal diagnostic detail with Server=localhost in it.',
        );

        expect(failure.userMessage, isNotEmpty, reason: kind.name);

        // The diagnostic message must never be what the user is shown.
        expect(failure.userMessage, isNot(contains('Server=')), reason: kind.name);
      }
    });
  });
}
