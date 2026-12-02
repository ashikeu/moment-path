import 'dart:async';
import 'dart:convert';

import '../../../core/identifiers.dart';
import '../../../data/local/app_database.dart';
import '../../../data/local/dao/outbox_dao.dart';
import '../data/tracking_dao.dart';
import '../data/tracking_payloads.dart';
import '../domain/location_filter.dart';
import '../domain/location_fix.dart';
import '../domain/tracking_profile.dart';
import '../domain/tracking_snapshot.dart';
import 'location_source.dart';

/// Records a journey: the logic, with no platform in it.
///
/// Everything that decides what gets stored, what counts, when a gap opens and when a batch is
/// queued lives here, and all of it is driven by injected collaborators and an injected clock.
/// There are deliberately no timers inside. Time arrives through [tick], which the host calls —
/// the foreground service's own repeating event in production, and a test calling it directly
/// otherwise. That is what makes gap detection and batching testable at all: a rule that only
/// fires after three real minutes is a rule nobody verifies.
///
/// It never invents data. No interpolation, no smoothing, no bridging across a gap, and no
/// journey that the user did not start. The approved product rules forbid reconstructing
/// history, and the surest way to keep that promise is to have no code capable of breaking it.
class TrackingRecorder {
  TrackingRecorder(
    this._tracking,
    this._outbox,
    this._locationSource, {
    DateTime Function()? clock,
    this.batchSize = 25,
    this.flushInterval = const Duration(minutes: 1),
    this.resubscribeDelay = const Duration(seconds: 30),
  }) : _clock = clock ?? DateTime.now;

  final TrackingDao _tracking;
  final OutboxDao _outbox;
  final LocationSource _locationSource;
  final DateTime Function() _clock;

  /// Fixes to accumulate before a batch is queued.
  ///
  /// Small enough that losing the device loses little, large enough that a two-hour walk does
  /// not create hundreds of queue entries over a slow tunnel.
  final int batchSize;

  /// Longest a fix waits before being queued even if the batch is not full. A stationary user
  /// produces almost no fixes, and their journey should still reach the server.
  final Duration flushInterval;

  /// How long to wait before trying the location stream again after it faulted.
  final Duration resubscribeDelay;

  final StreamController<TrackingSnapshot> _snapshots =
      StreamController<TrackingSnapshot>.broadcast();

  StreamSubscription<LocationFix>? _subscription;

  TrackingProfile _profile = TrackingProfile.defaultProfile;
  String? _journeyId;
  DateTime? _journeyStartedAt;
  TrackingStatus _status = TrackingStatus.idle;
  LocationFix? _lastAccepted;
  LocationExclusionReason? _lastExclusion;
  DateTime? _lastFixAt;
  DateTime? _lastFlushAt;
  DateTime? _faultedAt;

  /// Snapshots for the user interface, emitted whenever something observable changes.
  Stream<TrackingSnapshot> get snapshots => _snapshots.stream;

  TrackingProfile get profile => _profile;

  String? get currentJourneyId => _journeyId;

  TrackingStatus get status => _status;

  /// How long without a fix counts as a gap worth recording.
  ///
  /// Derived from the active profile rather than fixed, because the profiles differ by almost
  /// an order of magnitude in how often they expect a fix. Six missed intervals, with a floor
  /// of three minutes so that a brief loss indoors is not reported as an interruption.
  Duration get noFixThreshold {
    final sixIntervals = _profile.interval * 6;

    return sixIntervals < const Duration(minutes: 3)
        ? const Duration(minutes: 3)
        : sixIntervals;
  }

  /// Starts a journey and begins recording.
  ///
  /// The journey row and its queued start are written before any fix arrives, so a journey the
  /// user started always exists even if the first fix never does — and the server learns about
  /// it whenever the queue drains, not when the network happens to be up.
  Future<TrackingSnapshot> start({TrackingProfile? profile}) async {
    if (_journeyId != null) {
      return publishSnapshot();
    }

    _profile = profile ?? _profile;

    final journeyId = Identifiers.generate('j');
    final startedAt = _clock();

    await _tracking.startJourney(
      clientJourneyId: journeyId,
      profileName: _profile.name,
      startedAt: startedAt,
    );

    await _enqueue(
      idempotencyKey: '${TrackingOperations.journeyStart}:$journeyId',
      operationType: TrackingOperations.journeyStart,
      payload: TrackingPayloads.journeyStart(
        clientJourneyId: journeyId,
        profileName: _profile.name,
        startedAt: startedAt,
      ),
    );

    _journeyId = journeyId;
    _journeyStartedAt = startedAt;
    _status = TrackingStatus.recording;
    _lastAccepted = null;
    _lastExclusion = null;
    _lastFixAt = null;
    _lastFlushAt = startedAt;
    _faultedAt = null;

    await _subscribe();

    return publishSnapshot();
  }

