import 'dart:async';

import 'package:dio/dio.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../data/globe_api.dart';
import '../domain/globe_area.dart';
import '../domain/globe_filter.dart';
import '../domain/globe_lattice.dart';
import '../domain/globe_models.dart';

/// What Globe is showing: counts, or the Moments themselves.
///
/// A sealed pair rather than one type with nullable halves, because the two are genuinely different
/// answers and the screen draws different things for each. With one type, "clusters is empty and
/// places is empty" would be indistinguishable from "this area is quiet", and the map would have no
/// way to know which it was looking at.
sealed class GlobeView {
  const GlobeView({required this.area, required this.filter});

  /// The area the answer is about, which is not necessarily the area the camera is on now.
  final GlobeArea area;

  /// The filter the answer is about, which is likewise not necessarily the one set now.
  ///
  /// Carried for the same reason the area is: an answer that arrives after the user has changed
  /// something is an answer about what they asked for, and the screen has to be able to say so.
  /// **It is what makes an empty view legible** - "nothing here" and "nothing here in the past day"
  /// are different statements, and only one of them is a claim about the world.
  final GlobeFilter filter;
}

/// Counts per cell: the answer for any view too wide or too busy to name Moment by Moment.
class GlobeCountsView extends GlobeView {
  const GlobeCountsView({
    required super.area,
    required super.filter,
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
  const GlobePlacesView({
    required super.area,
    required super.filter,
    required this.places,
  });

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

/// What the user has asked Globe to show: a window, a kind of media, or neither.
///
/// **Kept alive rather than auto-disposed, so the choice survives leaving the tab.** Part 6 made the
/// Moment/Path view choice widget state on the argument that state outliving its screen surprises a
/// user who comes back - and the rule behind that argument is not "state must not outlive the
/// screen" but *state the user cannot see must not*. A filter is visible: the chips name it on every
/// frame, and the status strip repeats it whenever the result is empty. Coming back to a map that
/// still says "Past week" is being reminded, not surprised.
///
/// It holds the user's choice and not a request. The window is relative - see `GlobeFilter.resolve`
/// - so turning it into the instants a request carries happens per fetch, in the provider below.
class GlobeFilterSelection extends Notifier<GlobeFilter> {
  @override
  GlobeFilter build() => GlobeFilter.none;

  void window(GlobeWindow window) => state = state.copyWith(window: window);

  void media(GlobeMediaChoice media) => state = state.copyWith(media: media);

  void clear() => state = GlobeFilter.none;
}

final globeFilterProvider = NotifierProvider<GlobeFilterSelection, GlobeFilter>(
  GlobeFilterSelection.new,
);

/// Where the view below reads "now" from, so a test can hold it still.
///
/// The app's usual shape for this is an optional `now` parameter defaulting to `DateTime.now()`,
/// which a provider cannot take. A provider instead, for one specific reason: the property worth
/// testing is that the window is resolved **once** per fetch, and the only way to fail that
/// deterministically is a clock that gives a different answer the second time it is asked. With
/// `DateTime.now()` the two answers would differ by microseconds, which is a test that passes by
/// luck on a fast machine and proves nothing.
final globeClockProvider = Provider<DateTime Function()>((ref) => DateTime.now);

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
///
/// **The filter is what makes that promise harder to keep, and is why it is resolved once below.**
/// The promise rests on the count and the list being about the same Moments; a filter is a second
/// thing both requests have to agree about, and a relative window resolved twice would make them
/// disagree by the width of one round trip. The server applies one predicate to both queries, so the
/// only way to break the pairing from here is to send two different filters - which is a mistake
/// this provider is written to make impossible rather than unlikely.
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

    final filter = ref.watch(globeFilterProvider);

    // **Resolved once, here, and handed to both calls.** "The past week" is a different week every
    // second: resolved inside each call, the Moment request's floor would be a few hundred
    // milliseconds later than the count request's, so the app would decide "these 98 will fit" from
    // one set of Moments and then draw a slightly different one. Resolved per fetch rather than when
    // the chip was tapped, so a map left open for an hour still asks about the hour that just ended.
    final resolved = filter.resolve(ref.watch(globeClockProvider)());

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
      filter: resolved,
      cancelToken: cancel,
    );

    if (!area.fitsPointQuery) {
      return GlobeCountsView(
        area: area,
        filter: filter,
        clusters: clusters,
        reason: GlobeCountsReason.areaTooWide,
      );
    }

    if (clusters.totalCount > GlobeLattice.pointQueryMaxMoments) {
      return GlobeCountsView(
        area: area,
        filter: filter,
        clusters: clusters,
        reason: GlobeCountsReason.tooManyMoments,
      );
    }

    final moments = await api.listMoments(
      area: area,
      filter: resolved,
      cancelToken: cancel,
    );

    if (moments.truncated) {
      return GlobeCountsView(
        area: area,
        filter: filter,
        clusters: clusters,
        reason: GlobeCountsReason.answerWasTruncated,
      );
    }

    return GlobePlacesView(
      area: area,
      filter: filter,
      places: PublicPlace.group(moments.moments),
    );
  },
);
