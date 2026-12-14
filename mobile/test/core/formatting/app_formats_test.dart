import 'package:flutter_test/flutter_test.dart';
import 'package:moment_path/core/formatting/app_formats.dart';

/// Tests for the tracking screens' formatting.
///
/// Two of these are honesty rules rather than cosmetics, which is why they are tested at all: a
/// distance is never shown with more precision than GPS fixes can justify, and a gap or duration
/// is never rendered as a negative number when a device clock has moved.
void main() {
  group('distance', () {
    test('is shown in whole metres below a kilometre', () {
      // GPS accuracy is several metres at best. A decimal place here would be precision the
      // data does not have.
      expect(AppFormats.distance(0), '0 m');
      expect(AppFormats.distance(0.4), '0 m');
      expect(AppFormats.distance(7.6), '8 m');
      expect(AppFormats.distance(999.4), '999 m');
    });

    test('switches to kilometres with two decimals', () {
      expect(AppFormats.distance(1000), '1.00 km');
      expect(AppFormats.distance(4567), '4.57 km');
    });
  });

  group('duration', () {
    test('uses the largest units that mean anything', () {
      expect(AppFormats.duration(const Duration(seconds: 45)), '45s');
      expect(AppFormats.duration(const Duration(minutes: 12)), '12m');
      expect(AppFormats.duration(const Duration(hours: 2, minutes: 5)), '2h 5m');
    });

    test('never renders a negative duration', () {
      // A device clock that moved backwards must not produce "-3m" on a journey card.
      expect(AppFormats.duration(const Duration(minutes: -3)), '0m');
    });
  });

  group('since', () {
    final now = DateTime.utc(2026, 11, 26, 12);

    test('describes recent moments plainly', () {
      expect(AppFormats.since(now, now), 'just now');
      expect(
        AppFormats.since(now.subtract(const Duration(minutes: 4)), now),
        '4m ago',
      );
    });

    test('treats a future timestamp as just now rather than as negative time', () {
      expect(AppFormats.since(now.add(const Duration(minutes: 5)), now), 'just now');
    });
  });

  group('counts', () {
    test('pluralise', () {
      expect(AppFormats.count(1, 'point'), '1 point');
      expect(AppFormats.count(0, 'point'), '0 points');
      expect(AppFormats.count(3, 'gap'), '3 gaps');
    });
  });

  group('dates and times', () {
    test('are zero padded', () {
      final moment = DateTime(2026, 2, 3, 4, 5);

      expect(AppFormats.date(moment), '2026-02-03');
      expect(AppFormats.timeOfDay(moment), '04:05');
    });
  });
}
