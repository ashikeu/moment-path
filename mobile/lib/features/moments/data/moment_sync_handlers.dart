import '../../../core/network/api_failure.dart';
import '../../../services/sync/outbox_worker.dart';
import 'moment_dao.dart';
import 'moment_payloads.dart';
import 'moments_api.dart';

/// Deletes a file the app is finished with, if it is still there.
///
/// A function rather than `File.delete` directly, so tests can run without touching a disk and
/// so a failure to delete is never allowed to fail the operation that asked for it. Orphaned
/// bytes in the app's own directory are a tidiness problem; a Moment stuck in the queue because
/// a file could not be unlinked would be a correctness one.
typedef MediaFileRemover = Future<void> Function(String path);

/// Turns an [ApiFailure] into an outbox outcome.
///
/// The question is "can sending this again ever work", and it is answered here rather than in the
/// worker because only this feature knows what its own refusals mean. The tracking handlers make
/// the same decision from the same categories; the Moment-specific part is the second switch,
/// which reads the server's stable codes.
OutboxOperationFailure _asOutboxFailure(ApiFailure failure) {
  final refusal = MomentRefusal.fromFailure(failure);

  // A refusal the user has to act on is never retried. Retrying "this place is full" for a day
  // would spend a day's battery discovering the same thing, and the user would never be told.
  if (refusal.isActionable) {
    return OutboxOperationFailure(
      code: failure.code,
      retryable: false,
      message: failure.message,
    );
  }

  final retryable = switch (failure.kind) {
    // The tunnel is down, the server is unwell, or there is no network. All temporary.
    ApiFailureKind.network ||
    ApiFailureKind.timeout ||
    ApiFailureKind.server ||
    ApiFailureKind.rateLimited =>
      true,

    // No base URL yet, which developer settings can fix. The capture waits rather than being
    // thrown away.
    ApiFailureKind.notConfigured => true,

    // The session has lapsed. Signing in again makes this work, so the photo waits instead of
    // being discarded because a token expired.
    ApiFailureKind.unauthenticated => true,

    // A conflict here is the duplicate-capture rule, which no retry changes.
    ApiFailureKind.conflict => false,

    ApiFailureKind.validation ||
    ApiFailureKind.forbidden ||
    ApiFailureKind.notFound ||
    ApiFailureKind.unexpectedResponse =>
      false,
  };

  return OutboxOperationFailure(
    code: failure.code,
    retryable: retryable,
    message: failure.message,
  );
}

String _requireString(Map<String, dynamic> payload, String key) {
  final value = payload[key];

  if (value is! String || value.isEmpty) {
    throw const OutboxOperationFailure(
      code: 'client_malformed_payload',
      retryable: false,
    );
  }

  return value;
}

/// Sends one queued capture.
///
/// Reads the row at send time rather than using a frozen payload, so a caption the user corrected
/// while the Moment sat in the queue is the one that gets uploaded (see [MomentPayloads]).
///
/// **A refusal is recorded on the row before it is reported to the worker.** The worker's job is
/// the queue; telling the user why their photo was not stored is this handler's, and the order
/// matters because the worker may mark the entry terminal and move on in the same breath.
class CaptureMomentHandler implements OutboxHandler {
  CaptureMomentHandler(this._api, this._dao, {DateTime Function()? clock})
      : _clock = clock ?? DateTime.now;

  final MomentsApi _api;
  final MomentDao _dao;
  final DateTime Function() _clock;

  @override
  String get operationType => MomentOperations.momentCreate;

  @override
  Future<void> handle(Map<String, dynamic> payload) async {
    final clientMomentId = _requireString(payload, 'clientMomentId');
    final local = await _dao.find(clientMomentId);

    if (local == null) {
      // Deleted on the device before it ever uploaded. Nothing to send and nothing wrong: the
      // entry is finished rather than failed, so the queue does not stall on a Moment that no
      // longer exists.
      return;
    }

    if (local.syncedAt != null) {
      // Already confirmed, by an earlier attempt whose response was lost. Re-sending would be
      // harmless - the server is idempotent on this identifier - but pointless, and on a video
      // it would be 64 MiB of pointless.
      return;
    }

    try {
      final outcome = await _api.capture(
        clientMomentId: clientMomentId,
        capturedAt: local.capturedAt,
        latitude: local.latitude,
        longitude: local.longitude,
        accuracyMeters: local.accuracyMeters,
        isMocked: local.isMocked,
        visibility: local.visibility,
        text: local.momentText,
        mediaPath: local.mediaPath,
        mediaKind: local.mediaKind,

        // Read off the row rather than the outbox payload, like every other field here: the row is
        // what the user chose, and the queue carries only the identifier (D-66).
        placeNeverPublic: local.placeNeverPublic,
      );

      await _dao.markSynced(
        clientMomentId: clientMomentId,
        syncedAt: _clock(),
        mediaByteSize: outcome.moment.media?.byteSize,
        mediaDuration: outcome.moment.media?.duration,
        mediaOrientation: outcome.moment.media?.orientation,
        publicPoint: outcome.moment.publicPoint,

        // The place's mark, learned from the same answer. A capture that created the place can
        // have set it (D-84, option B), and a capture at an existing place is the cheapest
        // moment to notice that another device marked it.
        placeNeverPublic: outcome.moment.placeNeverPublic,
      );
    } on ApiFailure catch (failure) {
      final outboxFailure = _asOutboxFailure(failure);

      if (!outboxFailure.retryable) {
        await _dao.markRefused(
          clientMomentId: clientMomentId,
          code: failure.code,
        );
      }

      throw outboxFailure;
    }
  }
}

/// Sends one queued deletion, then removes the local row and its file.
///
/// A 404 counts as success. The server not having it is the state this operation was asking for,
/// and reporting it as a failure would leave a row the user has already deleted on their screen
/// for a day before the queue gave up on it.
class DeleteMomentHandler implements OutboxHandler {
  DeleteMomentHandler(this._api, this._dao, this._removeFile);

  final MomentsApi _api;
  final MomentDao _dao;
  final MediaFileRemover _removeFile;

  @override
  String get operationType => MomentOperations.momentDelete;

  @override
  Future<void> handle(Map<String, dynamic> payload) async {
    final clientMomentId = _requireString(payload, 'clientMomentId');

    try {
      await _api.delete(clientMomentId);
    } on ApiFailure catch (failure) {
      if (failure.kind != ApiFailureKind.notFound) {
        throw _asOutboxFailure(failure);
      }
    }

    final path = await _dao.deleteLocal(clientMomentId);

    if (path != null) {
      await _removeFile(path);
    }
  }
}

/// Every Moment handler, wired to one API and one DAO.
List<OutboxHandler> momentOutboxHandlers(
  MomentsApi api,
  MomentDao dao, {
  required MediaFileRemover removeFile,
  DateTime Function()? clock,
}) =>
    [
      CaptureMomentHandler(api, dao, clock: clock),
      DeleteMomentHandler(api, dao, removeFile),
    ];
