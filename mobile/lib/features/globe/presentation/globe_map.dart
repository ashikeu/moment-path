import 'package:flutter/material.dart';
import 'package:flutter_map/flutter_map.dart';

import '../../../core/diagnostics/map_tile_error_log.dart';
import '../../../core/map/map_chrome.dart';
import '../../../core/map/map_tiles.dart';
import '../../../design_system/tokens.dart';
import '../domain/globe_area.dart';
import '../domain/globe_models.dart';
import '../state/globe_providers.dart';

/// The public map.
///
/// **The one rule this widget exists to keep: nothing here is drawn as a point.** Every coordinate
/// on this surface is an approximation - a place's published point, up to a kilometre from where
/// anything actually happened (A-02, D-72), or the centroid of several such points, which is not a
/// location at all. A pin asserts a position. So:
///
/// * **A place is drawn as the area it could be in**, a circle of
///   [PublicPlace.publishedErrorMeters] measured in metres on the ground, with a marker at its
///   centre. This is the GPS-accuracy idiom, borrowed on purpose: a position with a known
///   uncertainty drawn around it is exactly what a published point is, and it is an idiom people
///   already read correctly without being told.
///
///   The circle is sub-pixel at the wide end of the place view and large at street zoom, which is
///   the right way round - it becomes visible precisely when the user has zoomed in far enough to
///   mistake the marker for the real thing.
///
/// * **A cluster is drawn as a count, and tapping it zooms to its cell** rather than opening
///   anything. There is nothing at a centroid to open.
///
/// The widget takes a [GlobeView] rather than fetching one, so every state it can be in is a value
/// a test can construct.
class GlobeMap extends StatefulWidget {
  const GlobeMap({
    super.key,
    required this.view,
    required this.onCameraMoved,
    required this.onCameraSettled,
    this.onPlaceTapped,
    this.initialArea = GlobeArea.world,
    this.interactive = true,
    this.isOffline = false,
    this.onTileError,
  });

  /// What to draw, or null before the first answer has arrived.
  ///
  /// Null draws the backdrop and nothing on it, rather than an empty state: the map itself is
  /// useful while the counts are on their way, and replacing it with a spinner would make every
  /// pan flash.
  final GlobeView? view;

  /// Called on every camera change, to be coalesced by the caller.
  final void Function(GlobeArea area) onCameraMoved;

  /// Called when the camera has been put somewhere deliberately, including by this widget itself.
  final void Function(GlobeArea area) onCameraSettled;

  final void Function(PublicPlace place)? onPlaceTapped;

  final GlobeArea initialArea;
  final bool interactive;

  /// When true, no map is drawn at all and the reason is stated instead (D-54, I-31).
  final bool isOffline;

  final void Function(MapTileErrorRecord record)? onTileError;

  /// How a count is sized, so a glance distinguishes "a few" from "a great many".
  ///
  /// Banded rather than continuous. A radius proportional to the count would claim a precision the
  /// eye cannot read - nobody tells 60 from 70 by area - and would make a popular city a circle that
  /// covers the screen.
  static double bubbleDiameterFor(int count) => switch (count) {
        <= 9 => 36,
        <= 99 => 44,
        <= 999 => 52,
        _ => 60,
      };

  /// What a count reads as on the marker.
  ///
  /// Rounded down to a magnitude past a thousand, because "1.2k" in a 52-pixel circle is unreadable
  /// and the exact figure is not what a cluster is for.
  static String bubbleLabelFor(int count) =>
      count < 1000 ? '$count' : '${count ~/ 1000}k+';

  @override
  State<GlobeMap> createState() => _GlobeMapState();
}

class _GlobeMapState extends State<GlobeMap> {
  final MapController _controller = MapController();

  final TileFailureTracker _tiles = TileFailureTracker();

  bool _ready = false;

