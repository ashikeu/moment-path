import 'package:drift/drift.dart';

import '../app_database.dart';

class OutboxCounts {
  const OutboxCounts({
    required this.pending,
    required this.inFlight,
    required this.terminal,
  });

  final int pending;
  final int inFlight;
  final int terminal;

  int get total => pending + inFlight + terminal;

  bool get hasWork => pending > 0 || inFlight > 0;
}

/// Data access for the shared outbox.
///
/// All time is passed in rather than read from the clock inside, so the backoff schedule is
/// deterministic and testable instead of depending on when the test happened to run.
class OutboxDao {
  OutboxDao(this._db);

  final AppDatabase _db;

  /// Attempts before an entry is given up on. Chosen so that with the schedule below an entry
  /// keeps retrying for roughly a day before being surfaced as a permanent failure.
  static const int maxAttempts = 8;

  static const Duration baseRetryDelay = Duration(seconds: 30);
  static const Duration maxRetryDelay = Duration(hours: 6);

  /// Exponential backoff, capped. Deliberately without jitter so that tests can assert exact
  /// values; jitter belongs with the real sync worker, where concurrent clients actually matter.
  static Duration retryDelayForAttempt(int attemptCount) {
    if (attemptCount <= 1) {
      return baseRetryDelay;
    }

    final exponent = attemptCount - 1;

    // Guard against overflow before shifting.
    if (exponent >= 32) {
      return maxRetryDelay;
    }

    final scaled = baseRetryDelay * (1 << exponent);

    return scaled > maxRetryDelay ? maxRetryDelay : scaled;
  }

  /// Queues an operation.
  ///
  /// Idempotent on [idempotencyKey]: enqueuing the same key twice leaves one row. This is what
  /// makes it safe to call from a retry path that cannot tell whether the first call landed.
  /// Returns the row id of the entry that is now queued.
  Future<int> enqueue({
    required String idempotencyKey,
    required String operationType,
    required String payload,
    required DateTime now,
  }) async {
    final existing = await (_db.select(_db.outboxEntries)
          ..where((row) => row.idempotencyKey.equals(idempotencyKey)))
        .getSingleOrNull();

    if (existing != null) {
      return existing.id;
    }

    return _db.into(_db.outboxEntries).insert(
          OutboxEntriesCompanion.insert(
            idempotencyKey: idempotencyKey,
            operationType: operationType,
            payload: payload,
            status: OutboxStatus.pending,
            createdAt: now,
            nextAttemptAt: now,
          ),
        );
  }

  /// Entries that are due to be sent, oldest first.
  Future<List<OutboxEntry>> dueEntries({
    required DateTime now,
    int limit = 25,
  }) {
    return (_db.select(_db.outboxEntries)
          ..where((row) =>
              row.status.equalsValue(OutboxStatus.pending) &
              row.nextAttemptAt.isSmallerOrEqualValue(now))
          ..orderBy([(row) => OrderingTerm.asc(row.createdAt)])
          ..limit(limit))
        .get();
  }

  /// Marks an entry as being sent and counts the attempt.
  ///
  /// Returns false when the entry was not claimable, which happens if another run claimed it
  /// first. Callers must respect that rather than sending anyway.
  Future<bool> claim(int id) {
    // Inside a transaction so that the status check and the attempt increment cannot interleave
    // with another sync run claiming the same entry.
    return _db.transaction(() async {
      final entry = await (_db.select(_db.outboxEntries)..where((row) => row.id.equals(id)))
          .getSingleOrNull();

      if (entry == null || entry.status != OutboxStatus.pending) {
        return false;
      }

      await (_db.update(_db.outboxEntries)..where((row) => row.id.equals(id))).write(
        OutboxEntriesCompanion(
          status: const Value(OutboxStatus.inFlight),
          attemptCount: Value(entry.attemptCount + 1),
        ),
      );

      return true;
    });
  }

  /// Removes an entry after the server has confirmed it. Only confirmed work is deleted.
  Future<void> markSucceeded(int id) {
    return (_db.delete(_db.outboxEntries)..where((row) => row.id.equals(id))).go();
  }

  /// Records a failure, scheduling a retry or giving up.
  ///
  /// Giving up moves the entry to [OutboxStatus.terminal]; it is never deleted, so the user can
  /// be told about it and the data is still there.
  Future<OutboxStatus> markFailed({
    required int id,
    required String errorCode,
    required DateTime now,
    bool retryable = true,
  }) async {
    final entry = await (_db.select(_db.outboxEntries)..where((row) => row.id.equals(id)))
        .getSingleOrNull();

    if (entry == null) {
      return OutboxStatus.terminal;
    }

    final giveUp = !retryable || entry.attemptCount >= maxAttempts;

    if (giveUp) {
      await (_db.update(_db.outboxEntries)..where((row) => row.id.equals(id))).write(
        OutboxEntriesCompanion(
          status: const Value(OutboxStatus.terminal),
          lastErrorCode: Value(errorCode),
        ),
      );

      return OutboxStatus.terminal;
    }

    await (_db.update(_db.outboxEntries)..where((row) => row.id.equals(id))).write(
      OutboxEntriesCompanion(
        status: const Value(OutboxStatus.pending),
        lastErrorCode: Value(errorCode),
        nextAttemptAt: Value(now.add(retryDelayForAttempt(entry.attemptCount))),
      ),
    );

    return OutboxStatus.pending;
  }

  /// Returns entries stuck in flight to pending.
  ///
  /// Needed because the process can be killed mid-send. Without this, an entry claimed just
  /// before the app was terminated would never be retried.
  Future<int> recoverStaleInFlight({
    required DateTime now,
    Duration olderThan = const Duration(minutes: 5),
  }) {
    final cutoff = now.subtract(olderThan);

    return (_db.update(_db.outboxEntries)
          ..where((row) =>
              row.status.equalsValue(OutboxStatus.inFlight) &
              row.createdAt.isSmallerOrEqualValue(cutoff)))
        .write(OutboxEntriesCompanion(
          status: const Value(OutboxStatus.pending),
          nextAttemptAt: Value(now),
        ));
  }

  Future<OutboxCounts> counts() async {
    Future<int> countWhere(OutboxStatus status) async {
      final expression = _db.outboxEntries.id.count();

      final query = _db.selectOnly(_db.outboxEntries)
        ..addColumns([expression])
        ..where(_db.outboxEntries.status.equalsValue(status));

      final row = await query.getSingle();

      return row.read(expression) ?? 0;
    }

    return OutboxCounts(
      pending: await countWhere(OutboxStatus.pending),
      inFlight: await countWhere(OutboxStatus.inFlight),
      terminal: await countWhere(OutboxStatus.terminal),
    );
  }

  /// Emits whenever the outbox changes, so the UI can show sync state without polling.
  Stream<OutboxCounts> watchCounts() {
    return _db.select(_db.outboxEntries).watch().asyncMap((_) => counts());
  }
}
