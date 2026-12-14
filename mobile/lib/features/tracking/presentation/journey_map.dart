import 'package:flutter/material.dart';
import 'package:flutter_map/flutter_map.dart';
import 'package:latlong2/latlong.dart';

import '../../../core/diagnostics/map_tile_error_log.dart';
import '../../../core/map/map_chrome.dart';
import '../../../design_system/tokens.dart';
import '../domain/journey_route.dart';
import '../../../core/map/map_tiles.dart';

/// How a set of journeys is drawn.
enum JourneyLineMode {
  /// Each journey in its own colour, and each segment of it drawn separately.
  ///
  /// The default for a history map, because the question there is which journey is which.
  perJourney,

  /// Every journey in one colour.
  ///
  /// "Single Line mode" from the approved specification (P-09). Useful for seeing the shape of
  /// where someone goes in aggregate, where a dozen colours is noise rather than information.
  singleLine,
}

/// One journey to draw.
///
/// Carries the route rather than a flat list of points, because the segments are the whole point:
/// the drawing code must never be handed a single list it could join up.
@immutable
class JourneyLine {
  const JourneyLine({required this.route, required this.colour});

  final JourneyRoute route;
  final Color colour;
}

/// Colours for distinguishing journeys on one map.
///
/// Chosen to stay apart from each other and from the map underneath, and to remain
/// distinguishable for the commonest forms of colour blindness - which rules out the obvious
/// red/green pairing. Deliberately not derived from the theme: these must not change with the
/// light or dark scheme, or the same journey would be a different colour in the evening.
abstract final class JourneyPalette {
  static const List<Color> colours = [
    Color(0xFF1C6DD0), // blue
    Color(0xFFD1495B), // crimson
    Color(0xFF00897B), // teal
    Color(0xFF8E44AD), // violet
    Color(0xFFE07A1F), // amber
    Color(0xFF2E7D32), // green
    Color(0xFF5D4037), // brown
    Color(0xFF00838F), // cyan
  ];

  /// The colour used when every journey is drawn the same, for Single Line mode.
  static const Color single = Color(0xFF1C6DD0);

  /// Cycles, so any number of journeys gets a colour.
  ///
  /// Two journeys sharing a colour on a crowded map is a cosmetic loss; a crash or a blank line
  /// is not, so this never runs out.
  static Color forIndex(int index) => colours[index % colours.length];
}

/// Draws one or more journeys.
///
/// **The rule this widget exists to keep.** Every [RouteSegment] becomes its own [Polyline], and
/// nothing ever concatenates two of them. The space between two segments is a recorded gap, and
/// drawing a line across it would assert a route that was never observed (P-08). The server has
/// already decided where the breaks are; this widget's job is to not undo that.
///
/// Gaps are shown rather than hidden: the ends either side of a break are marked, so the user can
/// see that something is missing instead of wondering why the line stops.
class JourneyMap extends StatefulWidget {
  const JourneyMap({
    super.key,
    required this.lines,
    this.mode = JourneyLineMode.perJourney,
    this.showGapMarkers = true,
    this.interactive = true,
    this.isOffline = false,
    this.onTileError,
  });

  final List<JourneyLine> lines;
  final JourneyLineMode mode;
  final bool showGapMarkers;
  final bool interactive;

  /// When true, no map is drawn at all and the reason is stated instead.
  ///
  /// Tiles come from the network and **nothing is cached** (D-54, I-31), so with no connection
  /// there is no map to draw - only a grid of grey holes with a route floating on it. That would
  /// read as a broken screen rather than as an absent one, which is why this is an explicit state
  /// and not something left to the tile loader to fail at.
  final bool isOffline;

  /// Called for every tile that fails to load while online.
  ///
  /// A callback rather than this widget writing to the log itself, so the widget stays
  /// presentational and can be built in a test without a provider scope. The screens wire it to
  /// `mapTileErrorLogProvider`.
  final void Function(MapTileErrorRecord record)? onTileError;

  /// How many tile failures inside [tileFailureWindow] before the user is told.
  ///
  /// Kept as names on this widget because its tests and its documentation refer to them, but the
  /// rule itself now lives in [TileFailureTracker] - shared with Globe's map, which has exactly the
  /// same obligation and no reason to arrive at a second answer.
  static const int tileFailureThreshold = TileFailureTracker.defaultThreshold;

