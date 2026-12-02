import 'package:latlong2/latlong.dart';

import 'location_fix.dart';

/// Where a journey stands, as the server reports it.
///
/// Deliberately separate from [TrackingStatus], which is what the recorder on this device is
/// doing. The two can legitimately disagree: a journey the server still holds as `recording` is
/// `idle` here once the app has been reinstalled, and reconciling them is the recorder's job
/// rather than something a history screen should paper over.
///
/// Parsed from the contract's names, and anything unrecognised reads as completed rather than
/// throwing, so a newer server cannot break a journey screen on an older build.
enum JourneyState {
  recording,
  paused,
  completed;

  static JourneyState parse(Object? value) => switch (value) {
        'recording' => JourneyState.recording,
        'paused' => JourneyState.paused,
        _ => JourneyState.completed,
      };

  bool get isOpen => this != JourneyState.completed;
}

/// Reads a value that the contract declares as a number, without trusting that it is one.
double _readDouble(Object? value, [double fallback = 0]) =>
    value is num ? value.toDouble() : fallback;

double? _readNullableDouble(Object? value) => value is num ? value.toDouble() : null;

int _readInt(Object? value, [int fallback = 0]) => value is num ? value.toInt() : fallback;

/// Reads a nested object, whatever its declared key type.
///
/// `jsonDecode` produces `Map<String, dynamic>`, but a map built in Dart - a literal in a test,
/// or a cached value rebuilt from storage - can arrive as `Map<dynamic, dynamic>`, and a direct
/// cast of that throws. Every other read in this file tolerates input it did not expect; this
/// keeps the nested ones consistent with that instead of being the single place a journey screen
/// can be lost to a type.
Map<String, dynamic> _readObject(Object? value) {
  if (value is Map<String, dynamic>) {
    return value;
  }

  if (value is Map) {
    return {
      for (final entry in value.entries)
        if (entry.key is String) entry.key as String: entry.value,
    };
  }

  return const {};
}

/// Reads a list of nested objects, skipping anything that is not one.
List<Map<String, dynamic>> _readObjectList(Object? value) {
  if (value is! List) {
    return const [];
  }

  return [
    for (final entry in value)
      if (entry is Map) _readObject(entry),
  ];
}

/// Parses a timestamp, falling back to [fallback] when the value is unusable.
DateTime _readTime(Object? value, DateTime fallback) {
  if (value is String) {
    final parsed = DateTime.tryParse(value);

    if (parsed != null) {
      return parsed.toUtc();
    }
  }

  return fallback;
}

DateTime? _readNullableTime(Object? value) {
  if (value is String) {
    return DateTime.tryParse(value)?.toUtc();
  }

  return null;
}

/// A journey as the history list shows it.
class JourneySummary {
  const JourneySummary({
    required this.clientJourneyId,
    required this.state,
    required this.profileName,
    required this.startedAt,
    required this.endedAt,
    required this.pointCount,
    required this.acceptedPointCount,
    required this.gapCount,
    required this.distanceMeters,
  });

  final String clientJourneyId;
  final JourneyState state;
  final String profileName;
  final DateTime startedAt;
  final DateTime? endedAt;
  final int pointCount;
  final int acceptedPointCount;
  final int gapCount;

  /// The server's running total, which is approximate and bridges gaps.
  ///
  /// Shown in the list with a qualifier, never as a final figure. The authoritative, gap-aware
  /// distance comes from the route endpoint and appears on the detail screen, where there is
  /// room to say what it means.
  final double distanceMeters;

  bool get hasGaps => gapCount > 0;

  static JourneySummary fromJson(Map<String, dynamic> json) => JourneySummary(
        clientJourneyId: json['clientJourneyId'] as String? ?? '',
        state: JourneyState.parse(json['state']),
        profileName: json['profileName'] as String? ?? 'unknown',
        startedAt: _readTime(json['startedAt'], DateTime.now().toUtc()),
        endedAt: _readNullableTime(json['endedAt']),
        pointCount: _readInt(json['pointCount']),
        acceptedPointCount: _readInt(json['acceptedPointCount']),
        gapCount: _readInt(json['gapCount']),
        distanceMeters: _readDouble(json['distanceMeters']),
      );
}