  /// Whether an area has been handed to the caller yet.
  ///
  /// **The first camera is not the camera.** `flutter_map` reports one before it has applied
  /// [MapOptions.initialCameraFit] and another after, so publishing on `onMapReady` published a
  /// view the map was about to leave - two requests on open, the first for somewhere nobody was
  /// looking. The first camera this widget actually reports is therefore the first *position*, not
  /// the ready callback, and it settles at once because there is nothing before it to coalesce.
  bool _published = false;

  @override
  void dispose() {
    _tiles.dispose();
    _controller.dispose();
    super.dispose();
  }

  void _onTileError(Object error, int? zoom, int? statusCode) {
    final now = DateTime.now();
    final kind = _tiles.record(error: error, statusCode: statusCode, now: now);

    widget.onTileError?.call(MapTileErrorRecord(
      at: now,
      kind: kind,
      zoom: zoom,
      statusCode: statusCode,
    ));

    if (mounted) {
      setState(() {});
    }
  }

  /// Zooms to a cluster's own cell.
  ///
  /// The cell is the rectangle the count covers, so this is the one movement that answers the
  /// question the marker raises - "what is in there?" - without pretending to know where in there
  /// anything is. Reported as settled rather than moved, because a tap is a deliberate, final
  /// movement and there is nothing to coalesce behind it.
  void _zoomToCell(MomentCluster cluster) {
    if (!_ready) {
      return;
    }

    _controller.fitCamera(
      CameraFit.bounds(
        bounds: cluster.cell.area.toLatLngBounds(),
        padding: const EdgeInsets.all(Spacing.lg),
      ),
    );

    widget.onCameraSettled(GlobeArea.fromCamera(_controller.camera));
  }

  List<CircleMarker> _buildPlaceCircles(List<PublicPlace> places) {
    final theme = Theme.of(context);

    return [
      for (final place in places)
        CircleMarker(
          point: place.position,
          radius: PublicPlace.publishedErrorMeters,

          // Metres, not pixels. The whole point of the circle is that it is the size of the
          // uncertainty on the ground; in pixels it would be a decoration that shrinks when you
          // zoom in, which is the opposite of what it has to say.
          useRadiusInMeter: true,
          color: theme.colorScheme.primary.withValues(alpha: 0.12),
          borderColor: theme.colorScheme.primary.withValues(alpha: 0.45),
          borderStrokeWidth: 1,
        ),
    ];
  }

  List<Marker> _buildPlaceMarkers(List<PublicPlace> places) => [
        for (final place in places)
          Marker(
            point: place.position,
            width: Sizes.minTouchTarget,
            height: Sizes.minTouchTarget,
            child: _PlaceMarker(
              place: place,
              onTap: () => widget.onPlaceTapped?.call(place),
            ),
          ),
      ];

  List<Marker> _buildClusterMarkers(List<MomentCluster> clusters) => [
        for (final cluster in clusters)
          Marker(
            point: cluster.position,
            width: GlobeMap.bubbleDiameterFor(cluster.count),
            height: GlobeMap.bubbleDiameterFor(cluster.count),
            child: _ClusterMarker(
              cluster: cluster,
              onTap: () => _zoomToCell(cluster),
            ),
          ),
      ];

