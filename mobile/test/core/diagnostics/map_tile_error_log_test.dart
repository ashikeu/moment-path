import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:moment_path/app/config/app_config.dart';
import 'package:moment_path/core/diagnostics/map_tile_error_log.dart';

/// Tests for the map tile error taxonomy and its log.
///
/// The taxonomy exists so that a tile failure can be acted on rather than merely noticed, so the
/// tests are mostly about the distinctions being preserved: a rate limit must not read as a dead
/// socket, and a 403 must not offer a retry that cannot work. Two of the codes are the signal that
/// the development tile source has stopped being acceptable (I-10), which is why they are
/// classified separately rather than lumped together.
void main() {
  group('classifying by status code', () {
    test('403 is forbidden', () {
      expect(
        MapTileErrorKind.classify(statusCode: 403),
        MapTileErrorKind.forbidden,
      );
    });

    test('404 and 410 are not found', () {
      expect(
        MapTileErrorKind.classify(statusCode: 404),
        MapTileErrorKind.notFound,
      );
      expect(
        MapTileErrorKind.classify(statusCode: 410),
        MapTileErrorKind.notFound,
      );
    });

    test('429 is a rate limit, which is the one that matters for I-10', () {
      // The tile server refusing our volume is the signal that the free development source has
      // stopped being acceptable. It must be distinguishable at a glance.
      expect(
        MapTileErrorKind.classify(statusCode: 429),
        MapTileErrorKind.rateLimited,
      );
    });

    test('5xx is a server error', () {
      for (final status in [500, 502, 503, 599]) {
        expect(
          MapTileErrorKind.classify(statusCode: status),
          MapTileErrorKind.serverError,
          reason: '$status should be a server error',
        );
      }
    });

    test('an unmapped status is unknown rather than guessed at', () {
      expect(
        MapTileErrorKind.classify(statusCode: 418),
        MapTileErrorKind.unknown,
      );
    });

    test('the status wins over the exception text', () {
      // A 429 arrives as an ordinary HTTP response, and whatever exception wraps it may mention
      // sockets or connections. The status is the more specific signal, so it is checked first.
      expect(
        MapTileErrorKind.classify(
          statusCode: 429,
          error: Exception('SocketException: connection reset'),
        ),
        MapTileErrorKind.rateLimited,
      );
    });
  });

  group('classifying by exception when there is no status', () {
    test('a socket failure is a network failure', () {
      expect(
        MapTileErrorKind.classify(
          error: Exception('SocketException: Failed host lookup'),
        ),
        MapTileErrorKind.network,
      );
    });

    test('a timeout is a timeout, not a network failure', () {
      // Different fix: a timeout may clear on its own, a dead network will not.
      expect(
        MapTileErrorKind.classify(error: Exception('Connection timed out')),
        MapTileErrorKind.timeout,
      );
    });

    test('an undecodable response is its own kind', () {
      // Usually a captive portal or a proxy error page served with a 200, which is a completely
      // different problem from the server being down and would be hidden by a generic failure.
      expect(
        MapTileErrorKind.classify(error: Exception('Invalid image data')),
        MapTileErrorKind.decodeFailed,
      );
    });

    test('nothing recognisable is unknown', () {
      expect(
        MapTileErrorKind.classify(error: Exception('something odd')),
        MapTileErrorKind.unknown,
      );
      expect(MapTileErrorKind.classify(), MapTileErrorKind.unknown);
    });
  });

  group('the taxonomy itself', () {
    test('every kind has a distinct, stable code', () {
      final codes = MapTileErrorKind.values.map((kind) => kind.code).toSet();

      expect(codes, hasLength(MapTileErrorKind.values.length));

      for (final kind in MapTileErrorKind.values) {
        expect(kind.code, startsWith('map_tile_'));
      }
    });

    test('every kind has something to say to a user', () {
      for (final kind in MapTileErrorKind.values) {
        expect(kind.userMessage, isNotEmpty);
      }
    });

    test('a retry is not offered where it cannot work', () {
      // A 404 and a 403 will not fix themselves, and a button that cannot work teaches people to
      // distrust buttons.
      expect(MapTileErrorKind.notFound.isWorthRetrying, isFalse);
      expect(MapTileErrorKind.forbidden.isWorthRetrying, isFalse);

      expect(MapTileErrorKind.network.isWorthRetrying, isTrue);
      expect(MapTileErrorKind.timeout.isWorthRetrying, isTrue);
      expect(MapTileErrorKind.rateLimited.isWorthRetrying, isTrue);
      expect(MapTileErrorKind.serverError.isWorthRetrying, isTrue);
    });
  });

  group('the log', () {
    ProviderContainer container() {
      final created = ProviderContainer();
      addTearDown(created.dispose);

      return created;
    }

    MapTileErrorRecord record(
      MapTileErrorKind kind, {
      DateTime? at,
      int? zoom,
      int? statusCode,
    }) =>
        MapTileErrorRecord(
          at: at ?? DateTime.now(),
          kind: kind,
          zoom: zoom,
          statusCode: statusCode,
        );

    test('starts empty', () {
      expect(container().read(mapTileErrorLogProvider), isEmpty);
    });

    test('keeps the newest first', () {
      final c = container();
      final log = c.read(mapTileErrorLogProvider.notifier);

      log.record(record(MapTileErrorKind.network));
      log.record(record(MapTileErrorKind.rateLimited));

      expect(
        c.read(mapTileErrorLogProvider).first.kind,
        MapTileErrorKind.rateLimited,
      );
      expect(log.latest?.kind, MapTileErrorKind.rateLimited);
    });

    test('is bounded, so a failing map cannot grow without limit', () {
      // A map that cannot reach its tiles fails once per tile, repeatedly, for as long as the user
      // keeps panning. Unbounded, that is a memory leak driven by a network fault.
      final c = container();
      final log = c.read(mapTileErrorLogProvider.notifier);

      for (var i = 0; i < AppConfig.diagnosticsLogCapacity * 3; i++) {
        log.record(record(MapTileErrorKind.network));
      }

      expect(
        c.read(mapTileErrorLogProvider),
        hasLength(AppConfig.diagnosticsLogCapacity),
      );
    });

    test('counts only failures inside the window', () {
      // The window is what separates "a packet dropped while panning" from "the map is broken".
      final c = container();
      final log = c.read(mapTileErrorLogProvider.notifier);
      final now = DateTime(2026, 12, 2, 12);

      log.record(record(MapTileErrorKind.network, at: now.subtract(const Duration(minutes: 5))));
      log.record(record(MapTileErrorKind.network, at: now.subtract(const Duration(seconds: 3))));
      log.record(record(MapTileErrorKind.network, at: now.subtract(const Duration(seconds: 1))));

      expect(log.recentCount(const Duration(seconds: 15), now: now), 2);
      expect(log.recentCount(const Duration(hours: 1), now: now), 3);
    });

    test('retains the zoom but never the tile coordinates', () {
      // A tile's x and y identify a square of the Earth, so a log of failed tiles would be a log
      // of where the user was looking. The record has no field for them at all, which is stronger
      // than remembering not to fill one in.
      final stored = record(MapTileErrorKind.serverError, zoom: 16, statusCode: 503);

      expect(stored.zoom, 16);
      expect(stored.statusCode, 503);
      expect(stored.code, 'map_tile_server_error');
    });

    test('clears', () {
      final c = container();
      final log = c.read(mapTileErrorLogProvider.notifier);

      log.record(record(MapTileErrorKind.network));
      log.clear();

      expect(c.read(mapTileErrorLogProvider), isEmpty);
    });
  });
}
