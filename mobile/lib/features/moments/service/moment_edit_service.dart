import '../../../core/network/api_failure.dart';
import '../../tracking/domain/location_fix.dart';
import '../data/moment_dao.dart';
import '../data/moment_media_store.dart';
import '../data/moments_api.dart';
import '../domain/moment.dart';
import '../domain/moment_draft.dart';
import '../domain/moment_editability.dart';

/// What happened to an edit.
///
/// Four outcomes rather than a success flag, because the screen has to do four different things.
/// A refusal the user can act on ends in an explanation and an option; a connection failure ends
/// in "try again"; a local rejection never left the device at all. Collapsing them would mean
/// guessing, in front of the user, which of those four it was.
sealed class MomentEditResult {
  const MomentEditResult();
}

/// The server applied it, and this is the state it now holds.
class MomentEditApplied extends MomentEditResult {
  const MomentEditApplied(this.moment);

  final Moment moment;
}

/// The device refused before anything was sent.
class MomentEditRejected extends MomentEditResult {
  const MomentEditRejected(this.problem);

  final MomentDraftProblem problem;
}

/// The server refused for a reason the user has to do something about (D-66).
class MomentEditRefused extends MomentEditResult {
  const MomentEditRefused(this.refusal);

  final MomentRefusal refusal;
}

/// Something that is not about this edit: no connection, a lapsed session, a server fault.
///
/// [failure] is null when whatever went wrong was not an `ApiFailure` at all. That case is caught
/// **on purpose and not narrowed**: the user is looking at their own Moment, and an unhandled
/// exception on this screen is a red error page over a photograph. A failure nobody anticipated
/// still means "this change did not happen, try again", which is the one thing the screen needs
/// to be able to say.
class MomentEditFailed extends MomentEditResult {
  const MomentEditFailed([this.failure]);

  final ApiFailure? failure;
}

/// Applies edits to a Moment the server already holds.
///
/// **Every call here is interactive and none of them is queued**, which is a decision from D-67
/// rather than an omission. An edit to the text or the file is refused once the user leaves the
/// place (D-52), so a queued edit delivered an hour later from somewhere else would be refused
/// anyway: queueing it would manufacture a failure and report it late, when the user is no longer
/// anywhere they could do something about it. A visibility change is interactive for a different
/// reason - queueing "make this private" would mean telling somebody their Moment is private while
/// it is still public on the server, and that is not a lie this product should be able to tell.
///
/// The consequence is stated plainly because it is a real limitation: **with no connection, none
/// of this works.** The screen says so and offers deletion, which is queueable, rather than
/// pretending an edit was accepted.
class MomentEditService {
  MomentEditService(
    this._api,
    this._dao,
    this._mediaStore, {
    DateTime Function()? clock,
  }) : _clock = clock ?? DateTime.now;

  final MomentsApi _api;
  final MomentDao _dao;
  final MomentMediaStore _mediaStore;
  final DateTime Function() _clock;

  /// Rewrites the caption. Only while the user is still at the place (D-52).
  Future<MomentEditResult> editText({
    required String clientMomentId,
    required double momentLatitude,
    required double momentLongitude,
    required LocationFix? fix,
    required String text,
  }) async {
    final refusal = _locationRefusal(
      momentLatitude: momentLatitude,
      momentLongitude: momentLongitude,
      fix: fix,
    );

    if (refusal != null) {
      return MomentEditRefused(refusal);
    }

    final draft = _draftFor(fix!, text: text);
    final problem = MomentDraftRules.firstProblem(draft);

    // Only the text's own problems are this method's business. `nothingToSave` is not one of
    // them: clearing a caption is `removeText`, and the Moment's file is not visible from here.
    if (problem == MomentDraftProblem.textTooLong) {
      return const MomentEditRejected(MomentDraftProblem.textTooLong);
    }

    return _send(
      clientMomentId,
      () => _api.editText(
        clientMomentId: clientMomentId,
        text: draft.normalisedText,
        currentFix: _deviceFix(fix),
      ),
    );
  }

  /// Removes the caption. Allowed from anywhere, because removing is not rewriting (D-52).
  Future<MomentEditResult> removeText(String clientMomentId) =>
      _send(clientMomentId, () => _api.removeText(clientMomentId));

