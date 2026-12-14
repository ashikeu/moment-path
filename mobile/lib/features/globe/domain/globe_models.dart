import 'package:latlong2/latlong.dart';

import '../../../core/privacy/published_coordinate.dart';
import 'globe_area.dart';

/// Reads a value the contract declares as a number, without trusting that it is one.
double _readDouble(Object? value, [double fallback = 0]) =>
    value is num ? value.toDouble() : fallback;

int _readInt(Object? value, [int fallback = 0]) =>
    value is num ? value.toInt() : fallback;

String? _readText(Object? value) => value is String && value.isNotEmpty ? value : null;

DateTime _readTime(Object? value, DateTime fallback) {
  if (value is String) {
    final parsed = DateTime.tryParse(value);

    if (parsed != null) {
      return parsed.toUtc();
    }
  }

  return fallback;
}

Map<String, dynamic> _readObject(Object? value) {
  if (value is Map<String, dynamic>) {
    return value;
  }

  if (value is Map) {
    return {
      for (final entry in value.entries)
        if (entry.key is String) entry.key as String: entry.value,
    };
  }

  return const {};
}

List<Map<String, dynamic>> _readObjectList(Object? value) {
  if (value is! List) {
    return const [];
  }

  return [
    for (final entry in value)
      if (entry is Map) _readObject(entry),
  ];
}

/// What kind of file a public Moment has, when it has one.
///
/// Anything unrecognised reads as a photo rather than throwing, so a newer server cannot break an
/// older build's map - the same rule the journey contract follows.
enum PublicMediaKind {
  photo,
  video;

  static PublicMediaKind? parse(Object? value) => switch (value) {
        'video' => PublicMediaKind.video,
        'photo' => PublicMediaKind.photo,
        null => null,
        _ => PublicMediaKind.photo,
      };

  String get label => this == PublicMediaKind.video ? 'A video' : 'A photograph';
}

/// One public Moment, as Globe is allowed to know it.
///
/// **Its coordinate is the place's published approximation, never the capture.** Within about a
/// kilometre, and every Moment at one place carries the same pair (A-02, D-72) - which is why
/// [PublicPlace] exists and why nothing in this app should draw one of these as a pin on its own.
///
/// There is no author here because the contract has none. Worth stating rather than noticing later:
/// a public Moment is a thing that happened somewhere, not a person.
class PublicMoment {
  const PublicMoment({
    required this.id,
    required this.capturedAt,
    required this.position,
    this.text,
    this.mediaKind,
  });

  factory PublicMoment.fromJson(Map<String, dynamic> json) => PublicMoment(
        id: _readText(json['id']) ?? '',
        capturedAt: _readTime(json['capturedAt'], DateTime.fromMillisecondsSinceEpoch(0, isUtc: true)),
        position: LatLng(_readDouble(json['latitude']), _readDouble(json['longitude'])),
        text: _readText(json['text']),
        mediaKind: (_readBool(json['hasMedia']))
            ? PublicMediaKind.parse(json['mediaKind']) ?? PublicMediaKind.photo
            : null,
      );

  final String id;
  final DateTime capturedAt;

  /// The place's published point. Not where the Moment was captured.
  final LatLng position;

  final String? text;

  /// Null when there is no file. There is deliberately no way to fetch one (I-14).
  final PublicMediaKind? mediaKind;

  bool get hasMedia => mediaKind != null;

  static bool _readBool(Object? value) => value is bool && value;
}

/// The public Moments in a requested area, and whether the server could name all of them.
class GlobeMoments {
  const GlobeMoments({required this.moments, required this.truncated});

  factory GlobeMoments.fromJson(Map<String, dynamic> json) => GlobeMoments(
        moments: [
          for (final moment in _readObjectList(json['moments']))
            PublicMoment.fromJson(moment),
        ],
        truncated: json['truncated'] == true,
      );

  static const GlobeMoments empty = GlobeMoments(moments: [], truncated: false);

  final List<PublicMoment> moments;

  /// True when more public Moments lie in the box than were returned.
  ///
  /// **The app treats this as a bug report about its own arithmetic.** It only asks this query when
  /// it already expects a complete answer, so a truncated one means the prediction was wrong - and
  /// the map keeps the cluster view rather than drawing a partial map that looks finished.
  final bool truncated;
}

/// One published point, with everything that was captured there.
///
/// **This grouping is D-72 rendered.** The server guarantees that every Moment at one place carries
/// the same published coordinate, so a list of Moments from the Moment query is really a list of
/// places with Moments hanging off them. Drawn Moment by Moment, a place with forty Moments would be
/// forty identical circles stacked exactly on top of each other - a map that looks like one Moment
/// and is impossible to tap apart. Grouped, it is one circle that says forty.
///
/// It also keeps the app honest about what a shared coordinate means: two Moments at one point are
/// *the same place*, not the same spot, and nothing here should imply otherwise.
class PublicPlace {
  PublicPlace({required this.position, required this.moments});

