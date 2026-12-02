import 'package:dio/dio.dart';
import 'package:drift/native.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:moment_path/core/network/api_failure.dart';
import 'package:moment_path/data/local/app_database.dart';
import 'package:moment_path/features/tracking/data/journey_api.dart';
import 'package:moment_path/features/tracking/data/tracking_dao.dart';
import 'package:moment_path/features/tracking/data/tracking_payloads.dart';
import 'package:moment_path/features/tracking/data/tracking_sync_handlers.dart';
import 'package:moment_path/features/tracking/domain/location_fix.dart';
import 'package:moment_path/services/sync/outbox_worker.dart';

/// A journey API whose answers the test chooses.
class FakeJourneyApi extends JourneyApi {
  FakeJourneyApi() : super(Dio());

  ApiFailure? failure;
  AppendTrackingDataResult appendResult = const AppendTrackingDataResult(
    pointsStored: 0,
    pointsDuplicate: 0,
    pointsRejected: [],
    gapsStored: 0,
    gapsUpdated: 0,
  );

  final List<String> calls = [];

  void _maybeThrow(String call) {
    calls.add(call);

    final toThrow = failure;

    if (toThrow != null) {
      throw toThrow;
    }
  }

  @override
  Future<void> startJourney({
    required String clientJourneyId,
    required String profileName,
    required DateTime startedAt,
  }) async {
    _maybeThrow('start:$clientJourneyId');
  }

  @override
  Future<AppendTrackingDataResult> appendTrackingData({
    required String clientJourneyId,
    required List<Map<String, dynamic>> points,
    required List<Map<String, dynamic>> gaps,
  }) async {
    _maybeThrow('append:$clientJourneyId:${points.length}:${gaps.length}');

    return appendResult;
  }

  @override
  Future<void> pauseJourney(String clientJourneyId) async {
    _maybeThrow('pause:$clientJourneyId');
  }

  @override
  Future<void> resumeJourney(String clientJourneyId) async {
    _maybeThrow('resume:$clientJourneyId');
  }

  @override
  Future<void> completeJourney({
    required String clientJourneyId,
    required DateTime endedAt,
  }) async {
    _maybeThrow('complete:$clientJourneyId');
  }
}

ApiFailure failureOf(ApiFailureKind kind, {String code = 'code'}) =>
    ApiFailure(kind: kind, code: code, message: 'test');

