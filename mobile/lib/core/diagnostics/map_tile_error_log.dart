import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../app/config/app_config.dart';

/// Why a map tile failed to load.
///
/// A defined taxonomy rather than a free-text message, because the point of recording these is to
/// be able to act on them: a 429 from the tile server and a dead socket look identical to a user
/// and need completely different responses from us. Each kind carries a stable [code] so a report
/// from a device can be matched to a cause without interpreting prose.
///
/// **Two of these exist specifically because of I-10.** `rateLimited` and `forbidden` are what the
/// OpenStreetMap tile servers return when their usage policy is being enforced against us. They
/// are the signal that the development tile source has stopped being acceptable, and they must be
/// distinguishable at a glance rather than lumped into a generic failure.
enum MapTileErrorKind {
  /// No usable network path, while the app believed it was online.
  network('map_tile_network', 'No connection to the map server'),

  /// A connection existed but the tile did not arrive in time.
  timeout('map_tile_timeout', 'The map server did not respond in time'),

  /// 404. A tile that does not exist, usually a zoom level past what the source serves.
  notFound('map_tile_not_found', 'That part of the map is not available'),

  /// 429. The tile server is refusing our volume - see I-10.
  rateLimited('map_tile_rate_limited', 'The map server is limiting requests'),

  /// 403. Blocked outright: a rejected User-Agent or a policy block - see I-10.
  forbidden('map_tile_forbidden', 'The map server refused the request'),

  /// 5xx from the tile server.
  serverError('map_tile_server_error', 'The map server reported an error'),

  /// Bytes arrived but were not a usable image. Usually a captive portal or a proxy error page
  /// served with a 200, which is a very different problem from the server being down.
  decodeFailed('map_tile_decode_failed', 'The map server returned something unreadable'),

  unknown('map_tile_unknown', 'The map could not be loaded');

  const MapTileErrorKind(this.code, this.userMessage);

  /// A stable identifier, safe to quote in a bug report and safe to branch on.
  final String code;

  /// Text that is accurate and useful to show a user. Never the underlying exception.
  final String userMessage;

  /// Whether retrying unaided is plausible.
  ///
  /// A 404 will not fix itself, and nor will a 403: offering "try again" for those trains the user
  /// to tap a button that cannot work.
  bool get isWorthRetrying => switch (this) {
        MapTileErrorKind.notFound || MapTileErrorKind.forbidden => false,
        _ => true,
      };

  /// Classifies a tile failure from the status code and the exception, in that order.
  ///
  /// The status code is checked first because it is the more specific signal: a 429 arrives as an
  /// ordinary HTTP response, and the exception wrapping it says nothing useful about why.
  static MapTileErrorKind classify({int? statusCode, Object? error}) {
    if (statusCode != null) {
      return switch (statusCode) {
        403 => MapTileErrorKind.forbidden,
        404 || 410 => MapTileErrorKind.notFound,
        429 => MapTileErrorKind.rateLimited,
        >= 500 && < 600 => MapTileErrorKind.serverError,
        _ => MapTileErrorKind.unknown,
      };
    }

    final description = error?.toString().toLowerCase() ?? '';

    if (description.contains('timeout') || description.contains('timed out')) {
      return MapTileErrorKind.timeout;
    }

    if (description.contains('socket') ||
        description.contains('failed host lookup') ||
        description.contains('network is unreachable') ||
        description.contains('connection')) {
      return MapTileErrorKind.network;
    }

    if (description.contains('codec') ||
        description.contains('decode') ||
        description.contains('invalid image')) {
      return MapTileErrorKind.decodeFailed;
    }

    return MapTileErrorKind.unknown;
  }
}

/// One tile failure, as retained for diagnostics.
///
/// **No tile coordinates are kept, and that is deliberate.** A tile URL's `x` and `y` identify a
/// square of the Earth, so a log of failed tiles is a log of where the user was looking. The
/// existing API log already refuses to retain query strings for exactly this reason, and a
/// diagnostics screen is something a user may screenshot and send to someone. The zoom level is
/// kept because it is a number between 0 and 19 that locates nobody, and it is the one piece of
/// tile context that actually helps - a failure only at high zoom is a different problem from one
/// at every zoom.
class MapTileErrorRecord {
  const MapTileErrorRecord({
    required this.at,
    required this.kind,
    this.zoom,
    this.statusCode,
  });

  final DateTime at;
  final MapTileErrorKind kind;
  final int? zoom;
  final int? statusCode;

  String get code => kind.code;
}

/// A bounded, newest-first log of recent map tile failures.
///
/// In memory, like the API call log, and for the same reason: a release APK has no debugger
/// attached, so without this, "the map did not load" is unactionable. It is not persisted, because
/// a tile failure is only interesting while the session that produced it is still being
/// investigated - and because writing a record of where someone looked to disk is a worse trade
/// than losing it on restart.
class MapTileErrorLog extends Notifier<List<MapTileErrorRecord>> {
  @override
  List<MapTileErrorRecord> build() => const [];

  void record(MapTileErrorRecord record) {
    state = [
      record,
      ...state.take(AppConfig.diagnosticsLogCapacity - 1),
    ];
  }

  /// Failures newer than [window], used to decide whether to tell the user.
  ///
  /// A single failed tile is ordinary - a dropped packet while panning - and surfacing it would
  /// make the map feel broken when it is not. A run of them inside a short window is a real
  /// problem, which is what the threshold in the map widget is for.
  int recentCount(Duration window, {DateTime? now}) {
    final cutoff = (now ?? DateTime.now()).subtract(window);

    return state.where((record) => record.at.isAfter(cutoff)).length;
  }

  /// The most recent failure, which is the one worth naming to the user.
  MapTileErrorRecord? get latest => state.isEmpty ? null : state.first;

  void clear() => state = const [];
}

final mapTileErrorLogProvider =
    NotifierProvider<MapTileErrorLog, List<MapTileErrorRecord>>(
  MapTileErrorLog.new,
);
