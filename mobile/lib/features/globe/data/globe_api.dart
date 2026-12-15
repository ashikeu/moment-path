import 'package:dio/dio.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../../core/network/api_client.dart';
import '../../../core/network/auth_interceptor.dart';
import '../domain/globe_area.dart';
import '../domain/globe_filter.dart';
import '../domain/globe_models.dart';

/// Reads the public map.
///
/// **The only API in this app that returns other people's data**, which is worth saying in the
/// place a reader will look first. Nothing here sends anything about the user: both calls carry a
/// rectangle and, for clusters, a zoom. The access token is required by the server because an
/// anonymous public map is a scraper's endpoint, not because the answer is tailored to who asks.
///
/// Read-only, so there is no outbox and no offline queue behind it. A public map with no network is
/// not a map with stale contents - it is no map at all, because the tiles come from the network too
/// and nothing is cached (D-54, I-31).
///
/// **Both calls take the same resolved filter, and the caller is expected to pass the same instance
/// to both.** The server applies one predicate to the count and the list; this is the other end of
/// that promise. A caller that filtered one and not the other would decide whether an answer will be
/// complete from a count of something else - see `globe_providers.dart`, which resolves the filter
/// once for exactly this reason.
class GlobeApi {
  GlobeApi(this._dio);

  final Dio _dio;

  static const String _base = '/api/v1/globe';

  /// The public Moments whose place falls inside the area, newest capture first.
  ///
  /// The server refuses a box wider than [GlobeArea.maxPointQuerySpanDegrees] on either axis, and
  /// caps what it returns inside an allowed one. Callers are expected to have decided they want
  /// this rather than counts - see `globe_providers.dart`.
  Future<GlobeMoments> listMoments({
    required GlobeArea area,
    ResolvedGlobeFilter filter = ResolvedGlobeFilter.none,
    CancelToken? cancelToken,
  }) {
    return runApiCall(() async {
      final response = await _dio.get<Map<String, dynamic>>(
        '$_base/moments',
        queryParameters: {...area.queryParameters, ...filter.queryParameters},
        cancelToken: cancelToken,
      );

      return GlobeMoments.fromJson(response.data ?? const {});
    });
  }

  /// How many public Moments are in each cell of the lattice at [zoom] over the area.
  ///
  /// Any rectangle on Earth is allowed; what the server refuses is a lattice of too many cells at
  /// once. `GlobeLattice` chooses a zoom that stays inside that, so a refusal here means the app's
  /// arithmetic was wrong rather than that the user asked for something unreasonable.
  Future<GlobeClusters> listClusters({
    required GlobeArea area,
    required int zoom,
    ResolvedGlobeFilter filter = ResolvedGlobeFilter.none,
    CancelToken? cancelToken,
  }) {
    return runApiCall(() async {
      final response = await _dio.get<Map<String, dynamic>>(
        '$_base/clusters',
        queryParameters: {
          ...area.queryParameters,
          'zoom': zoom,
          ...filter.queryParameters,
        },
        cancelToken: cancelToken,
      );

      return GlobeClusters.fromJson(response.data ?? const {});
    });
  }
}

final globeApiProvider = Provider<GlobeApi>(
  (ref) => GlobeApi(ref.watch(authenticatedDioProvider)),
);
