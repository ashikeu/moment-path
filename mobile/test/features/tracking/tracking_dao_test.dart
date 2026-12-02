import 'package:drift/native.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:moment_path/data/local/app_database.dart';
import 'package:moment_path/features/tracking/data/tracking_dao.dart';
import 'package:moment_path/features/tracking/domain/location_fix.dart';

/// Tests for the on-device tracking store.
///
/// This is the local source of truth for capture, so the properties asserted here are the ones
/// the product promises: a fix is never counted twice, an excluded fix is kept but does not
/// shape the route, gaps are rows rather than inferences, and a stopped journey stays stopped.
void main() {
  late AppDatabase database;
  late TrackingDao dao;

  final startedAt = DateTime.utc(2026, 11, 26, 9);

  setUp(() {
    database = AppDatabase(NativeDatabase.memory());
    dao = TrackingDao(database);
  });

  tearDown(() async {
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
        recordedAt: startedAt.add(offset),
        latitude: latitude,
        longitude: longitude,
        accuracyMeters: accuracy,
        altitudeMeters: 12.5,
        speedMetersPerSecond: 1.4,
        headingDegrees: 275,
        isMocked: isMocked,
      );

  Future<void> startJourney([String id = 'j1']) => dao.startJourney(
        clientJourneyId: id,
        profileName: 'balanced',
        startedAt: startedAt,
      );

  Future<bool> record(
    String pointId, {
    String journey = 'j1',
    LocationFix? value,
    LocationExclusionReason? exclusion,
  }) =>
      dao.recordFix(
        clientJourneyId: journey,
        clientPointId: pointId,
        fix: value ?? fix(),
        exclusionReason: exclusion,
      );

  group('journeys', () {
    test('start creates a recording journey with nothing in it', () async {
      await startJourney();

      final journey = await dao.findJourney('j1');

      expect(journey, isNotNull);
      expect(journey!.state, JourneyRecordingState.recording);
      expect(journey.startedAt, startedAt);
      expect(journey.pointCount, 0);
      expect(journey.distanceMeters, 0);
      expect(journey.endedAt, isNull);
    });

    test('a repeated start does not reset a journey already underway', () async {
      await startJourney();
      await record('p1');

      await dao.startJourney(
        clientJourneyId: 'j1',
        profileName: 'accuracyFirst',
        startedAt: startedAt.add(const Duration(hours: 1)),
      );

      final journey = await dao.findJourney('j1');

      expect(journey!.pointCount, 1);
      expect(journey.startedAt, startedAt);
      expect(journey.profileName, 'balanced');
    });

    test('activeJourney finds an open journey and ignores a stopped one', () async {
      await startJourney('finished');
      await dao.completeJourney('finished', startedAt.add(const Duration(minutes: 10)));

      expect(await dao.activeJourney(), isNull);

      await dao.startJourney(
        clientJourneyId: 'open',
        profileName: 'balanced',
        startedAt: startedAt.add(const Duration(hours: 1)),
      );

      expect((await dao.activeJourney())!.clientJourneyId, 'open');
    });

    test('a paused journey is still open', () async {
      await startJourney();
      await dao.setJourneyState('j1', JourneyRecordingState.paused);

      expect((await dao.activeJourney())!.clientJourneyId, 'j1');
    });

    test('completing twice keeps the first end time', () async {
      // The first stop is when the user actually stopped. A later call must not rewrite it.
      await startJourney();

      final firstEnd = startedAt.add(const Duration(minutes: 20));

      await dao.completeJourney('j1', firstEnd);
      await dao.completeJourney('j1', startedAt.add(const Duration(hours: 3)));

      final journey = await dao.findJourney('j1');

      expect(journey!.endedAt, firstEnd);
      expect(journey.state, JourneyRecordingState.completed);
    });

    test('an end before the start is clamped rather than stored', () async {
      // A device clock that moved backwards must not produce a journey that ended before it
      // began: every duration computed from it afterwards would be negative.
      await startJourney();

      await dao.completeJourney('j1', startedAt.subtract(const Duration(minutes: 5)));

      expect((await dao.findJourney('j1'))!.endedAt, startedAt);
    });
  });

  group('fixes', () {
    test('an accepted fix is counted and measured', () async {
      await startJourney();

      await record('p1');
      await record(
        'p2',
        value: fix(latitude: 23.8113, offset: const Duration(seconds: 20)),
      );

      final journey = await dao.findJourney('j1');

      expect(journey!.pointCount, 2);
      expect(journey.acceptedPointCount, 2);

      // 0.001 degrees of latitude is about 111 m.
      expect(journey.distanceMeters, inInclusiveRange(105, 118));
      expect(journey.lastAcceptedAt, startedAt.add(const Duration(seconds: 20)));
    });

    test('an excluded fix is stored with its original values but shapes nothing', () async {
      await startJourney();

      await record('p1');
      await record(
        'p2',
        value: fix(latitude: 23.9103, accuracy: 480, offset: const Duration(seconds: 20)),
        exclusion: LocationExclusionReason.lowAccuracy,
      );

      final journey = await dao.findJourney('j1');

      expect(journey!.pointCount, 2);
      expect(journey.acceptedPointCount, 1);
      expect(journey.distanceMeters, 0);

      final stored = await dao.fixesForJourney('j1');
      final excluded = stored.firstWhere((row) => row.clientPointId == 'p2');

      expect(excluded.latitude, 23.9103);
      expect(excluded.accuracyMeters, 480);
      expect(excluded.exclusionReason, LocationExclusionReason.lowAccuracy);
    });

    test('the same point identifier is never stored or counted twice', () async {
      // A replayed platform callback must not inflate the journey, and must certainly not
      // double its distance.
      await startJourney();

      expect(await record('p1'), isTrue);
      expect(await record('p1'), isFalse);

      expect((await dao.findJourney('j1'))!.pointCount, 1);
      expect((await dao.fixesForJourney('j1')).length, 1);
    });

    test('a fix arriving out of order does not stretch the running distance', () async {
      await startJourney();

      await record('p1');
      await record(
        'p2',
        value: fix(latitude: 23.8113, offset: const Duration(seconds: 60)),
      );

      final afterInOrder = (await dao.findJourney('j1'))!.distanceMeters;

      await record(
        'p3',
        value: fix(latitude: 23.9000, offset: const Duration(seconds: 30)),
      );

      final journey = await dao.findJourney('j1');

      expect(journey!.distanceMeters, afterInOrder);
      expect(journey.acceptedPointCount, 3);
      expect(journey.lastAcceptedAt, startedAt.add(const Duration(seconds: 60)));
    });

    test('lastAcceptedFix ignores excluded fixes', () async {
      // The quality pipeline measures the next fix against the last *accepted* one. Measuring
      // against an excluded fix would let one bad reading distort the next judgement.
      await startJourney();

      await record('p1');
      await record(
        'p2',
        value: fix(latitude: 23.9103, offset: const Duration(seconds: 20)),
        exclusion: LocationExclusionReason.implausibleSpeed,
      );

      final last = await dao.lastAcceptedFix('j1');

      expect(last!.clientPointId, 'p1');
    });

    test('optional fields the platform did not report stay null', () async {
      await startJourney();

      await dao.recordFix(
        clientJourneyId: 'j1',
        clientPointId: 'p1',
        fix: LocationFix(
          recordedAt: startedAt,
          latitude: 23.8103,
          longitude: 90.4125,
          accuracyMeters: 8,
        ),
        exclusionReason: null,
      );

      final stored = (await dao.fixesForJourney('j1')).single;

      expect(stored.altitudeMeters, isNull);
      expect(stored.speedMetersPerSecond, isNull);
      expect(stored.headingDegrees, isNull);
    });
  });

  group('queueing', () {
    test('only unqueued fixes are offered for a batch', () async {
      await startJourney();

      await record('p1');
      await record('p2', value: fix(offset: const Duration(seconds: 20)));

      expect(await dao.unqueuedFixCount('j1'), 2);

      await dao.markFixesQueued(['p1']);

      final remaining = await dao.unqueuedFixes('j1');

      expect(remaining.map((row) => row.clientPointId), ['p2']);
      expect(await dao.unqueuedFixCount('j1'), 1);
    });

    test('a server rejection is recorded against the fix without altering it', () async {
      // The fix stays on the device, so nothing is lost; the note is what lets the user be told
      // that part of a journey never reached the server.
      await startJourney();
      await record('p1');

      await dao.markFixesRejectedByServer({'p1': 'outsideJourneyWindow'});

      final stored = (await dao.fixesForJourney('j1')).single;

      expect(stored.serverRejectionReason, 'outsideJourneyWindow');
      expect(stored.latitude, 23.8103);
      expect(await dao.serverRejectedFixCount('j1'), 1);
    });
  });

  group('gaps', () {
    test('opening a gap records a row and counts it', () async {
      await startJourney();

      await dao.openGap(
        clientJourneyId: 'j1',
        clientGapId: 'g1',
        startedAt: startedAt.add(const Duration(minutes: 5)),
        reason: TrackingGapReason.serviceStopped,
      );

      final gaps = await dao.gapsForJourney('j1');

      expect(gaps.single.clientGapId, 'g1');
      expect(gaps.single.endedAt, isNull);
      expect(gaps.single.reason, TrackingGapReason.serviceStopped);
      expect((await dao.findJourney('j1'))!.gapCount, 1);
    });

    test('a second gap is not opened while one is already open', () async {
      // Two overlapping gaps would be reported as two interruptions when one thing happened.
      await startJourney();

      final first = await dao.openGap(
        clientJourneyId: 'j1',
        clientGapId: 'g1',
        startedAt: startedAt.add(const Duration(minutes: 5)),
        reason: TrackingGapReason.noFixAvailable,
      );

      final second = await dao.openGap(
        clientJourneyId: 'j1',
        clientGapId: 'g2',
        startedAt: startedAt.add(const Duration(minutes: 6)),
        reason: TrackingGapReason.serviceStopped,
      );

      expect(second, first);
      expect((await dao.gapsForJourney('j1')).length, 1);
      expect((await dao.findJourney('j1'))!.gapCount, 1);
    });

    test('closing a gap clears the queued flag so the close is sent too', () async {
      // The server already has the gap but still believes it is open, so the close has to be
      // queued even though the open was synchronised.
      await startJourney();

      await dao.openGap(
        clientJourneyId: 'j1',
        clientGapId: 'g1',
        startedAt: startedAt.add(const Duration(minutes: 5)),
        reason: TrackingGapReason.userPaused,
      );

      await dao.markGapsQueued(['g1']);
      expect(await dao.unqueuedGaps('j1'), isEmpty);

      final closed = await dao.closeOpenGap(
        clientJourneyId: 'j1',
        endedAt: startedAt.add(const Duration(minutes: 9)),
      );

      expect(closed, isNotNull);
      expect(closed!.endedAt, startedAt.add(const Duration(minutes: 9)));
      expect((await dao.unqueuedGaps('j1')).single.clientGapId, 'g1');
    });

    test('closing when nothing is open does nothing', () async {
      await startJourney();

      expect(
        await dao.closeOpenGap(clientJourneyId: 'j1', endedAt: startedAt),
        isNull,
      );
    });

    test('a gap cannot be closed before it started', () async {
      await startJourney();

      await dao.openGap(
        clientJourneyId: 'j1',
        clientGapId: 'g1',
        startedAt: startedAt.add(const Duration(minutes: 5)),
        reason: TrackingGapReason.unknown,
      );

      final closed = await dao.closeOpenGap(
        clientJourneyId: 'j1',
        endedAt: startedAt.add(const Duration(minutes: 1)),
      );

      expect(closed!.endedAt, startedAt.add(const Duration(minutes: 5)));
    });
  });

  group('schema', () {
    test('deleting a journey removes its fixes and gaps', () async {
      // The cascade is declared on the tables and enabled with a pragma. Without the pragma
      // SQLite ignores it and the points become unreachable rows that still occupy the device.
      await startJourney();
      await record('p1');

      await dao.openGap(
        clientJourneyId: 'j1',
        clientGapId: 'g1',
        startedAt: startedAt,
        reason: TrackingGapReason.unknown,
      );

      await (database.delete(database.journeys)
            ..where((row) => row.clientJourneyId.equals('j1')))
          .go();

      expect(await dao.fixesForJourney('j1'), isEmpty);
      expect(await dao.gapsForJourney('j1'), isEmpty);
    });

    test('recentJourneys returns newest first', () async {
      await startJourney('older');

      await dao.startJourney(
        clientJourneyId: 'newer',
        profileName: 'balanced',
        startedAt: startedAt.add(const Duration(hours: 2)),
      );

      final journeys = await dao.recentJourneys();

      expect(journeys.map((j) => j.clientJourneyId), ['newer', 'older']);
    });
  });
}