  /// Groups Moments by their published point, newest first within each place.
  ///
  /// Keyed on the coordinate as text at the precision the server publishes, because that is what
  /// "the same place" means on this surface - and because comparing doubles for equality after a
  /// JSON round trip is the sort of thing that works until it does not.
  static List<PublicPlace> group(Iterable<PublicMoment> moments) {
    final byPoint = <String, List<PublicMoment>>{};

    for (final moment in moments) {
      final key = '${moment.position.latitude.toStringAsFixed(publishedDecimalPlaces)},'
          '${moment.position.longitude.toStringAsFixed(publishedDecimalPlaces)}';

      (byPoint[key] ??= []).add(moment);
    }

    final places = [
      for (final group in byPoint.values)
        PublicPlace(
          position: group.first.position,
          moments: [...group]..sort((a, b) => b.capturedAt.compareTo(a.capturedAt)),
        ),
    ];

    // Newest place first, so the order a list or a sheet shows them in matches the order the
    // Moment query itself returns.
    places.sort((a, b) => b.newestAt.compareTo(a.newestAt));

    return places;
  }

  /// How many decimal places a published coordinate carries (A-02).
  ///
  /// Aliases of [PublishedCoordinate], kept because this surface reads better for them and because
  /// the call sites and their tests were written against these names. The numbers live in `core/`
  /// since Your Moment's map needed them too (D-78).
  static const int publishedDecimalPlaces = PublishedCoordinate.decimalPlaces;

  /// How far a published point can be from the capture it stands for, in metres.
  static const double publishedErrorMeters = PublishedCoordinate.maxErrorMeters;

  final LatLng position;

  /// Every public Moment at this place, newest first.
  final List<PublicMoment> moments;

  int get count => moments.length;

  DateTime get newestAt => moments.first.capturedAt;

  bool get hasMedia => moments.any((moment) => moment.hasMedia);
}

/// One cell of the server's lattice, with its own rectangle.
class GlobeCell {
  const GlobeCell({
    required this.x,
    required this.y,
    required this.area,
  });

  factory GlobeCell.fromJson(Map<String, dynamic> json) => GlobeCell(
        x: _readInt(json['x']),
        y: _readInt(json['y']),
        area: GlobeArea(
          south: _readDouble(json['south']),
          north: _readDouble(json['north']),
          west: _readDouble(json['west']),
          east: _readDouble(json['east']),
        ),
      );

  /// The cell's place in the world lattice: a key that survives a pan at one zoom.
  final int x;
  final int y;

  /// The rectangle the count covers, and the box to ask about when it is tapped.
  final GlobeArea area;
}

/// How many public Moments are in one cell, and where to draw the figure.
class MomentCluster {
  const MomentCluster({
    required this.position,
    required this.count,
    required this.cell,
  });

  factory MomentCluster.fromJson(Map<String, dynamic> json) => MomentCluster(
        position: LatLng(_readDouble(json['latitude']), _readDouble(json['longitude'])),
        count: _readInt(json['count']),
        cell: GlobeCell.fromJson(_readObject(json['cell'])),
      );

  /// The mean of the published points in the cell - **not a location**.
  ///
  /// A cluster of two places renders where neither of them is. That is what a cluster marker means
  /// on any map, and it is why tapping one zooms to [GlobeCell.area] rather than opening anything:
  /// there is nothing at this coordinate to open.
  final LatLng position;

  final int count;
  final GlobeCell cell;
}

/// Public Moments counted by area, at one zoom level.
///
/// There is no truncation flag, and the server means that as a promise: every cell with anything in
/// it is here. See `globe_providers.dart` for what the app does with that promise.
class GlobeClusters {
  const GlobeClusters({required this.zoom, required this.clusters});

  factory GlobeClusters.fromJson(Map<String, dynamic> json) => GlobeClusters(
        zoom: _readInt(json['zoom']),
        clusters: [
          for (final cluster in _readObjectList(json['clusters']))
            MomentCluster.fromJson(cluster),
        ],
      );

  static const GlobeClusters empty = GlobeClusters(zoom: 0, clusters: []);

  final int zoom;
  final List<MomentCluster> clusters;

  /// How many public Moments are in the whole view.
  ///
  /// The figure the app decides on: if this fits in one Moment response, it asks for the Moments.
  int get totalCount =>
      clusters.fold(0, (total, cluster) => total + cluster.count);
}
