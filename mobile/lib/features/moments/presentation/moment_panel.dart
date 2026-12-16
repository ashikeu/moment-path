import 'dart:io';

import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../../data/local/app_database.dart';
import '../../../design_system/components/state_views.dart';
import '../../../design_system/tokens.dart';
import '../../../core/map/map_chrome.dart';
import '../data/moments_api.dart';
import '../domain/moment.dart';
import '../domain/moment_place.dart';
import '../service/moment_refresh_service.dart';
import '../state/moment_providers.dart';
import 'captured_place_sheet.dart';
import 'moment_map.dart';

/// Your Moment: what this device has captured.
///
/// Deliberately a list of **this device's** captures rather than a feed from the server. The
/// Moments a user made are theirs whether or not the upload has happened, and a screen that
/// listed only what the server had confirmed would make a Moment captured on a train disappear
/// until the train reached a city.
///
/// Which means each row has to say where it stands, honestly (M-08). Three states exist and all
/// three are shown: on this device and confirmed, on this device and waiting, and refused with a
/// reason the user can act on.
///
/// **Two views of the same rows since 2026-12-14** - a list and a map - because a Moment has two
/// handles on it and neither is the other. A list answers "what have I recorded lately"; a map
/// answers "what did I record *there*", which is the question a Moment is actually filed under in
/// a person's memory. Both read the same local table, so a capture appears on both in the same
/// frame and neither needs a connection.
///
/// **Since 2026-12-15 it also asks the server what it knows**, once a session and on a pull, and
/// writes the answer onto those same rows - see `MomentRefreshService`. Nothing here waits for it.
/// The rows are drawn from SQLite on the first frame whatever the network is doing, which is the
/// promise the paragraph above makes; the refresh changes figures the device could not have worked
/// out for itself, chiefly what Globe published about a place (D-78).
class MomentPanel extends ConsumerStatefulWidget {
  const MomentPanel({super.key, this.onCapture, this.onOpen});

  /// Opens the capture screen. Passed in rather than navigated to from here, because this panel
  /// is one half of a shell branch and the route it pushes belongs to the branch, not the panel.
  final VoidCallback? onCapture;

  /// Opens one Moment, by its device identifier. Passed in for the same reason.
  final void Function(String clientMomentId)? onOpen;

  @override
  ConsumerState<MomentPanel> createState() => _MomentPanelState();
}

enum MomentPanelView { list, map }

class _MomentPanelState extends ConsumerState<MomentPanel> {
  /// Which view is showing.
  ///
  /// Widget state, not a provider - unlike the Moment/Path choice one level up, which survives
  /// leaving the product area because the approved structure requires it. This is a preference
  /// about one panel, and a panel whose own state outlived the screen would be the kind of thing
  /// that surprises a user who returns expecting the list they left.
  MomentPanelView _view = MomentPanelView.list;

  @override
  Widget build(BuildContext context) {
    // Watched, which is what starts it: the first frame of Your Moment asks the server once. The
    // value is used for exactly one sentence - see `_buildAccountNotice` - and the panel draws its
    // rows without reference to it either way.
    final refresh = ref.watch(momentRefreshProvider);

    return switch (_view) {
      MomentPanelView.list => _buildList(refresh),
      MomentPanelView.map => _buildMap(refresh),
    };
  }

  /// Re-asks the server, for a pull.
  ///
  /// **The only path that says anything when it fails.** The automatic refresh is silent, because a
  /// user who did not ask does not need to be told that a backfill they never knew about did not
  /// happen - the list is their own rows and is exactly as correct as it was. A pull is a question,
  /// and a question deserves an answer even when the answer is "not now".
  Future<void> _refresh() async {
    ref.invalidate(momentRefreshProvider);

    try {
      await ref.read(momentRefreshProvider.future);
    } catch (_) {
      if (!mounted) {
        return;
      }

      ScaffoldMessenger.of(context).showSnackBar(
        const SnackBar(
          content: Text('Your Moments could not be checked with the server.'),
        ),
      );
    }
  }

