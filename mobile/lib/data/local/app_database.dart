import 'package:drift/drift.dart';
import 'package:drift_flutter/drift_flutter.dart';

import '../../features/tracking/domain/location_fix.dart';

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

/// Journeys as recorded on this device.
///
/// The device-generated identifier is the primary key here as well as the handle the API is
/// addressed by. There is deliberately no separate server id column: a journey that has not
/// synchronised yet is not a lesser journey, and giving it a nullable server id would invite
/// code that treats it as one.
///
/// This table is the local source of truth for capture. The server is the authority for privacy
/// and limits, but it is not the authority for what this phone recorded.
class Journeys extends Table {
  TextColumn get clientJourneyId => text().withLength(min: 1, max: 64)();

  /// Which tracking profile was in force, so a sparse route can be explained by its settings
  /// rather than looking like lost data.
  TextColumn get profileName => text().withLength(min: 1, max: 32)();

  DateTimeColumn get startedAt => dateTime()();

  DateTimeColumn get endedAt => dateTime().nullable()();

  TextColumn get state => textEnum<JourneyRecordingState>()();

  /// Every fix stored for this journey, including excluded ones.
  IntColumn get pointCount => integer().withDefault(const Constant(0))();

  /// Fixes the quality pipeline accepted for route geometry.
  IntColumn get acceptedPointCount => integer().withDefault(const Constant(0))();

  IntColumn get gapCount => integer().withDefault(const Constant(0))();

  RealColumn get distanceMeters => real().withDefault(const Constant(0))();

  DateTimeColumn get lastAcceptedAt => dateTime().nullable()();

  /// The last accepted position, kept so distance accumulates without re-reading the fixes.
  RealColumn get lastAcceptedLatitude => real().nullable()();

  RealColumn get lastAcceptedLongitude => real().nullable()();

  @override
  Set<Column> get primaryKey => {clientJourneyId};
}

/// Raw location fixes, exactly as sampled.
///
/// Append-only by convention and by the absence of any update path: nothing in the app rewrites
/// a coordinate or a timestamp here. [exclusionReason] records what the quality pipeline thought
/// of the fix without altering it, which is what lets a wrong-looking route be explained later.
class LocationFixes extends Table {
  TextColumn get clientPointId => text().withLength(min: 1, max: 64)();

  TextColumn get clientJourneyId =>
      text().references(Journeys, #clientJourneyId, onDelete: KeyAction.cascade)();

  DateTimeColumn get recordedAt => dateTime()();

  RealColumn get latitude => real()();

  RealColumn get longitude => real()();

  RealColumn get accuracyMeters => real()();

  RealColumn get altitudeMeters => real().nullable()();

  RealColumn get speedMetersPerSecond => real().nullable()();

  RealColumn get headingDegrees => real().nullable()();

  BoolColumn get isMocked => boolean().withDefault(const Constant(false))();

  /// Null when the fix is usable for route geometry.
  TextColumn get exclusionReason => textEnum<LocationExclusionReason>().nullable()();

  /// True once this fix has been handed to the outbox.
  ///
  /// Means queued for delivery, not delivered: the outbox owns delivery and reports its own
  /// failures. The fix stays in this table either way, so a batch that never reaches the server
  /// has still not lost the data.
  BoolColumn get isQueued => boolean().withDefault(const Constant(false))();

  /// Set when the server accepted the batch but refused this particular fix.
  ///
  /// Recorded rather than ignored. The fix stays on the device, so nothing is lost, but the
  /// difference between "on the server" and "only here" is something the user can be told about
  /// instead of being left to assume everything synchronised.
  TextColumn get serverRejectionReason => text().nullable()();

  @override
  Set<Column> get primaryKey => {clientPointId};
}

/// Tracking gaps as first-class rows.
///
/// The approved product rules require gaps to be shown as gaps and never bridged, which is only
/// possible if a gap is recorded rather than inferred. Absent rows cannot be told apart from
/// rows that have not been written yet, and a renderer joining the points either side of a
/// missing hour draws a line the user never walked.
class TrackingGaps extends Table {
  TextColumn get clientGapId => text().withLength(min: 1, max: 64)();

