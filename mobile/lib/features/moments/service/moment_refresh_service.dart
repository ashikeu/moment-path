import '../../../data/local/app_database.dart';
import '../data/moment_dao.dart';
import '../data/moment_media_store.dart';
import '../data/moments_api.dart';
import '../domain/moment.dart';

/// What a refresh found, in the four figures that say how complete it was.
///
/// A report rather than nothing, because a reconciliation that silently does less than it looks
/// like it did is the kind of thing nobody notices until a user asks why their map is wrong. Every
/// number here names a limit of this feature rather than a result of this run.
///
/// **Only [notOnThisDevice] is shown to a user today**, as one sentence on Your Moment. The rest are
/// what the tests hold this service to, and they are kept as fields rather than trimmed to the one
/// in use because each is a statement about what the refresh did *not* do: the list is drawn from a
/// stream and redraws itself, so nothing here needs to be read for the screen to be correct.
class MomentRefreshReport {
  const MomentRefreshReport({
    this.serverListed = 0,
    this.reconciled = 0,
    this.notOnThisDevice = 0,
    this.leftToTheOutbox = 0,
    this.olderMomentsNotAskedAbout = false,
  });

  /// How many Moments the server named.
  final int serverListed;

  /// How many local rows were brought up to date with it.
  final int reconciled;

  /// How many of the server's Moments this device has no row for.
  ///
  /// **Not an error, and not inserted** - see [MomentRefreshService]. A user's other phone's
  /// captures land here, and so does anything captured before this device was signed in.
  final int notOnThisDevice;

  /// How many were skipped because the device is still trying to deliver them.
  final int leftToTheOutbox;

  /// Whether the server had as many as it would say in one answer, so there are probably older
  /// Moments this refresh never asked about.
  final bool olderMomentsNotAskedAbout;
}

/// Asks the server what it knows about the Moments this device holds, and writes it down.
///
/// **The gap this closes was named when it was created** (part 7). A published point is
/// `HMAC(serverSecret, locationId)`; the key is deliberately not on the phone (D-73), so the
/// device cannot derive one and can only be told. It was told on exactly two occasions - an
/// upload's confirmation and an interactive edit's answer - which left two kinds of Moment with no
/// point and no way to get one: a Moment captured before that field existed, and a Moment whose
/// place published after the last time anything about it was confirmed. Neither is fixable locally,
/// and both are fixed by asking.
///
/// ## What it writes, and what it refuses to touch
///
/// **Only rows that are already synced.** A row the outbox is still trying to deliver, or one the
/// server refused, is that machinery's business: two writers to one row's delivery state is how a
/// state machine acquires a bug that only shows up on a bad connection. If the server names a
/// Moment this device still thinks is queued, the upload landed and its confirmation was lost - and
/// the outbox's own retry resolves that idempotently (D-66) *and* clears its queue entry, which
/// this cannot.
///
/// **Nothing is ever deleted because the server did not mention it.** The list answers with the
/// newest hundred (`MomentService.MaxMomentListLimit`), so absence from it is overwhelmingly
/// "older than the hundredth Moment" rather than "deleted". A sync that treated silence as a
/// deletion would, for any user with more than a hundred Moments, delete the rest of them. That is
/// the single most destructive mistake available in this file, so it is stated before anything
/// else it does.
///
/// **A Moment the server knows and this device does not is counted, not inserted.** It would
/// usually be a capture from the user's other phone, and showing it is the better product (I-40) -
/// but the local table is this device's captures, and a row with no capture of its own behind it
/// changes what every reader of that table is looking at: the places the map groups, the rows the
/// outbox watches, what "unsynced" means. That is a decision with its own consequences rather than
/// a line of code, so it is left out and counted instead.
///
/// ## The file on disk
///
/// The metadata written here describes the server's copy. When it describes a *different* file
/// from the one this row points at - a photograph replaced on another device - the local path is
/// cleared and the bytes are deleted, because the alternative is a row whose size and duration
/// belong to one file while its path points at another, and a viewer that confidently shows the
/// wrong photograph. Nothing is lost: the server holds the current file, and the viewer already
/// knows how to fetch bytes for a row that has none, which it does for a restored backup.
///
/// It is only ever safe because of the first rule. An unsynced row's file is the only copy there
/// is, and an unsynced row is never touched here.
class MomentRefreshService {
  MomentRefreshService(
    this._api,
    this._dao,
    this._media, {
    DateTime Function()? clock,
  }) : _clock = clock ?? DateTime.now;