  /// Picks up a journey that was left open, and records the time that was missed as a gap.
  ///
  /// Called at start-up. The process can be killed at any moment, and when it comes back the
  /// honest thing to do is say that the intervening minutes were not recorded — not to quietly
  /// resume and leave a straight line across them.
  Future<TrackingSnapshot> adoptOpenJourney() async {
    final journey = await _tracking.activeJourney();

    if (journey == null) {
      _status = TrackingStatus.idle;

      return publishSnapshot();
    }

    _journeyId = journey.clientJourneyId;
    _journeyStartedAt = journey.startedAt;
    _profile = TrackingProfile.fromName(journey.profileName);

    final lastFix = await _tracking.lastAcceptedFix(journey.clientJourneyId);

    _lastAccepted = lastFix == null ? null : _toFix(lastFix);
    _lastFixAt = lastFix?.recordedAt;
    _lastFlushAt = _clock();

    if (journey.state == JourneyRecordingState.paused) {
      _status = TrackingStatus.paused;

      return publishSnapshot();
    }

    // Recording was on when the process ended. Whether anything was missed depends on how long
    // ago the last fix was, which is exactly the judgement the profile's threshold encodes.
    final since = _lastFixAt ?? journey.startedAt;

    if (_clock().difference(since) > noFixThreshold) {
      await _openGap(TrackingGapReason.appRestarted, startedAt: since);
    }

    _status = TrackingStatus.recording;

    await _subscribe();

    return publishSnapshot();
  }

  /// Pauses recording, which is a deliberate gap rather than a fault.
  Future<TrackingSnapshot> pause() async {
    final journeyId = _journeyId;

    if (journeyId == null || _status == TrackingStatus.paused) {
      return publishSnapshot();
    }

    await _cancelSubscription();

    await _tracking.setJourneyState(journeyId, JourneyRecordingState.paused);
    await _openGap(TrackingGapReason.userPaused, startedAt: _clock());

    await _enqueue(
      idempotencyKey: '${TrackingOperations.journeyPause}:$journeyId:'
          '${_clock().microsecondsSinceEpoch}',
      operationType: TrackingOperations.journeyPause,
      payload: TrackingPayloads.journeyState(clientJourneyId: journeyId),
    );

    _status = TrackingStatus.paused;

    // Flushed on pause so that what has been recorded so far starts syncing immediately rather
    // than waiting for a resume that may never come.
    await flush();

    return publishSnapshot();
  }

  Future<TrackingSnapshot> resume() async {
    final journeyId = _journeyId;

    if (journeyId == null || _status == TrackingStatus.recording) {
      return publishSnapshot();
    }

    await _tracking.setJourneyState(journeyId, JourneyRecordingState.recording);
    await _closeOpenGap();

    await _enqueue(
      idempotencyKey: '${TrackingOperations.journeyResume}:$journeyId:'
          '${_clock().microsecondsSinceEpoch}',
      operationType: TrackingOperations.journeyResume,
      payload: TrackingPayloads.journeyState(clientJourneyId: journeyId),
    );

    _status = TrackingStatus.recording;
    _faultedAt = null;

    await _subscribe();

    return publishSnapshot();
  }

  /// Stops the journey, permanently, and queues everything that is left.
  Future<TrackingSnapshot> stop() async {
    final journeyId = _journeyId;

    if (journeyId == null) {
      return publishSnapshot();
    }

    await _cancelSubscription();

    final endedAt = _clock();

    await _closeOpenGap(at: endedAt);
    await _tracking.completeJourney(journeyId, endedAt);

    // The remaining fixes are queued before the stop, so the queue's strict ordering delivers
    // them while the journey is still open on the server.
    await flush();

    await _enqueue(
      idempotencyKey: '${TrackingOperations.journeyComplete}:$journeyId',
      operationType: TrackingOperations.journeyComplete,
      payload: TrackingPayloads.journeyComplete(
        clientJourneyId: journeyId,
        endedAt: endedAt,
      ),
    );

    _journeyId = null;
    _journeyStartedAt = null;
    _status = TrackingStatus.idle;
    _lastAccepted = null;
    _lastExclusion = null;
    _lastFixAt = null;
    _faultedAt = null;

    return publishSnapshot();
  }

