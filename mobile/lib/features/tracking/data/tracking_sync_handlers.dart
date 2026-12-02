import '../../../core/network/api_failure.dart';
import '../../../services/sync/outbox_worker.dart';
import 'journey_api.dart';
import 'tracking_dao.dart';
import 'tracking_payloads.dart';

/// Turns an [ApiFailure] into an outbox outcome.
///
/// The decision is "can sending this again ever work", and it is made here rather than inside
/// the worker because it depends on what the operation means. Everything that is a property of
/// the connection or the server's health is retryable; everything that is a property of the
/// request itself is not, and is reported to the user instead of being retried for a day.
OutboxOperationFailure _asOutboxFailure(
  ApiFailure failure, {
  bool treatConflictAsRetryable = false,
}) {
  final retryable = switch (failure.kind) {
    // The tunnel is down, the server is unwell, or the device has no network. All temporary.
    ApiFailureKind.network ||
    ApiFailureKind.timeout ||
    ApiFailureKind.server ||
    ApiFailureKind.rateLimited =>
      true,

    // No base URL on this device yet, which the developer settings screen can fix. The data
    // waits rather than being thrown away.
    ApiFailureKind.notConfigured => true,

    // The session has lapsed. Signing in again makes this work, so the queue holds the data
    // instead of discarding a journey because a token expired.
    ApiFailureKind.unauthenticated => true,

    ApiFailureKind.conflict => treatConflictAsRetryable,

    // The request itself is wrong, refused, or answered by something that is not the API.
    // Retrying an unchanged request cannot change any of those.
    ApiFailureKind.validation ||
    ApiFailureKind.forbidden ||
    ApiFailureKind.notFound ||
    ApiFailureKind.unexpectedResponse =>
      false,
  };

  return OutboxOperationFailure(
    code: failure.code,
    retryable: retryable,
    message: failure.message,
  );
}

String _requireString(Map<String, dynamic> payload, String key) {
  final value = payload[key];

  if (value is! String || value.isEmpty) {
    // Malformed beyond repair: the worker marks it terminal rather than retrying forever.
    throw const OutboxOperationFailure(
      code: 'client_malformed_payload',
      retryable: false,
    );
  }

  return value;
}

DateTime _requireTime(Map<String, dynamic> payload, String key) {
  final parsed = DateTime.tryParse(_requireString(payload, key));

  if (parsed == null) {
    throw const OutboxOperationFailure(
      code: 'client_malformed_payload',
      retryable: false,
    );
  }

  return parsed;
}

class StartJourneyHandler implements OutboxHandler {
  StartJourneyHandler(this._api);

  final JourneyApi _api;

  @override
  String get operationType => TrackingOperations.journeyStart;

  @override
  Future<void> handle(Map<String, dynamic> payload) async {
    try {
      await _api.startJourney(
        clientJourneyId: _requireString(payload, 'clientJourneyId'),
        profileName: _requireString(payload, 'profileName'),
        startedAt: _requireTime(payload, 'startedAt'),
      );
    } on ApiFailure catch (failure) {
      throw _asOutboxFailure(failure);
    }
  }
}

/// Sends one batch of fixes and gaps, and records what the server refused.
class AppendTrackingDataHandler implements OutboxHandler {
  AppendTrackingDataHandler(this._api, this._dao);

  final JourneyApi _api;
  final TrackingDao _dao;

  @override
  String get operationType => TrackingOperations.journeyPoints;

  @override
  Future<void> handle(Map<String, dynamic> payload) async {
    final clientJourneyId = _requireString(payload, 'clientJourneyId');

    final points = _readObjects(payload, 'points');
    final gaps = _readObjects(payload, 'gaps');

    try {
      final result = await _api.appendTrackingData(
        clientJourneyId: clientJourneyId,
        points: points,
        gaps: gaps,
      );

      if (result.pointsRejected.isNotEmpty) {
        // The batch succeeded, so the entry is done; these fixes simply never reached the
        // server. Recording that is what allows the user to be told, rather than leaving them
        // to assume the whole journey synchronised.
        await _dao.markFixesRejectedByServer({
          for (final rejected in result.pointsRejected)
            rejected.clientPointId: rejected.reason,
        });
      }
    } on ApiFailure catch (failure) {
      // A 409 on a batch means two writes raced on the idempotency index, and the retry sees
      // the rows and counts them as duplicates. This is the one operation where a conflict is
      // worth repeating.
      throw _asOutboxFailure(failure, treatConflictAsRetryable: true);
    }
  }

  static List<Map<String, dynamic>> _readObjects(
    Map<String, dynamic> payload,
    String key,
  ) {
    final value = payload[key];

    if (value is! List) {
      return const [];
    }

    return [
      for (final entry in value)
        if (entry is Map) Map<String, dynamic>.from(entry),
    ];
  }
}

/// Sends a pause or a resume.
///
/// A conflict here means the journey is already stopped, which no retry can undo, so it is
/// terminal. The pause interval itself is not lost by that: it is recorded as a tracking gap
/// and travels with the points.
class JourneyStateHandler implements OutboxHandler {
  JourneyStateHandler(this._api, {required this.isPause});

  final JourneyApi _api;
  final bool isPause;

  @override
  String get operationType =>
      isPause ? TrackingOperations.journeyPause : TrackingOperations.journeyResume;

  @override
  Future<void> handle(Map<String, dynamic> payload) async {
    final clientJourneyId = _requireString(payload, 'clientJourneyId');

    try {
      if (isPause) {
        await _api.pauseJourney(clientJourneyId);
      } else {
        await _api.resumeJourney(clientJourneyId);
      }
    } on ApiFailure catch (failure) {
      throw _asOutboxFailure(failure);
    }
  }
}

class CompleteJourneyHandler implements OutboxHandler {
  CompleteJourneyHandler(this._api);

  final JourneyApi _api;

  @override
  String get operationType => TrackingOperations.journeyComplete;

  @override
  Future<void> handle(Map<String, dynamic> payload) async {
    try {
      await _api.completeJourney(
        clientJourneyId: _requireString(payload, 'clientJourneyId'),
        endedAt: _requireTime(payload, 'endedAt'),
      );
    } on ApiFailure catch (failure) {
      throw _asOutboxFailure(failure);
    }
  }
}

/// Every tracking handler, in one place so that registration cannot miss one.
List<OutboxHandler> trackingOutboxHandlers(JourneyApi api, TrackingDao dao) => [
      StartJourneyHandler(api),
      AppendTrackingDataHandler(api, dao),
      JourneyStateHandler(api, isPause: true),
      JourneyStateHandler(api, isPause: false),
      CompleteJourneyHandler(api),
    ];