  static const Duration tileFailureWindow = TileFailureTracker.defaultWindow;

  /// Whether a run of tile failures is bad enough to tell the user about.
  static bool isTileFailureRunSignificant(
    Iterable<DateTime> failures, {
    DateTime? now,
  }) =>
      TileFailureTracker.isRunSignificant(failures, now: now);

  @override
  State<JourneyMap> createState() => _JourneyMapState();
}

class _JourneyMapState extends State<JourneyMap> {
  final MapController _controller = MapController();

  /// Set once the map has laid out, after which camera moves are safe to issue.
  bool _ready = false;

  final TileFailureTracker _tiles = TileFailureTracker();

  bool get _tilesAreFailing => _tiles.isFailing;

  void _onTileError(Object error, StackTrace? _, int? zoom, int? statusCode) {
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

  void _retryTiles() => setState(_tiles.retry);

  @override
  void didUpdateWidget(JourneyMap oldWidget) {
    super.didUpdateWidget(oldWidget);

    // Reframing on new data matters because the history map's content changes with the filter.
    // Without this, changing the filter leaves the camera over journeys that are no longer shown.
    if (_ready && !_sameExtent(oldWidget.lines, widget.lines)) {
      WidgetsBinding.instance.addPostFrameCallback((_) => _fitToContent());
    }
  }

  @override
  void dispose() {
    _tiles.dispose();
    _controller.dispose();
    super.dispose();
  }

  /// Whether two sets of lines cover the same ground, so the camera can be left alone.
  static bool _sameExtent(List<JourneyLine> a, List<JourneyLine> b) {
    if (a.length != b.length) {
      return false;
    }

    for (var i = 0; i < a.length; i++) {
      if (a[i].route.clientJourneyId != b[i].route.clientJourneyId) {
        return false;
      }
    }

    return true;
  }

  /// Every position being drawn, for framing the camera.
  List<LatLng> get _allPositions => [
        for (final line in widget.lines)
          for (final segment in line.route.segments)
            for (final point in segment.points) point.position,
      ];

  void _fitToContent() {
    final positions = _allPositions;

    if (positions.isEmpty || !mounted) {
      return;
    }

    if (positions.length == 1) {
      // A single fix has no extent to fit. Fitting a zero-sized box zooms to the maximum, which
      // shows a building rather than a place, so this picks a sane neighbourhood zoom instead.
      _controller.move(positions.first, 16);

      return;
    }

    _controller.fitCamera(
      CameraFit.bounds(
        bounds: LatLngBounds.fromPoints(positions),
        padding: const EdgeInsets.all(Spacing.xl),
      ),
    );
  }

  /// The polylines for all journeys: one per segment, never one per journey.
  List<Polyline> _buildPolylines() {
    final polylines = <Polyline>[];

    for (final line in widget.lines) {
      final colour = widget.mode == JourneyLineMode.singleLine
          ? JourneyPalette.single
          : line.colour;

      for (final segment in line.route.segments) {
        // A one-point segment has no line; it is drawn as a marker instead, so that a position
        // recorded between two interruptions is still visible.
        if (segment.points.length < 2) {
          continue;
        }

        polylines.add(Polyline(
          points: segment.positions,
          color: colour,
          strokeWidth: 4,
          borderColor: Colors.white.withValues(alpha: 0.7),
          borderStrokeWidth: 1,
        ));
      }
    }

    return polylines;
  }

  /// Markers for where recording stopped and started again, and for lone fixes.
  ///
  /// This is how a gap becomes visible. The alternative - a dotted line across it - was rejected
  /// because a line of any kind across a gap suggests a path, and there was none.
  List<Marker> _buildGapMarkers() {
    if (!widget.showGapMarkers) {
      return const [];
    }

    final markers = <Marker>[];

    for (final line in widget.lines) {
      final segments = line.route.segments;

      for (var i = 0; i < segments.length; i++) {
        final segment = segments[i];

        if (segment.points.isEmpty) {
          continue;
        }

        if (segment.points.length == 1) {
          markers.add(_gapMarker(segment.points.first.position, _GapMarkerKind.lonePoint));

          continue;
        }

        // The end of this segment is a break unless it is the last one, and the start of this
        // segment is a break unless it is the first.
        if (i > 0) {
          markers.add(_gapMarker(segment.points.first.position, _GapMarkerKind.resumed));
        }

        if (i < segments.length - 1) {
          markers.add(_gapMarker(segment.points.last.position, _GapMarkerKind.interrupted));
        }
      }
    }

    return markers;
  }

  Marker _gapMarker(LatLng position, _GapMarkerKind kind) => Marker(
        point: position,
        width: 16,
        height: 16,
        child: DecoratedBox(
          decoration: BoxDecoration(
            shape: BoxShape.circle,
            color: switch (kind) {
              _GapMarkerKind.lonePoint => AppColors.trackingGap,
              _ => Colors.white,
            },
            border: Border.all(color: AppColors.trackingGap, width: 3),
          ),
        ),
      );

  /// Markers for the first and last position of each journey.
  List<Marker> _buildEndpointMarkers() {
    final markers = <Marker>[];

    for (final line in widget.lines) {
      final segments = line.route.segments
          .where((segment) => segment.points.isNotEmpty)
          .toList();

      if (segments.isEmpty) {
        continue;
      }

      final colour = widget.mode == JourneyLineMode.singleLine
          ? JourneyPalette.single
          : line.colour;

      markers.add(_endpointMarker(
        segments.first.points.first.position,
        colour,
        Icons.play_arrow_rounded,
      ));

      // Only a finished journey gets an end marker. A journey still recording has no end yet,
      // and marking its latest fix as one would be a small lie that a glance would absorb.
      if (!line.route.state.isOpen) {
        markers.add(_endpointMarker(
          segments.last.points.last.position,
          colour,
          Icons.stop_rounded,
        ));
      }
    }

    return markers;
  }

  Marker _endpointMarker(LatLng position, Color colour, IconData icon) => Marker(
        point: position,
        width: 28,
        height: 28,
        child: Container(
          decoration: BoxDecoration(
            shape: BoxShape.circle,
            color: colour,
            border: Border.all(color: Colors.white, width: 2),
          ),
          child: Icon(icon, size: 16, color: Colors.white),
        ),
      );

  @override
  Widget build(BuildContext context) {
    if (widget.isOffline) {
      return const MapUnavailableOffline(
        reassurance: 'Your recorded journeys are safe and are not affected.',
      );
    }

    final positions = _allPositions;
    final source = MapTileSource.current;

    return FlutterMap(
      mapController: _controller,
      options: MapOptions(
        // Centred on the first position when there is one. There is no invented default centre:
        // a map of nowhere in particular is handled by the caller, which shows an empty state
        // rather than asking this widget to draw a journey it does not have.
        initialCenter: positions.isNotEmpty ? positions.first : const LatLng(0, 0),
        initialZoom: positions.isNotEmpty ? 15 : 2,
        maxZoom: source.maxZoom,
        interactionOptions: InteractionOptions(
          flags: widget.interactive ? InteractiveFlag.all : InteractiveFlag.none,
        ),
        onMapReady: () {
          _ready = true;
          _fitToContent();
        },
      ),
      children: [
        source.toLayer(
          onError: (tile, error, stackTrace) => _onTileError(
            error,
            stackTrace,
            tile.coordinates.z,
            TileFailureTracker.statusFrom(error),
          ),
          reset: _tiles.resetStream,
        ),
        PolylineLayer(polylines: _buildPolylines()),
        MarkerLayer(markers: _buildGapMarkers()),
        MarkerLayer(markers: _buildEndpointMarkers()),
        MapAttributionBadge(text: source.attribution),
        if (_tilesAreFailing)
          MapTileFailureBanner(
            kind: _tiles.lastKind ?? MapTileErrorKind.unknown,
            onRetry: _retryTiles,
            reassurance: 'Your journey is unaffected.',
          ),
      ],
    );
  }
}

enum _GapMarkerKind { interrupted, resumed, lonePoint }
