import 'package:dio/dio.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../../core/network/api_client.dart';
import '../../../core/network/auth_interceptor.dart';
import '../domain/journey_route.dart';

/// Reads journeys back from the server.
///
/// Separate from [JourneyApi], which writes. The split is not ceremony: writing is driven by the
/// outbox and must be idempotent and retry-safe, while reading is driven by a screen and must be
/// cancellable and cheap to repeat. They have different callers, different failure handling and,
/// after Phase 5, different cache lifetimes.
class JourneyHistoryApi {
  JourneyHistoryApi(this._dio);

  final Dio _dio;

  static const String _base = '/api/v1/journeys';

  /// The signed-in user's journeys, newest first.
  ///
  /// [from] and [to] narrow the result to journeys that *overlap* that window, so a journey which
  /// crossed midnight is found by a request for either day.
  Future<List<JourneySummary>> listJourneys({
    DateTime? from,
    DateTime? to,
    int? limit,
    CancelToken? cancelToken,
  }) {
    return runApiCall(() async {
      final response = await _dio.get<Map<String, dynamic>>(
        _base,
        queryParameters: {
          'from': ?from?.toUtc().toIso8601String(),
          'to': ?to?.toUtc().toIso8601String(),
          'limit': ?limit,
        },
        cancelToken: cancelToken,
      );

      final journeys = response.data?['journeys'];

      if (journeys is! List) {
        return <JourneySummary>[];
      }

      return [
        for (final journey in journeys)
          if (journey is Map<String, dynamic>) JourneySummary.fromJson(journey),
      ];
    });
  }

  /// One journey as drawable geometry, with its gaps and authoritative statistics.
  ///
  /// [simplifyToleranceMeters] thins the geometry for drawing only. It cannot change any figure
  /// in the statistics, and the server echoes back the tolerance it actually applied.
  Future<JourneyRoute> getRoute({
    required String clientJourneyId,
    double? simplifyToleranceMeters,
    CancelToken? cancelToken,
  }) {
    return runApiCall(() async {
      final response = await _dio.get<Map<String, dynamic>>(
        '$_base/$clientJourneyId/route',
        queryParameters: {'simplifyToleranceMeters': ?simplifyToleranceMeters},
        cancelToken: cancelToken,
      );

      return JourneyRoute.fromJson(response.data ?? const {});
    });
  }
}

final journeyHistoryApiProvider = Provider<JourneyHistoryApi>(
  (ref) => JourneyHistoryApi(ref.watch(authenticatedDioProvider)),
);
