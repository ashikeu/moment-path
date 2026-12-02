import 'dart:async';
import 'dart:convert';

import 'package:drift/native.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:moment_path/data/local/app_database.dart';
import 'package:moment_path/data/local/dao/outbox_dao.dart';
import 'package:moment_path/features/tracking/data/tracking_dao.dart';
import 'package:moment_path/features/tracking/data/tracking_payloads.dart';
import 'package:moment_path/features/tracking/domain/location_fix.dart';
import 'package:moment_path/features/tracking/domain/tracking_profile.dart';
import 'package:moment_path/features/tracking/domain/tracking_snapshot.dart';
import 'package:moment_path/features/tracking/service/location_source.dart';
import 'package:moment_path/features/tracking/service/tracking_recorder.dart';

/// A location source the test drives by hand.
///
/// This is what the abstraction over `geolocator` is for. Every rule in the recorder — the
/// quality pipeline, gap detection, batching, restart recovery — is exercised here with ordinary
/// values and a controlled clock, none of which is possible against a real GPS.
class FakeLocationSource implements LocationSource {
  FakeLocationSource({this.available = true});

  final StreamController<LocationFix> _controller =
      StreamController<LocationFix>.broadcast();

  bool available;
  int subscribeCount = 0;

  @override
  Future<bool> isAvailable() async => available;

  @override
  Future<LocationFix?> currentFix(TrackingProfile profile) async => null;

  @override
  Stream<LocationFix> watchFixes(TrackingProfile profile) {
    subscribeCount++;

    return _controller.stream;
  }

  void emit(LocationFix fix) => _controller.add(fix);

  void fail(LocationStreamFault fault) =>
      _controller.addError(LocationStreamException(fault));

  Future<void> close() => _controller.close();
}

