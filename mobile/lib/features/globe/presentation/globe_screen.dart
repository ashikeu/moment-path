import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../../core/diagnostics/map_tile_error_log.dart';
import '../../../core/formatting/app_formats.dart';
import '../../../core/map/map_chrome.dart';
import '../../../design_system/tokens.dart';
import '../../shell/presentation/app_shell.dart';
import '../domain/globe_area.dart';
import '../domain/globe_models.dart';
import '../state/globe_providers.dart';
import 'globe_map.dart';
import 'public_place_sheet.dart';

/// Globe: public Moments, everywhere (G-01).
///
/// **The map is the screen.** Every other state this product shows - loading, error, empty - is
/// drawn *over* the map rather than instead of it, with one exception: with no connection there are
/// no tiles either, so there is nothing to draw over. The reason is that panning is itself the way
/// out of most of the states this screen can be in. A view that is too busy to show Moments is
/// fixed by zooming in; a quiet one by zooming out; a failed request often by moving. Replacing the
/// map with a message takes away the control that would resolve the message.
///
/// **What this screen is not yet.** There is no way to report, block, hide or favourite anything
/// here (G-02), no filter of any kind, and no way to see a public photograph (I-14). It is a map of
/// public Moments with no means of governing what appears on it, which is the gap that keeps Globe
/// a prototype rather than a product - recorded here, where somebody enabling the tab will read it,
/// as well as in the server that serves it.
class GlobeScreen extends ConsumerWidget {
  const GlobeScreen({super.key, this.initialArea = GlobeArea.world});

  /// Where the map opens.
  ///
  /// The whole world by default - the view part 4 built clustering to make possible, and the one a
  /// discovery surface should open on rather than asking for your location first. A parameter
  /// because the next thing to want it is a link that opens Globe somewhere in particular.
  final GlobeArea initialArea;

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final view = ref.watch(globeViewProvider);
    final area = ref.watch(globeAreaProvider);

    // `hasError` rather than a type test, because a provider that failed and is being retried is
    // reported as loading *carrying* the error it failed with. Keying on the type would make a
    // retry flicker back to "looking" and then to the failure again, and would have hidden the
    // offline state entirely for as long as the retry was in flight.
    final offline = view.hasError && isOfflineFailure(view.error);

    return Scaffold(
      appBar: AppBar(
        title: const Text('Globe'),
        actions: const [SettingsAction()],
      ),
      body: Stack(
        children: [
          Positioned.fill(
            child: GlobeMap(
              initialArea: initialArea,
              view: view.value,
              isOffline: offline,
              onCameraMoved: (moved) =>
                  ref.read(globeAreaProvider.notifier).cameraMoved(moved),
              onCameraSettled: (settled) =>
                  ref.read(globeAreaProvider.notifier).cameraSettled(settled),
              onPlaceTapped: (place) => _showPlace(context, place),
              onTileError: (record) =>
                  ref.read(mapTileErrorLogProvider.notifier).record(record),
            ),
          ),
          if (!offline)
            Positioned(
              left: 0,
              right: 0,
              bottom: 0,
              child: _GlobeStatus(
                view: view,
                hasCamera: area != null,
                onRetry: () => ref.invalidate(globeViewProvider),
              ),
            ),
        ],
      ),
    );
  }

  void _showPlace(BuildContext context, PublicPlace place) {
    showModalBottomSheet<void>(
      context: context,
      showDragHandle: true,
      shape: const RoundedRectangleBorder(borderRadius: Radii.sheetRadius),
      builder: (context) => PublicPlaceSheet(place: place),
    );
  }
}

/// The strip along the bottom that says what is being shown, and what is not.
///
/// It carries two different things on purpose. The first is the state of the request, which is
/// ordinary. The second is **what the figures mean**, which is not: a count on a map is read as a
/// fact about a place, and on this surface it is a fact about a kilometre-wide area. Saying so once
/// in a sheet somebody may never open would not be saying so.
class _GlobeStatus extends StatelessWidget {
  const _GlobeStatus({
    required this.view,
    required this.hasCamera,
    required this.onRetry,
  });

  final AsyncValue<GlobeView?> view;
  final bool hasCamera;
  final VoidCallback onRetry;

  @override
  Widget build(BuildContext context) {
    final theme = Theme.of(context);

    final (message, detail, retry) = _describe();

    return Padding(
      // Clear of the attribution badge, which has its own corner and is not optional.
      padding: const EdgeInsets.fromLTRB(
        Spacing.sm,
        Spacing.sm,
        Spacing.sm,
        Spacing.xl,
      ),
      child: Material(
        color: theme.colorScheme.surface.withValues(alpha: 0.92),
        borderRadius: Radii.cardRadius,
        child: Padding(
          padding: const EdgeInsets.all(Spacing.sm),
          child: Row(
            children: [
              Expanded(
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.start,
                  children: [
                    Text(
                      message,
                      style: theme.textTheme.bodyMedium
                          ?.copyWith(fontWeight: FontWeight.w600),
                    ),
                    const SizedBox(height: Spacing.xs),
                    Text(
                      detail,
                      style: theme.textTheme.labelSmall?.copyWith(
                        color: theme.colorScheme.onSurfaceVariant,
                      ),
                    ),
                  ],
                ),
              ),
              if (retry)
                TextButton(onPressed: onRetry, child: const Text('Retry')),
            ],
          ),
        ),
      ),
    );
  }

  /// What to say, in the user's terms, for every state this screen can be in.
  (String, String, bool) _describe() {
    if (view.hasError) {
      return (
        'Public Moments could not be loaded',
        'The map itself is fine. Move the map or try again.',
        true,
      );
    }

    if (!hasCamera || view.value == null) {
      return (
        'Looking for public Moments',
        'Public locations are always approximated, never exact.',
        false,
      );
    }

    return switch (view.value) {
      GlobePlacesView(isEmpty: true) => (
          'No public Moments here',
          'Zoom out to find the parts of the world that have some.',
          false,
        ),
      final GlobePlacesView places => (
          '${AppFormats.count(places.momentCount, 'public Moment')} at '
              '${AppFormats.count(places.places.length, 'place')}',
          'Each circle is roughly where a Moment was captured, to within about a kilometre.',
          false,
        ),
      GlobeCountsView(isEmpty: true) => (
          'No public Moments in view',
          'Nothing has been shared publicly in this part of the world yet.',
          false,
        ),
      final GlobeCountsView counts => (
          '${AppFormats.count(counts.clusters.totalCount, 'public Moment')} in view',
          switch (counts.reason) {
            // Said differently in each case, because the user's way out differs. "Too wide" is
            // fixed by zooming in anywhere; "too many" is fixed by zooming in *here*; the third
            // should never happen and says nothing about what to do, because there is nothing the
            // user did wrong.
            GlobeCountsReason.areaTooWide =>
              'Zoom in to see individual Moments. Each number counts a wide area.',
            GlobeCountsReason.tooManyMoments =>
              'Too many to show individually. Zoom in on a number to open it up.',
            GlobeCountsReason.answerWasTruncated =>
              'Showing counts, because the full list would have been incomplete.',
          },
          false,
        ),
      null => (
          'Looking for public Moments',
          'Public locations are always approximated, never exact.',
          false,
        ),
    };
  }
}
