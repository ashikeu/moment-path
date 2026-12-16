import 'package:flutter_test/flutter_test.dart';
import 'package:moment_path/core/privacy/published_coordinate.dart';
import 'package:moment_path/data/local/app_database.dart';
import 'package:moment_path/features/moments/domain/moment.dart';
import 'package:moment_path/features/moments/domain/published_disclosure.dart';

/// Tests for where one Moment stands with Globe.
///
/// **The interesting assertions are the two that cross** - a Moment that is public with no point,
/// and a Moment that is private with one. Both are states a reader would call impossible and both
/// are ordinary: the first is a capture the server has not answered about yet, and the second is a
/// place that published once and never un-published (D-73). Collapsing either into "is it public"
/// is how a screen comes to tell its owner something false about their own data.
void main() {
  /// Degrees of latitude per metre, near enough for a fixture.
  const double metre = 1 / 111320;
  const double latitude = 23.8103;
  const double longitude = 90.4125;

  CapturedMoment moment({
    MomentVisibility visibility = MomentVisibility.onlyMe,
    double? publicLatitude,
    double? publicLongitude,
    DateTime? publicPublishedAt,
  }) =>
      CapturedMoment(
        clientMomentId: 'm-1',
        capturedAt: DateTime.utc(2026, 12, 14, 9),
        latitude: latitude,
        longitude: longitude,
        accuracyMeters: 8,
        isMocked: false,
        visibility: visibility,
        textGraphemeLength: 0,
        isQueued: false,
        syncedAt: DateTime.utc(2026, 12, 14, 9, 1),
        publicLatitude: publicLatitude,
        publicLongitude: publicLongitude,
        publicPublishedAt: publicPublishedAt,
        createdAt: DateTime.utc(2026, 12, 14, 9),
      );

  group('the four states', () {
    test('private and never published is the ordinary one', () {
      expect(
        PublishedDisclosure.of(moment()),
        PublishedDisclosure.neverPublished,
      );
    });

    test('public with no point is waiting to be told, not unpublished', () {
      // A Moment captured offline, or one from before the server reported the field. The device
      // cannot compute the point, so silence here is ignorance rather than absence.
      expect(
        PublishedDisclosure.of(moment(visibility: MomentVisibility.public)),
        PublishedDisclosure.publicAwaitingPoint,
      );
    });

    test('public with a point is the useful case', () {
      expect(
        PublishedDisclosure.of(
          moment(
            visibility: MomentVisibility.public,
            publicLatitude: latitude + 500 * metre,
            publicLongitude: longitude,
          ),
        ),
        PublishedDisclosure.published,
      );
    });

    test('private with a point is a place that did not un-publish', () {
      // The state a user is most likely to be wrong about, and the reason this is four states
      // rather than a boolean.
      expect(
        PublishedDisclosure.of(
          moment(
            publicLatitude: latitude + 500 * metre,
            publicLongitude: longitude,
          ),
        ),
        PublishedDisclosure.publishedButPrivate,
      );
    });

    test('Earth Mates is not public, whatever else it is', () {
      // Globe publishes nothing for it (D-74), so a place shared with Earth Mates alone has no
      // point and is not waiting for one.
      expect(
        PublishedDisclosure.of(moment(visibility: MomentVisibility.earthMate)),
        PublishedDisclosure.neverPublished,
      );
    });

    test('half a point is no point', () {
      // Defensive, and cheap: the two columns are written together and a row with one of them is a
      // row no code path produces. Reading it as "published" would print a distance to nowhere.
      expect(
        PublishedDisclosure.of(
          moment(
            visibility: MomentVisibility.public,
            publicLatitude: latitude + 500 * metre,
          ),
        ),
        PublishedDisclosure.publicAwaitingPoint,
      );
    });
  });

  group('how far away it is', () {
    test('the distance is measured to the published point, not guessed', () {
      final offset = PublishedDisclosure.offsetMeters(
        moment(
          visibility: MomentVisibility.public,
          publicLatitude: latitude + 500 * metre,
          publicLongitude: longitude,
        ),
      );

      expect(offset, closeTo(500, 1));
    });

    test('a point with no offset at all measures zero rather than nothing', () {
      // The projector can land a point on the capture - a disc includes its centre - and "0 m" is
      // the honest answer, where null would mean "not published".
      final offset = PublishedDisclosure.offsetMeters(
        moment(
          visibility: MomentVisibility.public,
          publicLatitude: latitude,
          publicLongitude: longitude,
        ),
      );

      expect(offset, closeTo(0, 0.001));
    });

    test('nothing published measures nothing', () {
      expect(PublishedDisclosure.offsetMeters(moment()), isNull);
    });

    test('the offset the server can produce stays inside the published bound', () {
      // Not a test of this function so much as of the number it will be shown beside: a figure
      // larger than the circle drawn around it would say the circle is wrong.
      final offset = PublishedDisclosure.offsetMeters(
        moment(
          visibility: MomentVisibility.public,
          publicLatitude: latitude + 1000 * metre,
          publicLongitude: longitude,
        ),
      );

      expect(offset, lessThan(PublishedCoordinate.maxErrorMeters));
    });
  });

  group('the question the dialog asks', () {
    test('a place with no point would be published for the first time', () {
      expect(
        PublishedDisclosure.wouldPublishForTheFirstTime(moment()),
        isTrue,
      );
    });

    test('a place that has published would not', () {
      // **The asymmetry is the whole decision.** The second public Moment at a place discloses
      // nothing the first did not, so there is nothing to ask about.
      expect(
        PublishedDisclosure.wouldPublishForTheFirstTime(
          moment(
            publicLatitude: latitude + 500 * metre,
            publicLongitude: longitude,
          ),
        ),
        isFalse,
      );
    });

    test('it is asked of the point and not of the visibility', () {
      // A Moment already public with no point has nothing to confirm - it is published - and one
      // that is private with a point has nothing to confirm either. Both fall out of asking about
      // the point, and neither would if the question were "is it public".
      expect(
        PublishedDisclosure.wouldPublishForTheFirstTime(
          moment(visibility: MomentVisibility.public),
        ),
        isTrue,
      );

      expect(
        PublishedDisclosure.wouldPublishForTheFirstTime(
          moment(
            visibility: MomentVisibility.public,
            publicLatitude: latitude + 500 * metre,
            publicLongitude: longitude,
          ),
        ),
        isFalse,
      );
    });
  });
}
