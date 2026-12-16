import 'package:drift/drift.dart';
import 'package:drift_flutter/drift_flutter.dart';

import '../../features/moments/domain/moment.dart';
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

/// Moments captured on this device.
///
/// The local source of truth for capture, on the same principle as [Journeys]: the server is the
/// authority for limits and privacy, but it is not the authority for what this phone recorded. A
/// Moment captured in a cellar with no signal is a Moment, and it has to be visible to its owner
/// immediately and survive a restart.
///
/// **Delivery state is not duplicated here.** Whether something has been sent, how many attempts
/// it has had and when the next one is due all belong to the outbox, which already implements
/// retry, backoff and terminal failure once for every feature. [isQueued] means handed over, not
/// delivered; [syncedAt] is set only when the server has confirmed; and [serverRefusalCode] holds
/// the one thing the outbox cannot express for this feature - that the server refused this Moment
/// for a reason the user has to be told, such as the place being full or needing an ad.
class CapturedMoments extends Table {
  /// Generated on the device before any network call, and the handle the API is addressed by.
  TextColumn get clientMomentId => text().withLength(min: 1, max: 64)();

  /// When the shutter was pressed. Never overwritten with the time it was eventually sent.
  DateTimeColumn get capturedAt => dateTime()();

  RealColumn get latitude => real()();

  RealColumn get longitude => real()();

  RealColumn get accuracyMeters => real()();

  BoolColumn get isMocked => boolean().withDefault(const Constant(false))();

  TextColumn get visibility => textEnum<MomentVisibility>()();

  /// The caption.
  ///
  /// The getter cannot be called `text`: drift's own column builder is `Table.text()`, and a
  /// field of that name shadows it, which breaks every other column in the table rather than
  /// just this one. `.named('text')` keeps the SQL column matching the server's field name, so
  /// the two schemas still read as the same thing.
  TextColumn get momentText => text().named('text').nullable()();

  /// The count as the user was shown it, stored so a list does not recompute it per row.
  IntColumn get textGraphemeLength => integer().withDefault(const Constant(0))();

  TextColumn get mediaKind => textEnum<MomentMediaKind>().nullable()();

  /// Where the file is on this device.
  ///
  /// A path rather than the bytes: a 64 MiB video in a SQLite row would be read into memory to be
  /// written and again to be sent. The file lives in the app's documents directory - not a cache
  /// directory, which the system may empty, because a queued Moment that loses its file is lost
  /// data.
  ///
  /// Kept after the upload succeeds, so the Moment can be shown without downloading what this
  /// device already has. Cleared when the Moment is deleted.
  TextColumn get mediaPath => text().nullable()();

  IntColumn get mediaByteSize => integer().nullable()();

  IntColumn get mediaDurationMs => integer().nullable()();

  /// Which way to turn the *server's* copy of a photograph, as the server reported it.
  ///
  /// Null until a server answer has been applied, and null for a text-only Moment. It matters only
  /// for a file this device has to download: the server strips every photograph's metadata as it
  /// arrives (M-06), so a downloaded JPEG has no orientation tag and `Image.file` shows the pixels
  /// the way the sensor recorded them - sideways, for a phone held upright.
  ///
  /// A locally captured file needs none of this, because it is the camera's own file with its EXIF
  /// still in it. So this column is about one case: showing a Moment whose bytes came back from
  /// the account rather than from this phone's camera.
  IntColumn get mediaOrientation => integer().nullable()();

  /// What Globe published about this Moment's **place**, as the server reported it (I-39, D-78).
  ///
  /// Null until the place has published anything, which is the ordinary case: a place acquires its
  /// approximated point the first time something at it becomes public, and never loses it (D-73).
  /// So a Moment that has since been made private can still have a point here, and that is the case
  /// its owner would most want shown.
  ///
  /// **The device cannot compute these and never tries.** The point is
  /// `HMAC(serverSecret, locationId)` and the key is deliberately not on the phone, so this column
  /// is a cache of an answer rather than a derivation - which is also why a Moment captured offline
  /// has nothing here until its upload is confirmed, even when its visibility is public. The map
  /// says "waiting to upload" for such a Moment anyway, so there is no state in which the user is
  /// shown a published circle that does not exist.
  RealColumn get publicLatitude => real().nullable()();

  RealColumn get publicLongitude => real().nullable()();

  /// When the place published, which is not when this Moment was captured or made public.
  DateTimeColumn get publicPublishedAt => dateTime().nullable()();

  /// Whether the owner has said this Moment's **place** must never be on Globe (D-84, option B).
  ///
  /// A place-level fact cached on every row at that place, like the three columns above, and for
  /// the same reason: the device has no place table, so a place is whatever its Moments say it is.
  ///
  /// **Not nullable, and false by default.** A place whose owner has never touched this control is
  /// a place that may publish, and writing that as `false` says so once rather than leaving every
  /// reader to decide what a null means about somebody's privacy. The default is also what makes
  /// the migration additive over Moments already captured.
  ///
  /// The server is the authority. This column decides whether the Public control is offered; it
  /// never decides whether something is published, and a device whose copy is stale offers a
  /// control the server then refuses with a reason the screen can show.
  BoolColumn get placeNeverPublic => boolean().withDefault(const Constant(false))();