  /// The one thing the refresh is allowed to say unprompted.
  ///
  /// **A limitation made visible rather than written down somewhere nobody reads** (I-40). The
  /// server knows about Moments this device has no row for - the user's other phone's captures,
  /// or anything from before this phone was signed in - and this panel deliberately does not insert
  /// them. A map that quietly omits them reads as "I was never there", so the number is stated
  /// instead, in the one place a user would notice it is missing something.
  Widget _buildAccountNotice(AsyncValue<MomentRefreshReport> refresh) {
    final elsewhere = refresh.value?.notOnThisDevice ?? 0;

    if (elsewhere == 0) {
      return const SizedBox.shrink();
    }

    final theme = Theme.of(context);

    return Padding(
      padding: const EdgeInsets.fromLTRB(Spacing.md, 0, Spacing.md, Spacing.md),
      child: Row(
        children: [
          Icon(
            Icons.devices_outlined,
            size: 16,
            color: theme.colorScheme.onSurfaceVariant,
          ),
          const SizedBox(width: Spacing.xs),
          Expanded(
            child: Text(
              elsewhere == 1
                  ? '1 Moment on your account was captured on another device '
                      'and is not shown here.'
                  : '$elsewhere Moments on your account were captured on other '
                      'devices and are not shown here.',
              style: theme.textTheme.labelSmall?.copyWith(
                color: theme.colorScheme.onSurfaceVariant,
              ),
            ),
          ),
        ],
      ),
    );
  }

  Widget _buildToggle() => Padding(
        padding: const EdgeInsets.fromLTRB(Spacing.md, 0, Spacing.md, Spacing.md),
        child: SegmentedButton<MomentPanelView>(
          segments: const [
            ButtonSegment(
              value: MomentPanelView.list,
              icon: Icon(Icons.view_list_outlined),
              label: Text('List'),
            ),
            ButtonSegment(
              value: MomentPanelView.map,
              icon: Icon(Icons.map_outlined),
              label: Text('Map'),
            ),
          ],
          selected: {_view},
          onSelectionChanged: (selection) =>
              setState(() => _view = selection.first),
        ),
      );

  Widget _buildHeader() => Column(
        children: [
          Padding(
            padding: const EdgeInsets.fromLTRB(
              Spacing.md,
              Spacing.md,
              Spacing.md,
              Spacing.md,
            ),
            child: SizedBox(
              width: double.infinity,
              child: FilledButton.icon(
                key: const Key('open-capture'),
                onPressed: widget.onCapture,
                icon: const Icon(Icons.camera_alt_outlined),
                label: const Text('Capture a Moment'),
              ),
            ),
          ),
          _buildToggle(),
        ],
      );

  /// The map of this device's places.
  ///
  /// The empty state is the list's, not a map of nowhere: a user with no Moments would otherwise be
  /// shown the Atlantic and left to work out that the ocean was not the problem.
  Widget _buildMap(AsyncValue<MomentRefreshReport> refresh) {
    final places = ref.watch(capturedPlacesProvider);

    return Column(
      children: [
        _buildHeader(),
        _buildAccountNotice(refresh),
        Expanded(
          child: places.when(
            loading: () => const LoadingView(),
            error: (error, stackTrace) => const ErrorView(
              title: 'Your Moments could not be read',
              body: 'The Moments on this device could not be loaded. Capturing still works.',
            ),

            // **No pull-to-refresh on the map**, unlike the list. A map is dragged: a downward
            // drag is how a user pans north, and a gesture that sometimes pans and sometimes
            // fetches would make the map feel broken in the one way a map must not. The refresh
            // still runs for this view - it is started by `build`, not by the gesture - and the
            // list one tap away is where it can be asked for again.
            data: (grouped) => grouped.isEmpty
                ? const EmptyView(
                    icon: Icons.map_outlined,
                    title: 'Nothing on your map yet',
                    body:
                        'Every Moment you capture is pinned where it happened, exactly where it '
                        'happened. The map works with no connection; only the backdrop needs one.',
                  )
                : MomentMap(
                    places: grouped,
                    isOffline: _mapIsOffline(places),
                    onPlaceTapped: _openPlace,
                  ),
          ),
        ),
      ],
    );
  }

