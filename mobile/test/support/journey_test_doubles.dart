import 'package:dio/dio.dart';
import 'package:moment_path/features/tracking/data/journey_history_api.dart';
import 'package:moment_path/features/tracking/domain/journey_route.dart';

/// A [JourneyHistoryApi] that answers from memory.
///
/// Subclassed rather than hidden behind a new interface, because the real class is already a thin
/// wrapper over Dio with no logic worth re-stating in a fake. It records the windows it was asked
/// for, which is how the filter tests check that a chip actually reached the API rather than only
/// changing colour.
class FakeJourneyHistoryApi extends JourneyHistoryApi {
  FakeJourneyHistoryApi() : super(Dio());

  /// Journeys returned by [listJourneys], regardless of the window.
  List<JourneySummary> journeys = [];

  /// Routes returned by [getRoute], keyed by journey identifier.
  Map<String, JourneyRoute> routes = {};

  /// Every window asked for, in order.
  final List<({DateTime? from, DateTime? to})> listCalls = [];

  /// Every route asked for, in order.
  final List<String> routeCalls = [];

  /// Set to make the next list call fail, for the error-state tests.
  Object? listFailure;

  /// Journey identifiers whose route request should fail.
  Set<String> failingRoutes = {};

  @override
  Future<List<JourneySummary>> listJourneys({
    DateTime? from,
    DateTime? to,
    int? limit,
    CancelToken? cancelToken,
  }) async {
    listCalls.add((from: from, to: to));

    if (listFailure case final failure?) {
      throw failure;
    }

    return journeys;
  }

  @override
  Future<JourneyRoute> getRoute({
    required String clientJourneyId,
    double? simplifyToleranceMeters,
    CancelToken? cancelToken,
  }) async {
    routeCalls.add(clientJourneyId);

    if (failingRoutes.contains(clientJourneyId)) {
      throw StateError('route unavailable for $clientJourneyId');
    }

    final route = routes[clientJourneyId];

    if (route == null) {
      throw StateError('no route seeded for $clientJourneyId');
    }

    return route;
  }
}

/// Builders for journey JSON, so tests describe the shape they care about and nothing else.
abstract final class JourneyFixtures {
  static Map<String, dynamic> point(double lat, double lon, String at) => {
        'at': at,
        'lat': lat,
        'lon': lon,
        'acc': 8.0,
      };

  static Map<String, dynamic> segment({
    required int index,
    required List<Map<String, dynamic>> points,
    double distanceMeters = 100,
    String startedAt = '2026-12-01T09:00:00Z',
    String endedAt = '2026-12-01T09:10:00Z',
  }) => {
        'index': index,
        'startedAt': startedAt,
        'endedAt': endedAt,
        'distanceMeters': distanceMeters,
        'pointCount': points.length,
        'points': points,
      };

  static Map<String, dynamic> gap({
    String clientGapId = 'gap-1',
    String startedAt = '2026-12-01T09:10:00Z',
    String? endedAt = '2026-12-01T09:20:00Z',
    String reason = 'userPaused',
  }) => {
        'clientGapId': clientGapId,
        'startedAt': startedAt,
        'endedAt': endedAt,
        'reason': reason,
      };

  static Map<String, dynamic> statistics({
    double distanceMeters = 1000,
    double recordedDurationSeconds = 600,
    double observedDurationSeconds = 600,
    double closedGapDurationSeconds = 0,
    int segmentCount = 1,
    int acceptedPointCount = 10,
    int excludedPointCount = 0,
    int openGapCount = 0,
    double? averageSpeedMetersPerSecond = 1.6,
    double? maxReportedSpeedMetersPerSecond,
  }) => {
        'distanceMeters': distanceMeters,
        'recordedDurationSeconds': recordedDurationSeconds,
        'observedDurationSeconds': observedDurationSeconds,
        'closedGapDurationSeconds': closedGapDurationSeconds,
        'segmentCount': segmentCount,
        'acceptedPointCount': acceptedPointCount,
        'excludedPointCount': excludedPointCount,
        'openGapCount': openGapCount,
        'averageSpeedMetersPerSecond': averageSpeedMetersPerSecond,
        'maxReportedSpeedMetersPerSecond': maxReportedSpeedMetersPerSecond,
        'bounds': {
          'minLatitude': 23.8103,
          'minLongitude': 90.4125,
          'maxLatitude': 23.8201,
          'maxLongitude': 90.4130,
        },
      };

  static JourneySummary summary({
    String clientJourneyId = 'journey-1',
    String state = 'completed',
    String startedAt = '2026-12-01T09:00:00Z',
    String? endedAt = '2026-12-01T10:00:00Z',
    int pointCount = 10,
    int acceptedPointCount = 10,
    int gapCount = 0,
    double distanceMeters = 1000,
  }) =>
      JourneySummary.fromJson({
        'clientJourneyId': clientJourneyId,
        'state': state,
        'profileName': 'balanced',
        'startedAt': startedAt,
        'endedAt': endedAt,
        'pointCount': pointCount,
        'acceptedPointCount': acceptedPointCount,
        'gapCount': gapCount,
        'distanceMeters': distanceMeters,
      });

  /// A route with one unbroken stretch.
  static JourneyRoute route({
    String clientJourneyId = 'journey-1',
    String state = 'completed',
    List<Map<String, dynamic>>? segments,
    List<Map<String, dynamic>>? gaps,
    Map<String, dynamic>? stats,
    double? simplifyToleranceMeters,
  }) =>
      JourneyRoute.fromJson({
        'clientJourneyId': clientJourneyId,
        'state': state,
        'profileName': 'balanced',
        'startedAt': '2026-12-01T09:00:00Z',
        'endedAt': '2026-12-01T10:00:00Z',
        'simplifyToleranceMeters': simplifyToleranceMeters,
        'segments': segments ??
            [
              segment(index: 0, points: [
                point(23.8103, 90.4125, '2026-12-01T09:00:00Z'),
                point(23.8104, 90.4125, '2026-12-01T09:00:10Z'),
              ]),
            ],
        'gaps': gaps ?? const [],
        'statistics': stats ?? statistics(),
      });

  /// A route broken into two stretches by a recorded gap.
  static JourneyRoute routeWithGap({String clientJourneyId = 'journey-1'}) => route(
        clientJourneyId: clientJourneyId,
        segments: [
          segment(index: 0, points: [
            point(23.8103, 90.4125, '2026-12-01T09:00:00Z'),
            point(23.8104, 90.4125, '2026-12-01T09:00:10Z'),
          ]),
          segment(
            index: 1,
            startedAt: '2026-12-01T09:20:00Z',
            endedAt: '2026-12-01T09:30:00Z',
            points: [
              point(23.8200, 90.4125, '2026-12-01T09:20:00Z'),
              point(23.8201, 90.4125, '2026-12-01T09:20:10Z'),
            ],
          ),
        ],
        gaps: [gap()],
        stats: statistics(
          segmentCount: 2,
          // Two ten-minute stretches with a ten-minute gap between them: the figures are
          // internally consistent, so a test asserting one of them cannot match another by
          // coincidence.
          recordedDurationSeconds: 1200,
          closedGapDurationSeconds: 600,
          observedDurationSeconds: 1800,
        ),
      );
}
