import 'package:flutter/material.dart';
import 'package:flutter_map/flutter_map.dart';

/// Where map tiles come from, and what must be shown alongside them.
///
/// **This is the one place the tile provider is named** (D-43). The provider is an open cost and
/// licensing question (I-10), so it is configured rather than hard-coded: the whole of Phase 4
/// draws against this one class, and changing provider is a value here plus an attribution
/// string, not a change to any screen.
///
/// **The default is for development only, and that is a recorded position rather than an
/// oversight.** OpenStreetMap's public tile servers are run on donated capacity and their usage
/// policy does not permit an app to rely on them in production. They are used here because this
/// phase has to draw a real map to be testable at all, the development deployment is one physical
/// device against one developer's machine, and that is within what the policy tolerates. Shipping
/// to users requires a paid provider or self-hosting, which is I-10 and is still open.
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
  /// A single getter, so the choice is made once. When I-10 is settled this returns the chosen
  /// provider - and, if that provider needs a key, reads it from the same `--dart-define`
  /// mechanism the API base URL already uses (D-06) rather than being committed.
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