  /// Whether to say the backdrop needs a network before trying to draw one.
  ///
  /// There is nothing to ask here: the places came from SQLite and cannot fail for want of a
  /// connection. So this is always false, and the parameter is passed anyway to keep the one place
  /// that decides it visible - a map that silently grew a hidden offline state would be the kind of
  /// difference between these two maps that nobody wrote down.
  bool _mapIsOffline(AsyncValue<List<CapturedPlace>> places) =>
      places.hasError && isOfflineFailure(places.error);

  /// Opens a place: the Moment itself when there is one, the sheet when there are several.
  ///
  /// A sheet over a single row would be a tap that asks for another tap.
  void _openPlace(CapturedPlace place) {
    if (place.count == 1) {
      widget.onOpen?.call(place.newest.clientMomentId);
      return;
    }

    showModalBottomSheet<void>(
      context: context,
      showDragHandle: true,
      isScrollControlled: true,
      builder: (sheetContext) => CapturedPlaceSheet(
        place: place,
        onOpen: (clientMomentId) {
          Navigator.of(sheetContext).pop();
          widget.onOpen?.call(clientMomentId);
        },
      ),
    );
  }

  Widget _buildList(AsyncValue<MomentRefreshReport> refresh) {
    final moments = ref.watch(capturedMomentsProvider);

    return Column(
      children: [
        _buildHeader(),
        _buildAccountNotice(refresh),
        Expanded(
          child: moments.when(
            loading: () => const LoadingView(),
            error: (error, stackTrace) => const ErrorView(
              title: 'Your Moments could not be read',
              body: 'The Moments on this device could not be loaded. Capturing still works.',
            ),

            // **The pull is over the rows, not instead of them.** A RefreshIndicator round a list
            // that is already drawn keeps the promise this panel is built on: the rows come from
            // SQLite and are never waiting on a network. What the spinner is waiting for is an
            // answer to a question about those rows, and the list stays readable throughout.
            //
            // An empty list is not scrollable, so the pull needs somewhere to happen: the empty
            // state goes inside a scroll view that always overscrolls. A user with nothing on this
            // device is exactly the user most likely to pull - they have signed in on a new phone
            // and are waiting for their Moments to appear - and telling them nothing is here while
            // refusing the gesture that would check is the worst of both.
            data: (rows) => RefreshIndicator(
              onRefresh: _refresh,
              child: rows.isEmpty
                  ? ListView(
                      physics: const AlwaysScrollableScrollPhysics(),
                      children: const [
                        EmptyView(
                          icon: Icons.camera_alt_outlined,
                          title: 'No Moments captured yet',
                          body:
                              'A Moment is a photo, a 15-second video or a few words, recorded '
                              'where you are. Capture one and it is stored on this device '
                              'straight away.',
                        ),
                      ],
                    )
                  : ListView.separated(
                      physics: const AlwaysScrollableScrollPhysics(),
                      padding: const EdgeInsets.fromLTRB(Spacing.md, 0, Spacing.md, Spacing.md),
                      itemCount: rows.length,
                      separatorBuilder: (context, index) => const SizedBox(height: Spacing.sm),
                      itemBuilder: (context, index) =>
                          MomentTile(moment: rows[index], onOpen: widget.onOpen),
                    ),
            ),
          ),
        ),
      ],
    );
  }
}

/// One Moment, as a card.
///
/// Public since 2026-12-14 so the map's place sheet shows the same row the list does - the status,
/// the caption, the delete confirmation and the tap target all behave identically whether a Moment
/// was reached by scrolling or by tapping a pin. Two presentations of one row would have drifted,
/// and the one that drifts is always the one with fewer tests.
class MomentTile extends ConsumerWidget {
  const MomentTile({super.key, required this.moment, this.onOpen});

  final CapturedMoment moment;
  final void Function(String clientMomentId)? onOpen;

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final theme = Theme.of(context);
    final status = _MomentStatus.of(moment);

