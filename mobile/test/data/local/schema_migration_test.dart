import 'dart:io';

import 'package:drift/drift.dart';
import 'package:drift/native.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:moment_path/core/privacy/published_coordinate.dart';
import 'package:moment_path/data/local/app_database.dart';
import 'package:moment_path/data/local/dao/outbox_dao.dart';
import 'package:moment_path/features/moments/data/captured_moment_media.dart';
import 'package:moment_path/features/moments/data/moment_dao.dart';
import 'package:moment_path/features/moments/domain/moment.dart';
import 'package:moment_path/features/tracking/data/tracking_dao.dart';
import 'package:moment_path/features/tracking/domain/location_fix.dart';
import 'package:sqlite3/sqlite3.dart' as sqlite;

/// Tests the on-device schema upgrades against real database files of the earlier schema.
///
/// A migration that has never been executed is a migration that does not work, and it cannot be
/// exercised through the drift API alone: opening the database is what runs the migration, so
/// the earlier state has to be built underneath it first. Phase 1 shipped schema 1 in a release
/// APK, so a device somewhere can hold it, and the approved rules forbid losing queued data.
///
/// Schema 3 adds Moment capture. Its upgrade is tested from schema 1 as well as from schema 2,
/// because a device that has not been opened since Phase 1 runs both steps in one go, and "each
/// step works" is not the same statement as "the sequence works".
///
/// Schema 4 adds a photograph's orientation, and it is the case that proves the point above.
/// `createTable` builds a table from the class as it stands today, so the schema-3 step hands a
/// device arriving from schema 1 or 2 a table that *already* has the new column - and the schema-4
/// step then tried to add it a second time, which SQLite refuses and which failed the whole
/// upgrade. Every one of the older paths broke; the schema-4 path alone passed. That is exactly
/// the shape of bug a per-step test cannot see.
void main() {
  late Directory directory;
  late File file;

  setUpAll(() {
    // Each test deliberately opens its own database over its own file. The warning exists for
    // two instances sharing one executor, which is not what happens here.
    driftRuntimeOptions.dontWarnAboutMultipleDatabases = true;
  });

  setUp(() {
    directory = Directory.systemTemp.createTempSync('moment_path_migration');
    file = File('${directory.path}/moment_path.sqlite');
  });

  tearDown(() {
    try {
      if (directory.existsSync()) {
        directory.deleteSync(recursive: true);
      }
    } on FileSystemException {
      // Windows keeps a handle on the file briefly after the connection closes. The temporary
      // directory is the operating system's to clean up, and failing a passing test over it
      // would be noise.
    }
  });

  /// Writes the exact schema Phase 1 shipped, including the integer timestamp columns.
  // Computed rather than written as a literal, so the fixture cannot drift from what it claims
  // to represent.
  final legacyQueuedAt = DateTime.utc(2026, 11, 25, 12);

  void createSchemaOneDatabase({bool withQueuedEntry = false}) {
    final database = sqlite.sqlite3.open(file.path);

    database.execute('''
      CREATE TABLE app_settings (
        key TEXT NOT NULL,
        value TEXT NOT NULL,
        PRIMARY KEY (key)
      );
    ''');

    database.execute('''
      CREATE TABLE outbox_entries (
        id INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT,
        idempotency_key TEXT NOT NULL UNIQUE,
        operation_type TEXT NOT NULL,
        payload TEXT NOT NULL,
        attempt_count INTEGER NOT NULL DEFAULT 0,
        status TEXT NOT NULL,
        created_at INTEGER NOT NULL,
        next_attempt_at INTEGER NOT NULL,
        last_error_code TEXT NULL
      );
    ''');

    database.execute(
      "INSERT INTO app_settings (key, value) "
      "VALUES ('api_base_url_override', 'https://example.ngrok-free.app')",
    );

    if (withQueuedEntry) {
      // A unix timestamp in seconds, which is exactly what schema 1 wrote.
      final seconds = legacyQueuedAt.millisecondsSinceEpoch ~/ 1000;

      database.execute(
        'INSERT INTO outbox_entries '
        '(idempotency_key, operation_type, payload, attempt_count, status, created_at, '
        'next_attempt_at) '
        "VALUES ('legacy-key', 'location_batch', '{}', 2, 'pending', $seconds, $seconds)",
      );
    }

    database.execute('PRAGMA user_version = 1');
    database.close();
  }

  /// Builds a database in the state schema 2 would have left it, with data in it.
  ///
  /// Constructed rather than written out as literal SQL, and the construction is the interesting
  /// part: the current code creates everything, a journey and a fix are recorded through the real
  /// DAO, and then the Moment table, its indexes and the version marker are taken back out. What
  /// is left is a schema-2 database - because schema 3 only added - and it cannot drift away from
  /// what schema 2 meant the way a hand-copied `CREATE TABLE` would.
  ///
  /// The schema-1 fixture is written out literally instead, and for a good reason: schema 1 had
  /// *different* column types for the outbox timestamps, so it cannot be built by removing things
  /// from the current schema.
  Future<void> createSchemaTwoDatabase() async {
    final seeded = AppDatabase(NativeDatabase(file));
    final tracking = TrackingDao(seeded);

    await tracking.startJourney(
      clientJourneyId: 'legacy-journey',
      profileName: 'balanced',
      startedAt: DateTime.utc(2026, 11, 26, 9),
    );

    await tracking.recordFix(
      clientJourneyId: 'legacy-journey',
      clientPointId: 'legacy-fix',
      fix: LocationFix(
        recordedAt: DateTime.utc(2026, 11, 26, 9, 0, 7, 250),
        latitude: 23.8103,
        longitude: 90.4125,
        accuracyMeters: 8,
      ),
      exclusionReason: null,
    );

    await seeded.close();

    final database = sqlite.sqlite3.open(file.path);

    database.execute('DROP INDEX IF EXISTS idx_captured_moments_captured');
    database.execute('DROP INDEX IF EXISTS idx_captured_moments_unsynced');
    database.execute('DROP TABLE IF EXISTS captured_moments');
    database.execute('PRAGMA user_version = 2');
    database.close();
  }

  /// Builds a database in the state schema 3 would have left it, with a Moment already captured.
  ///
  /// Built the same way as the schema-2 fixture and for the same reason: the current code creates
  /// everything, a Moment is captured through the real DAO, and then the one column schema 4 added
  /// is dropped again. What is left is a schema-3 database holding a real row, which is the state
  /// of every device that has captured anything since Phase 5.
  Future<void> createSchemaThreeDatabase() async {
    final seeded = AppDatabase(NativeDatabase(file));
    final moments = MomentDao(seeded, OutboxDao(seeded));

    await moments.enqueueCapture(
      clientMomentId: 'legacy-moment',
      capturedAt: DateTime.utc(2026, 12, 11, 9),
      latitude: 23.8103,
      longitude: 90.4125,
      accuracyMeters: 8,
      isMocked: false,
      visibility: MomentVisibility.onlyMe,
      now: DateTime.utc(2026, 12, 11, 9, 0, 30),
      text: 'Captured under schema 3.',
    );

    await seeded.close();

    final database = sqlite.sqlite3.open(file.path);

    database.execute('ALTER TABLE captured_moments DROP COLUMN media_orientation');
    dropPublishedColumns(database);
    dropNeverPublicColumn(database);
    database.execute('PRAGMA user_version = 3');
    database.close();
  }

  /// Builds a database in the state schema 4 would have left it, with a Moment already captured.
  ///
  /// The state of every device that has opened the app since Phase 5's orientation fix and before
  /// the published point existed - which, the day this was written, is every device there is.
  Future<void> createSchemaFourDatabase() async {
    final seeded = AppDatabase(NativeDatabase(file));
    final moments = MomentDao(seeded, OutboxDao(seeded));

    await moments.enqueueCapture(
      clientMomentId: 'legacy-moment',
      capturedAt: DateTime.utc(2026, 12, 11, 9),
      latitude: 23.8103,
      longitude: 90.4125,
      accuracyMeters: 8,
      isMocked: false,
      visibility: MomentVisibility.public,
      now: DateTime.utc(2026, 12, 11, 9, 0, 30),
      text: 'Captured under schema 4, and public.',
    );

    await seeded.close();

    final database = sqlite.sqlite3.open(file.path);

    dropPublishedColumns(database);
    dropNeverPublicColumn(database);
    database.execute('PRAGMA user_version = 4');
    database.close();
  }

  /// Builds a database in the state schema 5 would have left it, with a Moment already captured.
  ///
  /// The state of every device that has opened the app since the published point shipped and
  /// before the never-public mark existed (D-84, option B) - which, the day this was written, is
  /// every device there is. The published columns are kept this time, because schema 5 had them:
  /// only the one column schema 6 adds is dropped.
  Future<void> createSchemaFiveDatabase() async {
    final seeded = AppDatabase(NativeDatabase(file));
    final moments = MomentDao(seeded, OutboxDao(seeded));

    await moments.enqueueCapture(
      clientMomentId: 'legacy-moment',
      capturedAt: DateTime.utc(2026, 12, 11, 9),
      latitude: 23.8103,
      longitude: 90.4125,
      accuracyMeters: 8,
      isMocked: false,
      visibility: MomentVisibility.public,
      now: DateTime.utc(2026, 12, 11, 9, 0, 30),
      text: 'Captured under schema 5.',
    );

    await seeded.close();

    final database = sqlite.sqlite3.open(file.path);

    dropNeverPublicColumn(database);
    database.execute('PRAGMA user_version = 5');
    database.close();
  }

  test('upgrading adds the tracking tables and keeps existing settings', () async {
    createSchemaOneDatabase();

    final upgraded = AppDatabase(NativeDatabase(file));

    // Reading forces the migration to run.
    final tracking = TrackingDao(upgraded);

    await tracking.startJourney(
      clientJourneyId: 'j1',
      profileName: 'balanced',
      startedAt: DateTime.utc(2026, 11, 26, 9),
    );

    await tracking.recordFix(
      clientJourneyId: 'j1',
      clientPointId: 'p1',
      fix: LocationFix(
        recordedAt: DateTime.utc(2026, 11, 26, 9, 0, 7, 250),
        latitude: 23.8103,
        longitude: 90.4125,
        accuracyMeters: 8,
      ),
      exclusionReason: null,
    );

    expect((await tracking.findJourney('j1'))!.pointCount, 1);

    // The Phase 1 setting is a value the user typed in on a device, and the upgrade must not be
    // the reason they have to type it again.
    final settings = await upgraded.select(upgraded.appSettings).get();

    expect(settings.single.key, 'api_base_url_override');
    expect(settings.single.value, 'https://example.ngrok-free.app');

    await upgraded.close();
  });

  test('a queued schema-1 outbox entry survives with its timestamps intact', () async {
    // The approved rules forbid silently discarding pending data, which includes discarding it
    // by leaving it unreadable.
    createSchemaOneDatabase(withQueuedEntry: true);

    final upgraded = AppDatabase(NativeDatabase(file));
    final outbox = OutboxDao(upgraded);

    final due = await outbox.dueEntries(now: DateTime.utc(2026, 11, 26));

    expect(due.length, 1);
    expect(due.single.idempotencyKey, 'legacy-key');
    expect(due.single.attemptCount, 2);
    expect(due.single.status, OutboxStatus.pending);

    // The same instant the integer encoded, now read back as UTC rather than reinterpreted
    // against the device's current offset.
    expect(
      due.single.createdAt.isAtSameMomentAs(legacyQueuedAt),
      isTrue,
      reason: 'createdAt was ${due.single.createdAt}',
    );
    expect(due.single.createdAt.isUtc, isTrue);

    await upgraded.close();
  });

  test('upgrading from schema 1 runs every step in order', () async {
    // **The path that has broken twice now.** `createTable` builds the table from the class as it
    // stands today, so a device arriving from schema 1 is handed every later column at once - and
    // each later step then has to be bounded below, or it adds a column that is already there and
    // SQLite fails the whole upgrade. Schema 4 found that the hard way; schema 5 was written with
    // the same bound for the same reason, and this is the test that says so.
    createSchemaOneDatabase();

    final upgraded = AppDatabase(NativeDatabase(file));
    final moments = MomentDao(upgraded, OutboxDao(upgraded));

    await moments.enqueueCapture(
      clientMomentId: 'after-upgrade',
      capturedAt: DateTime.utc(2026, 12, 14, 9),
      latitude: 23.8103,
      longitude: 90.4125,
      accuracyMeters: 8,
      isMocked: false,
      visibility: MomentVisibility.public,
      now: DateTime.utc(2026, 12, 14, 9, 0, 30),
      text: 'Captured after a full upgrade.',
    );

    await moments.markSynced(
      clientMomentId: 'after-upgrade',
      syncedAt: DateTime.utc(2026, 12, 14, 10),
      mediaOrientation: MediaOrientation.rotate90,
      publicPoint: PublicPoint(
        latitude: 23.8145,
        longitude: 90.4100,
        radiusMeters: PublishedCoordinate.maxErrorMeters,
        publishedAt: DateTime.utc(2026, 12, 13, 8),
      ),
    );

    final stored = (await moments.find('after-upgrade'))!;

    // Every column from every step, writable on a database that started at schema 1.
    expect(stored.orientation, MediaOrientation.rotate90);
    expect(stored.publicLatitude, 23.8145);

    await upgraded.close();
  });

  test('upgrading from schema 1 runs both steps and adds Moment capture', () async {
    createSchemaOneDatabase(withQueuedEntry: true);

    final upgraded = AppDatabase(NativeDatabase(file));
    final moments = MomentDao(upgraded, OutboxDao(upgraded));

    await moments.enqueueCapture(
      clientMomentId: 'm1',
      capturedAt: DateTime.utc(2026, 12, 11, 9),
      latitude: 23.8103,
      longitude: 90.4125,
      accuracyMeters: 8,
      isMocked: false,
      visibility: MomentVisibility.onlyMe,
      now: DateTime.utc(2026, 12, 11, 9, 0, 30),
      text: 'A quiet afternoon.',
    );

    expect((await moments.find('m1'))!.momentText, 'A quiet afternoon.');

    // The schema-1 journey tables still arrived, and the Phase 1 setting is still there: an
    // additive migration that quietly dropped either would be a user losing recorded data.
    await TrackingDao(upgraded).startJourney(
      clientJourneyId: 'j1',
      profileName: 'balanced',
      startedAt: DateTime.utc(2026, 11, 26, 9),
    );

    expect((await TrackingDao(upgraded).findJourney('j1'))!.pointCount, 0);

    final settings = await upgraded.select(upgraded.appSettings).get();

    expect(settings.single.value, 'https://example.ngrok-free.app');

    // And the queued batch from Phase 1 is still queued, through two migrations.
    final due = await OutboxDao(upgraded).dueEntries(now: DateTime.utc(2026, 12, 11));

    expect(due.map((entry) => entry.idempotencyKey), contains('legacy-key'));

    await upgraded.close();
  });

  test('upgrading from schema 2 adds Moment capture and keeps recorded journeys', () async {
    // The step a device that has been used since Phase 3 actually takes.
    await createSchemaTwoDatabase();

    final upgraded = AppDatabase(NativeDatabase(file));
    final tracking = TrackingDao(upgraded);

    // The journey recorded under schema 2 is still there, with its fix.
    expect((await tracking.findJourney('legacy-journey'))!.pointCount, 1);
    expect((await tracking.fixesForJourney('legacy-journey')).single.clientPointId, 'legacy-fix');

    final moments = MomentDao(upgraded, OutboxDao(upgraded));

    await moments.enqueueCapture(
      clientMomentId: 'm1',
      capturedAt: DateTime.utc(2026, 12, 11, 9),
      latitude: 23.8103,
      longitude: 90.4125,
      accuracyMeters: 8,
      isMocked: false,
      visibility: MomentVisibility.public,
      now: DateTime.utc(2026, 12, 11, 9, 0, 30),
      text: 'Captured after the upgrade.',
    );

    expect((await moments.find('m1'))!.visibility, MomentVisibility.public);

    await upgraded.close();
  });

  test('upgrading from schema 3 adds the orientation and keeps captured Moments', () async {
    // The step every device that has used Phase 5 takes.
    await createSchemaThreeDatabase();

    final upgraded = AppDatabase(NativeDatabase(file));
    final moments = MomentDao(upgraded, OutboxDao(upgraded));

    final legacy = await moments.find('legacy-moment');

    // The Moment captured under schema 3 is still there, text and all.
    expect(legacy?.momentText, 'Captured under schema 3.');

    // And its orientation reads as no rotation rather than as an error. No server answer has ever
    // been applied to this row, so there is nothing for the column to hold - which is a value,
    // not a gap, and is why the column is nullable and there is no backfill.
    expect(legacy!.orientation, MediaOrientation.normal);

    // The column is really there and really writable, which `find` alone would not prove.
    await moments.markSynced(
      clientMomentId: 'legacy-moment',
      syncedAt: DateTime.utc(2026, 12, 12, 10),
      mediaOrientation: MediaOrientation.rotate90,
    );

    expect((await moments.find('legacy-moment'))!.orientation, MediaOrientation.rotate90);

    await upgraded.close();
  });

  test('upgrading from schema 4 adds the published point and keeps captured Moments', () async {
    // The step every device takes on the build that added I-39, which is the common path rather
    // than a legacy one.
    await createSchemaFourDatabase();

    final upgraded = AppDatabase(NativeDatabase(file));
    final moments = MomentDao(upgraded, OutboxDao(upgraded));

    final legacy = await moments.find('legacy-moment');

    expect(legacy?.momentText, 'Captured under schema 4, and public.');

    // **Public, and with no published point.** There is no backfill and there cannot be one: the
    // point is the server's to compute. Until the next server answer arrives this row is a public
    // Moment whose published circle this device does not know - which the map renders as no circle
    // rather than as a guess.
    expect(legacy!.visibility, MomentVisibility.public);
    expect(legacy.publicLatitude, null);
    expect(legacy.publicPublishedAt, null);

    // The columns are really there and really writable, which `find` alone would not prove.
    await moments.markSynced(
      clientMomentId: 'legacy-moment',
      syncedAt: DateTime.utc(2026, 12, 14, 10),
      publicPoint: PublicPoint(
        latitude: 23.8145,
        longitude: 90.4100,
        radiusMeters: PublishedCoordinate.maxErrorMeters,
        publishedAt: DateTime.utc(2026, 12, 13, 8),
      ),
    );

    final told = (await moments.find('legacy-moment'))!;

    expect(told.publicLatitude, 23.8145);
    expect(told.publicPublishedAt, DateTime.utc(2026, 12, 13, 8));

    await upgraded.close();
  });

  test('upgrading from schema 5 adds the never-public mark and keeps captured Moments', () async {
    await createSchemaFiveDatabase();

    final upgraded = AppDatabase(NativeDatabase(file));
    final moments = MomentDao(upgraded, OutboxDao(upgraded));

    final legacy = await moments.find('legacy-moment');

    expect(legacy?.momentText, 'Captured under schema 5.');

    // **Unmarked, and still public.** The column is not nullable, so this asserts what the
    // default means as much as that it was applied: a place whose owner has never seen this
    // control is a place that may publish, and a migration that marked places on a user's behalf
    // would have silenced Moments they chose to share. This row is one of them.
    expect(legacy!.placeNeverPublic, false);
    expect(legacy.visibility, MomentVisibility.public);

    // The column is really there and really writable, which `find` alone would not prove.
    await moments.applyServerState(
      clientMomentId: 'legacy-moment',
      visibility: MomentVisibility.onlyMe,
      syncedAt: DateTime.utc(2026, 12, 16, 10),
      text: 'Captured under schema 5.',
      placeNeverPublic: true,
    );

    final marked = (await moments.find('legacy-moment'))!;

    expect(marked.placeNeverPublic, true);
    expect(marked.visibility, MomentVisibility.onlyMe);

    await upgraded.close();
  });

  test('a fresh install stores timestamps with their precision and offset', () async {
    // The fresh-install path and the upgrade path must agree, or a bug appears only for users
    // who have had the app since Phase 1.
    final fresh = AppDatabase(NativeDatabase(file));
    final tracking = TrackingDao(fresh);

    final recordedAt = DateTime.utc(2026, 11, 26, 9, 0, 7, 250, 500);

    await tracking.startJourney(
      clientJourneyId: 'j1',
      profileName: 'balanced',
      startedAt: DateTime.utc(2026, 11, 26, 9),
    );

    await tracking.recordFix(
      clientJourneyId: 'j1',
      clientPointId: 'p1',
      fix: LocationFix(
        recordedAt: recordedAt,
        latitude: 23.8103,
        longitude: 90.4125,
        accuracyMeters: 8,
      ),
      exclusionReason: null,
    );

    final stored = (await tracking.fixesForJourney('j1')).single;

    // Drift's default integer storage would have truncated this to the second and returned a
    // local value. Both matter: the first is a silent data loss in the append-only tier, the
    // second changes meaning when a traveller crosses a time zone.
    expect(stored.recordedAt, recordedAt);
    expect(stored.recordedAt.isUtc, isTrue);
    expect(stored.recordedAt.millisecond, 250);

    await fresh.close();
  });
}

/// Removes the columns schema 5 added, so a fixture can claim to predate them.
///
/// Top-level rather than a local function, because the fixtures that call it are declared above
/// where a local one could be. The schema-3 fixture needs it as well as the schema-4 one: both are
/// built by today's code, which creates every column.
void dropPublishedColumns(sqlite.Database database) {
  database.execute('ALTER TABLE captured_moments DROP COLUMN public_latitude');
  database.execute('ALTER TABLE captured_moments DROP COLUMN public_longitude');
  database.execute('ALTER TABLE captured_moments DROP COLUMN public_published_at');
}

/// Removes the column schema 6 added (D-84, option B), for the same reason as the three above.
///
/// **Every fixture that predates schema 6 needs this, which is all of them.** A fixture is built
/// by today's `createTable`, so it already holds this column; leaving it in place makes the
/// upgrade's `ADD COLUMN` a duplicate-column error that fails the whole migration. That is the
/// third time this exact trap has been sprung here, and the migration's own comment names it -
/// so the lesson is now in two places rather than one.
void dropNeverPublicColumn(sqlite.Database database) {
  database.execute('ALTER TABLE captured_moments DROP COLUMN place_never_public');
}
