import 'package:flutter_test/flutter_test.dart';
import 'package:moment_path/core/privacy/published_coordinate.dart';
import 'package:moment_path/data/local/app_database.dart';
import 'package:moment_path/features/moments/domain/moment.dart';
import 'package:moment_path/features/moments/domain/moment_limits.dart';
import 'package:moment_path/features/moments/domain/moment_place.dart';

/// Tests for the device grouping its own captures into places.
///
/// **What makes this worth testing is that it is a second implementation of D-49.** The server
/// decides which anchor a capture belongs to, and this reproduces that decision locally so a map
/// can be drawn offline. Two implementations of one rule is a thing this project otherwise avoids;
/// here it is unavoidable (the phone cannot ask on a train) and the mitigation is that the rule is
/// small, stated in one constant both sides read, and tested at its boundary.
///
/// The ordering tests matter more than they look. The server's anchor is created by the *first*
/// capture at a place and never moves, so a grouping that seeded from the newest capture would put
/// the pin somewhere the server's anchor is not - and the two would disagree about a place while
/// both being within a hundred metres of it.
void main() {
  /// Degrees of latitude per metre, near enough for a test fixture.
  const double metre = 1 / 111320;

  var sequence = 0;

  CapturedMoment momentAt({
    required double latitude,
    required double longitude,
    DateTime? capturedAt,
    String? id,
    double accuracyMeters = 8,
    MomentMediaKind? mediaKind,
    DateTime? syncedAt,
    String? refusalCode,
    MomentVisibility visibility = MomentVisibility.onlyMe,
    double? publicLatitude,
    double? publicLongitude,
    DateTime? publicPublishedAt,
    bool placeNeverPublic = false,
  }) {
    sequence++;

    return CapturedMoment(
      clientMomentId: id ?? 'moment-$sequence',
      capturedAt: capturedAt ?? DateTime(2026, 12, 14, 9, sequence),
      latitude: latitude,
      longitude: longitude,
      accuracyMeters: accuracyMeters,
      isMocked: false,
      visibility: visibility,
      textGraphemeLength: 0,
      mediaKind: mediaKind,
      isQueued: true,
      syncedAt: syncedAt,
      serverRefusalCode: refusalCode,
      publicLatitude: publicLatitude,
      publicLongitude: publicLongitude,
      publicPublishedAt: publicPublishedAt,
      placeNeverPublic: placeNeverPublic,
      createdAt: capturedAt ?? DateTime(2026, 12, 14, 9, sequence),
    );
  }

  setUp(() => sequence = 0);

  group('the radius is the server own', () {
    test('two captures a few metres apart are one place', () {
      final places = CapturedPlace.group([
        momentAt(latitude: 23.8103, longitude: 90.4125),
        momentAt(latitude: 23.8103 + 20 * metre, longitude: 90.4125),
      ]);

      expect(places, hasLength(1));
      expect(places.single.count, 2);
    });

    test('a capture just inside the radius joins', () {
      final places = CapturedPlace.group([
        momentAt(latitude: 23.8103, longitude: 90.4125),
        momentAt(
          latitude: 23.8103 +
              (MomentLimits.sameLocationRadiusMeters - 1) * metre,
          longitude: 90.4125,
        ),
      ]);

      expect(places, hasLength(1));
    });

    test('a capture just outside it is a place of its own', () {
      // The boundary belongs to the server's constant, which both sides read from one place.
      final places = CapturedPlace.group([
        momentAt(latitude: 23.8103, longitude: 90.4125),
        momentAt(
          latitude: 23.8103 +
              (MomentLimits.sameLocationRadiusMeters + 5) * metre,
          longitude: 90.4125,
        ),
      ]);

      expect(places, hasLength(2));
    });
  });

  group('the pin is the anchor, which is the first capture', () {
    test('the oldest capture decides where the place is', () {
      // The server's anchor is created once by the first capture and never moves, so a grouping
      // that seeded from the newest would pin the place somewhere the server's anchor is not.
      final first = momentAt(
        latitude: 23.8100,
        longitude: 90.4125,
        capturedAt: DateTime(2026, 12, 10, 8),
      );

      final later = momentAt(
        latitude: 23.8100 + 50 * metre,
        longitude: 90.4125,
        capturedAt: DateTime(2026, 12, 14, 8),
      );

      // Handed over newest-first, as the database returns them.
      final places = CapturedPlace.group([later, first]);

      expect(places.single.position.latitude, first.latitude);
    });

    test('a capture inside two radii joins the nearer place', () {
      // Two anchors 150 m apart with a capture between them is inside both. Attaching it to
      // whichever came first in the list would make the grouping depend on the order places were
      // created rather than on where the capture was.
      final near = momentAt(
        latitude: 23.8100,
        longitude: 90.4125,
        capturedAt: DateTime(2026, 12, 10, 8),
      );

      final far = momentAt(
        latitude: 23.8100 + 150 * metre,
        longitude: 90.4125,
        capturedAt: DateTime(2026, 12, 11, 8),
      );

      final between = momentAt(
        latitude: 23.8100 + 120 * metre,
        longitude: 90.4125,
        capturedAt: DateTime(2026, 12, 12, 8),
      );

      final places = CapturedPlace.group([near, far, between]);

      expect(places, hasLength(2));

      final joined = places.firstWhere(
        (place) => place.position.latitude == far.latitude,
      );

      expect(joined.count, 2);
    });
  });

  group('what a place reports about itself', () {
    test('its Moments come back newest first', () {
      final places = CapturedPlace.group([
        momentAt(
          latitude: 23.81,
          longitude: 90.41,
          id: 'old',
          capturedAt: DateTime(2026, 12, 10),
        ),
        momentAt(
          latitude: 23.81,
          longitude: 90.41,
          id: 'new',
          capturedAt: DateTime(2026, 12, 14),
        ),
      ]);

      expect(places.single.moments.first.clientMomentId, 'new');
      expect(places.single.newest.clientMomentId, 'new');
    });

    test('places come back newest first', () {
      final places = CapturedPlace.group([
        momentAt(
          latitude: 23.70,
          longitude: 90.41,
          id: 'quiet',
          capturedAt: DateTime(2026, 12, 10),
        ),
        momentAt(
          latitude: 23.90,
          longitude: 90.41,
          id: 'recent',
          capturedAt: DateTime(2026, 12, 14),
        ),
      ]);

      expect(places.first.newest.clientMomentId, 'recent');
    });

    test('the accuracy is the worst fix here, not the best', () {
      // The circle drawn from it is a claim about where this place might be, and the honest claim
      // is the weakest one that still covers every fix that formed it.
      final places = CapturedPlace.group([
        momentAt(latitude: 23.81, longitude: 90.41, accuracyMeters: 6),
        momentAt(latitude: 23.81, longitude: 90.41, accuracyMeters: 45),
      ]);

      expect(places.single.accuracyMeters, 45);
    });

    test('a place knows whether anything there is still waiting', () {
      final places = CapturedPlace.group([
        momentAt(
          latitude: 23.81,
          longitude: 90.41,
          syncedAt: DateTime(2026, 12, 14),
        ),
        momentAt(latitude: 23.81, longitude: 90.41),
      ]);

      expect(places.single.hasUnsynced, isTrue);
      expect(places.single.hasRefused, isFalse);
    });

    test('a refusal is reported separately from waiting', () {
      final places = CapturedPlace.group([
        momentAt(
          latitude: 23.81,
          longitude: 90.41,
          refusalCode: 'rewarded_ad_required',
        ),
      ]);

      expect(places.single.hasRefused, isTrue);
    });

    test('a place knows whether it is on Globe', () {
      final places = CapturedPlace.group([
        momentAt(
          latitude: 23.81,
          longitude: 90.41,
          visibility: MomentVisibility.onlyMe,
        ),
        momentAt(
          latitude: 23.81,
          longitude: 90.41,
          visibility: MomentVisibility.public,
        ),
      ]);

      // One public Moment is enough: the place itself has a published point from the moment
      // anything at it became public, and that point never goes away (D-73).
      expect(places.single.isPublic, isTrue);
    });

    test('a place with nothing public is not on Globe', () {
      final places = CapturedPlace.group([
        momentAt(
          latitude: 23.81,
          longitude: 90.41,
          visibility: MomentVisibility.earthMate,
        ),
      ]);

      expect(places.single.isPublic, isFalse);
    });
  });

  test('nothing captured is no places', () {
    expect(CapturedPlace.group(const []), isEmpty);
  });

  /// Tests for what the place knows about its own published point (I-39, D-78).
  ///
  /// **The distinction these hold is between "is public" and "has published", which are not the
  /// same question and have different answers for the same place.** A place publishes the first time
  /// anything at it becomes public and never un-publishes (D-73), so a place can be entirely private
  /// today and still be on Globe - and that is the case its owner would most want to be shown.
  group('what Globe published about this place', () {
    test('a place with no answer yet has no point', () {
      // A Moment captured offline carries nothing here until its upload is confirmed: the point is
      // HMAC(serverSecret, locationId) and the key is deliberately not on the phone (D-73).
      final places = CapturedPlace.group([
        momentAt(
          latitude: 23.81,
          longitude: 90.41,
          visibility: MomentVisibility.public,
        ),
      ]);

      expect(places.single.isPublic, isTrue);
      expect(places.single.publicPoint, isNull);
      expect(places.single.publishedOffsetMeters, isNull);
    });

    test('the point is read from whichever Moment here carries it', () {
      // Every Moment at an anchor reports the identical point (D-72), so there is nothing to
      // reconcile - but a Moment captured after the place published may be the only one that has
      // been told, and the place is on Globe either way.
      final places = CapturedPlace.group([
        momentAt(
          latitude: 23.81,
          longitude: 90.41,
          visibility: MomentVisibility.public,
        ),
        momentAt(
          latitude: 23.81,
          longitude: 90.41,
          visibility: MomentVisibility.public,
          publicLatitude: 23.815,
          publicLongitude: 90.414,
          publicPublishedAt: DateTime(2026, 12, 13),
        ),
      ]);

      final point = places.single.publicPoint;

      expect(point, isNotNull);
      expect(point!.latitude, 23.815);
      expect(point.publishedAt, DateTime(2026, 12, 13));
    });

    test('the radius is the published error, not a guess', () {
      final places = CapturedPlace.group([
        momentAt(
          latitude: 23.81,
          longitude: 90.41,
          visibility: MomentVisibility.public,
          publicLatitude: 23.815,
          publicLongitude: 90.414,
        ),
      ]);

      expect(
        places.single.publicPoint!.radiusMeters,
        PublishedCoordinate.maxErrorMeters,
      );
    });

    test('the offset is the real distance for this place, not the maximum', () {
      // "Up to a kilometre" is what a stranger can be told. The actual figure is the one only an
      // owner can ever be given, and it is the one that makes the circle mean something.
      final places = CapturedPlace.group([
        momentAt(
          latitude: 23.8100,
          longitude: 90.4100,
          visibility: MomentVisibility.public,
          publicLatitude: 23.8145,
          publicLongitude: 90.4100,
        ),
      ]);

      final offset = places.single.publishedOffsetMeters;

      // 0.0045 degrees of latitude is about 500 m.
      expect(offset, isNotNull);
      expect(offset, closeTo(500, 10));
      expect(offset, lessThan(PublishedCoordinate.maxErrorMeters));
    });

    test('a place that is private now can still have published', () {
      // **The disclosure a user is entitled to and would not guess.** Nothing here is public, and
      // Globe still shows this place.
      final places = CapturedPlace.group([
        momentAt(
          latitude: 23.81,
          longitude: 90.41,
          visibility: MomentVisibility.onlyMe,
          publicLatitude: 23.815,
          publicLongitude: 90.414,
          publicPublishedAt: DateTime(2026, 12, 13),
        ),
      ]);

      expect(places.single.isPublic, isFalse);
      expect(places.single.publicPoint, isNotNull);
    });

    test('one row saying never-public marks the whole place', () {
      // **Any row is enough, and the asymmetry is deliberate.** The mark belongs to the place, so
      // every row here reports it once the server has been heard from - but a Moment captured
      // offline, or one stored before the mark was made, carries the default. Reading it as set
      // when any row says so makes those stale rows harmless, and leaves the safe error: the
      // Public control is withheld at a place that permits it, which is a tap to correct.
      final places = CapturedPlace.group([
        momentAt(latitude: 23.81, longitude: 90.41),
        momentAt(
          latitude: 23.81,
          longitude: 90.41,
          capturedAt: DateTime(2026, 12, 15),
          placeNeverPublic: true,
        ),
      ]);

      expect(places.single.count, 2);
      expect(places.single.isNeverPublic, isTrue);
    });

    test('a place nobody has marked is not marked', () {
      final places = CapturedPlace.group([
        momentAt(latitude: 23.81, longitude: 90.41),
      ]);

      expect(places.single.isNeverPublic, isFalse);
    });

    test('marking one place leaves a neighbouring place alone', () {
      // The mark is per place, not per area - unlike the published point, which is now per cell
      // (D-84, option D). Two anchors 300 m apart are two places and two answers.
      final places = CapturedPlace.group([
        momentAt(latitude: 23.81, longitude: 90.41, placeNeverPublic: true),
        momentAt(
          latitude: 23.81 + 300 / 111320,
          longitude: 90.41,
          capturedAt: DateTime(2026, 12, 15),
        ),
      ]);

      expect(places, hasLength(2));
      expect(places.where((place) => place.isNeverPublic), hasLength(1));
    });

    test('a point with no published time falls back to the capture rather than failing', () {
      // Only reachable from a row written before the column existed. A date that is merely early
      // is better than a place that cannot be drawn.
      final moment = momentAt(
        latitude: 23.81,
        longitude: 90.41,
        visibility: MomentVisibility.public,
        publicLatitude: 23.815,
        publicLongitude: 90.414,
      );

      final places = CapturedPlace.group([moment]);

      expect(places.single.publicPoint!.publishedAt, moment.capturedAt);
    });
  });
}
