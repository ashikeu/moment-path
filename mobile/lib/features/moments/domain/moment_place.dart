import 'package:latlong2/latlong.dart';

import '../../../core/geo/geo.dart';
import '../../../core/privacy/published_coordinate.dart';
import '../../../data/local/app_database.dart';
import 'moment.dart';
import 'moment_limits.dart';

/// Captures on this device, grouped into the places they happened at.
///
/// **This is the device replaying the server's anchor rule, not inventing one.** D-49 says a Moment
/// attaches to an existing place when it is within [MomentLimits.sameLocationRadiusMeters] of it,
/// and the place's coordinate is the first capture's fix - the anchor is created once and never
/// moves. So the grouping here walks the captures **oldest first** and seeds a place from each
/// capture that is not already near one, which is the same algorithm arriving at the same answer
/// from the same inputs.
///
/// **It is for drawing, and nothing else.** The server matches a fix against anchors in the nine
/// grid cells around it and then by distance, so a capture near a cell boundary can be grouped
/// differently there than here, and this device holds only what this device captured - a place a
/// user filled from another phone is a place this map does not know is full. Every allowance
/// question goes to `GET /moments/allowance`, which is the authority (M-02), and nothing in this
/// file is consulted before a camera opens.
///
/// Grouping at all is not cosmetic. The free tier is two media per place and the ceiling is five
/// (D-49), so Moments *are* clustered at a handful of coordinates by design: a user's favourite
/// café holds up to five, drawn individually as five markers within a few metres, overlapping into
/// something that looks like one marker and cannot be tapped apart.
class CapturedPlace {
  CapturedPlace._({
    required this.position,
    required this.moments,
  });

  /// The anchor: the coordinate of the oldest capture here, exactly as the device recorded it.
  ///
  /// **Exact, not approximated** - the whole difference between this map and Globe. These are the
  /// user's own captures shown to the user, so there is nothing to protect them from; a published
  /// point exists only for a place something public was captured at, is not stored on the device,
  /// and is [whatGlobeShows].
  final LatLng position;

  /// The captures here, newest first.
  final List<CapturedMoment> moments;

  int get count => moments.length;

  CapturedMoment get newest => moments.first;

  /// The worst accuracy among the fixes here, in metres.
  ///
  /// The worst rather than the best or the mean, because the circle drawn from it is a claim about
  /// where this place might be, and the honest claim is the weakest one that still covers every fix
  /// that formed it. A place is at most as well known as its least certain capture.
  double get accuracyMeters => moments
      .map((moment) => moment.accuracyMeters)
      .reduce((a, b) => a > b ? a : b);

  bool get hasMedia => moments.any((moment) => moment.mediaKind != null);

  /// Whether anything here is still waiting to reach the server, or was refused.
  ///
  /// Shown on the marker, because a map is the one view where a user is looking for a Moment rather
  /// than at a list of them, and a Moment that never uploaded must not be indistinguishable from
  /// one that did (M-08).
  bool get hasUnsynced => moments.any((moment) => moment.syncedAt == null);

  bool get hasRefused =>
      moments.any((moment) => moment.serverRefusalCode != null);

  /// Whether anything here is public, which is to say whether this place is on Globe **now**.
  ///
  /// Distinct from [publicPoint] being present: a place that was public once and is private again
  /// still has a published point standing behind it (D-73). Both are shown, and they mean different
  /// things.
  bool get isPublic =>
      moments.any((moment) => moment.visibility == MomentVisibility.public);

  /// Whether the owner has said this place must never be on Globe (D-84, option B).
  ///
  /// **Any row saying so is enough.** The mark belongs to the place, so every Moment here reports
  /// the same answer once the server has been heard from - but a Moment captured offline, or one
  /// stored before the mark was made, carries the default. Reading the mark as set when *any* row
  /// says it is set makes the stale rows harmless, and the error it leaves is the safe one: the
  /// Public control is withheld at a place that permits it, which the user can correct in a tap,
  /// rather than offered at a place that refuses it.
  bool get isNeverPublic =>
      moments.any((moment) => moment.placeNeverPublic);