  /// Adds or swaps the file. Needs a fix, and is charged like any other upload (I-33).
  ///
  /// The order is **upload, then adopt the file locally**, which is the opposite of capture and
  /// is right for the opposite reason. In capture the device is the only place the photograph
  /// exists, so the file is secured before the row. Here the server has the bytes the moment the
  /// request succeeds, so the local file is a cache: if adopting it fails, the row simply has no
  /// local copy and the viewer fetches the bytes it needs.
  Future<MomentEditResult> replaceMedia({
    required String clientMomentId,
    required double momentLatitude,
    required double momentLongitude,
    required LocationFix? fix,
    required String sourcePath,
    required MomentMediaKind kind,
    Duration? duration,
  }) async {
    final refusal = _locationRefusal(
      momentLatitude: momentLatitude,
      momentLongitude: momentLongitude,
      fix: fix,
    );

    if (refusal != null) {
      return MomentEditRefused(refusal);
    }

    final draft = _draftFor(
      fix!,
      mediaSourcePath: sourcePath,
      mediaKind: kind,
      mediaDuration: duration,
    );

    final problem = MomentDraftRules.firstProblem(draft);

    if (problem != null) {
      return MomentEditRejected(problem);
    }

    if (!await _mediaStore.exists(sourcePath)) {
      return const MomentEditRejected(MomentDraftProblem.mediaMissing);
    }

    // Measured before the upload rather than after it. The server refuses an oversized file
    // anyway, but it refuses it at the end of however long the upload took, on a connection the
    // user is standing outdoors with.
    if (await _mediaStore.sizeOf(sourcePath) > kind.maxBytes) {
      return const MomentEditRejected(MomentDraftProblem.mediaTooLarge);
    }

    return _send(
      clientMomentId,
      () => _api.setMedia(
        clientMomentId: clientMomentId,
        mediaPath: sourcePath,
        mediaKind: kind,
        currentFix: _deviceFix(fix),
      ),
      adopt: (moment) async {
        try {
          return await _mediaStore.adopt(
            sourcePath: sourcePath,
            clientMomentId: clientMomentId,
            kind: kind,
          );
        } on Object {
          // The bytes are on the server. A missing local copy costs a download, which is the
          // cheapest of the available failures and the only one that loses nothing.
          return null;
        }
      },
    );
  }

  /// Removes the file. Allowed from anywhere, and does not refund a free upload (D-49).
  Future<MomentEditResult> removeMedia(String clientMomentId) =>
      _send(clientMomentId, () => _api.removeMedia(clientMomentId));

  /// Changes who may see it. Never location-checked, by decision (D-59, I-34).
  Future<MomentEditResult> changeVisibility({
    required String clientMomentId,
    required MomentVisibility visibility,
  }) =>
      _send(
        clientMomentId,
        () => _api.changeVisibility(
          clientMomentId: clientMomentId,
          visibility: visibility,
        ),
      );

  /// Marks this Moment's **place** never-public, or withdraws that (D-84, option B).
  ///
  /// Interactive and never queued, like every other call here and for the sharpest version of
  /// D-67's reason: queueing "keep this place off Globe" would mean telling somebody their place
  /// is private while it is still public on the server. That is not a lie this product should be
  /// able to tell, so with no connection this refuses rather than promising.
  ///
  /// Marking makes every Moment at the place private, so the row this writes back may carry a
  /// visibility nothing asked to change - which is why it goes through [_send] like the rest
  /// rather than writing the field alone.
  Future<MomentEditResult> setPlaceNeverPublic({
    required String clientMomentId,
    required bool neverPublic,
  }) =>
      _send(
        clientMomentId,
        () => _api.setPlaceNeverPublic(
          clientMomentId: clientMomentId,
          neverPublic: neverPublic,
        ),
      );

