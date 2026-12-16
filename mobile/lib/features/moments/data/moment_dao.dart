import 'package:drift/drift.dart';

import '../../../data/local/app_database.dart';
import '../../../data/local/dao/outbox_dao.dart';
import '../domain/moment.dart';
import '../domain/moment_text.dart';
import 'moment_payloads.dart';

/// Data access for Moments captured on this device.
///
/// Time is always passed in rather than read from a clock inside, so behaviour here is
/// deterministic and testable rather than depending on when a test happened to run - the rule the
/// tracking DAO follows, for the same reason.
///
/// **A capture and its outbox entry are written in one transaction.** Either both exist or
/// neither does. The alternative - row first, queue second - produces a Moment the user can see
/// that nothing will ever send, which is the specific failure the approved rules call out: data
/// that looks saved and is not.
class MomentDao {
  MomentDao(this._db, this._outbox);

  final AppDatabase _db;
  final OutboxDao _outbox;

  /// Stores a capture and queues it for delivery, in one transaction.
  ///
  /// The caller has already written any media file to [mediaPath] and normalised [text]. Both are
  /// deliberately not done here: writing a file inside a database transaction would hold the
  /// transaction open for as long as the disk takes, and a DAO is the wrong place to own the
  /// filesystem.
  ///
  /// Idempotent on [clientMomentId]. Calling it twice with the same identifier leaves one row and
  /// one queue entry, which is what makes it safe to call from a path that cannot tell whether
  /// the first call landed.
  Future<void> enqueueCapture({
    required String clientMomentId,
    required DateTime capturedAt,
    required double latitude,
    required double longitude,
    required double accuracyMeters,
    required bool isMocked,
    required MomentVisibility visibility,
    required DateTime now,
    String? text,
    MomentMediaKind? mediaKind,
    String? mediaPath,
    int? mediaByteSize,
    Duration? mediaDuration,
    bool placeNeverPublic = false,
  }) {
    final normalised = MomentText.normalise(text);
    final storedText = normalised.isEmpty ? null : normalised;

    return _db.transaction(() async {
      await _db.into(_db.capturedMoments).insert(
            CapturedMomentsCompanion.insert(
              clientMomentId: clientMomentId,
              capturedAt: capturedAt,
              latitude: latitude,
              longitude: longitude,
              accuracyMeters: accuracyMeters,
              isMocked: Value(isMocked),
              visibility: visibility,
              momentText: Value(storedText),
              textGraphemeLength: Value(MomentText.countGraphemes(storedText)),
              mediaKind: Value(mediaKind),
              mediaPath: Value(mediaPath),
              mediaByteSize: Value(mediaByteSize),
              mediaDurationMs: Value(mediaDuration?.inMilliseconds),
              isQueued: const Value(true),

              // **What the user asked for, before the server has been told.** This column is the
              // server's answer everywhere else; here it is a request, and the two meet when the
              // upload is confirmed and the answer overwrites the claim. Holding it optimistically
              // is right in the one direction that matters: the app withholds the Public control
              // at a place it believes is marked, which is the conservative error, and a capture
              // that never reaches the server is a place nothing was published from anyway.
              placeNeverPublic: Value(placeNeverPublic),
              createdAt: now,
            ),

            // A retry of the same capture must not reset the row's state - least of all
            // `syncedAt`, which would send a Moment the server already holds back to the queue.
            mode: InsertMode.insertOrIgnore,
          );

      await _outbox.enqueue(
        idempotencyKey: MomentOperations.captureKey(clientMomentId),
        operationType: MomentOperations.momentCreate,
        payload: MomentPayloads.encode(
          MomentPayloads.capture(clientMomentId: clientMomentId),
        ),
        now: now,
      );
    });
  }

  /// Queues a deletion, and keeps the row until the server has confirmed it.
  ///
  /// The row stays visible as "being deleted" rather than vanishing, because a deletion made
  /// offline has not happened yet and showing it as done would be the same lie in the other
  /// direction. The local file is removed by the caller once the server confirms.
  Future<void> enqueueDeletion({
    required String clientMomentId,
    required DateTime now,
  }) {
    return _db.transaction(() async {
      await (_db.update(_db.capturedMoments)
            ..where((row) => row.clientMomentId.equals(clientMomentId)))
          .write(const CapturedMomentsCompanion(
        isQueued: Value(true),
        serverRefusalCode: Value(null),
      ));

      await _outbox.enqueue(
        idempotencyKey: MomentOperations.deleteKey(clientMomentId),
        operationType: MomentOperations.momentDelete,
        payload: MomentPayloads.encode(
          MomentPayloads.capture(clientMomentId: clientMomentId),
        ),
        now: now,
      );
    });
  }

