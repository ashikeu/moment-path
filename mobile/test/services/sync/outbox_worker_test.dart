import 'package:drift/native.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:moment_path/data/local/app_database.dart';
import 'package:moment_path/data/local/dao/outbox_dao.dart';
import 'package:moment_path/services/sync/outbox_worker.dart';

/// A handler whose outcome the test chooses.
class ScriptedHandler implements OutboxHandler {
  ScriptedHandler(this.operationType, {this.outcomes = const []});

  @override
  final String operationType;

  /// One entry per call. Null means success; a failure is thrown as given.
  final List<OutboxOperationFailure?> outcomes;

  final List<Map<String, dynamic>> received = [];

  int _calls = 0;

  @override
  Future<void> handle(Map<String, dynamic> payload) async {
    received.add(payload);

    final outcome = _calls < outcomes.length ? outcomes[_calls] : null;
    _calls++;

    if (outcome != null) {
      throw outcome;
    }
  }
}

/// Tests for the shared outbox worker.
///
/// Two properties matter most, and both are about failure rather than success. Operations on one
/// journey are causally ordered, so a run must not step past an entry it will retry. And an
/// entry that has been given up on must not freeze the queue forever.
void main() {
  late AppDatabase database;
  late OutboxDao dao;

  var now = DateTime.utc(2026, 11, 26, 9);

  setUp(() {
    now = DateTime.utc(2026, 11, 26, 9);
    database = AppDatabase(NativeDatabase.memory());
    dao = OutboxDao(database);
  });

  tearDown(() async {
    await database.close();
  });

  Future<int> enqueue(String type, {String? key, String payload = '{"a":1}'}) {
    return dao.enqueue(
      idempotencyKey: key ?? '$type-${DateTime.now().microsecondsSinceEpoch}-${_counter++}',
      operationType: type,
      payload: payload,
      now: now,
    );
  }

  OutboxWorker worker(List<OutboxHandler> handlers) =>
      OutboxWorker(dao, handlers: handlers, clock: () => now);

  group('successful delivery', () {
    test('sends due entries and removes them', () async {
      final handler = ScriptedHandler('alpha');

      await enqueue('alpha');
      await enqueue('alpha');

      final summary = await worker([handler]).drain();

      expect(summary.succeeded, 2);
      expect(summary.terminal, 0);
      expect(handler.received.length, 2);

      // Only confirmed work is deleted.
      expect(await database.select(database.outboxEntries).get(), isEmpty);
    });

    test('passes the decoded payload through', () async {
      final handler = ScriptedHandler('alpha');

      await enqueue('alpha', payload: '{"clientJourneyId":"j1","points":[]}');

      await worker([handler]).drain();

      expect(handler.received.single['clientJourneyId'], 'j1');
    });

    test('leaves an entry that is not due yet alone', () async {
      final handler = ScriptedHandler('alpha');

      final id = await enqueue('alpha');

      await dao.claim(id);
      await dao.markFailed(id: id, errorCode: 'server_down', now: now);

      final summary = await worker([handler]).drain();

      expect(summary.attempted, 0);
      expect(handler.received, isEmpty);

      // Once the backoff has elapsed it is sent.
      now = now.add(const Duration(minutes: 5));

      expect((await worker([handler]).drain()).succeeded, 1);
    });
  });

  group('ordering', () {
    test('halts at a retryable failure instead of sending what follows', () async {
      // Sending the later entry would tell the server a journey stopped before it heard that
      // it started.
      final first = ScriptedHandler(
        'start',
        outcomes: [
          const OutboxOperationFailure(code: 'client_network_unreachable', retryable: true),
        ],
      );

      final second = ScriptedHandler('complete');

      await enqueue('start');
      await enqueue('complete');

      final summary = await worker([first, second]).drain();

      expect(summary.haltedEarly, isTrue);
      expect(summary.retryable, 1);
      expect(summary.succeeded, 0);
      expect(second.received, isEmpty);
    });

    test('resumes from the failed entry on the next run', () async {
      final handler = ScriptedHandler(
        'alpha',
        outcomes: [
          const OutboxOperationFailure(code: 'client_timeout', retryable: true),
        ],
      );

      await enqueue('alpha', key: 'first');
      await enqueue('alpha', key: 'second');

      await worker([handler]).drain();

      now = now.add(const Duration(minutes: 5));

      final summary = await worker([handler]).drain();

      expect(summary.succeeded, 2);
      expect(handler.received.length, 3);
    });

    test('steps over an entry it has given up on', () async {
      // An entry that will never succeed must not freeze the queue. This is exactly why the
      // server allows a bounded window for points that arrive after a journey was stopped.
      final blocked = ScriptedHandler(
        'blocked',
        outcomes: [
          const OutboxOperationFailure(code: 'validation_failed', retryable: false),
        ],
      );

      final following = ScriptedHandler('following');

      await enqueue('blocked');
      await enqueue('following');

      final summary = await worker([blocked, following]).drain();

      expect(summary.terminal, 1);
      expect(summary.succeeded, 1);
      expect(summary.haltedEarly, isFalse);
      expect(following.received.length, 1);
    });
  });

  group('giving up', () {
    test('a permanent failure is kept, never deleted', () async {
      final handler = ScriptedHandler(
        'alpha',
        outcomes: [
          const OutboxOperationFailure(code: 'validation_failed', retryable: false),
        ],
      );

      await enqueue('alpha');

      await worker([handler]).drain();

      final entry = (await database.select(database.outboxEntries).get()).single;

      expect(entry.status, OutboxStatus.terminal);
      expect(entry.lastErrorCode, 'validation_failed');
    });

    test('retrying stops after the attempt limit', () async {
      final handler = ScriptedHandler(
        'alpha',
        outcomes: List.filled(
          OutboxDao.maxAttempts + 2,
          const OutboxOperationFailure(code: 'client_timeout', retryable: true),
        ),
      );

      await enqueue('alpha');

      for (var attempt = 0; attempt < OutboxDao.maxAttempts + 1; attempt++) {
        await worker([handler]).drain();
        now = now.add(const Duration(hours: 12));
      }

      final entry = (await database.select(database.outboxEntries).get()).single;

      expect(entry.status, OutboxStatus.terminal);
      expect(entry.attemptCount, OutboxDao.maxAttempts);
    });

    test('an operation this build cannot send is kept rather than discarded', () async {
      // A payload a future version may understand. The row stays, so the data is not lost
      // because an older build met a newer queue.
      await enqueue('from_the_future');

      final summary = await worker([ScriptedHandler('alpha')]).drain();

      expect(summary.terminal, 1);

      final entry = (await database.select(database.outboxEntries).get()).single;

      expect(entry.status, OutboxStatus.terminal);
      expect(entry.lastErrorCode, 'client_unknown_operation');
    });

    test('an unreadable payload is terminal, not retried forever', () async {
      await enqueue('alpha', payload: 'not json at all');

      final summary = await worker([ScriptedHandler('alpha')]).drain();

      expect(summary.terminal, 1);

      expect(
        (await database.select(database.outboxEntries).get()).single.lastErrorCode,
        'client_malformed_payload',
      );
    });

    test('a payload that is valid JSON but not an object is terminal', () async {
      await enqueue('alpha', payload: '[1,2,3]');

      expect((await worker([ScriptedHandler('alpha')]).drain()).terminal, 1);
    });
  });

  group('crash recovery', () {
    test('an entry left in flight by a killed process is retried', () async {
      // Without this the entry stays claimed and is invisible to every later run.
      final id = await enqueue('alpha');

      await dao.claim(id);

      now = now.add(const Duration(minutes: 30));

      final handler = ScriptedHandler('alpha');
      final summary = await worker([handler]).drain();

      expect(summary.succeeded, 1);
      expect(handler.received.length, 1);
    });
  });

  group('concurrency', () {
    test('a second run does not interleave with the first', () async {
      // Two runs interleaving would break the ordering guarantee even though each individual
      // entry is claimed exactly once.
      final handler = ScriptedHandler('alpha');

      await enqueue('alpha');

      final subject = worker([handler]);

      final results = await Future.wait([subject.drain(), subject.drain()]);

      final totalSent = results.fold<int>(0, (sum, result) => sum + result.succeeded);

      expect(totalSent, 1);
      expect(handler.received.length, 1);
    });
  });
}

int _counter = 0;
