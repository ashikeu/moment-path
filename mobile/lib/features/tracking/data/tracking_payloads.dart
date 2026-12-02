import '../../../data/local/app_database.dart';

/// The operation types this feature puts in the shared outbox.
///
/// Strings rather than an enum because they are persisted in the database and read back by a
/// possibly newer build. An enum value renamed in Dart would stop matching rows already queued
/// on a user's device; a string constant cannot.
abstract final class TrackingOperations {
  static const String journeyStart = 'journey_start';
  static const String journeyPoints = 'journey_points';
  static const String journeyPause = 'journey_pause';
  static const String journeyResume = 'journey_resume';
  static const String journeyComplete = 'journey_complete';

  static const List<String> all = [
    journeyStart,
    journeyPoints,
    journeyPause,
    journeyResume,
    journeyComplete,
  ];
}

/// Builds the wire payloads for queued tracking operations.
///
/// The queued payload is the request body, built once at enqueue time rather than re-derived
/// when the batch is finally sent. That matters because the two can be hours apart: re-reading
/// the database at send time would quietly include fixes recorded after the batch was formed,
/// and a retry would then send a different batch under the same idempotency key.
abstract final class TrackingPayloads {
  static Map<String, dynamic> journeyStart({
    required String clientJourneyId,
    required String profileName,
    required DateTime startedAt,
  }) =>
      {
        'clientJourneyId': clientJourneyId,
        'profileName': profileName,
        'startedAt': startedAt.toUtc().toIso8601String(),
      };

  static Map<String, dynamic> journeyState({required String clientJourneyId}) => {
        'clientJourneyId': clientJourneyId,
      };

  static Map<String, dynamic> journeyComplete({
    required String clientJourneyId,
    required DateTime endedAt,
  }) =>
      {
        'clientJourneyId': clientJourneyId,
        'endedAt': endedAt.toUtc().toIso8601String(),
      };

  static Map<String, dynamic> trackingBatch({
    required String clientJourneyId,
    required List<LocationFixe> fixes,
    required List<TrackingGap> gaps,
  }) =>
      {
        'clientJourneyId': clientJourneyId,
        'points': [for (final fix in fixes) locationPoint(fix)],
        'gaps': [for (final gap in gaps) trackingGap(gap)],
      };

  /// One fix, in the shape the API expects.
  ///
  /// Null optional fields are omitted rather than sent as nulls, so the request carries only
  /// what the platform actually reported. A heading of null and a heading of zero mean very
  /// different things, and the wire format keeps them distinct.
  static Map<String, dynamic> locationPoint(LocationFixe fix) => {
        'clientPointId': fix.clientPointId,
        'recordedAt': fix.recordedAt.toUtc().toIso8601String(),
        'latitude': fix.latitude,
        'longitude': fix.longitude,
        'accuracyMeters': fix.accuracyMeters,
        if (fix.altitudeMeters != null) 'altitudeMeters': fix.altitudeMeters,
        if (fix.speedMetersPerSecond != null)
          'speedMetersPerSecond': fix.speedMetersPerSecond,
        if (fix.headingDegrees != null) 'headingDegrees': fix.headingDegrees,
        'isMocked': fix.isMocked,
        if (fix.exclusionReason != null) 'exclusionReason': fix.exclusionReason!.name,
      };

  /// One gap. An absent end is sent as an absent field, which is how the API represents a gap
  /// that is still open.
  static Map<String, dynamic> trackingGap(TrackingGap gap) => {
        'clientGapId': gap.clientGapId,
        'startedAt': gap.startedAt.toUtc().toIso8601String(),
        if (gap.endedAt != null) 'endedAt': gap.endedAt!.toUtc().toIso8601String(),
        'reason': gap.reason.name,
      };

  /// Reads the fix and gap identifiers out of a queued batch.
  ///
  /// Used when a batch is re-formed or reported on, so that the identifiers come from the
  /// payload that was actually queued rather than from a fresh database read.
  static List<String> pointIdsIn(Map<String, dynamic> payload) {
    final points = payload['points'];

    if (points is! List) {
      return const [];
    }

    return [
      for (final point in points)
        if (point is Map && point['clientPointId'] is String)
          point['clientPointId'] as String,
    ];
  }
}