  /// True once this Moment has been handed to the outbox.
  BoolColumn get isQueued => boolean().withDefault(const Constant(false))();

  /// Set when the server has confirmed it, including the confirmation a retry gets.
  DateTimeColumn get syncedAt => dateTime().nullable()();

  /// The stable error code from a refusal the user has to act on.
  ///
  /// A code, never a message: nothing from a server response is persisted as prose. Null while
  /// nothing has gone wrong, and cleared if a later attempt succeeds.
  TextColumn get serverRefusalCode => text().nullable()();

  DateTimeColumn get createdAt => dateTime()();

  @override
  Set<Column> get primaryKey => {clientMomentId};
}

@DriftDatabase(
  tables: [
    AppSettings,
    OutboxEntries,
    Journeys,
    LocationFixes,
    TrackingGaps,
    CapturedMoments,
  ],
)
class AppDatabase extends _$AppDatabase {
  /// Opens the on-device database. Pass an executor in tests to use an in-memory database.
  AppDatabase([QueryExecutor? executor])
      : super(executor ?? driftDatabase(name: 'moment_path'));

  @override
  int get schemaVersion => 6;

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
          await _createMomentIndexes(migrator);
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

          // Schema 3 adds Moment capture. Purely additive: no existing column changes type or
          // meaning, so a device holding recorded journeys and a queued batch arrives here with
          // both intact. The steps are written as separate `if`s rather than an `else if` chain
          // so that a device coming from schema 1 runs both in order.
          if (from < 3) {
            await migrator.createTable(capturedMoments);
            await _createMomentIndexes(migrator);
          }

          // Schema 4 adds the orientation of the server's copy of a photograph, which the server
          // started removing from the file itself (M-06). Additive and nullable, so a device
          // arriving with Moments already captured keeps every one of them; the column fills in
          // the next time each Moment's server answer is applied, and until then a downloaded
          // photograph may show rotated. Nothing is lost by that - the bytes are intact and the
          // row is intact - which is why there is no backfill here.
          //
          // **The lower bound is not decoration.** `createTable` above builds the table from the
          // class as it is *today*, which already declares this column - so a device coming from
          // schema 1 or 2 has just been given it, and adding it again is a duplicate-column error
          // that fails the whole upgrade. Only a device that already had the table from schema 3
          // is missing the column. The tests for the two older paths are what caught this.
          if (from >= 3 && from < 4) {
            await migrator.addColumn(capturedMoments, capturedMoments.mediaOrientation);
          }

          // Schema 5 adds what Globe published about a Moment's place, which the server started
          // reporting to the owner on 2026-12-14 (I-39, D-78). Additive and nullable, with the same
          // lower bound and for the same reason as schema 4's: `createTable` has already given this
          // column to anybody arriving from schema 1 or 2.
          //
          // No backfill. The values arrive the next time each Moment's server answer is applied,
          // and until then a public place simply does not draw its published circle - which is the
          // honest rendering of "this device has not been told yet", and is distinguishable from
          // "nothing was published" only by asking the server, which is what the next sync does.
          if (from >= 3 && from < 5) {
            await migrator.addColumn(capturedMoments, capturedMoments.publicLatitude);
            await migrator.addColumn(capturedMoments, capturedMoments.publicLongitude);
            await migrator.addColumn(capturedMoments, capturedMoments.publicPublishedAt);
          }

          // Schema 6 adds the never-public mark on a Moment's place (D-84, option B). Additive,
          // with the same lower bound as schemas 4 and 5 and for the same reason: `createTable`
          // has already given this column to anybody arriving from schema 1 or 2.
          //
          // **Not nullable, so this one needs its default and gets it from the column
          // definition.** Every row the migration touches belongs to a place whose owner has never
          // seen this control, and "may publish" is exactly what those places were - so false is a
          // statement about the data rather than a guess at it. No backfill in the other direction
          // either: marking places on a user's behalf would silence Moments they chose to publish.
          if (from >= 3 && from < 6) {
            await migrator.addColumn(capturedMoments, capturedMoments.placeNeverPublic);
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

  /// Supports the two reads this feature makes: the user's Moments newest first, and "what is
  /// still waiting to be sent".
  Future<void> _createMomentIndexes(Migrator migrator) async {
    await migrator.database.customStatement(
      'CREATE INDEX IF NOT EXISTS idx_captured_moments_captured '
      'ON captured_moments (captured_at DESC)',
    );

    await migrator.database.customStatement(
      'CREATE INDEX IF NOT EXISTS idx_captured_moments_unsynced '
      'ON captured_moments (synced_at)',
    );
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