/// One recorded position on a drawn route.
class RoutePoint {
  const RoutePoint({
    required this.recordedAt,
    required this.position,
    required this.accuracyMeters,
  });

  final DateTime recordedAt;
  final LatLng position;
  final double accuracyMeters;

  static RoutePoint fromJson(Map<String, dynamic> json) => RoutePoint(
        recordedAt: _readTime(json['at'], DateTime.now().toUtc()),
        position: LatLng(_readDouble(json['lat']), _readDouble(json['lon'])),
        accuracyMeters: _readDouble(json['acc']),
      );
}

/// A stretch that may be drawn as one unbroken line.
///
/// The server decides where these begin and end, because it holds the recorded gaps. A client
/// must never join two of them: the space between is a gap, and drawing across it would assert a
/// route nobody observed.
class RouteSegment {
  const RouteSegment({
    required this.index,
    required this.startedAt,
    required this.endedAt,
    required this.distanceMeters,
    required this.points,
  });

  final int index;
  final DateTime startedAt;
  final DateTime endedAt;

  /// Measured over this segment's full recorded fixes, even when [points] has been thinned for
  /// drawing. A measurement and a picture, deliberately allowed to disagree.
  final double distanceMeters;

  final List<RoutePoint> points;

  Duration get duration => endedAt.difference(startedAt);

  /// A position with no line to draw: somewhere recorded between two interruptions.
  bool get isSinglePoint => points.length == 1;

  List<LatLng> get positions => [for (final point in points) point.position];

  static RouteSegment fromJson(Map<String, dynamic> json) => RouteSegment(
        index: _readInt(json['index']),
        startedAt: _readTime(json['startedAt'], DateTime.now().toUtc()),
        endedAt: _readTime(json['endedAt'], DateTime.now().toUtc()),
        distanceMeters: _readDouble(json['distanceMeters']),
        points: [
          for (final point in _readObjectList(json['points']))
            RoutePoint.fromJson(point),
        ],
      );
}

/// A recorded interruption in a journey.
class RouteGap {
  const RouteGap({
    required this.clientGapId,
    required this.startedAt,
    required this.endedAt,
    required this.reason,
  });

  final String clientGapId;
  final DateTime startedAt;

  /// Absent while the gap is still open, which means its length is genuinely unknown.
  final DateTime? endedAt;

  final TrackingGapReason reason;

  Duration? get duration => endedAt?.difference(startedAt);

  bool get isOpen => endedAt == null;

  static RouteGap fromJson(Map<String, dynamic> json) => RouteGap(
        clientGapId: json['clientGapId'] as String? ?? '',
        startedAt: _readTime(json['startedAt'], DateTime.now().toUtc()),
        endedAt: _readNullableTime(json['endedAt']),
        reason: TrackingGapReason.fromName(json['reason'] as String?),
      );
}

class RouteBounds {
  const RouteBounds({
    required this.southWest,
    required this.northEast,
  });

  final LatLng southWest;
  final LatLng northEast;

  static RouteBounds? fromJson(Object? json) {
    if (json is! Map) {
      return null;
    }

    json = _readObject(json);

    return RouteBounds(
      southWest: LatLng(
        _readDouble(json['minLatitude']),
        _readDouble(json['minLongitude']),
      ),
      northEast: LatLng(
        _readDouble(json['maxLatitude']),
        _readDouble(json['maxLongitude']),
      ),
    );
  }
}

