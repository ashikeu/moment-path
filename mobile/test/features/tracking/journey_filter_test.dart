import 'package:flutter_test/flutter_test.dart';
import 'package:moment_path/features/tracking/domain/journey_filter.dart';

/// Tests for the history date filters.
///
/// Every assertion here is about a boundary, because the boundaries are what make a filter feel
/// wrong: a journey recorded this morning falling out of "Today" late in the evening, or an
/// evening journey on the last chosen day being excluded from a custom range.
void main() {
  // Mid-evening, so that a "last 24 hours" implementation would visibly differ from a
  // "since local midnight" one.
  final now = DateTime(2026, 12, 9, 21, 30);

  group('presets', () {
    test('all time has no window at all', () {
      final filter = JourneyFilter.preset(JourneyDateRange.all, now);

      expect(filter.from, isNull);
      expect(filter.to, isNull);
      expect(filter.isFiltered, isFalse);
      expect(filter.hasWindow, isFalse);
    });

    test('today runs from local midnight, not from 24 hours ago', () {
      // The case that matters: at 21:30, a journey recorded at 08:00 is still part of today.
      final filter = JourneyFilter.preset(JourneyDateRange.today, now);

      expect(filter.from, DateTime(2026, 12, 9));
      expect(filter.to, DateTime(2026, 12, 10));

      final thisMorning = DateTime(2026, 12, 9, 8);

      expect(thisMorning.isAfter(filter.from!), isTrue);
      expect(thisMorning.isBefore(filter.to!), isTrue);
    });

    test('today excludes yesterday evening', () {
      final filter = JourneyFilter.preset(JourneyDateRange.today, now);
      final lastNight = DateTime(2026, 12, 8, 23, 30);

      expect(lastNight.isBefore(filter.from!), isTrue);
    });

    test('last 7 days covers seven calendar days ending today', () {
      // Inclusive of today, so the window spans the 3rd to the 9th: seven days, not six and a
      // fraction.
      final filter = JourneyFilter.preset(JourneyDateRange.last7Days, now);

      expect(filter.from, DateTime(2026, 12, 3));
      expect(filter.to, DateTime(2026, 12, 10));
      expect(filter.to!.difference(filter.from!).inDays, 7);
    });

    test('last 30 days covers thirty calendar days ending today', () {
      final filter = JourneyFilter.preset(JourneyDateRange.last30Days, now);

      expect(filter.from, DateTime(2026, 11, 10));
      expect(filter.to, DateTime(2026, 12, 10));
      expect(filter.to!.difference(filter.from!).inDays, 30);
    });

    test('a preset includes a journey recorded a moment ago', () {
      final filter = JourneyFilter.preset(JourneyDateRange.today, now);

      expect(now.isAfter(filter.from!), isTrue);
      expect(now.isBefore(filter.to!), isTrue);
    });

    test('custom carries no dates until the user picks them', () {
      // Inventing a window here would show the user a range they never chose.
      final filter = JourneyFilter.preset(JourneyDateRange.custom, now);

      expect(filter.range, JourneyDateRange.custom);
      expect(filter.from, isNull);
      expect(filter.to, isNull);
      expect(filter.isFiltered, isTrue);
      expect(filter.hasWindow, isFalse);
    });

    test('presets work across a month boundary', () {
      final filter = JourneyFilter.preset(
        JourneyDateRange.last7Days,
        DateTime(2026, 12, 2, 10),
      );

      expect(filter.from, DateTime(2026, 11, 26));
      expect(filter.to, DateTime(2026, 12, 3));
    });

    test('presets work across a year boundary', () {
      final filter = JourneyFilter.preset(
        JourneyDateRange.last7Days,
        DateTime(2027, 1, 2, 10),
      );

      expect(filter.from, DateTime(2026, 12, 27));
      expect(filter.to, DateTime(2027, 1, 3));
    });

    test('every preset has a label', () {
      for (final range in JourneyDateRange.values) {
        expect(range.label, isNotEmpty);
      }
    });
  });

  group('custom range', () {
    test('includes all of the last chosen day', () {
      // A user who picks the 1st to the 3rd means the whole of the 3rd. Without the end being
      // pushed to the following midnight, an 18:00 journey on the 3rd would be excluded.
      final filter = JourneyFilter.customRange(
        DateTime(2026, 12, 1),
        DateTime(2026, 12, 3),
      );

      expect(filter.from, DateTime(2026, 12, 1));
      expect(filter.to, DateTime(2026, 12, 4));

      final lateOnTheLastDay = DateTime(2026, 12, 3, 18);

      expect(lateOnTheLastDay.isBefore(filter.to!), isTrue);
    });

    test('swaps dates chosen the wrong way round', () {
      // Two dates from a picker are simply two dates; the intent is unmistakable. The API
      // deliberately does not do this, because a backwards window in a built request is a bug.
      final filter = JourneyFilter.customRange(
        DateTime(2026, 12, 9),
        DateTime(2026, 12, 1),
      );

      expect(filter.from, DateTime(2026, 12, 1));
      expect(filter.to, DateTime(2026, 12, 10));
    });

    test('a single day is a window of one whole day', () {
      final filter = JourneyFilter.customRange(
        DateTime(2026, 12, 5),
        DateTime(2026, 12, 5),
      );

      expect(filter.from, DateTime(2026, 12, 5));
      expect(filter.to, DateTime(2026, 12, 6));
    });

    test('the time of day in the chosen dates is discarded', () {
      // A picker returns whole days; carrying a stray time through would make an identical
      // selection produce two different windows.
      final filter = JourneyFilter.customRange(
        DateTime(2026, 12, 1, 14, 37, 12),
        DateTime(2026, 12, 3, 2, 5, 55),
      );

      expect(filter.from, DateTime(2026, 12, 1));
      expect(filter.to, DateTime(2026, 12, 4));
    });

    test('is reported as both filtered and windowed', () {
      final filter = JourneyFilter.customRange(
        DateTime(2026, 12, 1),
        DateTime(2026, 12, 3),
      );

      expect(filter.isFiltered, isTrue);
      expect(filter.hasWindow, isTrue);
    });
  });
}
