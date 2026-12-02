import 'dart:convert';

import '../../data/local/app_database.dart';
import '../../data/local/dao/outbox_dao.dart';

/// A failure raised by an outbox handler, which decides whether retrying can help.
///
/// Retryability belongs to the handler rather than to the worker, because only the handler knows
/// what a given status means for its own operation. A 409 on a batch of points means two writes
/// raced and a retry succeeds; the same 409 on pausing a stopped journey will never succeed.
class OutboxOperationFailure implements Exception {
  const OutboxOperationFailure({
    required this.code,
    required this.retryable,
    this.message,
  });

  final String code;
  final bool retryable;
  final String? message;

  @override
  String toString() => 'OutboxOperationFailure($code, retryable=$retryable)';
}

/// Sends one kind of queued operation.
abstract interface class OutboxHandler {
  /// Matches [OutboxEntry.operationType].
  String get operationType;

  /// Sends the operation, or throws [OutboxOperationFailure].
  Future<void> handle(Map<String, dynamic> payload);
}

class OutboxRunSummary {
  const OutboxRunSummary({
    this.succeeded = 0,
    this.retryable = 0,
    this.terminal = 0,
    this.skipped = 0,
    this.haltedEarly = false,
  });

  final int succeeded;

  /// Entries that failed but will be tried again later.
  final int retryable;

  /// Entries given up on. Never deleted, and surfaced to the user.
  final int terminal;

  /// Entries another run had already claimed.
  final int skipped;

  /// True when the run stopped at a retryable failure rather than working past it.
  final bool haltedEarly;

  int get attempted => succeeded + retryable + terminal;

  @override
  String toString() => 'OutboxRunSummary(succeeded: $succeeded, retryable: $retryable, '
      'terminal: $terminal, skipped: $skipped, haltedEarly: $haltedEarly)';
}

/// Drains the shared outbox.
///
/// Two rules shape this, and both exist because of what the queue actually carries.
///
/// **Strict order, and halt on a retryable failure.** Operations on one journey are causally
/// ordered: a journey is started, then has points added, then is stopped. Sending a later
/// operation after an earlier one failed would tell the server a journey stopped before it heard
/// that it started. So a run stops at the first failure that will be retried, and resumes from
/// there next time.
///
/// **Step over a terminal failure.** An entry that has been given up on will never succeed, so
/// halting on it would freeze the queue forever. Stepping over it is what makes a bounded
/// late-arrival window necessary on the server, and that window exists for exactly this reason.
class OutboxWorker {
  OutboxWorker(
    this._dao, {
    required List<OutboxHandler> handlers,
    DateTime Function()? clock,
  })  : _clock = clock ?? DateTime.now,
        _handlers = {
          for (final handler in handlers) handler.operationType: handler,
        };

  final OutboxDao _dao;
  final Map<String, OutboxHandler> _handlers;
  final DateTime Function() _clock;

  bool _running = false;

  /// True while a run is in progress. A second caller joins nothing and simply does not run.
  bool get isRunning => _running;

  /// Sends everything that is due, in order.
  ///
  /// Single-flight: a concurrent call returns an empty summary rather than racing the first one.
  /// The per-entry claim in the DAO already prevents double sends, but two runs interleaving
  /// would break the ordering guarantee above.
  Future<OutboxRunSummary> drain({int maxEntries = 50}) async {
    if (_running) {
      return const OutboxRunSummary();
    }

    _running = true;

    try {
      // The process can be killed mid-send, leaving an entry claimed and therefore invisible to
      // every later run. Without this it would never be retried.
      await _dao.recoverStaleInFlight(now: _clock());

      var succeeded = 0;
      var retryable = 0;
      var terminal = 0;
      var skipped = 0;

      final due = await _dao.dueEntries(now: _clock(), limit: maxEntries);

      for (final entry in due) {
        if (!await _dao.claim(entry.id)) {
          skipped++;
          continue;
        }

        final outcome = await _send(entry);

        switch (outcome) {
          case _SendOutcome.sent:
            await _dao.markSucceeded(entry.id);
            succeeded++;

          case _SendOutcome.retryable:
            retryable++;

            // Everything behind this entry waits for it, so the run ends here.
            return OutboxRunSummary(
              succeeded: succeeded,
              retryable: retryable,
              terminal: terminal,
              skipped: skipped,
              haltedEarly: true,
            );

          case _SendOutcome.terminal:
            terminal++;
        }
      }

      return OutboxRunSummary(
        succeeded: succeeded,
        retryable: retryable,
        terminal: terminal,
        skipped: skipped,
      );
    } finally {
      _running = false;
    }
  }

  Future<_SendOutcome> _send(OutboxEntry entry) async {
    final handler = _handlers[entry.operationType];

    if (handler == null) {
      // A payload this build cannot send. Marked terminal rather than retried, because a future
      // version of the app may understand it and the row is kept, not deleted.
      await _dao.markFailed(
        id: entry.id,
        errorCode: 'client_unknown_operation',
        now: _clock(),
        retryable: false,
      );

      return _SendOutcome.terminal;
    }

    Map<String, dynamic> payload;

    try {
      final decoded = jsonDecode(entry.payload);

      if (decoded is! Map<String, dynamic>) {
        throw const FormatException('An outbox payload must be a JSON object.');
      }

      payload = decoded;
    } on FormatException {
      // Nothing can be done with this row by retrying it.
      await _dao.markFailed(
        id: entry.id,
        errorCode: 'client_malformed_payload',
        now: _clock(),
        retryable: false,
      );

      return _SendOutcome.terminal;
    }

    try {
      await handler.handle(payload);

      return _SendOutcome.sent;
    } on OutboxOperationFailure catch (failure) {
      final status = await _dao.markFailed(
        id: entry.id,
        errorCode: failure.code,
        now: _clock(),
        retryable: failure.retryable,
      );

      return status == OutboxStatus.terminal
          ? _SendOutcome.terminal
          : _SendOutcome.retryable;
    }
  }
}

enum _SendOutcome { sent, retryable, terminal }
