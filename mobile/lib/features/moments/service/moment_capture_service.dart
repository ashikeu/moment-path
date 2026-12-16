import '../../../core/identifiers.dart';
import '../data/moment_dao.dart';
import '../data/moment_media_store.dart';
import '../domain/moment_draft.dart';

/// What happened to a capture on this device.
///
/// Stored means stored *here*, in the app's database, with its file in the app's own directory
/// and an entry in the outbox. It does not mean the server has it, and the wording is deliberate:
/// the one thing this screen must never do is report a Moment as safe when it is still only on a
/// phone that could be dropped in a river. The sync state is shown separately, from the row.
sealed class MomentCaptureResult {
  const MomentCaptureResult();
}

/// The capture is on this device and queued for delivery.
class MomentCaptured extends MomentCaptureResult {
  const MomentCaptured(this.clientMomentId);

  final String clientMomentId;
}

/// The device itself refused the draft, before anything was written.
class MomentCaptureRejected extends MomentCaptureResult {
  const MomentCaptureRejected(this.problem);

  final MomentDraftProblem problem;
}

/// Stores a capture on this device and hands it to the outbox.
///
/// **This never calls the network.** A capture succeeds or fails on the device's own disk, and
/// delivery is the outbox's job - which is what makes capturing in a cellar with no signal the
/// ordinary path rather than an error case. The service returns as soon as the row and the queue
/// entry are committed; the caller may then ask the worker to drain, and whether that drain
/// succeeds has no bearing on whether the Moment was captured.
///
/// The order of operations is the part worth arguing about:
///
/// 1. **Check the draft**, so nothing is written for a capture that cannot be stored.
/// 2. **Take ownership of the file**, moving it out of the camera's temporary directory into one
///    the app controls. Before the row, because a row pointing at a file that is not there is
///    worse than a file no row points at: the first loses the user's photo, the second wastes
///    some bytes until the next cleanup.
/// 3. **Measure the file**, and refuse it here if it is over the ceiling - cheaper for the user
///    than discovering it after a long upload. The server measures it again regardless.
/// 4. **Write the row and the queue entry in one transaction.** Either the Moment is both visible
///    and queued, or it is neither.
///
/// If step 4 fails, step 2's file is removed, because nothing will ever point at it.
class MomentCaptureService {
  MomentCaptureService(
    this._dao,
    this._mediaStore, {
    DateTime Function()? clock,
    String Function()? identifiers,
  })  : _clock = clock ?? DateTime.now,
        _identifiers = identifiers ?? (() => Identifiers.generate('m'));

  final MomentDao _dao;
  final MomentMediaStore _mediaStore;
  final DateTime Function() _clock;
  final String Function() _identifiers;

  Future<MomentCaptureResult> capture(MomentDraft draft) async {
    final problem = MomentDraftRules.firstProblem(draft);

    if (problem != null) {
      return MomentCaptureRejected(problem);
    }

    final clientMomentId = _identifiers();
    final normalised = draft.normalisedText;

    String? storedPath;
    int? byteSize;

    if (draft.hasMedia) {
      if (!await _mediaStore.exists(draft.mediaSourcePath!)) {
        return const MomentCaptureRejected(MomentDraftProblem.mediaMissing);
      }

      storedPath = await _mediaStore.adopt(
        sourcePath: draft.mediaSourcePath!,
        clientMomentId: clientMomentId,
        kind: draft.mediaKind!,
      );

      byteSize = await _mediaStore.sizeOf(storedPath);

      if (byteSize > draft.mediaKind!.maxBytes) {
        await _mediaStore.remove(storedPath);

        return const MomentCaptureRejected(MomentDraftProblem.mediaTooLarge);
      }
    }

    try {
      await _dao.enqueueCapture(
        clientMomentId: clientMomentId,
        capturedAt: draft.capturedAt,
        latitude: draft.latitude,
        longitude: draft.longitude,
        accuracyMeters: draft.accuracyMeters,
        isMocked: draft.isMocked,
        visibility: draft.visibility,
        placeNeverPublic: draft.placeNeverPublic,
        now: _clock(),
        text: normalised.isEmpty ? null : normalised,
        mediaKind: draft.mediaKind,
        mediaPath: storedPath,
        mediaByteSize: byteSize,
        mediaDuration: draft.mediaDuration,
      );
    } catch (_) {
      // Nothing will ever point at this file, so it is removed before the error is re-thrown.
      // Left behind, it would be bytes the user cannot see and the app cannot account for.
      if (storedPath != null) {
        await _mediaStore.remove(storedPath);
      }

      rethrow;
    }

    return MomentCaptured(clientMomentId);
  }

  /// Queues a deletion. Always allowed, from anywhere (D-52).
  ///
  /// The row and the file stay until the server confirms, so a deletion made offline is visible
  /// as pending rather than appearing to have happened. The handler removes both on confirmation.
  Future<void> delete(String clientMomentId) =>
      _dao.enqueueDeletion(clientMomentId: clientMomentId, now: _clock());
}
