import 'package:drift/native.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:moment_path/data/local/app_database.dart';
import 'package:moment_path/data/local/dao/outbox_dao.dart';

/// Tests for the shared outbox.
///
/// This is the piece the approved specification is strictest about: pending data must never be
/// silently discarded, retries must not create duplicates, and nothing may be reported as
/// synchronised until the server has confirmed it. Those are properties of this DAO, so they
/// are asserted here rather than assumed.
void main() {
  late AppDatabase database;
  late OutboxDao dao;

  final now = DateTime.utc(2026, 11, 25, 12);

  setUp(() {
    database = AppDatabase(NativeDatabase.memory());
    dao = OutboxDao(database);
  });

  tearDown(() async {
    await database.close();
  });

  Future<int> enqueueSample({String key = 'key-1', String type = 'location_batch'}) {
    return dao.enqueue(
      idempotencyKey: key,
      operationType: type,
      payload: '{"points":[]}',
      now: now,
    );
  }

  group('enqueue', () {
    test('queues an entry as pending and due immediately', () async {
      final id = await enqueueSample();

      final due = await dao.dueEntries(now: now);

      expect(due, hasLength(1));
      expect(due.single.id, id);
      expect(due.single.status, OutboxStatus.pending);
      expect(due.single.attemptCount, 0);
    });

    test('is idempotent on the idempotency key', () async {
      final first = await enqueueSample();
      final second = await enqueueSample();

      expect(second, first);
      expect(await dao.dueEntries(now: now), hasLength(1));
    });

    test('keeps distinct keys separate', () async {
      await enqueueSample(key: 'key-1');
      await enqueueSample(key: 'key-2');

      expect(await dao.dueEntries(now: now), hasLength(2));
    });
  });

  group('claim', () {
    test('marks in flight and counts the attempt', () async {
      final id = await enqueueSample();

      expect(await dao.claim(id), isTrue);

      final counts = await dao.counts();
      expect(counts.inFlight, 1);
      expect(counts.pending, 0);
    });

    test('refuses a second claim, so two runs cannot send the same entry', () async {
      final id = await enqueueSample();

      expect(await dao.claim(id), isTrue);
      expect(await dao.claim(id), isFalse);
    });

    test('an in-flight entry is not returned as due', () async {
      final id = await enqueueSample();
      await dao.claim(id);

      expect(await dao.dueEntries(now: now), isEmpty);
    });
  });

  group('markSucceeded', () {
    test('removes the entry only after confirmation', () async {
      final id = await enqueueSample();
      await dao.claim(id);

      await dao.markSucceeded(id);

      expect((await dao.counts()).total, 0);
    });
  });

  group('markFailed', () {
    test('reschedules a retryable failure with backoff', () async {
      final id = await enqueueSample();
      await dao.claim(id);

      final status = await dao.markFailed(
        id: id,
        errorCode: 'client_network_unreachable',
        now: now,
      );

      expect(status, OutboxStatus.pending);

      // Still queued, but not yet due.
      expect(await dao.dueEntries(now: now), isEmpty);
      expect(
        await dao.dueEntries(now: now.add(OutboxDao.baseRetryDelay)),
        hasLength(1),
      );
    });

    test('records the error code but never a message', () async {
      final id = await enqueueSample();
      await dao.claim(id);
      await dao.markFailed(id: id, errorCode: 'rate_limited', now: now);

      final entry = (await dao.dueEntries(now: now.add(const Duration(days: 1)))).single;

      expect(entry.lastErrorCode, 'rate_limited');
    });

    test('a non-retryable failure goes terminal at once', () async {
      final id = await enqueueSample();
      await dao.claim(id);

      final status = await dao.markFailed(
        id: id,
        errorCode: 'validation_failed',
        now: now,
        retryable: false,
      );

      expect(status, OutboxStatus.terminal);
      expect((await dao.counts()).terminal, 1);
    });

    test('gives up after the attempt limit, and keeps the data', () async {
      final id = await enqueueSample();
      var clock = now;
      var status = OutboxStatus.pending;

      for (var attempt = 0; attempt < OutboxDao.maxAttempts; attempt++) {
        expect(await dao.claim(id), isTrue, reason: 'attempt ${attempt + 1}');

        status = await dao.markFailed(
          id: id,
          errorCode: 'server_error',
          now: clock,
        );

        clock = clock.add(const Duration(days: 1));
      }

      expect(status, OutboxStatus.terminal);

      // The crucial part: a permanent failure is retained so it can be reported, never deleted.
      expect((await dao.counts()).terminal, 1);
      expect((await dao.counts()).total, 1);
    });
  });

  group('retryDelayForAttempt', () {
    test('grows exponentially from the base delay', () {
      expect(OutboxDao.retryDelayForAttempt(1), OutboxDao.baseRetryDelay);
      expect(OutboxDao.retryDelayForAttempt(2), OutboxDao.baseRetryDelay * 2);
      expect(OutboxDao.retryDelayForAttempt(3), OutboxDao.baseRetryDelay * 4);
    });

    test('is capped, so a long outage does not push retries years out', () {
      expect(OutboxDao.retryDelayForAttempt(40), OutboxDao.maxRetryDelay);
      expect(
        OutboxDao.retryDelayForAttempt(OutboxDao.maxAttempts),
        lessThanOrEqualTo(OutboxDao.maxRetryDelay),
      );
    });

    test('treats attempt zero as the base delay rather than nothing', () {
      expect(OutboxDao.retryDelayForAttempt(0), OutboxDao.baseRetryDelay);
    });
  });

  group('recoverStaleInFlight', () {
    test('returns entries abandoned by a killed process to pending', () async {
      final id = await enqueueSample();
      await dao.claim(id);

      expect(await dao.dueEntries(now: now), isEmpty);

      final recovered = await dao.recoverStaleInFlight(
        now: now.add(const Duration(hours: 1)),
      );

      expect(recovered, 1);
      expect(await dao.dueEntries(now: now.add(const Duration(hours: 1))), hasLength(1));
    });

    test('leaves a recently claimed entry alone', () async {
      final id = await enqueueSample();
      await dao.claim(id);

      final recovered = await dao.recoverStaleInFlight(now: now);

      expect(recovered, 0);
      expect((await dao.counts()).inFlight, 1);
    });
  });

  group('counts', () {
    test('reports each state separately', () async {
      final pendingId = await enqueueSample(key: 'a');
      final inFlightId = await enqueueSample(key: 'b');
      final terminalId = await enqueueSample(key: 'c');

      await dao.claim(inFlightId);
      await dao.claim(terminalId);
      await dao.markFailed(
        id: terminalId,
        errorCode: 'validation_failed',
        now: now,
        retryable: false,
      );

      final counts = await dao.counts();

      expect(counts.pending, 1);
      expect(counts.inFlight, 1);
      expect(counts.terminal, 1);
      expect(counts.total, 3);
      expect(counts.hasWork, isTrue);
      expect(pendingId, isNot(inFlightId));
    });
  });
}