  /// Runs one call, writes what came back, and tidies up any file nothing points at.
  ///
  /// The row is written before the old file is deleted, which is the ordering D-63 settled on the
  /// server for the same reason: the other order can leave a Moment whose photo has been deleted,
  /// which is broken, visible to its owner and unfixable. This order can leave a file nothing
  /// points at, which a sweep can find.
  Future<MomentEditResult> _send(
    String clientMomentId,
    Future<Moment> Function() call, {
    Future<String?> Function(Moment moment)? adopt,
  }) async {
    final Moment moment;

    try {
      moment = await call();
    } on ApiFailure catch (failure) {
      final refusal = MomentRefusal.fromFailure(failure);

      // A product code means the user has to do something; anything else is the connection, the
      // session or the server, and is not this edit's fault. The same split the outbox makes.
      return refusal == MomentRefusal.other
          ? MomentEditFailed(failure)
          : MomentEditRefused(refusal);
    } catch (_) {
      // Anything else at all. Nothing is written, and the screen says the change did not happen.
      return const MomentEditFailed();
    }

    final existing = await _dao.find(clientMomentId);
    final previousPath = existing?.mediaPath;

    final adoptedPath = adopt == null ? null : await adopt(moment);

    // Derived from what the server says it holds, never from what was asked for. A row with a
    // path and no media, or media and no path, is the shape that shows somebody a photograph
    // they deleted.
    final path = moment.hasMedia ? (adoptedPath ?? previousPath) : null;

    await _dao.applyServerState(
      clientMomentId: clientMomentId,
      visibility: moment.visibility,
      syncedAt: _clock(),
      text: moment.text,
      mediaKind: moment.media?.kind,
      mediaByteSize: moment.media?.byteSize,
      mediaDuration: moment.media?.duration,
      mediaPath: path,
      mediaOrientation: moment.media?.orientation,

      // Carried through the edit path too, because making a Moment public *is* an edit: the
      // response to a visibility change is the first moment the device can learn what was
      // published, and dropping it here would leave the map silent until the next capture.
      publicPoint: moment.publicPoint,

      // Carried for the same reason, and it is this path that writes it most: the never-public
      // control reaches the server through here, so this is where the row learns the answer to
      // the request the user just made.
      placeNeverPublic: moment.placeNeverPublic,
    );

    if (previousPath != null && previousPath != path) {
      await _mediaStore.remove(previousPath);
    }

    return MomentEditApplied(moment);
  }

  /// The refusal D-52 would produce from here, or null if the edit is allowed.
  ///
  /// Checked on the device so the screen can explain itself, and checked again by the server on
  /// the request that would apply the change. The two codes returned are the server's own
  /// (D-66), so a locally refused edit and a server-refused one are indistinguishable to the
  /// screen - which is what stops two explanations of one rule drifting apart.
  MomentRefusal? _locationRefusal({
    required double momentLatitude,
    required double momentLongitude,
    required LocationFix? fix,
  }) {
    final verdict = MomentEditability.verdictFor(
      momentLatitude: momentLatitude,
      momentLongitude: momentLongitude,
      fix: fix,
    );

    return switch (verdict) {
      MomentEditVerdict.permitted => null,
      MomentEditVerdict.outsideRadius => MomentRefusal.outsideMomentRadius,
      MomentEditVerdict.noFix ||
      MomentEditVerdict.invalidFix ||
      MomentEditVerdict.fixTooInaccurate =>
        MomentRefusal.currentLocationUnknown,
    };
  }

  /// A draft at the current fix, so the device's own checks are the ones capture already uses.
  ///
  /// A replacement really is a draft taken here and now - same coordinates, same limits, same
  /// rules - so reusing `MomentDraftRules` is not code-sharing for its own sake: a second set of
  /// local checks would be a second place for the text limit and the video limit to be wrong.
  MomentDraft _draftFor(
    LocationFix fix, {
    String? text,
    String? mediaSourcePath,
    MomentMediaKind? mediaKind,
    Duration? mediaDuration,
  }) =>
      MomentDraft(
        capturedAt: _clock(),
        latitude: fix.latitude,
        longitude: fix.longitude,
        accuracyMeters: fix.accuracyMeters,
        isMocked: fix.isMocked,
        visibility: MomentVisibility.onlyMe,
        text: text,
        mediaSourcePath: mediaSourcePath,
        mediaKind: mediaKind,
        mediaDuration: mediaDuration,
      );

  DeviceFix _deviceFix(LocationFix fix) => DeviceFix(
        latitude: fix.latitude,
        longitude: fix.longitude,
        accuracyMeters: fix.accuracyMeters,
      );
}
