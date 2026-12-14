import 'package:flutter/material.dart';
import 'package:flutter_map/flutter_map.dart';
import 'package:latlong2/latlong.dart';

import '../../../core/diagnostics/map_tile_error_log.dart';
import '../../../core/map/map_chrome.dart';
import '../../../core/map/map_tiles.dart';
import '../../../design_system/tokens.dart';
import '../domain/moment_place.dart';

/// Your Moment, on a map.
///
/// **This widget is the deliberate inverse of `GlobeMap`, and the contrast is the design.** Globe
/// draws other people's Moments and so may not draw a coordinate as a point; this draws the user's
/// own, to the user, so it draws them exactly - at the fix the phone recorded, with the accuracy
/// that fix reported, and nothing softened. A user looking at their own map is trying to remember
/// where they were, and an approximation would be a privacy measure protecting them from
/// themselves.
///
/// The two maps consequently differ in every choice that matters, and each difference has the same
/// cause:
///
/// | | Globe | here |
/// |---|---|---|
/// | the point | published, ~1 km off, frozen (A-02) | the GPS fix, exact |
/// | the circle | a constant 1,080 m: the uncertainty the scheme creates | the fix's own accuracy, which varies per capture |
/// | what is missing | nothing - the server answers completely or not at all | nothing - every row this device holds is drawn |
/// | offline | no map **and** no Moments | no map, but the Moments are still here |
///
/// That last row is why the offline panel says something different. Globe offline has no data to
/// show; this map's data is in SQLite on the phone and only the backdrop is missing.
///
/// Takes the places rather than fetching them, like `GlobeMap`, so every state is a value a test
/// can construct.
class MomentMap extends StatefulWidget {
  const MomentMap({
    super.key,
    required this.places,
    this.onPlaceTapped,
    this.interactive = true,
    this.isOffline = false,
    this.onTileError,
  });

  /// Every place this device holds, newest first.
  ///
  /// **Every** one, not a page: the map loads the whole table. A list may show the fifty most
  /// recent because a list is scrolled, but a map that quietly omitted Moments would be a map that
  /// lied about where its owner had been, and there is no scroll bar to hint at the omission.
  final List<CapturedPlace> places;

  final void Function(CapturedPlace place)? onPlaceTapped;

  final bool interactive;

  /// When true, no map is drawn at all and the reason is stated instead (D-54, I-31).
  final bool isOffline;

  final void Function(MapTileErrorRecord record)? onTileError;

  /// Where the map opens when there is nothing to open on.
  ///
  /// Only reached by a user with no Moments at all, who sees the empty state over it. Deliberately
  /// not the device's current location: this map is about where the user *has been*, asking for a
  /// location permission to draw an empty map would be asking for one to show nothing, and Your
  /// Path is the surface that already has that permission for a reason.
  static const LatLng fallbackCentre = LatLng(0, 0);

  /// How wide a view to open on, given one place: about a kilometre across.
  static const double singlePlaceZoom = 15;

  @override
  State<MomentMap> createState() => _MomentMapState();
}

class _MomentMapState extends State<MomentMap> {
  final MapController _controller = MapController();

  final TileFailureTracker _tiles = TileFailureTracker();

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

  /// Everything that has to be on screen: the places, and where Globe put the public ones.
  ///
  /// The published point can be a kilometre from its place, so a camera fitted to the places alone
  /// would open with half the explanation off the edge.
  List<LatLng> get _everything => [
        for (final place in widget.places) ...[
          place.position,
          if (place.publicPoint case final point?)
            LatLng(point.latitude, point.longitude),
        ],
      ];

  /// The view that shows everything, computed once rather than tracked.
  ///
  /// There is no camera state here and no query behind one: the places are already in memory, so
  /// the map opens on all of them and the user moves it from there. The absence of the whole
  /// camera-settle apparatus Globe needs is the point - nothing is fetched when this map moves.
  ///
  /// **One place is centred rather than fitted.** A fit over a single coordinate is a fit over a
  /// rectangle of zero size; it does not move the camera, so the map stayed on whatever
  /// [MapOptions.initialCenter] said - which was the null island, because the first version set the
  /// centre only for the no-places case. A user whose Moments were all at one place got the
  /// Atlantic with no error on it. The centre is now always the answer and the fit is only used
  /// where there is a rectangle worth fitting.
  CameraFit? _fitAll() {
    final coordinates = _everything;

    if (coordinates.length < 2) {
      return null;
    }

    return CameraFit.coordinates(
      coordinates: coordinates,
      padding: const EdgeInsets.all(Spacing.xl),
    );
  }

  /// Where to open when there is no rectangle to fit: the one place, or nowhere.
  LatLng get _centre => switch (widget.places.length) {
        1 => widget.places.single.position,
        _ => MomentMap.fallbackCentre,
      };

  /// The accuracy of each place's fix, on the ground.
  ///
  /// Measured in metres for the same reason Globe's circle is, and saying the opposite thing: this
  /// one is small, because a phone standing still outdoors knows where it is to within a few
  /// metres. A user who sees a wide circle here is seeing a genuinely uncertain fix - indoors, or
  /// in a street of tall buildings - which is worth knowing and is exactly the kind of thing a
  /// constant radius would hide.
  List<CircleMarker> _buildAccuracyCircles() {
    final theme = Theme.of(context);

    return [
      for (final place in widget.places)
        CircleMarker(
          point: place.position,
          radius: place.accuracyMeters,
          useRadiusInMeter: true,
          color: theme.colorScheme.secondary.withValues(alpha: 0.10),
          borderColor: theme.colorScheme.secondary.withValues(alpha: 0.35),
          borderStrokeWidth: 1,
        ),
    ];
  }