    return Card(
      margin: EdgeInsets.zero,
      child: InkWell(
        key: Key('open-${moment.clientMomentId}'),
        borderRadius: Radii.cardRadius,
        onTap: onOpen == null ? null : () => onOpen!(moment.clientMomentId),
        child: Padding(
          padding: const EdgeInsets.all(Spacing.md),
          child: Row(
            crossAxisAlignment: CrossAxisAlignment.start,
            children: [
              _Thumbnail(moment: moment),
              const SizedBox(width: Spacing.md),
              Expanded(
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.start,
                  children: [
                    Text(
                      _caption(moment),
                      style: theme.textTheme.bodyMedium,
                      maxLines: 2,
                      overflow: TextOverflow.ellipsis,
                    ),
                    const SizedBox(height: Spacing.xs),
                    Text(_when(moment.capturedAt), style: theme.textTheme.bodySmall),
                    const SizedBox(height: Spacing.sm),
                    _StatusChip(status: status),
                    if (status.detail != null) ...[
                      const SizedBox(height: Spacing.xs),
                      Text(
                        status.detail!,
                        style: theme.textTheme.bodySmall?.copyWith(color: theme.colorScheme.error),
                      ),
                    ],
                  ],
                ),
              ),
              IconButton(
                key: Key('delete-${moment.clientMomentId}'),
                icon: const Icon(Icons.delete_outline),
                tooltip: 'Delete this Moment',
                onPressed: () => _confirmDelete(context, ref),
              ),
            ],
          ),
        ),
      ),
    );
  }

  /// Asks first, because a Moment is not recoverable.
  ///
  /// Deletion is the one operation the rules allow from anywhere at any time, which makes it the
  /// one operation a mis-tap can complete. A dialog is cheap; the photograph is not.
  Future<void> _confirmDelete(BuildContext context, WidgetRef ref) async {
    final confirmed = await showDialog<bool>(
      context: context,
      builder: (context) => AlertDialog(
        title: const Text('Delete this Moment?'),
        content: const Text(
          'It will be removed from this device and from your account. This cannot be undone.',
        ),
        actions: [
          TextButton(onPressed: () => Navigator.of(context).pop(false), child: const Text('Keep')),
          FilledButton(
            key: const Key('confirm-delete'),
            onPressed: () => Navigator.of(context).pop(true),
            child: const Text('Delete'),
          ),
        ],
      ),
    );

    if (confirmed ?? false) {
      await ref.read(momentCaptureServiceProvider).delete(moment.clientMomentId);
    }
  }

  static String _caption(CapturedMoment moment) {
    final text = moment.momentText;

    if (text != null && text.trim().isNotEmpty) {
      return text;
    }

    return switch (moment.mediaKind) {
      MomentMediaKind.photo => 'A photo of this place',
      MomentMediaKind.video => 'A video of this place',
      null => 'A Moment here',
    };
  }

  /// A plain, local description of when this happened.
  ///
  /// Not a relative time ("3 minutes ago"), because nothing on this list rebuilds on a clock and
  /// a stale relative time is a small lie. The stored value keeps its offset (D-37), and it is
  /// shown in local time because that is where the person was standing.
  static String _when(DateTime capturedAt) {
    final local = capturedAt.toLocal();

    String two(int value) => value.toString().padLeft(2, '0');

    return '${local.year}-${two(local.month)}-${two(local.day)} '
        '${two(local.hour)}:${two(local.minute)}';
  }
}

class _Thumbnail extends StatelessWidget {
  const _Thumbnail({required this.moment});

  final CapturedMoment moment;

  @override
  Widget build(BuildContext context) {
    final theme = Theme.of(context);
    final path = moment.mediaPath;

    const size = 64.0;

    Widget placeholder(IconData icon) => Container(
      width: size,
      height: size,
      decoration: BoxDecoration(
        color: theme.colorScheme.surfaceContainerHighest,
        borderRadius: BorderRadius.circular(Radii.sm),
      ),
      child: Icon(icon, color: theme.colorScheme.onSurfaceVariant),
    );

    if (path == null) {
      return placeholder(Icons.notes_outlined);
    }

    if (moment.mediaKind == MomentMediaKind.video) {
      return placeholder(Icons.videocam_outlined);
    }

    return ClipRRect(
      borderRadius: BorderRadius.circular(Radii.sm),
      child: Image.file(
        File(path),
        width: size,
        height: size,
        fit: BoxFit.cover,
        // The file can be gone: a user can clear the app's storage, and a restore from a backup
        // brings rows back without the files. A tile that says so beats a broken image, and the
        // row is still a real Moment on the server.
        errorBuilder: (context, error, stackTrace) =>
            placeholder(Icons.image_not_supported_outlined),
      ),
    );
  }
}

