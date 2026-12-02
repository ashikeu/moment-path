import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../../data/local/dao/settings_dao.dart';
import '../../../data/local/providers.dart';
import '../../../services/sync/outbox_worker.dart';
import '../data/journey_api.dart';
import '../data/tracking_dao.dart';
import '../data/tracking_sync_handlers.dart';
import '../domain/tracking_profile.dart';
import '../service/location_source.dart';
import '../service/tracking_recorder.dart';

final trackingDaoProvider = Provider<TrackingDao>(
  (ref) => TrackingDao(ref.watch(databaseProvider)),
);

/// The production location source.
///
/// Overridden in tests, and the one place to change if the device spike finds that `geolocator`
/// cannot be relied on inside the foreground-service isolate (R-12).
final locationSourceProvider = Provider<LocationSource>(
  (ref) => const GeolocatorLocationSource(),
);

/// The recorder the user interface drives.
///
/// There can be a second recorder inside the foreground-service isolate, with its own database
/// connection, because that isolate cannot reach these providers. Both read and write the same
/// journey rows, and both are safe to do so: the journey identifier is the primary key, fixes
/// are inserted once by identifier, and the counters are updated inside transactions.
final trackingRecorderProvider = Provider<TrackingRecorder>((ref) {
  final recorder = TrackingRecorder(
    ref.watch(trackingDaoProvider),
    ref.watch(outboxDaoProvider),
    ref.watch(locationSourceProvider),
  );

  ref.onDispose(recorder.dispose);

  return recorder;
});

/// Journeys recorded on this device, newest first.
final recordedJourneysProvider = StreamProvider(
  (ref) => ref.watch(trackingDaoProvider).watchRecentJourneys(),
);

/// The outbox worker, wired with every tracking handler.
final outboxWorkerProvider = Provider<OutboxWorker>((ref) {
  return OutboxWorker(
    ref.watch(outboxDaoProvider),
    handlers: trackingOutboxHandlers(
      ref.watch(journeyApiProvider),
      ref.watch(trackingDaoProvider),
    ),
  );
});

/// The tracking profile, persisted on the device.
///
/// A user-selectable setting by decision: the three profiles are the real control surface over
/// accuracy and battery, since the package choice does not affect per-fix accuracy (D-29).
///
/// Changing it mid-journey is deliberately not applied to the journey in progress. The stored
/// profile is what explains the shape of a recorded route, and rewriting it halfway through
/// would leave a journey whose sampling cannot be accounted for.
class TrackingProfileSetting extends AsyncNotifier<TrackingProfile> {
  static const String settingKey = 'tracking_profile';

  @override
  Future<TrackingProfile> build() async {
    final stored = await _settings.read(settingKey);

    return TrackingProfile.fromName(stored);
  }

  SettingsDao get _settings => SettingsDao(ref.read(databaseProvider));

  Future<void> select(TrackingProfile profile) async {
    await _settings.write(settingKey, profile.name);

    state = AsyncData(profile);
  }
}

final trackingProfileProvider =
    AsyncNotifierProvider<TrackingProfileSetting, TrackingProfile>(
  TrackingProfileSetting.new,
);