  /// Time passing, delivered by the host.
  ///
  /// Three things depend on elapsed time rather than on a fix arriving, and all three are here
  /// because a fix arriving is precisely what may have stopped happening.
  Future<TrackingSnapshot> tick() async {
    final journeyId = _journeyId;

    if (journeyId == null) {
      return publishSnapshot();
    }

    final now = _clock();

    if (_status == TrackingStatus.recording ||
        _status == TrackingStatus.interrupted) {
      // The stream faulted; try again, because a disabled service or a revoked permission can
      // be put back.
      if (_faultedAt != null && now.difference(_faultedAt!) >= resubscribeDelay) {
        await _subscribe();
      }

      // Nothing has arrived for long enough that the silence is worth recording. Measured from
      // the journey's start when no fix has ever arrived, so a journey that never got a single
      // fix still reports the gap rather than waiting for one that is not coming.
      final since = _lastFixAt ?? _journeyStartedAt ?? now;

      if (now.difference(since) > noFixThreshold) {
        await _openGap(TrackingGapReason.noFixAvailable, startedAt: since);

        if (_status == TrackingStatus.recording) {
          _status = TrackingStatus.interrupted;
        }
      }
    }

    final lastFlush = _lastFlushAt;

    if (lastFlush == null || now.difference(lastFlush) >= flushInterval) {
      await flush();
    }

    return publishSnapshot();
  }

  /// Forms a batch from whatever has not been queued and hands it to the outbox.
  ///
  /// The batch is built once, here, and the payload it produces is what gets retried. Rebuilding
  /// it at send time would quietly change its contents between attempts, and two different
  /// bodies under one idempotency key is the one thing idempotency cannot survive.
  Future<void> flush() async {
    final journeyId = _journeyId ?? (await _tracking.activeJourney())?.clientJourneyId;

    if (journeyId == null) {
      return;
    }

    _lastFlushAt = _clock();

    final fixes = await _tracking.unqueuedFixes(journeyId, limit: 200);
    final gaps = await _tracking.unqueuedGaps(journeyId);

    if (fixes.isEmpty && gaps.isEmpty) {
      return;
    }

    final batchId = Identifiers.generate('b');

    await _enqueue(
      idempotencyKey: '${TrackingOperations.journeyPoints}:$journeyId:$batchId',
      operationType: TrackingOperations.journeyPoints,
      payload: TrackingPayloads.trackingBatch(
        clientJourneyId: journeyId,
        fixes: fixes,
        gaps: gaps,
      ),
    );

    // Marked only after the queue entry exists. If the process dies between the two, the fixes
    // are simply queued again next time — a duplicate batch the server de-duplicates, which is
    // the failure this whole design is built to prefer over losing a point.
    await _tracking.markFixesQueued(fixes.map((fix) => fix.clientPointId));
    await _tracking.markGapsQueued(gaps.map((gap) => gap.clientGapId));
  }

  /// Handles one fix. Public so the quality pipeline and gap behaviour can be driven in tests
  /// without a GPS.
  Future<void> handleFix(LocationFix fix) async {
    final journeyId = _journeyId;

    if (journeyId == null || _status == TrackingStatus.paused) {
      // A fix that arrives after a pause belongs to the gap, not to the route.
      return;
    }

    final exclusion = LocationFilter(profile: _profile)
        .evaluate(fix, previousAccepted: _lastAccepted);

    final stored = await _tracking.recordFix(
      clientJourneyId: journeyId,
      clientPointId: Identifiers.generate('p'),
      fix: fix,
      exclusionReason: exclusion,
    );

    if (!stored) {
      return;
    }

    _lastFixAt = fix.recordedAt;
    _lastExclusion = exclusion;
    _faultedAt = null;

    if (exclusion == null) {
      _lastAccepted = fix;
    }

    // Fixes are arriving again, so whatever gap was open has ended.
    await _closeOpenGap(at: fix.recordedAt);

    if (_status == TrackingStatus.interrupted) {
      _status = TrackingStatus.recording;
    }

    final pending = await _tracking.unqueuedFixCount(journeyId);

    if (pending >= batchSize) {
      await flush();
    }

    await publishSnapshot();
  }