  @override
  Widget build(BuildContext context) {
    if (widget.isOffline) {
      return const MapUnavailableOffline(
        reassurance: 'Nothing you have captured is affected.',
      );
    }

    final source = MapTileSource.current;
    final view = widget.view;

    final places = view is GlobePlacesView ? view.places : const <PublicPlace>[];
    final clusters =
        view is GlobeCountsView ? view.clusters.clusters : const <MomentCluster>[];

    return FlutterMap(
      mapController: _controller,
      options: MapOptions(
        initialCameraFit: CameraFit.bounds(
          bounds: widget.initialArea.toLatLngBounds(),
        ),
        maxZoom: source.maxZoom,
        interactionOptions: InteractionOptions(
          flags: widget.interactive ? InteractiveFlag.all : InteractiveFlag.none,
        ),
        onMapReady: () => _ready = true,
        onPositionChanged: (camera, hasGesture) {
          if (!_ready) {
            return;
          }

          final area = GlobeArea.fromCamera(camera);

          // The first one is published without waiting out the settle delay, because the
          // alternative is a third of a second of blank map on every visit to the tab.
          if (_published) {
            widget.onCameraMoved(area);
          } else {
            _published = true;
            widget.onCameraSettled(area);
          }
        },
      ),
      children: [
        source.toLayer(
          onError: (tile, error, stackTrace) => _onTileError(
            error,
            tile.coordinates.z,
            TileFailureTracker.statusFrom(error),
          ),
          reset: _tiles.resetStream,
        ),

        // The circles are under the markers, so a marker is always tappable even where several
        // places overlap.
        CircleLayer(circles: _buildPlaceCircles(places)),
        MarkerLayer(markers: _buildPlaceMarkers(places)),
        MarkerLayer(markers: _buildClusterMarkers(clusters)),
        MapAttributionBadge(text: source.attribution),
        if (_tiles.isFailing)
          MapTileFailureBanner(
            kind: _tiles.lastKind ?? MapTileErrorKind.unknown,
            onRetry: () => setState(_tiles.retry),

            // No promise about the data, unlike the journey map's. This surface shows other
            // people's Moments, and the only thing this app can vouch for is the user's own.
            reassurance: 'The map backdrop is missing, not the Moments.',
          ),
      ],
    );
  }
}

/// A count, sitting on the mean of the points it counts.
class _ClusterMarker extends StatelessWidget {
  const _ClusterMarker({required this.cluster, required this.onTap});

  final MomentCluster cluster;
  final VoidCallback onTap;

  @override
  Widget build(BuildContext context) {
    final theme = Theme.of(context);

    return Semantics(
      button: true,
      label: '${cluster.count} public Moments here. Tap to zoom in.',
      child: GestureDetector(
        onTap: onTap,
        child: DecoratedBox(
          decoration: BoxDecoration(
            shape: BoxShape.circle,
            color: theme.colorScheme.primary.withValues(alpha: 0.85),
            border: Border.all(color: Colors.white, width: 2),
          ),
          child: Center(
            child: Text(
              GlobeMap.bubbleLabelFor(cluster.count),
              style: theme.textTheme.labelMedium?.copyWith(
                color: theme.colorScheme.onPrimary,
                fontWeight: FontWeight.w700,
              ),
            ),
          ),
        ),
      ),
    );
  }
}

/// A place, at the centre of the area it might be anywhere in.
class _PlaceMarker extends StatelessWidget {
  const _PlaceMarker({required this.place, required this.onTap});

  final PublicPlace place;
  final VoidCallback onTap;

  @override
  Widget build(BuildContext context) {
    final theme = Theme.of(context);

    return Semantics(
      button: true,
      label: place.count == 1
          ? 'A public Moment, somewhere in this area. Tap for details.'
          : '${place.count} public Moments at one place. Tap for details.',
      child: GestureDetector(
        onTap: onTap,
        child: Center(
          child: Container(
            width: Sizes.iconMd,
            height: Sizes.iconMd,
            decoration: BoxDecoration(
              shape: BoxShape.circle,
              color: theme.colorScheme.primary,
              border: Border.all(color: Colors.white, width: 2),
            ),
            child: place.count == 1
                ? Icon(
                    place.hasMedia
                        ? Icons.photo_camera_outlined
                        : Icons.place_outlined,
                    size: 12,
                    color: theme.colorScheme.onPrimary,
                  )
                : Center(
                    child: Text(
                      '${place.count}',
                      style: theme.textTheme.labelSmall?.copyWith(
                        color: theme.colorScheme.onPrimary,
                        fontWeight: FontWeight.w700,
                        height: 1,
                      ),
                    ),
                  ),
          ),
        ),
      ),
    );
  }
}