  Future<CapturedMoment?> find(String clientMomentId) {
    return (_db.select(_db.capturedMoments)
          ..where((row) => row.clientMomentId.equals(clientMomentId)))
        .getSingleOrNull();
  }

  /// One Moment, watched, so a screen showing it follows an edit without being told.
  ///
  /// Emits null once the row is gone, which is a state the viewer has to handle rather than an
  /// error: a confirmed deletion removes the row, and a screen still open on it must close rather
  /// than keep showing a Moment that no longer exists anywhere.
  Stream<CapturedMoment?> watchOne(String clientMomentId) {
    return (_db.select(_db.capturedMoments)
          ..where((row) => row.clientMomentId.equals(clientMomentId)))
        .watchSingleOrNull();
  }

  /// This device's Moments, newest capture first.
  ///
  /// Ordered by capture time rather than by when a row was written, so a Moment that waited two
  /// days in the queue still appears where it happened in the user's day rather than at the top.
  Stream<List<CapturedMoment>> watchRecent({int limit = 50}) {
    return (_db.select(_db.capturedMoments)
          ..orderBy([(row) => OrderingTerm.desc(row.capturedAt)])
          ..limit(limit))
        .watch();
  }

  /// Every Moment this device holds, newest capture first, with no limit.
  ///
  /// **Unlimited on purpose, and only for the map.** A list is scrolled, so showing the fifty most
  /// recent and stopping is honest - the user can see there is more below. A map has no scroll bar:
  /// a limit there would quietly leave places off and the user would have no way to tell that the
  /// gap was a limit rather than a year they went nowhere.
  ///
  /// The cost is a row per Moment in memory, which at the scale one phone captures is a few hundred
  /// kilobytes. If it ever stops being, the fix is a bounds query against the camera rather than a
  /// limit - the same shape Globe uses, and the reason that shape is worth recognising here.
  Stream<List<CapturedMoment>> watchAll() {
    return (_db.select(_db.capturedMoments)
          ..orderBy([(row) => OrderingTerm.desc(row.capturedAt)]))
        .watch();
  }

  /// Moments this device is still holding: queued, refused, or never handed over.
  Stream<List<CapturedMoment>> watchUnsynced() {
    return (_db.select(_db.capturedMoments)
          ..where((row) => row.syncedAt.isNull())
          ..orderBy([(row) => OrderingTerm.asc(row.capturedAt)]))
        .watch();
  }

  /// Records that the server has it.
  ///
  /// Also writes back what the server measured - the byte size and, for a video, the duration it
  /// read out of the file. Those are the server's numbers rather than the device's, and keeping
  /// them means a list can show the length of a clip without asking the file again.
  ///
  /// Clears [CapturedMoments.serverRefusalCode], because an earlier refusal that has since
  /// succeeded is not something to keep telling the user about.
  Future<void> markSynced({
    required String clientMomentId,
    required DateTime syncedAt,
    int? mediaByteSize,
    Duration? mediaDuration,
    MediaOrientation? mediaOrientation,
    PublicPoint? publicPoint,
    bool? placeNeverPublic,
  }) {
    return (_db.update(_db.capturedMoments)
          ..where((row) => row.clientMomentId.equals(clientMomentId)))
        .write(CapturedMomentsCompanion(
      isQueued: const Value(false),
      syncedAt: Value(syncedAt),
      serverRefusalCode: const Value(null),
      mediaByteSize: mediaByteSize == null
          ? const Value.absent()
          : Value(mediaByteSize),
      mediaDurationMs: mediaDuration == null
          ? const Value.absent()
          : Value(mediaDuration.inMilliseconds),

      // Absent rather than null when the server did not say, following the rule the two above
      // keep: this writes what the upload confirmed, and a text-only Moment confirmed nothing
      // about a file.
      mediaOrientation: mediaOrientation == null
          ? const Value.absent()
          : Value(mediaOrientation.index),

      // Absent rather than null, like the three above. A confirmation carries a published point
      // only when the place has one; a null here would erase a point this row already knew about,
      // and a place never un-publishes (D-73), so erasing one is never correct.
      publicLatitude: publicPoint == null
          ? const Value.absent()
          : Value(publicPoint.latitude),
      publicLongitude: publicPoint == null
          ? const Value.absent()
          : Value(publicPoint.longitude),
      publicPublishedAt: publicPoint == null
          ? const Value.absent()
          : Value(publicPoint.publishedAt),

      // **Written in both directions when the server says, unlike the point above.** A published
      // point can only ever appear, so absent-when-silent is the only safe reading of it; this mark
      // can be withdrawn, so a stale `true` left behind would hide a control the user has since
      // given themselves back. Null here means the caller had no answer to write - an older server,
      // or a path that does not read the response - and not "false".
      placeNeverPublic: placeNeverPublic == null
          ? const Value.absent()
          : Value(placeNeverPublic),
    ));
  }

