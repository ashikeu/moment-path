import 'dart:io';

import 'package:drift/drift.dart';
import 'package:drift/native.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:moment_path/data/local/app_database.dart';
import 'package:moment_path/data/local/dao/outbox_dao.dart';
import 'package:moment_path/features/tracking/data/tracking_dao.dart';
import 'package:moment_path/features/tracking/domain/location_fix.dart';
import 'package:sqlite3/sqlite3.dart' as sqlite;

/// Tests the schema 1 to schema 2 upgrade against a real schema-1 database file.
///
/// A migration that has never been executed is a migration that does not work, and it cannot be
/// exercised through the drift API alone: opening the database is what runs the migration, so
/// the schema-1 state has to be built underneath it first. Phase 1 shipped schema 1 in a release
/// APK, so a device somewhere can hold it, and the approved rules forbid losing queued data.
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