void main() {
  late AppDatabase database;
  late TrackingDao tracking;
  late OutboxDao outbox;
  late FakeLocationSource source;
  late TrackingRecorder recorder;

  var now = DateTime.utc(2026, 11, 26, 9);

  setUp(() {
    now = DateTime.utc(2026, 11, 26, 9);
    database = AppDatabase(NativeDatabase.memory());
    tracking = TrackingDao(database);
    outbox = OutboxDao(database);
    source = FakeLocationSource();

    recorder = TrackingRecorder(
      tracking,
      outbox,
      source,
      clock: () => now,
      batchSize: 3,
      flushInterval: const Duration(minutes: 1),
      resubscribeDelay: const Duration(seconds: 30),
    );
  });

  tearDown(() async {
    await recorder.dispose();
    await source.close();
    await database.close();
  });

  LocationFix fix({
    double latitude = 23.8103,
    double longitude = 90.4125,
    double accuracy = 8,
    Duration offset = Duration.zero,
    bool isMocked = false,
  }) =>
      LocationFix(
        recordedAt: DateTime.utc(2026, 11, 26, 9).add(offset),
        latitude: latitude,
        longitude: longitude,
        accuracyMeters: accuracy,
        isMocked: isMocked,
      );

  void advance(Duration duration) => now = now.add(duration);

  Future<List<OutboxEntry>> queued() =>
      database.select(database.outboxEntries).get();

  Future<List<OutboxEntry>> queuedOfType(String type) async {
    final entries = await queued();

    return entries.where((entry) => entry.operationType == type).toList();
  }

  group('starting', () {
    test('creates the journey and queues its start before any fix arrives', () async {
      // A journey the user started must exist even if the first fix never does, and the server
      // has to learn about it whenever the queue drains rather than when the network is up.
      final snapshot = await recorder.start(profile: TrackingProfile.accuracyFirst);

      expect(snapshot.status, TrackingStatus.recording);
      expect(snapshot.clientJourneyId, isNotNull);
      expect(snapshot.profile, TrackingProfile.accuracyFirst);
      expect(snapshot.pointCount, 0);

      final journey = await tracking.findJourney(snapshot.clientJourneyId!);

      expect(journey!.state, JourneyRecordingState.recording);
      expect(journey.profileName, 'accuracyFirst');
      expect(journey.startedAt, now);

      final starts = await queuedOfType(TrackingOperations.journeyStart);
      expect(starts.length, 1);

      final payload = jsonDecode(starts.single.payload) as Map<String, dynamic>;
      expect(payload['clientJourneyId'], snapshot.clientJourneyId);
      expect(payload['profileName'], 'accuracyFirst');
    });

    test('starting twice does not create a second journey', () async {
      final first = await recorder.start();
      final second = await recorder.start();

      expect(second.clientJourneyId, first.clientJourneyId);
      expect((await tracking.recentJourneys()).length, 1);
    });

    test('subscribes to the location stream', () async {
      await recorder.start();

      expect(source.subscribeCount, 1);
    });

    test('records a gap instead of failing when location is unavailable', () async {
      // Location being off or unpermitted is a state of the device, not an exception. The
      // honest response is a recorded gap the user can act on.
      source.available = false;

      final snapshot = await recorder.start();

      expect(snapshot.status, TrackingStatus.interrupted);
      expect(snapshot.hasOpenGap, isTrue);
      expect(snapshot.openGapReason, TrackingGapReason.permissionRevoked);
      expect(source.subscribeCount, 0);
    });
  });

  group('recording fixes', () {
    test('stores an accepted fix and measures the route', () async {
      final started = await recorder.start();

      await recorder.handleFix(fix());
      await recorder.handleFix(
        fix(latitude: 23.8113, offset: const Duration(seconds: 20)),
      );

      final journey = await tracking.findJourney(started.clientJourneyId!);

      expect(journey!.pointCount, 2);
      expect(journey.acceptedPointCount, 2);
      expect(journey.distanceMeters, inInclusiveRange(105, 118));
    });

    test('keeps an excluded fix without letting it shape the route', () async {
      final started = await recorder.start();

      await recorder.handleFix(fix());
      await recorder.handleFix(
        fix(latitude: 23.9103, accuracy: 500, offset: const Duration(seconds: 20)),
      );

      final journey = await tracking.findJourney(started.clientJourneyId!);

      expect(journey!.pointCount, 2);
      expect(journey.acceptedPointCount, 1);
      expect(journey.distanceMeters, 0);

      final stored = await tracking.fixesForJourney(started.clientJourneyId!);
      expect(
        stored.last.exclusionReason,
        LocationExclusionReason.lowAccuracy,
      );
    });

    test('ignores fixes that arrive while paused', () async {
      // A fix that arrives after a pause belongs to the gap, not to the route. Counting it
      // would make a paused journey keep growing.
      final started = await recorder.start();
      await recorder.pause();

      await recorder.handleFix(fix(offset: const Duration(seconds: 30)));

      final journey = await tracking.findJourney(started.clientJourneyId!);
      expect(journey!.pointCount, 0);
    });

    test('ignores fixes when no journey is open', () async {
      await recorder.handleFix(fix());

      expect(await tracking.recentJourneys(), isEmpty);
    });

    test('reports the reason the last fix was excluded', () async {
      // A journey that looks stalled while fixes are in fact arriving needs a visible
      // explanation, or the user concludes the app is broken.
      await recorder.start();

      await recorder.handleFix(fix(isMocked: true));

      final snapshot = await recorder.publishSnapshot();

      expect(snapshot.lastExclusionReason, LocationExclusionReason.mockLocation);
      expect(snapshot.excludedPointCount, 1);
    });
  });

  group('batching', () {
    test('queues a batch once enough fixes have accumulated', () async {
      final started = await recorder.start();

      for (var index = 0; index < 3; index++) {
        await recorder.handleFix(fix(offset: Duration(seconds: 20 * index)));
      }

      final batches = await queuedOfType(TrackingOperations.journeyPoints);
      expect(batches.length, 1);

      final payload = jsonDecode(batches.single.payload) as Map<String, dynamic>;
      expect(TrackingPayloads.pointIdsIn(payload).length, 3);
      expect(payload['clientJourneyId'], started.clientJourneyId);

      // Queued fixes are not offered again, so the next batch cannot repeat them.
      expect(await tracking.unqueuedFixCount(started.clientJourneyId!), 0);
    });

    test('a batch carries the fix exactly as stored', () async {
      await recorder.start();

      await recorder.handleFix(
        LocationFix(
          recordedAt: DateTime.utc(2026, 11, 26, 9, 0, 7, 250),
          latitude: 23.8103,
          longitude: 90.4125,
          accuracyMeters: 8,
          altitudeMeters: 12.5,
          speedMetersPerSecond: 1.4,
          headingDegrees: 275,
        ),
      );

      await recorder.flush();

      final payload =
          jsonDecode((await queuedOfType(TrackingOperations.journeyPoints)).single.payload)
              as Map<String, dynamic>;

      final point = (payload['points'] as List).single as Map<String, dynamic>;

      expect(point['latitude'], 23.8103);
      expect(point['longitude'], 90.4125);
      expect(point['accuracyMeters'], 8);
      expect(point['altitudeMeters'], 12.5);
      expect(point['headingDegrees'], 275);
      expect(point['recordedAt'], '2026-11-26T09:00:07.250Z');
      expect(point.containsKey('exclusionReason'), isFalse);
    });

    test('an absent optional field is omitted rather than sent as a zero', () async {
      // Zero heading and no heading mean different things, and the platform reports zero for a
      // field it does not have. Sending the zero would invent data.
      await recorder.start();

      await recorder.handleFix(fix());
      await recorder.flush();

      final payload =
          jsonDecode((await queuedOfType(TrackingOperations.journeyPoints)).single.payload)
              as Map<String, dynamic>;

      final point = (payload['points'] as List).single as Map<String, dynamic>;

      expect(point.containsKey('headingDegrees'), isFalse);
      expect(point.containsKey('speedMetersPerSecond'), isFalse);
      expect(point.containsKey('altitudeMeters'), isFalse);
    });

    test('a tick flushes a partial batch once the interval has passed', () async {
      // A stationary user produces almost no fixes, and their journey still has to reach the
      // server rather than waiting for a batch that will never fill.
      await recorder.start();
      await recorder.handleFix(fix());

      expect(await queuedOfType(TrackingOperations.journeyPoints), isEmpty);

      advance(const Duration(minutes: 2));
      await recorder.tick();

      expect((await queuedOfType(TrackingOperations.journeyPoints)).length, 1);
    });

    test('flushing with nothing pending queues nothing', () async {
      await recorder.start();
      await recorder.flush();

      expect(await queuedOfType(TrackingOperations.journeyPoints), isEmpty);
    });

    test('an excluded fix is still synchronised', () async {
      // The raw tier is append-only on the server too. An excluded fix is evidence about what
      // the device saw, and withholding it would make a wrong-looking route unexplainable.
      await recorder.start();

      await recorder.handleFix(fix(isMocked: true));
      await recorder.flush();

      final payload =
          jsonDecode((await queuedOfType(TrackingOperations.journeyPoints)).single.payload)
              as Map<String, dynamic>;

      final point = (payload['points'] as List).single as Map<String, dynamic>;

      expect(point['exclusionReason'], 'mockLocation');
      expect(point['isMocked'], isTrue);
    });
  });

  group('pause and resume', () {
    test('pausing opens a user gap, queues the pause and flushes', () async {
      final started = await recorder.start();
      await recorder.handleFix(fix());

      final snapshot = await recorder.pause();

      expect(snapshot.status, TrackingStatus.paused);
      expect(snapshot.openGapReason, TrackingGapReason.userPaused);

      final journey = await tracking.findJourney(started.clientJourneyId!);
      expect(journey!.state, JourneyRecordingState.paused);

      expect((await queuedOfType(TrackingOperations.journeyPause)).length, 1);

      // Flushed on pause so that what has been recorded starts syncing rather than waiting for
      // a resume that may never come.
      expect((await queuedOfType(TrackingOperations.journeyPoints)).length, 1);
    });

    test('resuming closes the gap and queues the resume', () async {
      final started = await recorder.start();
      await recorder.pause();

      advance(const Duration(minutes: 10));

      final snapshot = await recorder.resume();

      expect(snapshot.status, TrackingStatus.recording);
      expect(snapshot.hasOpenGap, isFalse);

      final gap = (await tracking.gapsForJourney(started.clientJourneyId!)).single;
      expect(gap.reason, TrackingGapReason.userPaused);
      expect(gap.endedAt, now);

      expect((await queuedOfType(TrackingOperations.journeyResume)).length, 1);
    });

    test('pausing twice changes nothing', () async {
      final started = await recorder.start();

      await recorder.pause();
      await recorder.pause();

      expect((await tracking.gapsForJourney(started.clientJourneyId!)).length, 1);
      expect((await queuedOfType(TrackingOperations.journeyPause)).length, 1);
    });

    test('the pause gap is queued with its end once it closes', () async {
      // The server has the open gap but still believes it is open, so the close has to travel
      // as well, or a finished journey keeps an interruption that never ended.
      final started = await recorder.start();

      await recorder.pause();
      await recorder.resume();
      await recorder.handleFix(fix(offset: const Duration(minutes: 11)));
      await recorder.flush();

      final batches = await queuedOfType(TrackingOperations.journeyPoints);
      final last = jsonDecode(batches.last.payload) as Map<String, dynamic>;
      final gaps = last['gaps'] as List;

      expect(gaps, hasLength(1));
      expect((gaps.single as Map)['endedAt'], isNotNull);
      expect((gaps.single as Map)['reason'], 'userPaused');
      expect(started.clientJourneyId, isNotNull);
    });
  });

  group('interruptions', () {
    test('a stream fault opens a gap with its real reason', () async {
      await recorder.start();
      await recorder.handleFix(fix());

      await recorder.reportUnavailable(TrackingGapReason.locationServicesDisabled);

      final snapshot = await recorder.publishSnapshot();

      expect(snapshot.status, TrackingStatus.interrupted);
      expect(snapshot.openGapReason, TrackingGapReason.locationServicesDisabled);
    });

    test('a fix arriving again closes the gap and resumes recording', () async {
      final started = await recorder.start();
      await recorder.handleFix(fix());
      await recorder.reportUnavailable(TrackingGapReason.serviceStopped);

      await recorder.handleFix(fix(offset: const Duration(minutes: 5)));

      final snapshot = await recorder.publishSnapshot();

      expect(snapshot.status, TrackingStatus.recording);
      expect(snapshot.hasOpenGap, isFalse);

      final gap = (await tracking.gapsForJourney(started.clientJourneyId!)).single;
      expect(gap.endedAt, isNotNull);
      expect(gap.reason, TrackingGapReason.serviceStopped);
    });

    test('silence longer than the profile allows is recorded as a gap', () async {
      // Six missed intervals on the balanced profile, floored at three minutes. Nothing
      // arriving is exactly the case a fix-driven check cannot notice.
      await recorder.start();
      await recorder.handleFix(fix());

      advance(const Duration(minutes: 2));
      await recorder.tick();

      expect((await recorder.publishSnapshot()).hasOpenGap, isFalse);

      advance(const Duration(minutes: 5));
      final snapshot = await recorder.tick();

      expect(snapshot.hasOpenGap, isTrue);
      expect(snapshot.openGapReason, TrackingGapReason.noFixAvailable);
      expect(snapshot.status, TrackingStatus.interrupted);
    });

    test('a journey that never received a fix still reports the gap', () async {
      // Measured from the journey start when no fix has ever arrived, rather than waiting for
      // one that is not coming.
      await recorder.start();

      advance(const Duration(minutes: 10));
      final snapshot = await recorder.tick();

      expect(snapshot.hasOpenGap, isTrue);
      expect(snapshot.openGapReason, TrackingGapReason.noFixAvailable);
    });

    test('a faulted stream is retried after the delay', () async {
      await recorder.start();
      expect(source.subscribeCount, 1);

      await recorder.reportUnavailable(TrackingGapReason.locationServicesDisabled);

      advance(const Duration(seconds: 10));
      await recorder.tick();
      expect(source.subscribeCount, 1, reason: 'too soon to retry');

      advance(const Duration(seconds: 40));
      await recorder.tick();
      expect(source.subscribeCount, 2);
    });

    test('a retry while location is still unavailable does not open a second gap', () async {
      source.available = false;
      await recorder.start();

      final journeyId = (await tracking.activeJourney())!.clientJourneyId;

      advance(const Duration(minutes: 1));
      await recorder.tick();

      expect((await tracking.gapsForJourney(journeyId)).length, 1);
    });
  });

  group('stopping', () {
    test('queues the remaining fixes before the stop', () async {
      // The queue delivers in order and halts on failure, so the points have to be queued
      // first to arrive while the journey is still open on the server.
      final started = await recorder.start();
      await recorder.handleFix(fix());

      final snapshot = await recorder.stop();

      expect(snapshot.status, TrackingStatus.idle);
      expect(snapshot.clientJourneyId, isNull);

      final entries = await queued();
      final types = entries.map((entry) => entry.operationType).toList();

      expect(types.indexOf(TrackingOperations.journeyPoints),
          lessThan(types.indexOf(TrackingOperations.journeyComplete)));

      final journey = await tracking.findJourney(started.clientJourneyId!);
      expect(journey!.state, JourneyRecordingState.completed);
      expect(journey.endedAt, now);
    });

    test('closes an open gap at the moment of stopping', () async {
      final started = await recorder.start();
      await recorder.reportUnavailable(TrackingGapReason.serviceStopped);

      advance(const Duration(minutes: 3));
      await recorder.stop();

      final gap = (await tracking.gapsForJourney(started.clientJourneyId!)).single;

      expect(gap.endedAt, now);
    });

    test('stopping with no journey open does nothing', () async {
      final snapshot = await recorder.stop();

      expect(snapshot.status, TrackingStatus.idle);
      expect(await queued(), isEmpty);
    });

    test('the queued completion carries the device end time', () async {
      await recorder.start();

      advance(const Duration(minutes: 42));
      await recorder.stop();

      final payload =
          jsonDecode((await queuedOfType(TrackingOperations.journeyComplete)).single.payload)
              as Map<String, dynamic>;

      expect(payload['endedAt'], now.toIso8601String());
    });
  });

  group('restart recovery', () {
    test('adopts an open journey and records the time that was missed', () async {
      // The process can be killed at any moment. When it comes back, the honest thing is to
      // say those minutes were not recorded, not to resume and leave a straight line.
      final started = await recorder.start();
      await recorder.handleFix(fix());

      advance(const Duration(minutes: 30));

      final revived = TrackingRecorder(
        tracking,
        outbox,
        source,
        clock: () => now,
      );

      final snapshot = await revived.adoptOpenJourney();

      expect(snapshot.clientJourneyId, started.clientJourneyId);
      expect(snapshot.status, TrackingStatus.recording);
      expect(snapshot.openGapReason, TrackingGapReason.appRestarted);

      await revived.dispose();
    });

    test('a brief restart does not invent a gap', () async {
      await recorder.start();
      await recorder.handleFix(fix());

      advance(const Duration(seconds: 30));

      final revived = TrackingRecorder(tracking, outbox, source, clock: () => now);
      final snapshot = await revived.adoptOpenJourney();

      expect(snapshot.hasOpenGap, isFalse);

      await revived.dispose();
    });

    test('a journey left paused is adopted as paused and not resumed', () async {
      // Resuming on the user's behalf would start recording they did not ask for.
      await recorder.start();
      await recorder.pause();

      advance(const Duration(hours: 2));

      final revived = TrackingRecorder(tracking, outbox, source, clock: () => now);
      final snapshot = await revived.adoptOpenJourney();

      expect(snapshot.status, TrackingStatus.paused);
      expect(snapshot.openGapReason, TrackingGapReason.userPaused);

      await revived.dispose();
    });

    test('adopting restores the profile the journey was recorded with', () async {
      await recorder.start(profile: TrackingProfile.batteryFirst);

      final revived = TrackingRecorder(tracking, outbox, source, clock: () => now);

      expect(
        (await revived.adoptOpenJourney()).profile,
        TrackingProfile.batteryFirst,
      );

      await revived.dispose();
    });

    test('nothing to adopt leaves the recorder idle', () async {
      final snapshot = await recorder.adoptOpenJourney();

      expect(snapshot.status, TrackingStatus.idle);
      expect(snapshot.clientJourneyId, isNull);
    });

    test('a stopped journey is never adopted', () async {
      await recorder.start();
      await recorder.stop();

      final revived = TrackingRecorder(tracking, outbox, source, clock: () => now);

      expect((await revived.adoptOpenJourney()).status, TrackingStatus.idle);

      await revived.dispose();
    });
  });

  group('snapshots', () {
    test('report what is still waiting to be queued', () async {
      await recorder.start();
      await recorder.handleFix(fix());
      await recorder.handleFix(fix(offset: const Duration(seconds: 20)));

      final snapshot = await recorder.publishSnapshot();

      expect(snapshot.pendingUploadCount, 2);
    });

    test('are emitted as recording progresses', () async {
      final seen = <TrackingStatus>[];
      final subscription = recorder.snapshots.listen((s) => seen.add(s.status));

      await recorder.start();
      await recorder.handleFix(fix());
      await recorder.pause();
      await recorder.stop();

      await subscription.cancel();

      expect(seen, contains(TrackingStatus.recording));
      expect(seen, contains(TrackingStatus.paused));
      expect(seen.last, TrackingStatus.idle);
    });
  });
}
