import 'package:flutter_test/flutter_test.dart';
import 'package:moment_path/features/tracking/domain/journey_route.dart';
import 'package:moment_path/features/tracking/domain/location_fix.dart';

/// Tests for parsing a journey route off the wire.
///
/// Parsing is written defensively on purpose, so these tests are mostly about what happens with
/// input that is wrong rather than input that is right. A history screen that throws because the
/// server added an enum value, or because one field arrived as a string, would lose the user
/// their whole journey list over a detail.
void main() {
  Map<String, dynamic> routeJson({
    List<Map<String, dynamic>>? segments,
    List<Map<String, dynamic>>? gaps,
    Map<String, dynamic>? statistics,
    Object? state = 'completed',
    Object? simplifyTolerance,
  }) => {
        'clientJourneyId': 'journey-1',
        'state': state,
        'profileName': 'balanced',
        'startedAt': '2026-12-01T09:00:00Z',
        'endedAt': '2026-12-01T10:00:00Z',
        'simplifyToleranceMeters': simplifyTolerance,
        'segments': segments ?? const [],
        'gaps': gaps ?? const [],
        'statistics': statistics ?? const {},
      };

  Map<String, dynamic> segmentJson({
    int index = 0,
    List<Map<String, dynamic>>? points,
    double distance = 100,
  }) => {
        'index': index,
        'startedAt': '2026-12-01T09:00:00Z',
        'endedAt': '2026-12-01T09:10:00Z',
        'distanceMeters': distance,
        'pointCount': points?.length ?? 0,
        'points': points ?? const [],
      };

  Map<String, dynamic> pointJson(double lat, double lon, String at) => {
        'at': at,
        'lat': lat,
        'lon': lon,
        'acc': 8.0,
      };

  group('parsing a route', () {
    test('reads segments, points and statistics', () {
      final route = JourneyRoute.fromJson(routeJson(
        segments: [
          segmentJson(points: [
            pointJson(23.8103, 90.4125, '2026-12-01T09:00:00Z'),
            pointJson(23.8104, 90.4125, '2026-12-01T09:00:10Z'),
          ]),
        ],
        statistics: {
          'distanceMeters': 1234.5,
          'recordedDurationSeconds': 600,
          'observedDurationSeconds': 3600,
          'closedGapDurationSeconds': 120,
          'segmentCount': 1,
          'acceptedPointCount': 2,
          'excludedPointCount': 0,
          'openGapCount': 0,
          'averageSpeedMetersPerSecond': 2.1,
          'maxReportedSpeedMetersPerSecond': 3.4,
          'bounds': {
            'minLatitude': 23.8103,
            'minLongitude': 90.4125,
            'maxLatitude': 23.8104,
            'maxLongitude': 90.4126,
          },
        },
      ));

      expect(route.clientJourneyId, 'journey-1');
      expect(route.state, JourneyState.completed);
      expect(route.segments, hasLength(1));
      expect(route.segments.first.points, hasLength(2));
      expect(route.statistics.distanceMeters, 1234.5);
      expect(route.statistics.recordedDuration, const Duration(minutes: 10));
      expect(route.statistics.closedGapDuration, const Duration(seconds: 120));
      expect(route.statistics.bounds, isNotNull);
      expect(route.hasGeometry, isTrue);
    });

    test('a journey with no segments has no geometry', () {
      final route = JourneyRoute.fromJson(routeJson());

      expect(route.segments, isEmpty);
      expect(route.hasGeometry, isFalse);
    });

    test('a segment with no points does not count as geometry', () {
      // The server should not send this, and if it ever does, a map must not report that it has
      // something to draw.
      final route = JourneyRoute.fromJson(routeJson(segments: [segmentJson()]));

      expect(route.segments, hasLength(1));
      expect(route.hasGeometry, isFalse);
    });

    test('absent statistics parse to zeroes rather than throwing', () {
      final route = JourneyRoute.fromJson(routeJson());

      expect(route.statistics.distanceMeters, 0);
      expect(route.statistics.segmentCount, 0);
      expect(route.statistics.bounds, isNull);
      expect(route.statistics.averageSpeedMetersPerSecond, isNull);
      expect(route.statistics.maxReportedSpeedMetersPerSecond, isNull);
    });

    test('an unknown state reads as completed instead of throwing', () {
      // A newer server adding a state must not break an older build's history screen.
      final route = JourneyRoute.fromJson(routeJson(state: 'archived'));

      expect(route.state, JourneyState.completed);
    });

    test('an open journey is reported as open', () {
      expect(
        JourneyRoute.fromJson(routeJson(state: 'recording')).state.isOpen,
        isTrue,
      );
      expect(
        JourneyRoute.fromJson(routeJson(state: 'paused')).state.isOpen,
        isTrue,
      );
      expect(
        JourneyRoute.fromJson(routeJson(state: 'completed')).state.isOpen,
        isFalse,
      );
    });

    test('a thinned route reports that it is thinned', () {
      final full = JourneyRoute.fromJson(routeJson());
      final thinned = JourneyRoute.fromJson(routeJson(simplifyTolerance: 8.0));

      expect(full.isThinned, isFalse);
      expect(thinned.isThinned, isTrue);
      expect(thinned.simplifyToleranceMeters, 8.0);
    });

    test('malformed entries in a list are skipped rather than failing the route', () {
      final route = JourneyRoute.fromJson({
        ...routeJson(),
        'segments': [
          'not a segment',
          42,
          segmentJson(points: [pointJson(23.8103, 90.4125, '2026-12-01T09:00:00Z')]),
        ],
      });

      expect(route.segments, hasLength(1));
    });

    test('a point with non-numeric coordinates falls back rather than throwing', () {
      final route = JourneyRoute.fromJson({
        ...routeJson(),
        'segments': [
          {
            ...segmentJson(),
            'points': [
              {'at': 'not a date', 'lat': 'north', 'lon': null, 'acc': 'wide'},
            ],
          },
        ],
      });

      final point = route.segments.single.points.single;

      expect(point.position.latitude, 0);
      expect(point.position.longitude, 0);
      expect(point.accuracyMeters, 0);
    });
  });

  group('parsing gaps', () {
    test('reads a closed gap with its reason and duration', () {
      final route = JourneyRoute.fromJson(routeJson(gaps: [
        {
          'clientGapId': 'gap-1',
          'startedAt': '2026-12-01T09:10:00Z',
          'endedAt': '2026-12-01T09:20:00Z',
          'reason': 'userPaused',
        },
      ]));

      final gap = route.gaps.single;

      expect(gap.reason, TrackingGapReason.userPaused);
      expect(gap.duration, const Duration(minutes: 10));
      expect(gap.isOpen, isFalse);
    });

    test('an open gap has no duration rather than a guessed one', () {
      // The length of an unresolved interruption is genuinely unknown. Measuring it against the
      // current clock would turn "we do not know" into a number.
      final route = JourneyRoute.fromJson(routeJson(gaps: [
        {
          'clientGapId': 'gap-1',
          'startedAt': '2026-12-01T09:10:00Z',
          'endedAt': null,
          'reason': 'noFixAvailable',
        },
      ]));

      final gap = route.gaps.single;

      expect(gap.isOpen, isTrue);
      expect(gap.duration, isNull);
    });

    test('an unrecognised reason reads as unknown', () {
      final route = JourneyRoute.fromJson(routeJson(gaps: [
        {
          'clientGapId': 'gap-1',
          'startedAt': '2026-12-01T09:10:00Z',
          'reason': 'somethingNewFromTheServer',
        },
      ]));

      expect(route.gaps.single.reason, TrackingGapReason.unknown);
    });

    test('every gap reason has something to say to the user', () {
      // The reason is only worth storing because the honest message differs between them, so an
      // empty or duplicated description would defeat the point of the field.
      final descriptions = <String>{};

      for (final reason in TrackingGapReason.values) {
        expect(reason.description, isNotEmpty);
        descriptions.add(reason.description);
      }

      expect(descriptions, hasLength(TrackingGapReason.values.length));
    });
  });

  group('parsing a journey summary', () {
    test('reads the fields the history list shows', () {
      final summary = JourneySummary.fromJson({
        'clientJourneyId': 'journey-9',
        'state': 'recording',
        'profileName': 'accuracy',
        'startedAt': '2026-12-01T09:00:00Z',
        'endedAt': null,
        'pointCount': 120,
        'acceptedPointCount': 118,
        'gapCount': 2,
        'distanceMeters': 2400.0,
      });

      expect(summary.clientJourneyId, 'journey-9');
      expect(summary.state, JourneyState.recording);
      expect(summary.endedAt, isNull);
      expect(summary.acceptedPointCount, 118);
      expect(summary.hasGaps, isTrue);
    });

    test('a journey with no gaps says so', () {
      final summary = JourneySummary.fromJson({
        'clientJourneyId': 'journey-9',
        'state': 'completed',
        'startedAt': '2026-12-01T09:00:00Z',
        'gapCount': 0,
      });

      expect(summary.hasGaps, isFalse);
    });

    test('timestamps are parsed as UTC so the device offset cannot shift them', () {
      // Journeys are recorded with their offset, and this is an app about travelling between
      // places. A value read back against the device's current zone would move an earlier
      // journey by hours.
      final summary = JourneySummary.fromJson({
        'clientJourneyId': 'journey-9',
        'startedAt': '2026-12-01T09:00:00+06:00',
      });

      expect(summary.startedAt.isUtc, isTrue);
      expect(summary.startedAt, DateTime.utc(2026, 12, 1, 3));
    });
  });

  group('segment helpers', () {
    test('a single-point segment is identified rather than discarded', () {
      final segment = RouteSegment.fromJson(segmentJson(
        points: [pointJson(23.8103, 90.4125, '2026-12-01T09:00:00Z')],
      ));

      expect(segment.isSinglePoint, isTrue);
      expect(segment.positions, hasLength(1));
    });

    test('duration comes from the segment timestamps', () {
      final segment = RouteSegment.fromJson(segmentJson());

      expect(segment.duration, const Duration(minutes: 10));
    });

    test('positions preserve order', () {
      final segment = RouteSegment.fromJson(segmentJson(points: [
        pointJson(23.8103, 90.4125, '2026-12-01T09:00:00Z'),
        pointJson(23.8104, 90.4126, '2026-12-01T09:00:10Z'),
        pointJson(23.8105, 90.4127, '2026-12-01T09:00:20Z'),
      ]));

      expect(
        segment.positions.map((position) => position.latitude),
        [23.8103, 23.8104, 23.8105],
      );
    });
  });
}
