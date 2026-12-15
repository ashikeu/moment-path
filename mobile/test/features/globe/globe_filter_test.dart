import 'package:flutter_test/flutter_test.dart';
import 'package:moment_path/features/globe/domain/globe_filter.dart';

/// Tests for what Globe is asked for beyond the rectangle (G-01).
///
/// **The split between the two types in this file is the thing being tested.** `GlobeFilter` is the
/// user's choice and is relative - "the past week" means something different every second.
/// `ResolvedGlobeFilter` is what a request carries, and a view's two requests have to carry the same
/// one. Most of what follows is about that boundary rather than about either type on its own.
void main() {
  final now = DateTime.utc(2026, 12, 15, 9, 30);

  group('what the user chose', () {
    test('Globe opens asking for everything', () {
      expect(GlobeFilter.none.isUnfiltered, isTrue);
      expect(GlobeFilter.none.window, GlobeWindow.anyTime);
      expect(GlobeFilter.none.media, GlobeMediaChoice.any);
    });

    test('either half on its own makes the view filtered', () {
      // The screen says what is being left out only when something is, so this decides whether the
      // chips are tinted and whether an empty view is allowed to claim the world is empty.
      expect(
        GlobeFilter.none.copyWith(window: GlobeWindow.pastDay).isUnfiltered,
        isFalse,
      );

      expect(
        GlobeFilter.none.copyWith(media: GlobeMediaChoice.videos).isUnfiltered,
        isFalse,
      );
    });

    test('copyWith changes one half and keeps the other', () {
      final filter = GlobeFilter.none
          .copyWith(window: GlobeWindow.pastWeek)
          .copyWith(media: GlobeMediaChoice.photos);

      expect(filter.window, GlobeWindow.pastWeek);
      expect(filter.media, GlobeMediaChoice.photos);
    });

    test('two filters asking for the same thing are the same filter', () {
      // Riverpod rebuilds on a changed value, so a filter without equality would refetch the whole
      // view every time the notifier was written with the choice it already held.
      expect(
        const GlobeFilter(window: GlobeWindow.pastDay, media: GlobeMediaChoice.photos),
        const GlobeFilter(window: GlobeWindow.pastDay, media: GlobeMediaChoice.photos),
      );

      expect(
        const GlobeFilter(window: GlobeWindow.pastDay),
        isNot(const GlobeFilter(window: GlobeWindow.pastWeek)),
      );
    });
  });

  group('resolving the window to an instant', () {
    test('a window becomes a floor measured back from now', () {
      final resolved = GlobeFilter.none
          .copyWith(window: GlobeWindow.pastWeek)
          .resolve(now);

      expect(resolved.capturedAfter, DateTime.utc(2026, 12, 8, 9, 30));
    });

    test('any time becomes no floor at all', () {
      // Not "since the beginning of time", which would be the same answer expressed as a predicate
      // the database has to evaluate - and a query parameter the server would rather not be sent.
      expect(GlobeFilter.none.resolve(now).capturedAfter, isNull);
      expect(GlobeFilter.none.resolve(now).queryParameters, isEmpty);
    });

    test('resolving in a local zone still sends an instant', () {
      // A device in Dhaka produces a local DateTime; the comparison the server makes is on the
      // instant. These are the same moment expressed two ways, and both have to reach it as one.
      final local = DateTime.utc(2026, 12, 15, 9, 30).toLocal();

      final resolved = GlobeFilter.none
          .copyWith(window: GlobeWindow.pastDay)
          .resolve(local);

      expect(resolved.capturedAfter, DateTime.utc(2026, 12, 14, 9, 30));
    });

    test('the media choice is carried through untouched', () {
      final resolved = GlobeFilter.none
          .copyWith(media: GlobeMediaChoice.videos)
          .resolve(now);

      expect(resolved.media, GlobeMediaChoice.videos);
    });
  });

  group('what a request carries', () {
    test('a timestamp is sent as UTC with a Z, never as an offset', () {
      // **The bug this prevents is invisible in a log.** The round-trip form of a local time ends
      // in `+06:00`, and a bare `+` in a query string decodes to a space - so the server sees
      // `...T03:30:00.000 06:00`, fails to parse it, and answers 400 to a request that looks
      // perfectly correct. A `Z` has nothing in it that a query string reinterprets.
      final sent = GlobeFilter.none
          .copyWith(window: GlobeWindow.pastDay)
          .resolve(now)
          .queryParameters['capturedAfter'] as String;

      expect(sent, endsWith('Z'));
      expect(sent, isNot(contains('+')));
      expect(DateTime.parse(sent).isUtc, isTrue);
    });

    test('an unasked-for parameter is absent rather than null', () {
      // An omitted parameter is "no floor" on the server; a present empty one is a parse error.
      final sent = GlobeFilter.none
          .copyWith(window: GlobeWindow.pastMonth)
          .resolve(now)
          .queryParameters;

      expect(sent.containsKey('capturedAfter'), isTrue);
      expect(sent.containsKey('media'), isFalse);
    });

    test('both halves are sent when both are asked for', () {
      final sent = const GlobeFilter(
        window: GlobeWindow.pastYear,
        media: GlobeMediaChoice.photos,
      ).resolve(now).queryParameters;

      expect(sent['capturedAfter'], '2025-12-15T09:30:00.000Z');
      expect(sent['media'], 'photos');
    });

    test('the media names are the ones the server binds', () {
      // **Spelled out here because they are a contract, not a label.** The server binds its enum by
      // name, case-insensitively, so each of these must match a member of `GlobeMediaFilterDto` -
      // and a Dart member renamed for the sake of a nicer chip must not change a URL. A mismatch is
      // a 400 on a filter that looks fine on screen.
      expect(
        {for (final media in GlobeMediaChoice.values) media.wireName},
        {'any', 'withMedia', 'photos', 'videos', 'textOnly'},
      );
    });

    test('asking for anything sends no media parameter', () {
      // The server's default, so sending it would be a parameter that changes nothing - and one
      // more thing in every URL for the view the map opens on.
      expect(
        GlobeFilter.none.resolve(now).queryParameters.containsKey('media'),
        isFalse,
      );
    });

    test('two resolutions of one choice at one instant are equal', () {
      // What lets the provider pass the same filter to both calls and a test assert they match.
      final filter = const GlobeFilter(
        window: GlobeWindow.pastWeek,
        media: GlobeMediaChoice.withMedia,
      );

      expect(filter.resolve(now), filter.resolve(now));
      expect(filter.resolve(now), isNot(filter.resolve(now.add(const Duration(seconds: 1)))));
    });

    test('nothing on a resolved filter is a coordinate', () {
      // The server's `GlobeFilter` asserts this of itself, for the reason that matters: a box is a
      // question about a position and has to be tested against the published point, while a filter
      // is not and must never become one. The same claim is worth making on the side that builds
      // the URL, because a radius smuggled in here would be a radius the server was asked for.
      final sent = const GlobeFilter(
        window: GlobeWindow.pastDay,
        media: GlobeMediaChoice.photos,
      ).resolve(now).queryParameters;

      expect(sent.keys, unorderedEquals(<String>['capturedAfter', 'media']));
    });
  });

  group('what the chips say', () {
    test('every window and every media choice has a label', () {
      // The labels are user-visible on a map with no other chrome, so an empty one is a blank chip.
      for (final window in GlobeWindow.values) {
        expect(window.label, isNotEmpty);
      }

      for (final media in GlobeMediaChoice.values) {
        expect(media.label, isNotEmpty);
      }
    });

    test('the windows are ordered from widest to narrowest', () {
      // The menu is drawn in declaration order, and "Any time" first is the one a user scanning
      // for "show me everything again" looks for.
      expect(GlobeWindow.values.first, GlobeWindow.anyTime);

      final lengths = [
        for (final window in GlobeWindow.values.skip(1)) window.length!.inDays,
      ];

      expect(lengths, orderedEquals([1, 7, 30, 365]));
    });
  });
}