/// Where a captured Moment stands, in the three states that actually exist.
class _MomentStatus {
  const _MomentStatus({required this.label, required this.icon, required this.tone, this.detail});

  final String label;
  final IconData icon;
  final _StatusTone tone;

  /// What the user has to do, when there is something.
  final String? detail;

  static _MomentStatus of(CapturedMoment moment) {
    if (moment.syncedAt != null) {
      return const _MomentStatus(
        label: 'Saved to your account',
        icon: Icons.cloud_done_outlined,
        tone: _StatusTone.good,
      );
    }

    final refusal = moment.serverRefusalCode;

    if (refusal != null) {
      return _MomentStatus(
        label: 'Not accepted',
        icon: Icons.error_outline,
        tone: _StatusTone.error,
        detail: _explain(refusal),
      );
    }

    return const _MomentStatus(
      label: 'On this device, waiting to upload',
      icon: Icons.cloud_upload_outlined,
      tone: _StatusTone.pending,
    );
  }

  /// The stored code turned into something a person can act on.
  ///
  /// The code is what was persisted, never a message from the server, so this mapping is the only
  /// place the wording lives and it can be corrected without a migration. An unrecognised code
  /// gets an honest fallback rather than being hidden: a Moment that did not upload and cannot say
  /// why is still something the user is entitled to see.
  static String _explain(String code) {
    final refusal = MomentRefusal.values.firstWhere(
      (candidate) => candidate.code == code,
      orElse: () => MomentRefusal.other,
    );

    return switch (refusal) {
      MomentRefusal.rewardedAdRequired =>
        'Both free uploads at this place are used. Rewarded ads are not available in this build '
            'yet, so this file cannot be uploaded - the words were saved.',
      MomentRefusal.mediaLimitReached =>
        'This place already holds the maximum number of files. Remove one of them and capture '
            'again.',
      MomentRefusal.outsideMomentRadius =>
        'This change needs you to be at the place the Moment records.',
      MomentRefusal.currentLocationUnknown =>
        'Your place could not be established accurately enough to accept this.',
      MomentRefusal.unsupportedMediaType => 'That file is not a kind this product stores.',
      MomentRefusal.mediaTooLarge => 'That file is larger than this product stores.',
      MomentRefusal.mediaUnreadable =>
        'The file could not be read as the kind it was sent as. Capture it again.',
      MomentRefusal.videoTooLong => 'That video is longer than 15 seconds.',
      MomentRefusal.duplicateCapture => 'A Moment already exists at this place at that exact time.',
      MomentRefusal.placeNeverPublic =>
        'This place is marked never public, so this Moment could not be captured as public. Turn '
            'that off first, or capture it privately.',
      MomentRefusal.other => 'The server did not accept this Moment, and gave the reason "$code".',
    };
  }
}

enum _StatusTone { good, pending, error }

class _StatusChip extends StatelessWidget {
  const _StatusChip({required this.status});

  final _MomentStatus status;

  @override
  Widget build(BuildContext context) {
    final theme = Theme.of(context);

    final colour = switch (status.tone) {
      _StatusTone.good => AppColors.trackingActive,
      _StatusTone.pending => AppColors.syncPending,
      _StatusTone.error => theme.colorScheme.error,
    };

    return Row(
      mainAxisSize: MainAxisSize.min,
      children: [
        Icon(status.icon, size: Sizes.iconSm, color: colour),
        const SizedBox(width: Spacing.xs),
        Flexible(
          child: Text(status.label, style: theme.textTheme.labelMedium?.copyWith(color: colour)),
        ),
      ],
    );
  }
}
