import 'package:flutter_test/flutter_test.dart';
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
}
