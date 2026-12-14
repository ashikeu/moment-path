import 'package:drift/drift.dart';

import '../../../data/local/app_database.dart';
import '../../../core/geo/geo.dart';
import '../domain/location_fix.dart';

/// Data access for recorded journeys, fixes and gaps.
///
/// Time is always passed in rather than read from a clock inside, so the behaviour here is
/// deterministic and testable instead of depending on when a test happened to run.
///
/// The journey counters are maintained the same way the backend maintains its own: a fix is
/// counted when stored, and distance accumulates only between consecutive accepted fixes in
/// time order. The two implementations are deliberately independent rather than one trusting
/// the other, so a disagreement between the phone and the server is a real signal about which
/// fixes each one saw, not an artefact of shared code.
class TrackingDao {
  TrackingDao(this._db);

  final AppDatabase _db;

  /// Creates a journey in the recording state.
  ///
  /// Does nothing if one with this identifier already exists, which keeps a retried start from
  /// resetting a journey that is already underway.
  Future<void> startJourney({
    required String clientJourneyId,
    required String profileName,
    required DateTime startedAt,
  }) async {
    await _db.into(_db.journeys).insert(
          JourneysCompanion.insert(
            clientJourneyId: clientJourneyId,
            profileName: profileName,
            startedAt: startedAt,
            state: JourneyRecordingState.recording,
          ),
          mode: InsertMode.insertOrIgnore,
        );
  }

  Future<Journey?> findJourney(String clientJourneyId) {
    return (_db.select(_db.journeys)
          ..where((row) => row.clientJourneyId.equals(clientJourneyId)))
        .getSingleOrNull();
  }

  /// The journey that is still open, if there is one.
  ///
  /// At most one journey is open at a time by design: the product records the journey the user
  /// started, not several at once. Ordered newest-first so that a database which somehow holds
  /// two open journeys resolves to the later one rather than to an arbitrary row.
  Future<Journey?> activeJourney() {
    return (_db.select(_db.journeys)
          ..where((row) => row.state.equalsValue(JourneyRecordingState.recording) |
              row.state.equalsValue(JourneyRecordingState.paused))
          ..orderBy([(row) => OrderingTerm.desc(row.startedAt)])
          ..limit(1))
        .getSingleOrNull();
  }

  Stream<Journey?> watchJourney(String clientJourneyId) {
    return (_db.select(_db.journeys)
          ..where((row) => row.clientJourneyId.equals(clientJourneyId)))
        .watchSingleOrNull();
  }

  Future<List<Journey>> recentJourneys({int limit = 30}) {
    return (_db.select(_db.journeys)
          ..orderBy([(row) => OrderingTerm.desc(row.startedAt)])
          ..limit(limit))
        .get();
  }

  Stream<List<Journey>> watchRecentJourneys({int limit = 30}) {
    return (_db.select(_db.journeys)
          ..orderBy([(row) => OrderingTerm.desc(row.startedAt)])
          ..limit(limit))
        .watch();
  }

  /// Stores a fix and updates the journey's counters in one transaction.
  ///
  /// Returns false when the fix was already stored, which is what a replayed platform callback
  /// looks like. Counting it twice would inflate the journey and, worse, double-count its
  /// distance.
  Future<bool> recordFix({
    required String clientJourneyId,
    required String clientPointId,
    required LocationFix fix,
    required LocationExclusionReason? exclusionReason,
  }) async {
    return _db.transaction(() async {
      // Checked inside the transaction rather than relying on an ignored insert's return value:
      // SQLite's last-inserted-row id is not cleared when a conflicting insert is ignored, so
      // "did that write anything" cannot be read from it.
      final existing = await (_db.select(_db.locationFixes)
            ..where((row) => row.clientPointId.equals(clientPointId)))
          .getSingleOrNull();

      if (existing != null) {
        return false;
      }

      await _db.into(_db.locationFixes).insert(
            LocationFixesCompanion.insert(
              clientPointId: clientPointId,
              clientJourneyId: clientJourneyId,
              recordedAt: fix.recordedAt,
              latitude: fix.latitude,
              longitude: fix.longitude,
              accuracyMeters: fix.accuracyMeters,
              altitudeMeters: Value(fix.altitudeMeters),
              speedMetersPerSecond: Value(fix.speedMetersPerSecond),
              headingDegrees: Value(fix.headingDegrees),
              isMocked: Value(fix.isMocked),
              exclusionReason: Value(exclusionReason),
            ),
          );

      final journey = await findJourney(clientJourneyId);

      if (journey == null) {
        return true;
      }

      final isAccepted = exclusionReason == null;

      var distance = journey.distanceMeters;
      var lastAcceptedAt = journey.lastAcceptedAt;
      var lastLatitude = journey.lastAcceptedLatitude;
      var lastLongitude = journey.lastAcceptedLongitude;
      var acceptedCount = journey.acceptedPointCount;

      if (isAccepted) {
        acceptedCount += 1;

        final isInOrder = lastAcceptedAt == null || fix.recordedAt.isAfter(lastAcceptedAt);

        if (isInOrder) {
          if (lastLatitude != null && lastLongitude != null) {
            distance += Geo.distanceMeters(
              lastLatitude,
              lastLongitude,
              fix.latitude,
              fix.longitude,
            );
          }

          lastAcceptedAt = fix.recordedAt;
          lastLatitude = fix.latitude;
          lastLongitude = fix.longitude;
        }
      }

      await (_db.update(_db.journeys)
            ..where((row) => row.clientJourneyId.equals(clientJourneyId)))
          .write(JourneysCompanion(
        pointCount: Value(journey.pointCount + 1),
        acceptedPointCount: Value(acceptedCount),
        distanceMeters: Value(distance),
        lastAcceptedAt: Value(lastAcceptedAt),
        lastAcceptedLatitude: Value(lastLatitude),
        lastAcceptedLongitude: Value(lastLongitude),
      ));

      return true;
    });
  }