  final MomentsApi _api;
  final MomentDao _dao;
  final MomentMediaStore _media;
  final DateTime Function() _clock;

  /// How many Moments to ask about: the most the server will name in one answer.
  ///
  /// A copy of `MomentService.MaxMomentListLimit`, and the reason
  /// [MomentRefreshReport.olderMomentsNotAskedAbout] exists. **Deliberately not worked around by
  /// walking the list backwards with the date filter**, which would be a second pagination
  /// mechanism in a product that has already decided to build one properly, once, for the feed
  /// (FD-02). Walking by capture time is also not free of its own bugs - two Moments sharing an
  /// instant at a page boundary either repeat forever or vanish, depending on which way the
  /// comparison leans - and getting that right here means getting it right twice.
  static const int pageSize = 100;

  Future<MomentRefreshReport> refresh() async {
    final listed = await _api.list(limit: pageSize);

    var reconciled = 0;
    var notOnThisDevice = 0;
    var leftToTheOutbox = 0;

    for (final moment in listed) {
      final local = await _dao.find(moment.clientMomentId);

      if (local == null) {
        notOnThisDevice++;
        continue;
      }

      // The first rule, in code. `syncedAt` alone is not enough: a row can be re-queued by a retry
      // after an earlier success, and a refused row has an action pending on it that belongs to the
      // user rather than to this.
      if (local.syncedAt == null ||
          local.isQueued ||
          local.serverRefusalCode != null) {
        leftToTheOutbox++;
        continue;
      }

      final keptPath = _pathToKeep(local, moment);

      await _dao.applyServerState(
        clientMomentId: moment.clientMomentId,
        visibility: moment.visibility,
        syncedAt: _clock(),
        text: moment.text,
        mediaKind: moment.media?.kind,
        mediaByteSize: moment.media?.byteSize,
        mediaDuration: moment.media?.duration,
        mediaPath: keptPath,
        mediaOrientation: moment.media?.orientation,
        publicPoint: moment.publicPoint,

        // **The one path that can learn a mark made on another device.** The control is local to
        // whichever phone used it, and the server is the only thing that knows about both - so
        // until the once-a-session refresh runs (D-80), this device still offers Public at a place
        // another device marked, and the server refuses it with a reason the screen can show.
        placeNeverPublic: moment.placeNeverPublic,
      );

      // After the row, never before: the order D-63 settled on the server, for the same reason.
      // This order can leave a file nothing points at, which a sweep can find; the other can leave
      // a row pointing at bytes that are gone, which is visible to its owner and unfixable.
      if (local.mediaPath case final orphaned? when keptPath == null) {
        await _media.remove(orphaned);
      }

      reconciled++;
    }

    return MomentRefreshReport(
      serverListed: listed.length,
      reconciled: reconciled,
      notOnThisDevice: notOnThisDevice,
      leftToTheOutbox: leftToTheOutbox,
      olderMomentsNotAskedAbout: listed.length >= pageSize,
    );
  }

  /// The local file this row may still claim, after the server has described its own.
  ///
  /// Three answers. The server holds no file, so neither does the row. The server holds the file
  /// this row already knew about, so the local copy stands. Or the server holds a *different* file,
  /// and the local copy is some earlier photograph that nothing should be showing.
  ///
  /// The comparison is on the three figures the row keeps, all of which are the **server's** own
  /// numbers rather than the local file's - `mediaByteSize` is the size after the server stripped
  /// the metadata (M-06), which is smaller than the bytes on this disk and always has been. So this
  /// compares what the server said then with what it says now, which is the only comparison that
  /// means anything. A replacement that happens to match on all three keeps the old file, and that
  /// is the acceptable half of an imperfect test: the figures come from the file, so matching on
  /// all three means the two files are the same size, the same kind and the same length.
  String? _pathToKeep(CapturedMoment local, Moment moment) {
    if (moment.media case final media?) {
      final sameFile = local.mediaKind == media.kind &&
          local.mediaByteSize == media.byteSize &&
          local.mediaDurationMs == media.duration?.inMilliseconds;

      return sameFile ? local.mediaPath : null;
    }

    return null;
  }
}
