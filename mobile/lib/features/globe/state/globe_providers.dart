import 'dart:async';

import 'package:dio/dio.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../data/globe_api.dart';
import '../domain/globe_area.dart';
import '../domain/globe_lattice.dart';
import '../domain/globe_models.dart';

/// What Globe is showing: counts, or the Moments themselves.
///
/// A sealed pair rather than one type with nullable halves, because the two are genuinely different
/// answers and the screen draws different things for each. With one type, "clusters is empty and
/// places is empty" would be indistinguishable from "this area is quiet", and the map would have no
/// way to know which it was looking at.
sealed class GlobeView {
  const GlobeView({required this.area});

  /// The area the answer is about, which is not necessarily the area the camera is on now.
  final GlobeArea area;
}

/// Counts per cell: the answer for any view too wide or too busy to name Moment by Moment.
class GlobeCountsView extends GlobeView {
  const GlobeCountsView({
    required super.area,
    required this.clusters,
    required this.reason,
  });

  final GlobeClusters clusters;

  /// Why counts rather than Moments, kept so the screen can say so.
  final GlobeCountsReason reason;

  bool get isEmpty => clusters.clusters.isEmpty;
}

/// The Moments themselves, grouped into the places they were published at.
class GlobePlacesView extends GlobeView {
  const GlobePlacesView({required super.area, required this.places});

  final List<PublicPlace> places;

  bool get isEmpty => places.isEmpty;

  int get momentCount => places.fold(0, (total, place) => total + place.count);
}

/// Why a view is showing counts.
enum GlobeCountsReason {
  /// The box is wider than the Moment query accepts.
  areaTooWide,

  /// The box is small enough, but holds more Moments than one response can carry.
  tooManyMoments,

  /// The app asked for Moments and the server said the answer was cut short.
  ///
  /// **This should not happen**, and it is handled anyway. It means
  /// [GlobeLattice.pointQueryMaxMoments] no longer matches the server's cap, and the right
  /// behaviour is to fall back to counts rather than to draw a map that is missing Moments and
  /// looks complete.
  answerWasTruncated,
}

/// How long the camera must be still before Globe asks the server anything.
///
/// A pan produces a camera event per frame. Without this, dragging across a city would fire sixty
/// requests a second at an endpoint that reads other people's data - which is the behaviour a rate
/// limit exists to stop, arrived at by accident. Long enough to coalesce a drag, short enough that
/// a deliberate move feels answered.
const Duration globeCameraSettleDelay = Duration(milliseconds: 350);

/// The area Globe is asking about, published only once the camera has settled.
///
/// **Starts as null, and the null is meaningful**: the map has not reported a camera yet, so there
/// is no area to ask about. There is deliberately no invented default - the server would answer a
/// made-up rectangle perfectly well, and a map of somewhere nobody is looking is worse than a map
/// that waits one frame. The screen shows its loading state until the first camera arrives.
class GlobeAreaSelection extends Notifier<GlobeArea?> {
  Timer? _timer;

  GlobeArea? _pending;

  @override
  GlobeArea? build() {
    ref.onDispose(() => _timer?.cancel());

    return null;
  }

  /// Records a camera position, to be published once it stops changing.
  ///
  /// A camera close enough to the one already published is dropped outright rather than restarting
  /// the timer: the inertia at the end of a fling emits a long tail of near-identical cameras, and
  /// without this a map would keep deciding it had moved.
  void cameraMoved(GlobeArea area) {
    if (!area.isDrawable) {
      return;
    }

    final current = state;

    if (current != null && area.isCloseTo(current)) {
      return;
    }

    _pending = area;
    _timer?.cancel();
    _timer = Timer(globeCameraSettleDelay, _publish);
  }

  /// Publishes a camera immediately, for the first frame and for a tap that moves the map.
  ///
  /// A tap on a cluster is a deliberate, final movement - there is nothing to coalesce - so making
  /// the user wait out the settle delay after one would be a delay with nothing behind it.
  void cameraSettled(GlobeArea area) {
    if (!area.isDrawable) {
      return;
    }

    _timer?.cancel();
    _pending = area;
    _publish();
  }

  void _publish() {
    final pending = _pending;

    if (pending != null) {
      state = pending;
    }
  }
}

final globeAreaProvider = NotifierProvider<GlobeAreaSelection, GlobeArea?>(
  GlobeAreaSelection.new,
);

/// What to draw for the current area.
///
/// **The query the app asks is decided by the answer to a cheaper one, not by the zoom level.** The
/// cluster query is asked first, always. Its total says how many public Moments are in the view, and
/// only when that total fits in one Moment response - and the box is narrow enough for the Moment
/// query to accept at all - does the app ask for the Moments themselves.
///
/// Deciding on zoom instead would have been simpler and wrong in both directions: a city block at
/// street zoom can hold four hundred Moments, and an ocean at continent zoom can hold two. The
/// counts know; a zoom level is guessing.
///
/// The consequence is one extra round trip at the moment the view becomes sparse enough to draw
/// Moment by Moment. That is the right place to spend it - the cluster response is small, and it is
/// what makes the promise below keepable:
///
/// **Globe never draws a partial map.** The cluster view is complete by the server's own contract,
/// and the Moment view is only ever asked for when it is expected to be complete - and if the server
/// says otherwise with `truncated`, the counts are drawn instead. There is no state in which this
/// screen shows some of the Moments in an area as though they were all of them.
/// What Globe is showing for the area the camera is on.
///
/// The `retry` that returns no delay turns off Riverpod's own exponential retry - passing `null`
/// does not, because `null` means "unspecified" and falls through to the container's default. **A failed request here is not retried
/// on its own**, for two reasons. The first is the server's: every device looking at a failed Globe
/// would be retrying a public, unauthenticated, read-everyone's-data endpoint on the same backoff
/// curve, which is the herd a rate limit exists to stop. The second is the user's: panning the map
/// refetches anyway, so the screen already has a retry the user can see and control, and a silent
/// one behind it only makes the figures change for no visible reason.
final globeViewProvider = FutureProvider.autoDispose<GlobeView?>(
  retry: (retryCount, error) => null,
  (ref) async {
    final area = ref.watch(globeAreaProvider);

    if (area == null) {
      return null;
    }

    final api = ref.watch(globeApiProvider);

    // Cancelled when the provider is disposed, which is what happens the moment the camera settles
    // somewhere else. Without it, a slow response for an area the user has left would still arrive,
    // and a fast one for where they are now could be overtaken by it.
    final cancel = CancelToken();
    ref.onDispose(cancel.cancel);

    final zoom = GlobeLattice.zoomForArea(area);

    final clusters = await api.listClusters(
      area: area,
      zoom: zoom,
      cancelToken: cancel,
    );

    if (!area.fitsPointQuery) {
      return GlobeCountsView(
        area: area,
        clusters: clusters,
        reason: GlobeCountsReason.areaTooWide,
      );
    }

    if (clusters.totalCount > GlobeLattice.pointQueryMaxMoments) {
      return GlobeCountsView(
        area: area,
        clusters: clusters,
        reason: GlobeCountsReason.tooManyMoments,
      );
    }

    final moments = await api.listMoments(area: area, cancelToken: cancel);

    if (moments.truncated) {
      return GlobeCountsView(
        area: area,
        clusters: clusters,
        reason: GlobeCountsReason.answerWasTruncated,
      );
    }

    return GlobePlacesView(
      area: area,
      places: PublicPlace.group(moments.moments),
    );
  },
);
