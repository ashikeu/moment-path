import 'package:flutter_test/flutter_test.dart';
import 'package:moment_path/core/privacy/published_coordinate.dart';
import 'package:moment_path/features/moments/domain/moment.dart';

/// Tests for reading what Globe published, off the owner's own Moment (I-39, D-78).
///
/// **The field this parses is the only approximated coordinate the app ever receives alongside the
/// exact one.** Everywhere else that pairing would be the leak A-01 exists to prevent; here the
/// recipient is the person both numbers describe. The parsing is therefore held to the same
/// tolerance as every other contract reader - a newer server must not break an older build - plus
/// one rule of its own: a half-read point is no point at all.
void main() {
  Map<String, dynamic> momentJson({Object? publicPoint}) => {
        'clientMomentId': 'moment-1',
        'capturedAt': '2026-12-14T09:00:00Z',
        'receivedAt': '2026-12-14T09:05:00Z',
        'latitude': 23.8103,
        'longitude': 90.4125,
        'accuracyMeters': 8.0,
        'isMocked': false,
        'visibility': 'public',
        'text': 'On the map.',
        'textGraphemeLength': 11,
        'media': null,
        'createdAt': '2026-12-14T09:05:00Z',
        'updatedAt': '2026-12-14T09:05:00Z',
        'publicPoint': ?publicPoint,
      };

  group('reading the published point', () {
    test('a full point is read, radius and time included', () {
      final moment = Moment.fromJson(momentJson(publicPoint: {
        'latitude': 23.8145,
        'longitude': 90.4100,
        'radiusMeters': 1080.0,
        'publishedAt': '2026-12-13T08:00:00Z',
      }));

      final point = moment.publicPoint;

      expect(point, isNotNull);
      expect(point!.latitude, 23.8145);
      expect(point.longitude, 90.4100);
      expect(point.radiusMeters, 1080.0);
      expect(point.publishedAt, DateTime.utc(2026, 12, 13, 8));
    });

    test('a Moment with no published point reads as none', () {
      // The ordinary case: a place acquires its point the first time something at it becomes
      // public, and most places never do.
      expect(Moment.fromJson(momentJson()).publicPoint, isNull);
    });

    test('a point with only one coordinate is no point at all', () {
      // **The rule of its own.** Half a point would draw a kilometre-wide circle somewhere on a
      // meridian, and a user would read it as where the server thinks they were - which is worse
      // than drawing nothing, because nothing is honest.
      final moment = Moment.fromJson(momentJson(publicPoint: {
        'latitude': 23.8145,
        'radiusMeters': 1080.0,
        'publishedAt': '2026-12-13T08:00:00Z',
      }));

      expect(moment.publicPoint, isNull);
    });

    test('a point that is not an object is no point', () {
      expect(
        Moment.fromJson(momentJson(publicPoint: 'somewhere')).publicPoint,
        isNull,
      );
    });

    test('a missing radius falls back to the error this build knows about', () {
      // An older app against a newer server, or the reverse. A circle of the right size beats a
      // circle of radius zero, which is a dot claiming to be a position.
      final moment = Moment.fromJson(momentJson(publicPoint: {
        'latitude': 23.8145,
        'longitude': 90.4100,
        'publishedAt': '2026-12-13T08:00:00Z',
      }));

      expect(
        moment.publicPoint!.radiusMeters,
        PublishedCoordinate.maxErrorMeters,
      );
    });

    test('the fallback radius is the published error, stated in one place', () {
      // Globe reads the same constant to draw other people's places. Two copies of 1,080 in two
      // features is the drift this moved to `core/` to prevent (D-78).
      expect(
        PublicPoint.fallbackRadiusMeters,
        PublishedCoordinate.maxErrorMeters,
      );
    });

    test('a point is reported even when the Moment is no longer public', () {
      // A place never un-publishes (D-73). The parser does not second-guess the server about it -
      // and the server is tested on exactly this case.
      final moment = Moment.fromJson({
        ...momentJson(publicPoint: {
          'latitude': 23.8145,
          'longitude': 90.4100,
          'radiusMeters': 1080.0,
          'publishedAt': '2026-12-13T08:00:00Z',
        }),
        'visibility': 'onlyMe',
      });

      expect(moment.visibility, MomentVisibility.onlyMe);
      expect(moment.publicPoint, isNotNull);
    });
  });
}
