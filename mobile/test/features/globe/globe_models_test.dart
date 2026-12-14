import 'package:flutter_test/flutter_test.dart';
import 'package:moment_path/features/globe/domain/globe_models.dart';

/// Tests for the public contract as the app reads it.
///
/// **The group worth reading is "Moments at one point are one place."** That grouping is D-72
/// rendered: the server guarantees every Moment at a place shares one published coordinate, so a
/// list of Moments is really a list of places. Drawn Moment by Moment, forty Moments at a café
/// would be forty identical circles stacked exactly on top of each other - a map that looks like
/// one Moment and cannot be tapped apart.
///
/// The parsing group exists for the same reason the journey contract's does: a newer server must
/// not be able to break an older build's map. Every read here tolerates what it did not expect.
void main() {
  Map<String, dynamic> momentJson({
    String id = 'moment-1',
    String capturedAt = '2026-12-14T09:00:00Z',
    double latitude = 23.8,
    double longitude = 90.4,
    String? text = 'a caption',
    bool hasMedia = false,
    String? mediaKind,
  }) =>
      {
        'id': id,
        'capturedAt': capturedAt,
        'latitude': latitude,
        'longitude': longitude,
        'text': ?text,
        'hasMedia': hasMedia,
        'mediaKind': ?mediaKind,
      };

  group('reading a public Moment', () {
    test('a photograph is reported without any way to fetch it', () {
      // The file is safe to serve, but a public media surface needs a way to report what it shows
      // (I-14). So the contract says one exists and offers no route to it.
      final moment = PublicMoment.fromJson(
        momentJson(hasMedia: true, mediaKind: 'photo'),
      );

      expect(moment.hasMedia, isTrue);
      expect(moment.mediaKind, PublicMediaKind.photo);
    });

    test('a media kind the app has never heard of reads as a photograph', () {
      // A newer server adding a third kind must not blank the map on an older build.
      final moment = PublicMoment.fromJson(
        momentJson(hasMedia: true, mediaKind: 'hologram'),
      );

      expect(moment.mediaKind, PublicMediaKind.photo);
    });

    test('hasMedia false means no kind, whatever the kind field says', () {
      // The two fields can only disagree if something upstream is wrong, and the safe reading is
      // the one that does not claim a file exists.
      final moment = PublicMoment.fromJson(
        momentJson(hasMedia: false, mediaKind: 'video'),
      );

      expect(moment.hasMedia, isFalse);
      expect(moment.mediaKind, isNull);
    });

    test('a coordinate that is not a number does not throw', () {
      final moment = PublicMoment.fromJson({
        'id': 'moment-1',
        'capturedAt': 'not a date',
        'latitude': 'north a bit',
        'longitude': null,
        'hasMedia': 'yes',
      });

      expect(moment.position.latitude, 0);
      expect(moment.hasMedia, isFalse);
    });

    test('an empty caption is absent rather than empty', () {
      // So a sheet shows nothing instead of a blank line pretending to be a caption.
      expect(PublicMoment.fromJson(momentJson(text: '')).text, isNull);
    });
  });

  group('Moments at one point are one place', () {
    test('three Moments at one published point are one place', () {
      final places = PublicPlace.group([
        PublicMoment.fromJson(momentJson(id: 'a', capturedAt: '2026-12-14T09:00:00Z')),
        PublicMoment.fromJson(momentJson(id: 'b', capturedAt: '2026-12-14T10:00:00Z')),
        PublicMoment.fromJson(momentJson(id: 'c', capturedAt: '2026-12-14T11:00:00Z')),
      ]);

      expect(places, hasLength(1));
      expect(places.single.count, 3);
    });

    test('a place lists its Moments newest first', () {
      final places = PublicPlace.group([
        PublicMoment.fromJson(momentJson(id: 'old', capturedAt: '2026-12-14T09:00:00Z')),
        PublicMoment.fromJson(momentJson(id: 'new', capturedAt: '2026-12-14T11:00:00Z')),
        PublicMoment.fromJson(momentJson(id: 'mid', capturedAt: '2026-12-14T10:00:00Z')),
      ]);

      expect(
        places.single.moments.map((moment) => moment.id),
        ['new', 'mid', 'old'],
      );
    });

    test('two points a published step apart are two places', () {
      // 0.001 degrees is the smallest difference two published coordinates can have, so it is the
      // smallest difference that must not be collapsed.
      final places = PublicPlace.group([
        PublicMoment.fromJson(momentJson(id: 'a', latitude: 23.800)),
        PublicMoment.fromJson(momentJson(id: 'b', latitude: 23.801)),
      ]);

      expect(places, hasLength(2));
    });

    test('places come back newest first', () {
      final places = PublicPlace.group([
        PublicMoment.fromJson(
          momentJson(id: 'quiet', latitude: 23.700, capturedAt: '2026-12-14T08:00:00Z'),
        ),
        PublicMoment.fromJson(
          momentJson(id: 'recent', latitude: 23.900, capturedAt: '2026-12-14T12:00:00Z'),
        ),
      ]);

      expect(places.first.moments.single.id, 'recent');
    });

    test('a place knows whether anything there has a file', () {
      final places = PublicPlace.group([
        PublicMoment.fromJson(momentJson(id: 'a')),
        PublicMoment.fromJson(momentJson(id: 'b', hasMedia: true, mediaKind: 'video')),
      ]);

      expect(places.single.hasMedia, isTrue);
    });

    test('nothing to group is no places rather than one empty one', () {
      expect(PublicPlace.group(const []), isEmpty);
    });
  });

  group('reading clusters', () {
    Map<String, dynamic> clusterJson(int count) => {
          'latitude': 23.8,
          'longitude': 90.4,
          'count': count,
          'cell': {
            'x': 10,
            'y': 20,
            'south': 23.0,
            'north': 24.0,
            'west': 90.0,
            'east': 91.0,
          },
        };

    test('the total is what the app decides on', () {
      final clusters = GlobeClusters.fromJson({
        'zoom': 6,
        'clusters': [clusterJson(40), clusterJson(2), clusterJson(500)],
      });

      expect(clusters.totalCount, 542);
    });

    test('a cluster carries the rectangle its count covers', () {
      final clusters = GlobeClusters.fromJson({
        'zoom': 6,
        'clusters': [clusterJson(7)],
      });

      final cell = clusters.clusters.single.cell;

      expect(cell.x, 10);
      expect(cell.y, 20);
      expect(cell.area.south, 23.0);
      expect(cell.area.east, 91.0);
    });

    test('a malformed response is an empty view rather than a crash', () {
      final clusters = GlobeClusters.fromJson({'zoom': 'six', 'clusters': 'none'});

      expect(clusters.clusters, isEmpty);
      expect(clusters.totalCount, 0);
    });

    test('a cluster with no cell still parses, at the origin', () {
      // Tolerant like everything else here: a cell that cannot be read gives a rectangle of
      // nothing, which draws nothing, rather than taking the map down.
      final clusters = GlobeClusters.fromJson({
        'zoom': 1,
        'clusters': [
          {'latitude': 1.0, 'longitude': 2.0, 'count': 3},
        ],
      });

      expect(clusters.clusters.single.count, 3);
      expect(clusters.clusters.single.cell.area.isDrawable, isFalse);
    });
  });

  group('reading a Moment response', () {
    test('truncated is read, because the app acts on it', () {
      expect(
        GlobeMoments.fromJson({'moments': const [], 'truncated': true}).truncated,
        isTrue,
      );
    });

    test('a missing truncated flag is not treated as truncated', () {
      expect(GlobeMoments.fromJson(const {}).truncated, isFalse);
    });

    test('entries that are not objects are skipped rather than failing the response', () {
      final moments = GlobeMoments.fromJson({
        'moments': ['not an object', momentJson(), 42],
        'truncated': false,
      });

      expect(moments.moments, hasLength(1));
    });
  });
}
