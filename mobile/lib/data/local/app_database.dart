import 'package:drift/drift.dart';
import 'package:drift_flutter/drift_flutter.dart';

part 'app_database.g.dart';

/// Where an outbox entry stands.
///
/// Deliberately small. A retryable failure stays [pending] with a later `nextAttemptAt`, rather
/// than getting its own state, so "what should I send now" is a single query.
enum OutboxStatus {
  /// Waiting to be sent, possibly after a backoff delay.
  pending,

  /// Claimed by a sync run. Prevents two runs sending the same entry.
  inFlight,

  /// Failed permanently. Never retried automatically, never silently discarded, and surfaced
  /// to the user, because the approved specification forbids losing pending data quietly.
  terminal,
}

/// Simple key-value storage for device-local settings.
///
/// Drift is used instead of adding a preferences package: the local database is already the
/// local source of truth, and one fewer dependency is one fewer thing to maintain.
class AppSettings extends Table {
  TextColumn get key => text()();

  TextColumn get value => text()();

  @override
  Set<Column> get primaryKey => {key};
}

/// The single shared outbox for everything that must eventually reach the server.
///
/// Location batches, Moment creations and media uploads all queue here. The approved
/// architecture calls for one mechanism rather than one queue per feature, so that retry,
/// backoff, idempotency and terminal-failure reporting are implemented and tested once.
class OutboxEntries extends Table {
  IntColumn get id => integer().autoIncrement()();

  /// Generated on the device and sent to the server as an idempotency key. Unique, so that a
  /// retry after an ambiguous failure cannot create a duplicate record server-side.
  TextColumn get idempotencyKey => text().unique()();

  /// Which kind of operation this is, for example `location_batch` or `moment_create`.
  TextColumn get operationType => text()();

  /// The operation's JSON payload.
  ///
  /// For location and Moment operations this contains exact coordinates, which is precisely why
  /// it lives only in the app's private database and is never written to a log.
  TextColumn get payload => text()();

  IntColumn get attemptCount => integer().withDefault(const Constant(0))();

  TextColumn get status => textEnum<OutboxStatus>()();

  DateTimeColumn get createdAt => dateTime()();

  /// Earliest time this entry may be attempted again. Drives the backoff schedule.
  DateTimeColumn get nextAttemptAt => dateTime()();

  /// The stable error code from the last failure. A code, never a message, so that nothing
  /// sensitive from a server response ends up persisted.
  TextColumn get lastErrorCode => text().nullable()();
}

@DriftDatabase(tables: [AppSettings, OutboxEntries])
class AppDatabase extends _$AppDatabase {
  /// Opens the on-device database. Pass an executor in tests to use an in-memory database.
  AppDatabase([QueryExecutor? executor])
      : super(executor ?? driftDatabase(name: 'moment_path'));

  @override
  int get schemaVersion => 1;
}
