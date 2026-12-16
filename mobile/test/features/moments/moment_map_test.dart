import 'package:flutter/material.dart';
import 'package:flutter_map/flutter_map.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:moment_path/core/map/map_chrome.dart';
import 'package:moment_path/core/privacy/published_coordinate.dart';
import 'package:moment_path/features/globe/domain/globe_models.dart';
import 'package:moment_path/features/moments/domain/moment.dart';
import 'package:moment_path/features/moments/domain/moment_place.dart';
import 'package:moment_path/features/moments/presentation/moment_map.dart';
import 'package:moment_path/data/local/app_database.dart';

/// Tests for Your Moment on a map.
///
/// **The group that carries the design is "the opposite of Globe".** Globe may not draw a
/// coordinate as a point and this map must: these are the user's own captures shown to the user,
/// and softening them would be a privacy measure protecting someone from themselves. The two maps
/// share a tile layer, a failure tracker and an attribution badge, and disagree about every choice
/// that touches a coordinate - so a test that pins the disagreement is the only thing stopping one
/// of them from drifting into the other as the shared code grows.
void main() {
  var sequence = 0;

  CapturedMoment momentAt({
    required double latitude,
    required double longitude,
    double accuracyMeters = 8,
    MomentMediaKind? mediaKind,
    DateTime? syncedAt,
    String? refusalCode,
    MomentVisibility visibility = MomentVisibility.onlyMe,
    double? publicLatitude,
    double? publicLongitude,
    bool placeNeverPublic = false,
  }) {
    sequence++;

    return CapturedMoment(
      clientMomentId: 'moment-$sequence',
      capturedAt: DateTime(2026, 12, 14, 9, sequence),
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
      publicPublishedAt: publicLatitude == null ? null : DateTime(2026, 12, 13),
      placeNeverPublic: placeNeverPublic,
      createdAt: DateTime(2026, 12, 14, 9, sequence),
    );
  }

  setUp(() => sequence = 0);

  Future<void> pumpMap(
    WidgetTester tester, {
    required List<CapturedPlace> places,
    bool isOffline = false,
    void Function(CapturedPlace place)? onPlaceTapped,
  }) async {
    await tester.pumpWidget(
      MaterialApp(
        home: Scaffold(
          body: SizedBox(
            width: 400,
            height: 600,
            child: MomentMap(
              places: places,
              isOffline: isOffline,
              interactive: false,
              onPlaceTapped: onPlaceTapped,
            ),
          ),
        ),
      ),
    );

    await tester.pump();
  }

  List<CircleMarker<Object>> circlesOf(WidgetTester tester) => [
        for (final layer in tester
            .widgetList<CircleLayer<Object>>(find.byType(CircleLayer<Object>)))
          ...layer.circles,
      ];

  group('the opposite of Globe', () {
    testWidgets('a place is drawn at the fix, not near it', (tester) async {
      final moment = momentAt(latitude: 23.8103, longitude: 90.4125);
      final places = CapturedPlace.group([moment]);

      await pumpMap(tester, places: places);

      // The exact coordinate the phone recorded. On Globe the equivalent assertion is that the
      // response has no field this could come from.
      expect(places.single.position.latitude, moment.latitude);
      expect(places.single.position.longitude, moment.longitude);
    });

    testWidgets('the circle is the fix own accuracy, which varies', (tester) async {
      // Globe's circle is a constant 1,080 m because the uncertainty is manufactured and identical
      // for every place. Here it is measured, so two places with different fixes get different
      // circles - and a wide one tells the user something true about where they were standing.
      final places = CapturedPlace.group([
        momentAt(latitude: 23.8103, longitude: 90.4125, accuracyMeters: 6),
        momentAt(latitude: 23.9000, longitude: 90.4125, accuracyMeters: 65),
      ]);

      await pumpMap(tester, places: places);

      final radii = circlesOf(tester).map((circle) => circle.radius).toList()
        ..sort();

      expect(radii, [6, 65]);
      expect(
        radii,
        isNot(contains(PublicPlace.publishedErrorMeters)),
        reason: 'this map drew the published approximation instead of the real fix',
      );
    });

    testWidgets('the circle is still measured on the ground', (tester) async {
      // The one choice both maps make the same way, for the same reason: an uncertainty drawn in
      // pixels shrinks as you zoom in, which is backwards in either case.
      await pumpMap(
        tester,
        places: CapturedPlace.group([
          momentAt(latitude: 23.8103, longitude: 90.4125),
        ]),
      );

      expect(circlesOf(tester).single.useRadiusInMeter, isTrue);
    });

    testWidgets('offline keeps the Moments and says only the backdrop is missing',
        (tester) async {
      // Globe offline has nothing to show. These Moments are in SQLite on this phone.
      await pumpMap(tester, places: const [], isOffline: true);

      expect(find.byType(FlutterMap), findsNothing);
      expect(find.byType(MapUnavailableOffline), findsOneWidget);
      expect(find.textContaining('safe on this device'), findsOneWidget);
    });
  });

  group('what a pin says', () {
    testWidgets('one Moment is a pin, several are a count', (tester) async {
      await pumpMap(
        tester,
        places: CapturedPlace.group([
          momentAt(latitude: 23.8103, longitude: 90.4125),
          momentAt(latitude: 23.8103, longitude: 90.4125),
          momentAt(latitude: 23.8103, longitude: 90.4125),
        ]),
      );

      // Three captures at one place: the free tier is two media per place and the ceiling is five
      // (D-49), so Moments are clustered at a handful of coordinates by design. Drawn individually
      // they would overlap into something that looks like one pin and cannot be tapped apart.
      expect(find.text('3'), findsOneWidget);
      expect(circlesOf(tester), hasLength(1));
    });

    testWidgets('a Moment still waiting does not look like one that arrived',
        (tester) async {
      // M-08's rule, on the one surface where a user is hunting for a Moment rather than reading a
      // list of them: pending data is never allowed to look delivered.
      final waiting = CapturedPlace.group([
        momentAt(latitude: 23.8103, longitude: 90.4125),
      ]).single;

      final arrived = CapturedPlace.group([
        momentAt(
          latitude: 23.8103,
          longitude: 90.4125,
          syncedAt: DateTime(2026, 12, 14),
        ),
      ]).single;

      expect(waiting.hasUnsynced, isTrue);
      expect(arrived.hasUnsynced, isFalse);

      await pumpMap(tester, places: [waiting]);

      expect(
        find.bySemanticsLabel(RegExp('waiting to upload')),
        findsOneWidget,
      );
    });

    testWidgets('a refused Moment says so rather than saying it is waiting',
        (tester) async {
      await pumpMap(
        tester,
        places: CapturedPlace.group([
          momentAt(
            latitude: 23.8103,
            longitude: 90.4125,
            refusalCode: 'rewarded_ad_required',
          ),
        ]),
      );

      expect(find.bySemanticsLabel(RegExp('not uploaded')), findsOneWidget);
    });

    testWidgets('tapping a pin reports the place', (tester) async {
      final tapped = <CapturedPlace>[];

      await pumpMap(
        tester,
        places: CapturedPlace.group([
          momentAt(latitude: 23.8103, longitude: 90.4125),
          momentAt(latitude: 23.8103, longitude: 90.4125),
        ]),
        onPlaceTapped: tapped.add,
      );

      await tester.tap(find.text('2'));
      await tester.pump();

      expect(tapped.single.count, 2);
    });
  });

  group('drawing nothing, and drawing everything', () {
    testWidgets('no places draws a map and nothing on it', (tester) async {
      // Reached only by a caller that chose to draw an empty map; the panel shows an empty state
      // instead, because a user with no Moments would otherwise be shown the Atlantic.
      await pumpMap(tester, places: const []);

      expect(find.byType(FlutterMap), findsOneWidget);
      expect(circlesOf(tester), isEmpty);
    });

    testWidgets('every place is drawn, with no limit anywhere', (tester) async {
      // A map has no scroll bar, so a limit would leave places off with no way for the user to
      // tell the gap was a limit rather than a year they went nowhere.
      final places = CapturedPlace.group([
        for (var index = 0; index < 60; index++)
          momentAt(latitude: 20 + index * 0.1, longitude: 90.4125),
      ]);

      expect(places, hasLength(60));

      await pumpMap(tester, places: places);

      expect(circlesOf(tester), hasLength(60));
    });

    testWidgets('one place alone opens centred on that place', (tester) async {
      // **Regression, and it has to be asserted on the camera rather than on what is drawn.** The
      // first version fitted the camera to the single coordinate, which is a rectangle of zero size
      // and moves nothing, and set `initialCenter` only when there were no places at all - so a
      // user whose Moments were all at one place opened on the null island and saw an empty
      // Atlantic with no error on it. In a test with a fixed 400x600 box the markers are on screen
      // anyway, so a test that looked for them passed in both states and guarded nothing.
      final moment =
          momentAt(latitude: 23.8103, longitude: 90.4125, mediaKind: MomentMediaKind.photo);

      await pumpMap(tester, places: CapturedPlace.group([moment]));

      final options = tester.widget<FlutterMap>(find.byType(FlutterMap)).options;

      expect(options.initialCenter.latitude, moment.latitude);
      expect(options.initialCenter.longitude, moment.longitude);
      expect(find.byIcon(Icons.photo_camera_outlined), findsOneWidget);
    });

    testWidgets('several places open on a view holding all of them', (tester) async {
      final places = CapturedPlace.group([
        momentAt(latitude: 23.0, longitude: 90.0),
        momentAt(latitude: 24.0, longitude: 91.0),
      ]);

      await pumpMap(tester, places: places);

      expect(
        tester.widget<FlutterMap>(find.byType(FlutterMap)).options.initialCameraFit,
        isNotNull,
      );
    });

    testWidgets('the attribution is on the map here too', (tester) async {
      await pumpMap(
        tester,
        places: CapturedPlace.group([
          momentAt(latitude: 23.8103, longitude: 90.4125),
        ]),
      );

      expect(find.byType(MapAttributionBadge), findsOneWidget);
    });
  });

  /// Tests for the two circles (I-39, D-78).
  ///
  /// **This is the part of the product that explains A-02 as a picture rather than as a sentence.**
  /// The small circle is where the user was; the large one, up to a kilometre away, is where
  /// strangers are told they were. At street zoom the two do not even overlap, so a user can see
  /// that the approximation is an approximation rather than a rounding - and the line between them
  /// is what makes the pairing legible once two places are within a kilometre of each other, which
  /// is the scale this whole feature operates at.
  group('what Globe published, drawn', () {
    List<Polyline<Object>> linesOf(WidgetTester tester) => [
          for (final layer in tester
              .widgetList<PolylineLayer<Object>>(find.byType(PolylineLayer<Object>)))
            ...layer.polylines,
        ];

    testWidgets('a published point is a second circle, at the published radius', (tester) async {
      final places = CapturedPlace.group([
        momentAt(
          latitude: 23.8100,
          longitude: 90.4100,
          accuracyMeters: 8,
          visibility: MomentVisibility.public,
          publicLatitude: 23.8145,
          publicLongitude: 90.4100,
        ),
      ]);

      await pumpMap(tester, places: places);

      final radii = circlesOf(tester).map((circle) => circle.radius).toList()..sort();

      // The fix's own accuracy and the published error, both on the ground, both to scale.
      expect(radii, [8, PublishedCoordinate.maxErrorMeters]);
      expect(
        circlesOf(tester).every((circle) => circle.useRadiusInMeter),
        isTrue,
      );
    });

    testWidgets('the published circle sits where Globe put it, not on the place', (tester) async {
      final places = CapturedPlace.group([
        momentAt(
          latitude: 23.8100,
          longitude: 90.4100,
          visibility: MomentVisibility.public,
          publicLatitude: 23.8145,
          publicLongitude: 90.4100,
        ),
      ]);

      await pumpMap(tester, places: places);

      final published = circlesOf(tester).firstWhere(
        (circle) => circle.radius == PublishedCoordinate.maxErrorMeters,
      );

      // **If this ever drew on the place itself, the map would be claiming Globe shows the truth.**
      expect(published.point.latitude, 23.8145);
      expect(published.point.latitude, isNot(places.single.position.latitude));
    });

    testWidgets('a line joins the place to what was published about it', (tester) async {
      await pumpMap(
        tester,
        places: CapturedPlace.group([
          momentAt(
            latitude: 23.8100,
            longitude: 90.4100,
            visibility: MomentVisibility.public,
            publicLatitude: 23.8145,
            publicLongitude: 90.4100,
          ),
        ]),
      );

      final line = linesOf(tester).single;

      expect(line.points.first.latitude, 23.8100);
      expect(line.points.last.latitude, 23.8145);
    });

    testWidgets('a place with no published point draws one circle and no line', (tester) async {
      await pumpMap(
        tester,
        places: CapturedPlace.group([
          momentAt(latitude: 23.81, longitude: 90.41),
        ]),
      );

      expect(circlesOf(tester), hasLength(1));
      expect(linesOf(tester), isEmpty);
    });

    testWidgets('the camera opens on both, not just the place', (tester) async {
      // A kilometre is far enough that a camera fitted to the places alone would open with half the
      // explanation off the edge of the screen.
      final places = CapturedPlace.group([
        momentAt(
          latitude: 23.8100,
          longitude: 90.4100,
          visibility: MomentVisibility.public,
          publicLatitude: 23.8190,
          publicLongitude: 90.4100,
        ),
      ]);

      await pumpMap(tester, places: places);

      // Two coordinates to cover, so a fit rather than a centre - which is the branch that would
      // have been skipped if the published point had been left out of the reckoning.
      expect(
        tester.widget<FlutterMap>(find.byType(FlutterMap)).options.initialCameraFit,
        isNotNull,
      );
    });

    testWidgets('a place private again still shows what Globe kept', (tester) async {
      // D-73 at the surface: the point stands whatever the Moment's visibility became afterwards.
      await pumpMap(
        tester,
        places: CapturedPlace.group([
          momentAt(
            latitude: 23.8100,
            longitude: 90.4100,
            visibility: MomentVisibility.onlyMe,
            publicLatitude: 23.8145,
            publicLongitude: 90.4100,
          ),
        ]),
      );

      expect(
        circlesOf(tester).where(
          (circle) => circle.radius == PublishedCoordinate.maxErrorMeters,
        ),
        hasLength(1),
      );
    });
  });
}
