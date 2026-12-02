import 'package:flutter/material.dart';
import 'package:flutter_map/flutter_map.dart';

/// Where map tiles come from, and what must be shown alongside them.
///
/// **This is the one place the tile provider is named** (D-43), so changing provider is a value
/// here plus an attribution string rather than a change to any screen.
///
/// **The direction is settled and the release source is not.** The user has ruled out paying for
/// tiles (D-54): free, OpenStreetMap-based tiles only. That narrows I-10 without closing it,
/// because the OSM Foundation's Tile Usage Policy does not permit an app to rely on
/// `tile.openstreetmap.org` in production, however free it is.
///
/// **The default below is therefore development-only, and that is a recorded position rather than
/// an oversight.** It is used because the feature has to draw a real map to be testable at all,
/// and the development deployment is one physical device against one developer's machine, which is
/// within what the policy tolerates. Two free, OSM-based routes remain for release:
///
/// * **OpenFreeMap** - a public instance with no API key and no stated request limit. Its tiles are
///   **vector**, so adopting it means adding a vector renderer rather than changing a URL here, and
///   its commercial terms need reading first.
/// * **Self-hosting** OpenFreeMap or a Protomaps extract - free software, a server to run.
///
/// **Do not add a tile cache.** This project is offline-first, so caching tiles for offline
/// viewing is an obvious next step, and the policy prohibits bulk downloading and prefetch
/// features outright. Tracked as I-31 rather than left to be discovered by doing it.
///
/// Two obligations are met here rather than left to each screen:
///
/// * **Attribution.** OpenStreetMap data is ODbL, which requires visible credit. [attribution]
///   is rendered by [JourneyMap] on every map, not just where someone remembered it.
/// * **Identification.** The tile policy requires a genuine identifying User-Agent, so
///   [userAgentPackageName] carries the application id. It deliberately carries nothing about who
///   is using the app.
@immutable
class MapTileSource {
  const MapTileSource({
    required this.urlTemplate,
    required this.attribution,
    required this.maxZoom,
    required this.isProductionReady,
    this.subdomains = const [],
  });

  /// OpenStreetMap's standard raster tiles. Development only - see the class comment.
  static const MapTileSource openStreetMapDevelopment = MapTileSource(
    urlTemplate: 'https://tile.openstreetmap.org/{z}/{x}/{y}.png',
    attribution: 'Map data (c) OpenStreetMap contributors',
    maxZoom: 19,
    isProductionReady: false,
  );

  /// The application id, sent so the tile server can identify the client as its policy requires.
  ///
  /// Nothing here identifies the person using the app, and nothing may be added that does.
  static const String userAgentPackageName = 'com.softechlimited.moment_path_app';

  final String urlTemplate;
  final String attribution;
  final double maxZoom;
  final List<String> subdomains;

  /// False for a source that may not be relied on in a shipped build.
  ///
  /// Carried as data rather than as a comment so the app can state it on screen. A developer
  /// build that quietly used donated capacity, with nothing saying so, is how that becomes a
  /// production dependency by accident.
  final bool isProductionReady;

  /// The source the app draws with.
  ///
  /// A single getter, so the choice is made once. When the release source is chosen (I-10) this
  /// returns it - and, were it ever to need a key, it would read it from the same `--dart-define`
  /// mechanism the API base URL already uses (D-06) rather than being committed. The free routes
  /// recorded in D-54 need no key at all.
  static MapTileSource get current => openStreetMapDevelopment;

  TileLayer toLayer() => TileLayer(
        urlTemplate: urlTemplate,
        userAgentPackageName: userAgentPackageName,
        maxNativeZoom: maxZoom.round(),
        subdomains: subdomains,
        // Keeps a partly loaded map readable while panning instead of flashing holes.
        panBuffer: 1,
      );
}
