import '../../../core/geo/geo.dart';
import '../../../data/local/app_database.dart';
import 'moment.dart';
import 'moment_limits.dart';
import 'moment_place.dart';

/// Where one Moment stands with Globe: whether its **place** has published, and how far away.
///
/// **The four states are not four renderings of one fact.** A place that has never published, a
/// public place whose point has not reached this device, a place publishing now, and a place that
/// published once and is private again are four different things to tell an owner, and three of
/// them are things only the owner can ever be told (I-39, D-78). The distinction the UI keeps
/// getting wrong if it is not written down is the last one: a place never un-publishes (D-73), so
/// making a Moment private does not withdraw the point, and a user who is not told that believes
/// something false about their own data.
enum PublishedDisclosure {
  /// The ordinary case. Nothing here has ever been public, so Globe has never heard of this place.
  ///
  /// **Says nothing on screen.** A notice on every private Moment in the product would be noise
  /// that teaches nobody anything, and the thing worth saying at this point is what *would* happen,
  /// which belongs next to the control that would do it rather than in a status line.
  neverPublished,

  /// Public, and the point has not arrived.
  ///
  /// A Moment captured offline, or one from before the server began reporting the field. The device
  /// cannot compute the point - the key is deliberately not on the phone (D-73) - so this state is
  /// "something is published and this device has not been told where", which is worth saying
  /// plainly rather than leaving as a silence that looks like [neverPublished].
  publicAwaitingPoint,

  /// Public, and the point is known: the useful case, and the only one that can name a distance.
  published,

  /// Private now, published before. The state a user is most likely to be wrong about.
  publishedButPrivate;

  /// Which of the four this row is in.
  static PublishedDisclosure of(CapturedMoment moment) {
    final isPublic = moment.visibility == MomentVisibility.public;

    if (moment.publicLatitude == null || moment.publicLongitude == null) {
      return isPublic ? publicAwaitingPoint : neverPublished;
    }

    return isPublic ? published : publishedButPrivate;
  }

  /// How far the published point is from where this Moment was actually captured, in metres.
  ///
  /// **The real figure for this place, not the bound.** "Up to about a kilometre" is what a
  /// stranger can infer; the owner can be told that theirs is 740 m, because the distance is
  /// between two numbers the owner already holds and reveals nothing to anybody else. Null when
  /// there is no point to measure to.
  static double? offsetMeters(CapturedMoment moment) {
    final latitude = moment.publicLatitude;
    final longitude = moment.publicLongitude;

    if (latitude == null || longitude == null) {
      return null;
    }

    return Geo.distanceMeters(
      moment.latitude,
      moment.longitude,
      latitude,
      longitude,
    );
  }

  /// Whether making this Moment public would publish its place for the first time.
  ///
  /// **The one irreversible thing on the viewer, and it is irreversible in a way nothing says.**
  /// A place acquires its approximated point the first time something at it becomes public and
  /// never loses it (D-73), so the first public Moment at a place is a decision with no undo -
  /// while the second, and every later one, discloses nothing that is not already disclosed. That
  /// asymmetry is why this is a question about the row's point rather than about its visibility.
  ///
  /// **Answered from this device's knowledge, which can be out of date in the safe direction.**
  /// The point is carried per row, so a place another phone published at has no point here until a
  /// refresh brings one (I-40, D-80) - and then this says "first time" about a place that has in
  /// fact already published. Over-warning is the error worth having: the other way round, a user
  /// is told nothing before the one act they cannot take back.
  static bool wouldPublishForTheFirstTime(CapturedMoment moment) =>
      moment.publicLatitude == null;

  /// The same question for a capture that does not exist yet, asked of a position.
  ///
  /// **The capture screen cannot ask [wouldPublishForTheFirstTime], because there is no row.** The
  /// point is carried per row and the row is written when the Moment is saved, so on the way *in*
  /// the only thing available is where the device is standing and what this device already holds.
  /// The answer comes from the places the device can see: find the one this capture would join by
  /// D-49's radius rule - the same rule [CapturedPlace.group] replays and the server anchors with -
  /// and ask whether that place has a published point.
  ///
  /// **A position matching no place is a first publish, and that is the common case.** A place this
  /// device has never captured at has nothing published from it that this device knows of, so the
  /// answer is yes; the risk in that direction is asking a user about a place their other phone
  /// published (I-40), the same harmless error [wouldPublishForTheFirstTime] already accepts.
  ///
  /// **The fix's accuracy deliberately does not widen the search.** A vague fix is likelier to fall
  /// inside some existing place's radius than a sharp one, and matching a place is what *silences*
  /// the question - so inflating the radius by the accuracy would turn an uncertain position into a
  /// reason not to warn. The radius stays the product's one radius, which leaves the uncertainty
  /// pointing at over-warning rather than at silence.
  static bool wouldPublishForTheFirstTimeAt(
    double latitude,
    double longitude,
    Iterable<CapturedPlace> places,
  ) {
    final place = nearestPlaceTo(latitude, longitude, places);

    return place == null || place.publicPoint == null;
  }

  /// The place a capture at this position would join, or null if it would start a new one.
  ///
  /// The nearest within the radius rather than the first found, for the reason
  /// [CapturedPlace.group] gives: two anchors can sit 150 m apart with a capture inside both of
  /// them, and picking by list order would make the answer depend on which place was created first.
  static CapturedPlace? nearestPlaceTo(
    double latitude,
    double longitude,
    Iterable<CapturedPlace> places,
  ) {
    CapturedPlace? nearest;
    var nearestMeters = double.infinity;

    for (final place in places) {
      final meters = Geo.distanceMeters(
        place.position.latitude,
        place.position.longitude,
        latitude,
        longitude,
      );

      if (meters <= MomentLimits.sameLocationRadiusMeters &&
          meters < nearestMeters) {
        nearest = place;
        nearestMeters = meters;
      }
    }

    return nearest;
  }
}
