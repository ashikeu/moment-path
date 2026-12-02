import 'package:dio/dio.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../../core/network/api_client.dart';
import '../../../core/network/auth_interceptor.dart';

/// A point the server would not store, reported back by device identifier.
///
/// Returned rather than swallowed so the device can tell the user instead of retrying forever or
/// discarding recorded data quietly.
class RejectedPoint {
  const RejectedPoint({required this.clientPointId, required this.reason});

  final String clientPointId;
  final String reason;
}

/// What the server did with a batch.
class AppendTrackingDataResult {
  const AppendTrackingDataResult({
    required this.pointsStored,
    required this.pointsDuplicate,
    required this.pointsRejected,
    required this.gapsStored,
    required this.gapsUpdated,
  });

  final int pointsStored;

  /// Points the server already had. A success, not a warning: this is what a retry whose first
  /// attempt actually landed looks like.
  final int pointsDuplicate;

  final List<RejectedPoint> pointsRejected;
  final int gapsStored;
  final int gapsUpdated;

  static AppendTrackingDataResult fromJson(Map<String, dynamic>? data) {
    final rejected = <RejectedPoint>[];
    final rawRejected = data?['pointsRejected'];

    if (rawRejected is List) {
      for (final entry in rawRejected) {
        if (entry is Map && entry['clientPointId'] is String) {
          rejected.add(RejectedPoint(
            clientPointId: entry['clientPointId'] as String,
            reason: entry['reason'] is String ? entry['reason'] as String : 'unknown',
          ));
        }
      }
    }

    int readInt(String key) {
      final value = data?[key];

      return value is num ? value.toInt() : 0;
    }

    return AppendTrackingDataResult(
      pointsStored: readInt('pointsStored'),
      pointsDuplicate: readInt('pointsDuplicate'),
      pointsRejected: rejected,
      gapsStored: readInt('gapsStored'),
      gapsUpdated: readInt('gapsUpdated'),
    );
  }
}

/// Calls the journey endpoints.
///
/// Every method is safe to call twice. The server keys journeys, points and gaps on the
/// identifiers this device generated, so a retry after an ambiguous failure is the expected
/// path rather than a hazard — which is what allows the outbox to retry at all.
class JourneyApi {
  JourneyApi(this._dio);

  final Dio _dio;

  static const String _base = '/api/v1/journeys';

  Future<void> startJourney({
    required String clientJourneyId,
    required String profileName,
    required DateTime startedAt,
  }) {
    return runApiCall(() async {
      await _dio.post<Map<String, dynamic>>(
        _base,
        data: {
          'clientJourneyId': clientJourneyId,
          'profileName': profileName,
          'startedAt': startedAt.toUtc().toIso8601String(),
        },
      );
    });
  }

  /// Sends one batch of fixes and gaps.
  ///
  /// Both travel in the same request because they describe the same stretch of time. Sending
  /// them separately would allow a journey to hold points for a period the device had already
  /// reported as having none.
  Future<AppendTrackingDataResult> appendTrackingData({
    required String clientJourneyId,
    required List<Map<String, dynamic>> points,
    required List<Map<String, dynamic>> gaps,
  }) {
    return runApiCall(() async {
      final response = await _dio.post<Map<String, dynamic>>(
        '$_base/$clientJourneyId/points',
        data: {'points': points, 'gaps': gaps},
      );

      return AppendTrackingDataResult.fromJson(response.data);
    });
  }

  Future<void> pauseJourney(String clientJourneyId) =>
      _postState(clientJourneyId, 'pause');

  Future<void> resumeJourney(String clientJourneyId) =>
      _postState(clientJourneyId, 'resume');

  Future<void> completeJourney({
    required String clientJourneyId,
    required DateTime endedAt,
  }) {
    return runApiCall(() async {
      await _dio.post<Map<String, dynamic>>(
        '$_base/$clientJourneyId/complete',
        data: {'endedAt': endedAt.toUtc().toIso8601String()},
      );
    });
  }

  Future<void> _postState(String clientJourneyId, String action) {
    return runApiCall(() async {
      await _dio.post<Map<String, dynamic>>('$_base/$clientJourneyId/$action');
    });
  }
}

final journeyApiProvider = Provider<JourneyApi>(
  (ref) => JourneyApi(ref.watch(authenticatedDioProvider)),
);
