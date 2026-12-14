import 'package:latlong2/latlong.dart';

import '../../../core/geo/geo.dart';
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

  /// Whether anything here is public, which is to say whether this place is on Globe.
  bool get isPublic =>
      moments.any((moment) => moment.visibility == MomentVisibility.public);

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

  /// What a stranger would see of this place on Globe, as far as this device can say.
  ///
  /// Which is: that there is something here, within about a kilometre of somewhere, and nothing
  /// more precise. **The device cannot compute the published point** - it comes from
  /// `HMAC(serverSecret, locationId)` and the key is deliberately not on the phone (D-73) - and the
  /// server does not yet report it on the owner's own Moment, so this map cannot draw the circle
  /// Globe actually drew. That is the honest gap, and it is why this says what is published rather
  /// than where.
  static const String whatGlobeShows =
      'Public Moments appear on Globe at an approximated point, up to about a '
      'kilometre away. Your own map always shows where you really were.';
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