  TextColumn get clientJourneyId =>
      text().references(Journeys, #clientJourneyId, onDelete: KeyAction.cascade)();

  DateTimeColumn get startedAt => dateTime()();

  /// Null while the gap is still open.
  DateTimeColumn get endedAt => dateTime().nullable()();

  TextColumn get reason => textEnum<TrackingGapReason>()();

  /// Reset to false when the gap closes, so that the close is queued as well as the open.
  BoolColumn get isQueued => boolean().withDefault(const Constant(false))();

  @override
  Set<Column> get primaryKey => {clientGapId};
}

@DriftDatabase(
  tables: [AppSettings, OutboxEntries, Journeys, LocationFixes, TrackingGaps],
)
class AppDatabase extends _$AppDatabase {
  /// Opens the on-device database. Pass an executor in tests to use an in-memory database.
  AppDatabase([QueryExecutor? executor])
      : super(executor ?? driftDatabase(name: 'moment_path'));

  @override
  int get schemaVersion => 2;

  /// Timestamps are stored as ISO-8601 text, not as unix timestamps.
  ///
  /// This is a data-integrity choice, not a stylistic one, and it is worth the migration it
  /// costs. Drift's default stores a datetime as `millisecondsSinceEpoch ~/ 1000` and returns a
  /// *local* value, which has two consequences this product cannot accept:
  ///
  /// * Sub-second precision is discarded. Fixes recorded seven seconds apart on the
  ///   accuracy-first profile are the finest data this app collects, and truncation is a silent
  ///   loss in the one table declared append-only and exact.
  /// * The UTC flag is lost on read. This is an app about travelling between places: a device
  ///   whose time zone changes mid-journey would read back its own earlier fixes reinterpreted
  ///   against a different offset, and a journey would appear to have been recorded at a
  ///   different time of day than it was.
  ///
  /// Text storage keeps the instant, the precision and the offset exactly as written.
  @override
  DriftDatabaseOptions get options =>
      const DriftDatabaseOptions(storeDateTimeAsText: true);

  @override
  MigrationStrategy get migration => MigrationStrategy(
        onCreate: (migrator) async {
          await migrator.createAll();
          await _createTrackingIndexes(migrator);
        },

        // Schema 1 shipped in Phase 1 with settings and the outbox only. An upgrade must add the
        // tracking tables without touching those two: a user who has already recorded nothing
        // still has a queued sign-in state and an API base URL override that must survive.
        onUpgrade: (migrator, from, to) async {
          if (from < 2) {
            await _convertOutboxTimestampsToText(migrator);

            await migrator.createTable(journeys);
            await migrator.createTable(locationFixes);
            await migrator.createTable(trackingGaps);
            await _createTrackingIndexes(migrator);
          }
        },
        beforeOpen: (details) async {
          // Without this SQLite ignores the cascade declared on the fix and gap tables, and
          // deleting a journey would leave its points behind as unreachable rows.
          await customStatement('PRAGMA foreign_keys = ON');
        },
      );

  /// Rewrites the schema-1 outbox timestamps from unix integers into ISO-8601 text.
  ///
  /// Schema 1 wrote `created_at` and `next_attempt_at` as integers, and schema 2 reads text. In
  /// practice no device can hold such a row: nothing in Phase 1 or Phase 2 ever enqueued
  /// anything, and this phase is the first producer. That is an argument, not a guarantee, and
  /// the approved rules forbid discarding queued data, so the conversion is written rather than
  /// assumed away.
  ///
  /// `strftime` with `unixepoch` is used because the value genuinely is a UTC unix timestamp;
  /// the `Z` suffix states that explicitly so the text is read back as UTC rather than being
  /// reinterpreted against the device's current offset.
  Future<void> _convertOutboxTimestampsToText(Migrator migrator) async {
    for (final column in ['created_at', 'next_attempt_at']) {
      await migrator.database.customStatement(
        'UPDATE outbox_entries SET $column = '
        "strftime('%Y-%m-%dT%H:%M:%S.000Z', $column, 'unixepoch') "
        'WHERE typeof($column) = \'integer\'',
      );
    }
  }

  /// Indexes are created explicitly rather than through table annotations so that the upgrade
  /// path and the fresh-install path provably create the same ones.
  Future<void> _createTrackingIndexes(Migrator migrator) async {
    await migrator.database.customStatement(
      'CREATE INDEX IF NOT EXISTS idx_location_fixes_journey_recorded '
      'ON location_fixes (client_journey_id, recorded_at)',
    );

    // Supports the batch flush, which asks for this journey's not-yet-queued fixes.
    await migrator.database.customStatement(
      'CREATE INDEX IF NOT EXISTS idx_location_fixes_queued '
      'ON location_fixes (client_journey_id, is_queued)',
    );

    await migrator.database.customStatement(
      'CREATE INDEX IF NOT EXISTS idx_tracking_gaps_journey_started '
      'ON tracking_gaps (client_journey_id, started_at)',
    );
  }
}