  /// Records that location became unavailable, with the reason, and opens a gap for it.
  Future<void> reportUnavailable(TrackingGapReason reason) async {
    if (_journeyId == null) {
      return;
    }

    _faultedAt = _clock();

    await _openGap(reason, startedAt: _lastFixAt ?? _clock());

    if (_status == TrackingStatus.recording) {
      _status = TrackingStatus.interrupted;
    }

    await publishSnapshot();
  }

  /// Reads the current state out of the database and emits it.
  Future<TrackingSnapshot> publishSnapshot() async {
    final journeyId = _journeyId;

    if (journeyId == null) {
      final idle = TrackingSnapshot.idle(profile: _profile);

      _emit(idle);

      return idle;
    }

    final journey = await _tracking.findJourney(journeyId);
    final openGap = await _tracking.openGapFor(journeyId);

    final snapshot = TrackingSnapshot(
      status: _status,
      profile: _profile,
      clientJourneyId: journeyId,
      startedAt: journey?.startedAt,
      pointCount: journey?.pointCount ?? 0,
      acceptedPointCount: journey?.acceptedPointCount ?? 0,
      gapCount: journey?.gapCount ?? 0,
      distanceMeters: journey?.distanceMeters ?? 0,
      lastFixAt: journey?.lastAcceptedAt ?? _lastFixAt,
      pendingUploadCount: await _tracking.unqueuedFixCount(journeyId),
      serverRejectedCount: await _tracking.serverRejectedFixCount(journeyId),
      openGapSince: openGap?.startedAt,
      openGapReason: openGap?.reason,
      lastExclusionReason: _lastExclusion,
    );

    _emit(snapshot);

    return snapshot;
  }

  Future<void> dispose() async {
    await _cancelSubscription();
    await _snapshots.close();
  }

  Future<void> _subscribe() async {
    await _cancelSubscription();

    if (!await _locationSource.isAvailable()) {
      // Deliberately not an exception. Location being off or unpermitted is a state of the
      // device, and the honest response is a recorded gap the user can act on.
      await reportUnavailable(TrackingGapReason.permissionRevoked);

      return;
    }

    _faultedAt = null;

    _subscription = _locationSource.watchFixes(_profile).listen(
      (fix) {
        // Fire and forget: the stream must not be blocked while a fix is written, and the
        // sequence is preserved because each write is awaited inside handleFix.
        handleFix(fix);
      },
      onError: (Object error) {
        final reason = error is LocationStreamException
            ? error.gapReason
            : TrackingGapReason.unknown;

        reportUnavailable(reason);
      },
      cancelOnError: true,
    );
  }

  Future<void> _cancelSubscription() async {
    final subscription = _subscription;
    _subscription = null;

    await subscription?.cancel();
  }

  Future<void> _openGap(
    TrackingGapReason reason, {
    required DateTime startedAt,
  }) async {
    final journeyId = _journeyId;

    if (journeyId == null) {
      return;
    }

    await _tracking.openGap(
      clientJourneyId: journeyId,
      clientGapId: Identifiers.generate('g'),
      startedAt: startedAt,
      reason: reason,
    );
  }

  Future<void> _closeOpenGap({DateTime? at}) async {
    final journeyId = _journeyId;

    if (journeyId == null) {
      return;
    }

    await _tracking.closeOpenGap(
      clientJourneyId: journeyId,
      endedAt: at ?? _clock(),
    );
  }

  Future<void> _enqueue({
    required String idempotencyKey,
    required String operationType,
    required Map<String, dynamic> payload,
  }) async {
    await _outbox.enqueue(
      idempotencyKey: idempotencyKey,
      operationType: operationType,
      payload: jsonEncode(payload),
      now: _clock(),
    );
  }

  void _emit(TrackingSnapshot snapshot) {
    if (!_snapshots.isClosed) {
      _snapshots.add(snapshot);
    }
  }

  static LocationFix _toFix(LocationFixe row) => LocationFix(
        recordedAt: row.recordedAt,
        latitude: row.latitude,
        longitude: row.longitude,
        accuracyMeters: row.accuracyMeters,
        altitudeMeters: row.altitudeMeters,
        speedMetersPerSecond: row.speedMetersPerSecond,
        headingDegrees: row.headingDegrees,
        isMocked: row.isMocked,
      );
}