  /// The newest accepted fix for a journey, which the quality pipeline measures the next one
  /// against.
  Future<LocationFixe?> lastAcceptedFix(String clientJourneyId) {
    return (_db.select(_db.locationFixes)
          ..where((row) =>
              row.clientJourneyId.equals(clientJourneyId) & row.exclusionReason.isNull())
          ..orderBy([(row) => OrderingTerm.desc(row.recordedAt)])
          ..limit(1))
        .getSingleOrNull();
  }

  Future<List<LocationFixe>> fixesForJourney(String clientJourneyId) {
    return (_db.select(_db.locationFixes)
          ..where((row) => row.clientJourneyId.equals(clientJourneyId))
          ..orderBy([(row) => OrderingTerm.asc(row.recordedAt)]))
        .get();
  }

  /// Fixes that have not yet been handed to the outbox, oldest first.
  Future<List<LocationFixe>> unqueuedFixes(String clientJourneyId, {int limit = 200}) {
    return (_db.select(_db.locationFixes)
          ..where((row) =>
              row.clientJourneyId.equals(clientJourneyId) & row.isQueued.equals(false))
          ..orderBy([(row) => OrderingTerm.asc(row.recordedAt)])
          ..limit(limit))
        .get();
  }

  Future<int> unqueuedFixCount(String clientJourneyId) async {
    final expression = _db.locationFixes.clientPointId.count();

    final query = _db.selectOnly(_db.locationFixes)
      ..addColumns([expression])
      ..where(_db.locationFixes.clientJourneyId.equals(clientJourneyId) &
          _db.locationFixes.isQueued.equals(false));

    final row = await query.getSingle();

    return row.read(expression) ?? 0;
  }

  Future<void> markFixesQueued(Iterable<String> clientPointIds) async {
    final ids = clientPointIds.toList();

    if (ids.isEmpty) {
      return;
    }

    await (_db.update(_db.locationFixes)..where((row) => row.clientPointId.isIn(ids)))
        .write(const LocationFixesCompanion(isQueued: Value(true)));
  }

  /// Opens a gap, unless one is already open for this journey.
  ///
  /// Returns the identifier of the gap that is now open. Refusing to open a second one matters:
  /// two overlapping gaps would be reported to the user as two separate interruptions when only
  /// one thing happened.
  Future<String> openGap({
    required String clientJourneyId,
    required String clientGapId,
    required DateTime startedAt,
    required TrackingGapReason reason,
  }) async {
    return _db.transaction(() async {
      final existing = await openGapFor(clientJourneyId);

      if (existing != null) {
        return existing.clientGapId;
      }

      await _db.into(_db.trackingGaps).insert(
            TrackingGapsCompanion.insert(
              clientGapId: clientGapId,
              clientJourneyId: clientJourneyId,
              startedAt: startedAt,
              reason: reason,
            ),
          );

      final journey = await findJourney(clientJourneyId);

      if (journey != null) {
        await (_db.update(_db.journeys)
              ..where((row) => row.clientJourneyId.equals(clientJourneyId)))
            .write(JourneysCompanion(gapCount: Value(journey.gapCount + 1)));
      }

      return clientGapId;
    });
  }

