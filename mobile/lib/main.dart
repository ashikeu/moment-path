import 'dart:io';

import 'package:flutter/material.dart';
import 'package:flutter_foreground_task/flutter_foreground_task.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:path_provider/path_provider.dart';

import 'app/app.dart';
import 'data/local/app_database.dart';
import 'data/local/dao/outbox_dao.dart';
import 'data/local/dao/settings_dao.dart';
import 'data/local/providers.dart';
import 'features/moments/data/moment_media_store.dart';
import 'features/moments/state/moment_providers.dart';

Future<void> main() async {
  WidgetsFlutterBinding.ensureInitialized();

  // Opens the port the recording service isolate uses to talk back to the app. It has to exist
  // before the service can be started, and it is harmless when no service ever runs.
  FlutterForegroundTask.initCommunicationPort();

  // The database is opened before the first frame so that device settings, in particular the
  // API base URL override, are available synchronously. Otherwise the app would briefly run
  // against the wrong address and the first requests would fail for no visible reason.
  final database = AppDatabase();

  final settings = SettingsDao(database);
  final apiBaseUrlOverride = await settings.readApiBaseUrlOverride();

  // The process can be killed while an outbox entry is being sent. Anything left marked as
  // in-flight from a previous run is returned to pending here, so queued work is never
  // abandoned, which the approved specification requires.
  await OutboxDao(database).recoverStaleInFlight(now: DateTime.now());

  // Where captured photos and videos wait for their upload. The documents directory, not a cache
  // directory: the system may empty a cache whenever it wants space, and a queued Moment whose
  // file has been emptied away is lost data. Resolved here because `path_provider` is
  // asynchronous and every reader of the store needs a real directory, not a future.
  final documents = await getApplicationDocumentsDirectory();
  final mediaDirectory = Directory(
    '${documents.path}${Platform.pathSeparator}${MomentMediaStore.directoryName}',
  );

  runApp(
    ProviderScope(
      overrides: [
        databaseProvider.overrideWithValue(database),
        initialApiBaseUrlOverrideProvider.overrideWithValue(apiBaseUrlOverride),
        momentMediaDirectoryProvider.overrideWithValue(mediaDirectory),
      ],
      child: const MomentPathApp(),
    ),
  );
}
