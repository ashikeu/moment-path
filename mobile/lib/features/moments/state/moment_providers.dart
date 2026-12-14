import 'dart:io';

import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../../data/local/app_database.dart';
import '../../../data/local/providers.dart';
import '../data/moment_dao.dart';
import '../data/moment_media_store.dart';
import '../data/moments_api.dart';
import '../domain/moment_place.dart';
import '../service/moment_camera.dart';
import '../service/moment_capture_service.dart';
import '../service/moment_edit_service.dart';

/// The directory captured media is kept in.
///
/// Overridden in `main` with a directory resolved before the first frame, the same arrangement
/// `databaseProvider` uses and for the same reason: `path_provider` is asynchronous, and a
/// synchronous provider that resolved it lazily would either block a frame or hand out a store
/// pointing at the wrong place until the future completed. Resolving it once at start-up means
/// every reader gets the real directory or the app has not started.
///
/// Throwing rather than defaulting is deliberate. A default - the system temporary directory,
/// say - would be a place the operating system empties, and the failure would be a user's queued
/// photo quietly disappearing rather than a crash on the first run in a test.
final momentMediaDirectoryProvider = Provider<Directory>((ref) {
  throw StateError(
    'momentMediaDirectoryProvider must be overridden in ProviderScope. See main().',
  );
});

final momentMediaStoreProvider = Provider<MomentMediaStore>(
  (ref) => MomentMediaStore(ref.watch(momentMediaDirectoryProvider)),
);

/// The camera.
///
/// A provider so a widget test can supply one that does not need hardware: no test can open a
/// real camera, and a capture screen written directly against the plugin would be a screen with
/// no tests - including no test of the 15-second cap or the retake path, which are the rules worth
/// testing on it.
final momentCameraProvider = Provider<MomentCamera>(
  (ref) => PluginMomentCamera(),
);

final momentDaoProvider = Provider<MomentDao>(
  (ref) => MomentDao(ref.watch(databaseProvider), ref.watch(outboxDaoProvider)),
);

final momentEditServiceProvider = Provider<MomentEditService>(
  (ref) => MomentEditService(
    ref.watch(momentsApiProvider),
    ref.watch(momentDaoProvider),
    ref.watch(momentMediaStoreProvider),
  ),
);

final momentCaptureServiceProvider = Provider<MomentCaptureService>(
  (ref) => MomentCaptureService(
    ref.watch(momentDaoProvider),
    ref.watch(momentMediaStoreProvider),
  ),
);

/// Moments captured on this device, newest first.
///
/// The device's own rows rather than the server's list, so the screen shows a Moment the instant
/// it is captured and keeps showing it while it waits in the queue. Reading the server here would
/// make a capture appear to fail whenever there was no signal, which is the situation this whole
/// feature is built for.
final capturedMomentsProvider = StreamProvider<List<CapturedMoment>>(
  (ref) => ref.watch(momentDaoProvider).watchRecent(),
);

/// Every Moment this device holds, grouped into the places they happened at.
///
/// Separate from [capturedMomentsProvider] because the two want different things from the same
/// table: a list wants the recent ones, a map wants all of them (see `MomentDao.watchAll`). Both
/// are live queries over the same rows, so a capture appears on the list and on the map in the same
/// frame.
///
/// The grouping is done here rather than in the widget so that the map is handed values and a test
/// can hand it others.
final capturedPlacesProvider = StreamProvider<List<CapturedPlace>>(
  (ref) => ref
      .watch(momentDaoProvider)
      .watchAll()
      .map(CapturedPlace.group),
);

/// One captured Moment, watched by its identifier.
///
/// Auto-disposed, because it exists for a screen that is open on one Moment. Keeping a stream per
/// Moment the user has ever looked at would mean a live query for each, and a list of fifty would
/// leave fifty behind.
final capturedMomentProvider =
    StreamProvider.autoDispose.family<CapturedMoment?, String>(
  (ref, clientMomentId) =>
      ref.watch(momentDaoProvider).watchOne(clientMomentId),
);

/// Moments this device is still holding: queued, refused, or never handed over.
///
/// Watched separately from the list so that "3 waiting to upload" can be shown honestly, which
/// the approved rules require: pending data is never allowed to look delivered.
final unsyncedMomentsProvider = StreamProvider<List<CapturedMoment>>(
  (ref) => ref.watch(momentDaoProvider).watchUnsynced(),
);
