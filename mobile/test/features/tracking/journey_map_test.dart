import 'package:flutter/material.dart';
import 'package:flutter_map/flutter_map.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:moment_path/features/tracking/domain/journey_route.dart';
import 'package:moment_path/core/network/api_failure.dart';
import 'package:moment_path/features/tracking/presentation/journey_map.dart';
import 'package:moment_path/core/map/map_chrome.dart';
import 'package:moment_path/core/map/map_tiles.dart';

/// Tests for drawing a journey.
///
/// The central assertion is P-08 at the rendering layer: a gap is never bridged. The server
/// decides where a journey breaks, and these tests exist because the mistake that would undo that
/// is an easy and tempting one - flattening the segments into a single point list, which draws a
/// tidier line and asserts a route nobody recorded.
void main() {
  Map<String, dynamic> pointJson(double lat, double lon, String at) => {
        'at': at,
        'lat': lat,
        'lon': lon,
        'acc': 8.0,
      };

  Map<String, dynamic> segmentJson({
    required int index,
    required List<Map<String, dynamic>> points,
    String startedAt = '2026-12-01T09:00:00Z',
    String endedAt = '2026-12-01T09:10:00Z',
  }) => {
        'index': index,
        'startedAt': startedAt,
        'endedAt': endedAt,
        'distanceMeters': 100.0,
        'pointCount': points.length,
        'points': points,
      };

  JourneyRoute route({
    required List<Map<String, dynamic>> segments,
    String state = 'completed',
    String id = 'journey-1',
  }) =>
      JourneyRoute.fromJson({
        'clientJourneyId': id,
        'state': state,
        'profileName': 'balanced',
        'startedAt': '2026-12-01T09:00:00Z',
        'endedAt': '2026-12-01T10:00:00Z',
        'segments': segments,
        'gaps': const [],
        'statistics': const {},
      });

  /// A journey broken into two stretches by a gap.
  JourneyRoute twoSegmentRoute({String id = 'journey-1'}) => route(
        id: id,
        segments: [
          segmentJson(index: 0, points: [
            pointJson(23.8103, 90.4125, '2026-12-01T09:00:00Z'),
            pointJson(23.8104, 90.4125, '2026-12-01T09:00:10Z'),
          ]),
          segmentJson(index: 1, points: [
            pointJson(23.8200, 90.4125, '2026-12-01T09:10:00Z'),
            pointJson(23.8201, 90.4125, '2026-12-01T09:10:10Z'),
          ]),
        ],
      );

  Future<void> pumpMap(
    WidgetTester tester, {
    required List<JourneyLine> lines,
    JourneyLineMode mode = JourneyLineMode.perJourney,
  }) async {
    await tester.pumpWidget(
      MaterialApp(
        home: Scaffold(
          body: SizedBox(
            width: 400,
            height: 400,
            child: JourneyMap(lines: lines, mode: mode, interactive: false),
          ),
        ),
      ),
    );

    // Tiles are never fetched in a test, so settling is not possible; one pump is enough for the
    // layers to be built, which is what is being asserted.
    await tester.pump();
  }

  List<Polyline> polylinesOf(WidgetTester tester) {
    final layers = tester
        .widgetList<PolylineLayer>(find.byType(PolylineLayer))
        .toList();

    return [for (final layer in layers) ...layer.polylines];
  }

  group('gaps are never bridged', () {
    testWidgets('each segment becomes its own polyline', (tester) async {
      await pumpMap(tester, lines: [
        JourneyLine(route: twoSegmentRoute(), colour: Colors.blue),
      ]);

      final polylines = polylinesOf(tester);

      expect(polylines, hasLength(2));
      expect(polylines[0].points, hasLength(2));
      expect(polylines[1].points, hasLength(2));
    });

    testWidgets('no polyline contains points from two segments', (tester) async {
      // The assertion that actually forbids the mistake. Flattening the segments would produce
      // one polyline of four points, with a line drawn straight across the gap.
      await pumpMap(tester, lines: [
        JourneyLine(route: twoSegmentRoute(), colour: Colors.blue),
      ]);

      for (final polyline in polylinesOf(tester)) {
        final latitudes = polyline.points.map((point) => point.latitude);

        final touchesFirst = latitudes.any((latitude) => latitude < 23.815);
        final touchesSecond = latitudes.any((latitude) => latitude > 23.815);

        expect(
          touchesFirst && touchesSecond,
          isFalse,
          reason: 'a polyline spanned the gap between two segments',
        );
      }
    });

    testWidgets('a journey with one stretch draws one line', (tester) async {
      await pumpMap(tester, lines: [
        JourneyLine(
          route: route(segments: [
            segmentJson(index: 0, points: [
              pointJson(23.8103, 90.4125, '2026-12-01T09:00:00Z'),
              pointJson(23.8104, 90.4125, '2026-12-01T09:00:10Z'),
              pointJson(23.8105, 90.4125, '2026-12-01T09:00:20Z'),
            ]),
          ]),
          colour: Colors.blue,
        ),
      ]);

      final polylines = polylinesOf(tester);

      expect(polylines, hasLength(1));
      expect(polylines.single.points, hasLength(3));
    });

    testWidgets('a single-point segment draws no line', (tester) async {
      // There is no line between one position and itself. It is shown as a marker instead, so
      // the position is still visible without inventing a path.
      await pumpMap(tester, lines: [
        JourneyLine(
          route: route(segments: [
            segmentJson(index: 0, points: [
              pointJson(23.8103, 90.4125, '2026-12-01T09:00:00Z'),
            ]),
          ]),
          colour: Colors.blue,
        ),
      ]);

      expect(polylinesOf(tester), isEmpty);
      expect(find.byType(MarkerLayer), findsWidgets);
    });

    testWidgets('three stretches draw three lines', (tester) async {
      await pumpMap(tester, lines: [
        JourneyLine(
          route: route(segments: [
            segmentJson(index: 0, points: [
              pointJson(23.8103, 90.4125, '2026-12-01T09:00:00Z'),
              pointJson(23.8104, 90.4125, '2026-12-01T09:00:10Z'),
            ]),
            segmentJson(index: 1, points: [
              pointJson(23.8200, 90.4125, '2026-12-01T09:10:00Z'),
              pointJson(23.8201, 90.4125, '2026-12-01T09:10:10Z'),
            ]),
            segmentJson(index: 2, points: [
              pointJson(23.8300, 90.4125, '2026-12-01T09:20:00Z'),
              pointJson(23.8301, 90.4125, '2026-12-01T09:20:10Z'),
            ]),
          ]),
          colour: Colors.blue,
        ),
      ]);

      expect(polylinesOf(tester), hasLength(3));
    });
  });

  group('drawing several journeys', () {
    testWidgets('each journey keeps its own colour', (tester) async {
      await pumpMap(tester, lines: [
        JourneyLine(route: twoSegmentRoute(id: 'a'), colour: Colors.red),
        JourneyLine(route: twoSegmentRoute(id: 'b'), colour: Colors.green),
      ]);

      final colours = polylinesOf(tester).map((line) => line.color).toSet();

      expect(colours, containsAll([Colors.red, Colors.green]));
      expect(polylinesOf(tester), hasLength(4));
    });

    testWidgets('single line mode draws everything in one colour', (tester) async {
      // "Single Line mode" from the approved specification. The segments still stay separate:
      // one colour is a presentation choice, and bridging a gap would not be.
      await pumpMap(
        tester,
        mode: JourneyLineMode.singleLine,
        lines: [
          JourneyLine(route: twoSegmentRoute(id: 'a'), colour: Colors.red),
          JourneyLine(route: twoSegmentRoute(id: 'b'), colour: Colors.green),
        ],
      );

      final polylines = polylinesOf(tester);
      final colours = polylines.map((line) => line.color).toSet();

      expect(colours, hasLength(1));
      expect(colours.single, JourneyPalette.single);
      expect(polylines, hasLength(4));
    });

    testWidgets('the palette cycles rather than running out', (tester) async {
      final colours = [
        for (var i = 0; i < JourneyPalette.colours.length * 2 + 3; i++)
          JourneyPalette.forIndex(i),
      ];

      expect(colours, hasLength(JourneyPalette.colours.length * 2 + 3));
      expect(colours.first, JourneyPalette.colours.first);
      expect(
        JourneyPalette.forIndex(JourneyPalette.colours.length),
        JourneyPalette.colours.first,
      );
    });

    testWidgets('the palette has no duplicate colours', (tester) async {
      // Two journeys sharing a colour on the same map defeats the purpose of per-journey
      // colouring, so the palette itself must be distinct.
      expect(
        JourneyPalette.colours.toSet(),
        hasLength(JourneyPalette.colours.length),
      );
    });
  });

  group('markers', () {
    testWidgets('a completed journey is marked at both ends', (tester) async {
      await pumpMap(tester, lines: [
        JourneyLine(route: twoSegmentRoute(), colour: Colors.blue),
      ]);

      expect(find.byIcon(Icons.play_arrow_rounded), findsOneWidget);
      expect(find.byIcon(Icons.stop_rounded), findsOneWidget);
    });

    testWidgets('a journey still recording has no end marker', (tester) async {
      // It has not ended. Marking its latest fix as an end is a small lie a glance would absorb.
      await pumpMap(tester, lines: [
        JourneyLine(
          route: route(
            state: 'recording',
            segments: [
              segmentJson(index: 0, points: [
                pointJson(23.8103, 90.4125, '2026-12-01T09:00:00Z'),
                pointJson(23.8104, 90.4125, '2026-12-01T09:00:10Z'),
              ]),
            ],
          ),
          colour: Colors.blue,
        ),
      ]);

      expect(find.byIcon(Icons.play_arrow_rounded), findsOneWidget);
      expect(find.byIcon(Icons.stop_rounded), findsNothing);
    });

    testWidgets('a journey with no geometry draws nothing and does not throw',
        (tester) async {
      await pumpMap(tester, lines: [
        JourneyLine(route: route(segments: const []), colour: Colors.blue),
      ]);

      expect(polylinesOf(tester), isEmpty);
      expect(tester.takeException(), isNull);
    });

    testWidgets('no lines at all is handled without throwing', (tester) async {
      await pumpMap(tester, lines: const []);

      expect(polylinesOf(tester), isEmpty);
      expect(tester.takeException(), isNull);
    });
  });

  group('offline', () {
    testWidgets('no map is drawn at all when offline', (tester) async {
      // Tiles come from the network and nothing is cached, so with no connection there is no map
      // to draw - only a grid of grey holes with a route floating on it, which reads as a broken
      // screen rather than an absent one.
      await tester.pumpWidget(
        const MaterialApp(
          home: Scaffold(
            body: SizedBox(
              width: 400,
              height: 400,
              child: JourneyMap(lines: [], isOffline: true),
            ),
          ),
        ),
      );

      await tester.pump();

      expect(find.byType(FlutterMap), findsNothing);
      expect(find.byType(TileLayer), findsNothing);
    });

    testWidgets('says the map needs the internet and the journeys are safe',
        (tester) async {
      // Two different facts, and a user who sees a missing map will assume the worse one.
      await tester.pumpWidget(
        const MaterialApp(
          home: Scaffold(
            body: SizedBox(
              width: 400,
              height: 600,
              child: JourneyMap(lines: [], isOffline: true),
            ),
          ),
        ),
      );

      await tester.pump();

      expect(
        find.text('The map needs an internet connection'),
        findsOneWidget,
      );
      expect(find.textContaining('not stored on this device'), findsOneWidget);
      expect(find.textContaining('journeys are safe'), findsOneWidget);
    });

    testWidgets('a network failure is recognised as offline', (tester) async {
      expect(
        isOfflineFailure(const ApiFailure(
          kind: ApiFailureKind.network,
          code: 'client_network_unreachable',
          message: 'no route',
        )),
        isTrue,
      );

      expect(
        isOfflineFailure(const ApiFailure(
          kind: ApiFailureKind.timeout,
          code: 'timeout',
          message: 'timed out',
        )),
        isTrue,
      );
    });

    testWidgets('a server failure is not mistaken for being offline',
        (tester) async {
      // A 500 is not a connectivity problem, and telling the user to check their network would
      // send them looking in the wrong place.
      expect(
        isOfflineFailure(const ApiFailure(
          kind: ApiFailureKind.server,
          code: 'server_error',
          message: 'boom',
        )),
        isFalse,
      );

      expect(isOfflineFailure(StateError('something else')), isFalse);
      expect(isOfflineFailure(null), isFalse);
    });
  });

  group('tile failure threshold', () {
    final now = DateTime(2026, 12, 2, 12);

    List<DateTime> failuresAgo(List<int> secondsAgo) =>
        [for (final s in secondsAgo) now.subtract(Duration(seconds: s))];

    testWidgets('one failure is not worth mentioning', (tester) async {
      // A dropped packet while panning. Surfacing it would make a working map feel broken.
      expect(
        JourneyMap.isTileFailureRunSignificant(failuresAgo([1]), now: now),
        isFalse,
      );
    });

    testWidgets('below the threshold stays quiet', (tester) async {
      expect(
        JourneyMap.isTileFailureRunSignificant(failuresAgo([1, 2, 3]), now: now),
        isFalse,
      );
    });

    testWidgets('a run at the threshold is reported', (tester) async {
      expect(
        JourneyMap.isTileFailureRunSignificant(
          failuresAgo([1, 2, 3, 4]),
          now: now,
        ),
        isTrue,
      );
    });

    testWidgets('failures outside the window do not count', (tester) async {
      // Four failures spread over an afternoon is a map that works. Four in fifteen seconds is not.
      expect(
        JourneyMap.isTileFailureRunSignificant(
          failuresAgo([20, 400, 3000, 9000]),
          now: now,
        ),
        isFalse,
      );
    });

    testWidgets('old failures do not top up a recent run', (tester) async {
      expect(
        JourneyMap.isTileFailureRunSignificant(
          failuresAgo([1, 2, 600, 900]),
          now: now,
        ),
        isFalse,
      );
    });

    testWidgets('no failures is quiet', (tester) async {
      expect(
        JourneyMap.isTileFailureRunSignificant(const [], now: now),
        isFalse,
      );
    });
  });

  group('tiles', () {
    testWidgets('the configured source is OpenStreetMap raster, single host',
        (tester) async {
      // The provider and format are what was asked for. The single host rather than the `{s}.`
      // form is deliberate: flutter_map warns that subdomain support "may become slow or be
      // removed in future", and dropping it serves the same tiles from the same provider.
      expect(
        MapTileSource.current.urlTemplate,
        'https://tile.openstreetmap.org/{z}/{x}/{y}.png',
      );
      expect(MapTileSource.current.subdomains, isEmpty);
    });

    testWidgets('the specified subdomain form is retained and reversible',
        (tester) async {
      expect(
        MapTileSource.openStreetMapRasterSubdomains.urlTemplate,
        'https://{s}.tile.openstreetmap.org/{z}/{x}/{y}.png',
      );
      expect(
        MapTileSource.openStreetMapRasterSubdomains.subdomains,
        ['a', 'b', 'c'],
      );
    });

    testWidgets('the tile layer identifies the app, not the user', (tester) async {
      // The tile policy requires a genuine app-identifying User-Agent rather than a library
      // default. It must never carry anything about who is using the app.
      expect(
        MapTileSource.userAgentPackageName,
        'com.softechlimited.moment_path_app',
      );
    });

    testWidgets('the source is still marked unfit for release', (tester) async {
      // tile.openstreetmap.org is free but its usage policy does not permit an app to rely on it
      // in production. Until the release source is chosen this stays false and the screen says so.
      expect(MapTileSource.current.isProductionReady, isFalse);
    });
  });

  group('attribution', () {
    testWidgets('the tile provider is credited on every map', (tester) async {
      // Required by the OpenStreetMap data licence, and rendered by the map itself so it cannot
      // be left off one screen.
      await pumpMap(tester, lines: [
        JourneyLine(route: twoSegmentRoute(), colour: Colors.blue),
      ]);

      expect(find.textContaining('OpenStreetMap'), findsOneWidget);
    });
  });
}