  Future<TrackingGap?> openGapFor(String clientJourneyId) {
    return (_db.select(_db.trackingGaps)
          ..where((row) =>
              row.clientJourneyId.equals(clientJourneyId) & row.endedAt.isNull())
          ..orderBy([(row) => OrderingTerm.desc(row.startedAt)])
          ..limit(1))
        .getSingleOrNull();
  }

  /// Closes the open gap for a journey, if there is one.
  ///
  /// Clears the queued flag so that the close is sent even when the open was already
  /// synchronised: the server has the gap but still believes it is open.
  Future<TrackingGap?> closeOpenGap({
    required String clientJourneyId,
    required DateTime endedAt,
  }) async {
    return _db.transaction(() async {
      final gap = await openGapFor(clientJourneyId);

      if (gap == null) {
        return null;
      }

      // A clock that moved backwards must not produce a gap that ends before it began.
      final end = endedAt.isBefore(gap.startedAt) ? gap.startedAt : endedAt;

      await (_db.update(_db.trackingGaps)
            ..where((row) => row.clientGapId.equals(gap.clientGapId)))
          .write(TrackingGapsCompanion(
        endedAt: Value(end),
        isQueued: const Value(false),
      ));

      return gap.copyWith(endedAt: Value(end), isQueued: false);
    });
  }

  Future<List<TrackingGap>> gapsForJourney(String clientJourneyId) {
    return (_db.select(_db.trackingGaps)
          ..where((row) => row.clientJourneyId.equals(clientJourneyId))
          ..orderBy([(row) => OrderingTerm.asc(row.startedAt)]))
        .get();
  }

  Future<List<TrackingGap>> unqueuedGaps(String clientJourneyId, {int limit = 50}) {
    return (_db.select(_db.trackingGaps)
          ..where((row) =>
              row.clientJourneyId.equals(clientJourneyId) & row.isQueued.equals(false))
          ..orderBy([(row) => OrderingTerm.asc(row.startedAt)])
          ..limit(limit))
        .get();
  }

  /// Records that the server accepted a batch but refused specific fixes.
  ///
  /// The fixes stay exactly as they are. Only the note about what the server did is written, so
  /// the data is still on the device and the user can be told the difference.
  Future<void> markFixesRejectedByServer(Map<String, String> reasonsByPointId) async {
    if (reasonsByPointId.isEmpty) {
      return;
    }

    await _db.transaction(() async {
      for (final entry in reasonsByPointId.entries) {
        await (_db.update(_db.locationFixes)
              ..where((row) => row.clientPointId.equals(entry.key)))
            .write(LocationFixesCompanion(serverRejectionReason: Value(entry.value)));
      }
    });
  }

  Future<int> serverRejectedFixCount(String clientJourneyId) async {
    final expression = _db.locationFixes.clientPointId.count();

    final query = _db.selectOnly(_db.locationFixes)
      ..addColumns([expression])
      ..where(_db.locationFixes.clientJourneyId.equals(clientJourneyId) &
          _db.locationFixes.serverRejectionReason.isNotNull());

    final row = await query.getSingle();

    return row.read(expression) ?? 0;
  }

  Future<void> markGapsQueued(Iterable<String> clientGapIds) async {
    final ids = clientGapIds.toList();

    if (ids.isEmpty) {
      return;
    }

    await (_db.update(_db.trackingGaps)..where((row) => row.clientGapId.isIn(ids)))
        .write(const TrackingGapsCompanion(isQueued: Value(true)));
  }

  Future<void> setJourneyState(String clientJourneyId, JourneyRecordingState state) async {
    await (_db.update(_db.journeys)
          ..where((row) => row.clientJourneyId.equals(clientJourneyId)))
        .write(JourneysCompanion(state: Value(state)));
  }

  /// Stops a journey, keeping the first end time if it is already stopped.
  Future<void> completeJourney(String clientJourneyId, DateTime endedAt) async {
    await _db.transaction(() async {
      final journey = await findJourney(clientJourneyId);

      if (journey == null || journey.endedAt != null) {
        return;
      }

      final end = endedAt.isBefore(journey.startedAt) ? journey.startedAt : endedAt;

      await (_db.update(_db.journeys)
            ..where((row) => row.clientJourneyId.equals(clientJourneyId)))
          .write(JourneysCompanion(
        state: const Value(JourneyRecordingState.completed),
        endedAt: Value(end),
      ));
    });
  }
}