/// The authoritative figures for a journey.
///
/// These replace the running total on the summary. Every nullable field is absent because the
/// answer is unknown rather than zero: no reported speed is not the same as standing still.
class JourneyStatistics {
  const JourneyStatistics({
    required this.distanceMeters,
    required this.recordedDuration,
    required this.observedDuration,
    required this.closedGapDuration,
    required this.segmentCount,
    required this.acceptedPointCount,
    required this.excludedPointCount,
    required this.openGapCount,
    required this.averageSpeedMetersPerSecond,
    required this.maxReportedSpeedMetersPerSecond,
    required this.bounds,
  });

  final double distanceMeters;

  /// Time actually spent recording: the sum of the segments, with every gap excluded.
  final Duration recordedDuration;

  /// The span from the start to the last thing observed.
  final Duration observedDuration;

  /// The total length of the gaps whose end is known. Open gaps are counted, not measured.
  final Duration closedGapDuration;

  final int segmentCount;
  final int acceptedPointCount;

  /// Fixes the device recorded but judged unusable for geometry. They are stored and counted, so
  /// a sparse route can be explained rather than looking like lost data.
  final int excludedPointCount;

  final int openGapCount;
  final double? averageSpeedMetersPerSecond;
  final double? maxReportedSpeedMetersPerSecond;
  final RouteBounds? bounds;

  static JourneyStatistics fromJson(Map<String, dynamic> json) => JourneyStatistics(
        distanceMeters: _readDouble(json['distanceMeters']),
        recordedDuration: Duration(
          milliseconds: (_readDouble(json['recordedDurationSeconds']) * 1000).round(),
        ),
        observedDuration: Duration(
          milliseconds: (_readDouble(json['observedDurationSeconds']) * 1000).round(),
        ),
        closedGapDuration: Duration(
          milliseconds: (_readDouble(json['closedGapDurationSeconds']) * 1000).round(),
        ),
        segmentCount: _readInt(json['segmentCount']),
        acceptedPointCount: _readInt(json['acceptedPointCount']),
        excludedPointCount: _readInt(json['excludedPointCount']),
        openGapCount: _readInt(json['openGapCount']),
        averageSpeedMetersPerSecond:
            _readNullableDouble(json['averageSpeedMetersPerSecond']),
        maxReportedSpeedMetersPerSecond:
            _readNullableDouble(json['maxReportedSpeedMetersPerSecond']),
        bounds: RouteBounds.fromJson(json['bounds']),
      );
}

/// A journey as a map can draw it.
class JourneyRoute {
  const JourneyRoute({
    required this.clientJourneyId,
    required this.state,
    required this.profileName,
    required this.startedAt,
    required this.endedAt,
    required this.simplifyToleranceMeters,
    required this.segments,
    required this.gaps,
    required this.statistics,
  });

  final String clientJourneyId;
  final JourneyState state;
  final String profileName;
  final DateTime startedAt;
  final DateTime? endedAt;

  /// The tolerance the server actually applied, which is null when the full geometry was sent.
  final double? simplifyToleranceMeters;

  final List<RouteSegment> segments;
  final List<RouteGap> gaps;
  final JourneyStatistics statistics;

  bool get hasGeometry => segments.any((segment) => segment.points.isNotEmpty);

  /// True when the drawn geometry is a thinned version of what was recorded.
  bool get isThinned => simplifyToleranceMeters != null;

  static JourneyRoute fromJson(Map<String, dynamic> json) => JourneyRoute(
        clientJourneyId: json['clientJourneyId'] as String? ?? '',
        state: JourneyState.parse(json['state']),
        profileName: json['profileName'] as String? ?? 'unknown',
        startedAt: _readTime(json['startedAt'], DateTime.now().toUtc()),
        endedAt: _readNullableTime(json['endedAt']),
        simplifyToleranceMeters: _readNullableDouble(json['simplifyToleranceMeters']),
        segments: [
          for (final segment in _readObjectList(json['segments']))
            RouteSegment.fromJson(segment),
        ],
        gaps: [
          for (final gap in _readObjectList(json['gaps'])) RouteGap.fromJson(gap),
        ],
        statistics: JourneyStatistics.fromJson(_readObject(json['statistics'])),
      );
}