  /// Writes a server-confirmed state onto the local row, after an interactive edit.
  ///
  /// **Everything here is set from the server's answer rather than from what was asked for**,
  /// including the nulls: a removed caption and a removed file have to come back as absent, and a
  /// column left alone by an "only write what changed" update is how a Moment keeps showing a
  /// caption its owner deleted. The one exception is [mediaPath], which is this device's own file
  /// and is passed separately - the service owns the filesystem, because a path written inside a
  /// transaction that then rolls back would point at bytes nobody deleted.
  ///
  /// [syncedAt] is set because an edit is interactive (D-67): the response *is* the confirmation,
  /// so there is no window in which the device holds a change the server has not seen. Any earlier
  /// refusal is cleared for the same reason it is cleared on a successful upload - a refusal that
  /// has since been overtaken is not something to keep telling the user about.
  Future<void> applyServerState({
    required String clientMomentId,
    required MomentVisibility visibility,
    required DateTime syncedAt,
    String? text,
    MomentMediaKind? mediaKind,
    int? mediaByteSize,
    Duration? mediaDuration,
    String? mediaPath,
    MediaOrientation? mediaOrientation,
    PublicPoint? publicPoint,
    bool? placeNeverPublic,
  }) {
    final normalised = MomentText.normalise(text);
    final storedText = normalised.isEmpty ? null : normalised;

    return (_db.update(_db.capturedMoments)
          ..where((row) => row.clientMomentId.equals(clientMomentId)))
        .write(CapturedMomentsCompanion(
      visibility: Value(visibility),
      momentText: Value(storedText),
      textGraphemeLength: Value(MomentText.countGraphemes(storedText)),
      mediaKind: Value(mediaKind),
      mediaPath: Value(mediaPath),
      mediaByteSize: Value(mediaByteSize),
      mediaDurationMs: Value(mediaDuration?.inMilliseconds),
      mediaOrientation: Value(mediaOrientation?.index),

      // **The one field on this method that is absent rather than null when the server is silent**,
      // against the rule the rest of it follows. Everything else here is written from the server's
      // answer *including* the nulls, because a caption or a file the owner deleted must come back
      // as absent. A published point cannot be deleted: a place publishes once and never
      // un-publishes (D-73), so "the server did not mention one" means this place has never
      // published - and overwriting a point this row already holds with null would be the app
      // forgetting a disclosure that still stands.
      publicLatitude: publicPoint == null
          ? const Value.absent()
          : Value(publicPoint.latitude),
      publicLongitude: publicPoint == null
          ? const Value.absent()
          : Value(publicPoint.longitude),
      publicPublishedAt: publicPoint == null
          ? const Value.absent()
          : Value(publicPoint.publishedAt),

      // Written in both directions when the caller has an answer, for the reason given on
      // `markSynced`: this mark can be withdrawn, and the point cannot.
      placeNeverPublic: placeNeverPublic == null
          ? const Value.absent()
          : Value(placeNeverPublic),
      isQueued: const Value(false),
      syncedAt: Value(syncedAt),
      serverRefusalCode: const Value(null),
    ));
  }

  /// Records that the server refused this Moment for a reason the user has to act on.
  ///
  /// The Moment stays on the device with its file. Nothing is discarded: a photo refused because
  /// the place is full is still the user's photo, and they may delete something there and try
  /// again, or keep it as text alone.
  Future<void> markRefused({
    required String clientMomentId,
    required String code,
  }) {
    return (_db.update(_db.capturedMoments)
          ..where((row) => row.clientMomentId.equals(clientMomentId)))
        .write(CapturedMomentsCompanion(
      isQueued: const Value(false),
      serverRefusalCode: Value(code),
    ));
  }

  /// Removes the local row after the server has confirmed a deletion.
  ///
  /// Returns the path of the file that row was holding, if any, so the caller can delete the
  /// bytes. The DAO does not touch the filesystem itself - a row deleted in a transaction that
  /// then rolls back would otherwise have taken the file with it.
  Future<String?> deleteLocal(String clientMomentId) async {
    final existing = await find(clientMomentId);

    await (_db.delete(_db.capturedMoments)
          ..where((row) => row.clientMomentId.equals(clientMomentId)))
        .go();

    return existing?.mediaPath;
  }
}