/// Tests the decision each handler makes about whether retrying can help.
///
/// This is where a wrong answer costs a user their data: treat a network outage as permanent and
/// a journey is abandoned; treat a rejected payload as temporary and the queue retries it for a
/// day and then gives up anyway, having told the user nothing useful in the meantime.
void main() {
  late AppDatabase database;
  late TrackingDao tracking;
  late FakeJourneyApi api;

  setUp(() {
    database = AppDatabase(NativeDatabase.memory());
    tracking = TrackingDao(database);
    api = FakeJourneyApi();
  });

  tearDown(() async {
    await database.close();
  });

  group('handler registration', () {
    test('there is exactly one handler for every tracking operation', () async {
      // A missing handler is not a crash: the worker marks the entry terminal, so the data
      // would quietly stop syncing. Worth asserting rather than trusting.
      final handlers = trackingOutboxHandlers(api, tracking);
      final types = handlers.map((handler) => handler.operationType).toList();

      expect(types..sort(), equals([...TrackingOperations.all]..sort()));
      expect(types.toSet().length, types.length);
    });
  });

  group('retryability', () {
    Future<OutboxOperationFailure> capture(
      OutboxHandler handler,
      Map<String, dynamic> payload,
    ) async {
      try {
        await handler.handle(payload);
      } on OutboxOperationFailure catch (failure) {
        return failure;
      }

      fail('Expected the handler to report a failure.');
    }

    final startPayload = TrackingPayloads.journeyStart(
      clientJourneyId: 'j1',
      profileName: 'balanced',
      startedAt: DateTime.utc(2026, 11, 26, 9),
    );

    test('a connection problem is temporary', () async {
      for (final kind in [
        ApiFailureKind.network,
        ApiFailureKind.timeout,
        ApiFailureKind.server,
        ApiFailureKind.rateLimited,
      ]) {
        api.failure = failureOf(kind);

        final failure = await capture(StartJourneyHandler(api), startPayload);

        expect(failure.retryable, isTrue, reason: 'for ${kind.name}');
      }
    });

    test('a lapsed session is temporary, so the journey is not thrown away', () async {
      // Signing in again makes this work. Discarding a recorded journey because a token
      // expired would be the worst possible response.
      api.failure = failureOf(ApiFailureKind.unauthenticated);

      expect((await capture(StartJourneyHandler(api), startPayload)).retryable, isTrue);
    });

    test('an unconfigured base URL is temporary', () async {
      // The developer settings screen can fix this, so the data waits.
      api.failure = failureOf(ApiFailureKind.notConfigured);

      expect((await capture(StartJourneyHandler(api), startPayload)).retryable, isTrue);
    });

    test('a refused or malformed request is permanent', () async {
      for (final kind in [
        ApiFailureKind.validation,
        ApiFailureKind.forbidden,
        ApiFailureKind.notFound,
        ApiFailureKind.unexpectedResponse,
      ]) {
        api.failure = failureOf(kind);

        final failure = await capture(StartJourneyHandler(api), startPayload);

        expect(failure.retryable, isFalse, reason: 'for ${kind.name}');
      }
    });

    test('a conflict is temporary for a batch and permanent for a state change', () async {
      // On a batch, a conflict means two writes raced on the idempotency index and the retry
      // counts the rows as duplicates. On a pause, it means the journey is already stopped,
      // which no retry can undo.
      api.failure = failureOf(ApiFailureKind.conflict, code: 'conflict');

      final batch = await capture(
        AppendTrackingDataHandler(api, tracking),
        TrackingPayloads.trackingBatch(clientJourneyId: 'j1', fixes: [], gaps: []),
      );

      expect(batch.retryable, isTrue);

      final pause = await capture(
        JourneyStateHandler(api, isPause: true),
        TrackingPayloads.journeyState(clientJourneyId: 'j1'),
      );

      expect(pause.retryable, isFalse);
    });

    test('a payload missing its journey identifier is permanent', () async {
      expect(
        (await capture(StartJourneyHandler(api), const {})).code,
        'client_malformed_payload',
      );
    });

    test('a payload with an unparseable timestamp is permanent', () async {
      final failure = await capture(CompleteJourneyHandler(api), {
        'clientJourneyId': 'j1',
        'endedAt': 'the day before yesterday',
      });

      expect(failure.code, 'client_malformed_payload');
      expect(failure.retryable, isFalse);
    });
  });

  group('server rejections', () {
    test('are recorded against the fixes without failing the batch', () async {
      // The batch succeeded, so the queue entry is done. These fixes simply never reached the
      // server, and recording that is what lets the user be told instead of assuming.
      await tracking.startJourney(
        clientJourneyId: 'j1',
        profileName: 'balanced',
        startedAt: DateTime.utc(2026, 11, 26, 9),
      );

      await tracking.recordFix(
        clientJourneyId: 'j1',
        clientPointId: 'p1',
        fix: LocationFix(
          recordedAt: DateTime.utc(2026, 11, 26, 9),
          latitude: 23.8103,
          longitude: 90.4125,
          accuracyMeters: 8,
        ),
        exclusionReason: null,
      );

      api.appendResult = const AppendTrackingDataResult(
        pointsStored: 0,
        pointsDuplicate: 0,
        pointsRejected: [
          RejectedPoint(clientPointId: 'p1', reason: 'outsideJourneyWindow'),
        ],
        gapsStored: 0,
        gapsUpdated: 0,
      );

      await AppendTrackingDataHandler(api, tracking).handle(
        TrackingPayloads.trackingBatch(clientJourneyId: 'j1', fixes: [], gaps: []),
      );

      expect(await tracking.serverRejectedFixCount('j1'), 1);

      final stored = (await tracking.fixesForJourney('j1')).single;

      expect(stored.serverRejectionReason, 'outsideJourneyWindow');
      expect(stored.latitude, 23.8103, reason: 'the fix itself must not be altered');
    });
  });

  group('payload forwarding', () {
    test('points and gaps are sent exactly as they were queued', () async {
      // The queued payload is what gets retried. Rebuilding it at send time would change its
      // contents between attempts, and two bodies under one idempotency key is the one thing
      // idempotency cannot survive.
      await AppendTrackingDataHandler(api, tracking).handle({
        'clientJourneyId': 'j1',
        'points': [
          {'clientPointId': 'p1'},
          {'clientPointId': 'p2'},
        ],
        'gaps': [
          {'clientGapId': 'g1'},
        ],
      });

      expect(api.calls.single, 'append:j1:2:1');
    });

    test('a batch with neither points nor gaps is still a valid request', () async {
      await AppendTrackingDataHandler(api, tracking).handle({'clientJourneyId': 'j1'});

      expect(api.calls.single, 'append:j1:0:0');
    });

    test('pause and resume reach different endpoints', () async {
      final payload = TrackingPayloads.journeyState(clientJourneyId: 'j1');

      await JourneyStateHandler(api, isPause: true).handle(payload);
      await JourneyStateHandler(api, isPause: false).handle(payload);

      expect(api.calls, ['pause:j1', 'resume:j1']);
    });
  });
}