  /// What Globe published about this place, as the server reported it (I-39, D-78).
  ///
  /// Null when the place has never published, **and also** when this device has not yet been told -
  /// a Moment captured offline carries no answer until its upload is confirmed. The two are
  /// deliberately not distinguished here, because the surface already distinguishes them better:
  /// a Moment waiting to upload says so on its own pin.
  ///
  /// Read from any Moment here that has one. Every Moment at an anchor reports the identical point
  /// (D-72), so there is nothing to reconcile - and that is asserted rather than assumed, because
  /// if it ever stopped being true this is where the map would start lying.
  PublicPoint? get publicPoint {
    for (final moment in moments) {
      if (moment.publicLatitude case final latitude?) {
        if (moment.publicLongitude case final longitude?) {
          return PublicPoint(
            latitude: latitude,
            longitude: longitude,

            // The row does not store the radius: it is one number for the whole product, the
            // server states it on every answer, and a column per row would be three hundred copies
            // of a constant waiting to disagree with each other.
            radiusMeters: PublicPoint.fallbackRadiusMeters,
            publishedAt: moment.publicPublishedAt ?? moment.capturedAt,
          );
        }
      }
    }

    return null;
  }

  /// How far the published point is from the truth, for this place, in metres.
  ///
  /// The actual distance rather than the maximum - the thing a user wants to know is not "up to a
  /// kilometre" but "how far, for *my* place", and only the owner can be told it.
  double? get publishedOffsetMeters {
    final point = publicPoint;

    if (point == null) {
      return null;
    }

    return Geo.distanceMeters(
      position.latitude,
      position.longitude,
      point.latitude,
      point.longitude,
    );
  }

  /// Groups captures into places.
  ///
  /// Linear in places and in captures - a greedy pass, not a clustering algorithm. At the scale
  /// one phone holds that is the right trade, and a user with enough Moments for the quadratic
  /// term to matter has a different problem first (the map loads every row to draw it).
  static List<CapturedPlace> group(Iterable<CapturedMoment> moments) {
    // Oldest first, so the seed of each group is the capture that created the server's anchor.
    final ordered = [...moments]
      ..sort((a, b) => a.capturedAt.compareTo(b.capturedAt));

    final places = <_Grouping>[];

    for (final moment in ordered) {
      final existing = places.where((place) =>
          Geo.distanceMeters(
            place.latitude,
            place.longitude,
            moment.latitude,
            moment.longitude,
          ) <=
          MomentLimits.sameLocationRadiusMeters);

      if (existing.isEmpty) {
        places.add(_Grouping(
          latitude: moment.latitude,
          longitude: moment.longitude,
          moments: [moment],
        ));
      } else {
        // The nearest, not the first found. Two anchors can be 150 m apart with a capture between
        // them inside both radii, and attaching it to whichever happens to be earlier in the list
        // would make the grouping depend on the order places were created rather than on where the
        // capture was.
        existing
            .reduce((a, b) =>
                Geo.distanceMeters(
                      a.latitude,
                      a.longitude,
                      moment.latitude,
                      moment.longitude,
                    ) <=
                    Geo.distanceMeters(
                      b.latitude,
                      b.longitude,
                      moment.latitude,
                      moment.longitude,
                    )
                ? a
                : b)
            .moments
            .add(moment);
      }
    }

    final grouped = [
      for (final place in places)
        CapturedPlace._(
          position: LatLng(place.latitude, place.longitude),
          moments: place.moments.reversed.toList(growable: false),
        ),
    ];

    // Newest first, matching every other list of Moments in the app.
    grouped.sort(
      (a, b) => b.newest.capturedAt.compareTo(a.newest.capturedAt),
    );

    return grouped;
  }

  /// What a stranger sees of this place on Globe, when the device has not been told where.
  ///
  /// Shown for a public place whose published point has not reached this device yet - a Moment
  /// captured offline, or a row from before the server began reporting it (I-39). Once the point
  /// arrives the map draws it instead, which is a great deal more useful than this sentence.
  static const String whatGlobeShows =
      'Public Moments appear on Globe at an approximated point, up to '
      '${PublishedCoordinate.approximateBound} away. Your own map always shows where '
      'you really were.';

  /// What a stranger sees of this place, when the device knows exactly where.
  static const String whereGlobeShows =
      'The wide circle is where Globe puts this place for everybody else. It is '
      'the same point for every Moment here, and it never moves.';
}

class _Grouping {
  _Grouping({
    required this.latitude,
    required this.longitude,
    required this.moments,
  });

  final double latitude;
  final double longitude;
  final List<CapturedMoment> moments;
}