  /// Where Globe puts each public place, for everybody else (I-39, D-78).
  ///
  /// **The two circles on one map are the point of this part.** The small one is where the user
  /// was; the large one, a kilometre of it away, is where strangers are told they were. Nothing
  /// else this product could show explains A-02 as well, because the explanation is the picture:
  /// the circles do not even overlap at street zoom, and the user can see that the approximation is
  /// an approximation rather than a rounding.
  ///
  /// Drawn in the outline style rather than filled, and under everything else, so it reads as a
  /// region of the map rather than as a thing at a location - which is exactly what it is.
  List<CircleMarker> _buildPublishedCircles() {
    final theme = Theme.of(context);

    return [
      for (final place in widget.places)
        if (place.publicPoint case final point?)
          CircleMarker(
            point: LatLng(point.latitude, point.longitude),
            radius: point.radiusMeters,
            useRadiusInMeter: true,
            color: theme.colorScheme.primary.withValues(alpha: 0.06),
            borderColor: theme.colorScheme.primary.withValues(alpha: 0.40),
            borderStrokeWidth: 1,
          ),
    ];
  }

  /// A line from the truth to what was published, for each public place.
  ///
  /// Without it the two circles are two unrelated marks on a map and the user has to guess which
  /// published point belongs to which place - which is unguessable the moment two places are within
  /// a kilometre of each other, and a kilometre is the scale this whole feature operates at.
  List<Polyline> _buildOffsetLines() {
    final theme = Theme.of(context);

    return [
      for (final place in widget.places)
        if (place.publicPoint case final point?)
          Polyline(
            points: [place.position, LatLng(point.latitude, point.longitude)],
            strokeWidth: 1,
            color: theme.colorScheme.primary.withValues(alpha: 0.35),
          ),
    ];
  }

  List<Marker> _buildPlaceMarkers() => [
        for (final place in widget.places)
          Marker(
            point: place.position,
            width: Sizes.minTouchTarget,
            height: Sizes.minTouchTarget,
            child: _CapturedPlaceMarker(
              place: place,
              onTap: () => widget.onPlaceTapped?.call(place),
            ),
          ),
      ];

  @override
  Widget build(BuildContext context) {
    if (widget.isOffline) {
      return const MapUnavailableOffline(
        // Different from Globe's, because the situation is different: these Moments are on this
        // phone and are not going anywhere.
        reassurance:
            'Your Moments are safe on this device. Only the map backdrop needs the network.',
      );
    }

    final source = MapTileSource.current;
    final fit = _fitAll();

    return FlutterMap(
      mapController: _controller,
      options: MapOptions(
        initialCameraFit: fit,
        initialCenter: _centre,
        initialZoom: MomentMap.singlePlaceZoom,
        maxZoom: source.maxZoom,
        interactionOptions: InteractionOptions(
          flags: widget.interactive ? InteractiveFlag.all : InteractiveFlag.none,
        ),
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
        // Published first, so the user's own place is drawn on top of what was said about it.
        CircleLayer(circles: _buildPublishedCircles()),
        PolylineLayer(polylines: _buildOffsetLines()),
        CircleLayer(circles: _buildAccuracyCircles()),
        MarkerLayer(markers: _buildPlaceMarkers()),
        MapAttributionBadge(text: source.attribution),
        if (_tiles.isFailing)
          MapTileFailureBanner(
            kind: _tiles.lastKind ?? MapTileErrorKind.unknown,
            onRetry: () => setState(_tiles.retry),
            reassurance: 'Your Moments are on this device, not in the map.',
          ),
      ],
    );
  }
}

/// One place: a pin, because here a pin is true.
class _CapturedPlaceMarker extends StatelessWidget {
  const _CapturedPlaceMarker({required this.place, required this.onTap});

  final CapturedPlace place;
  final VoidCallback onTap;

  @override
  Widget build(BuildContext context) {
    final theme = Theme.of(context);

    // A refusal outranks a pending upload, because it is the one the user has to act on; both
    // outrank the ordinary case, because a Moment that is not on the server yet must never look
    // the same as one that is (M-08).
    final colour = place.hasRefused
        ? theme.colorScheme.error
        : place.hasUnsynced
            ? theme.colorScheme.tertiary
            : theme.colorScheme.primary;

    return Semantics(
      button: true,
      label: _semanticsLabel(),
      child: GestureDetector(
        onTap: onTap,
        child: Center(
          child: Container(
            width: Sizes.iconMd,
            height: Sizes.iconMd,
            decoration: BoxDecoration(
              shape: BoxShape.circle,
              color: colour,
              border: Border.all(color: Colors.white, width: 2),
            ),
            child: place.count == 1
                ? Icon(
                    place.hasMedia
                        ? Icons.photo_camera_outlined
                        : Icons.notes_outlined,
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

  String _semanticsLabel() {
    final what = place.count == 1
        ? 'One Moment here'
        : '${place.count} Moments at one place';

    final state = place.hasRefused
        ? ', not uploaded'
        : place.hasUnsynced
            ? ', waiting to upload'
            : '';

    return '$what$state. Tap for details.';
  }
}
