import 'package:flutter_test/flutter_test.dart';
import 'package:moment_path/features/tracking/domain/location_filter.dart';
import 'package:moment_path/features/tracking/domain/location_fix.dart';
import 'package:moment_path/features/tracking/domain/tracking_profile.dart';

/// Tests for the quality pipeline.
///
/// These rules are what stand between a believable route and a map covered in impossible
/// straight lines, and they are the easiest thing in the whole feature to get subtly wrong, so
/// each one is pinned here with values rather than trusted to a device test.
void main() {
  final recordedAt = DateTime.utc(2026, 11, 26, 9);

  LocationFix fix({
    double latitude = 23.8103,
    double longitude = 90.4125,
    double accuracy = 8,
    bool isMocked = false,
    Duration offset = Duration.zero,
  }) =>
      LocationFix(
        recordedAt: recordedAt.add(offset),
        latitude: latitude,
        longitude: longitude,
        accuracyMeters: accuracy,
        isMocked: isMocked,
      );

  const balanced = LocationFilter(profile: TrackingProfile.balanced);

  test('accepts a good fix with nothing to compare it against', () {
    expect(balanced.evaluate(fix()), isNull);
  });

  test('accepts a good fix that follows another', () {
    final first = fix();
    final second = fix(latitude: 23.8113, offset: const Duration(seconds: 20));

    expect(balanced.evaluate(second, previousAccepted: first), isNull);
  });

  group('invalid coordinates', () {
    test('are rejected before anything else is considered', () {
      // Checked first on purpose: a fix with impossible coordinates must not be measured
      // against anything, because the distance to it is meaningless.
      expect(
        balanced.evaluate(fix(latitude: 120)),
        LocationExclusionReason.invalidCoordinate,
      );

      expect(
        balanced.evaluate(fix(longitude: -200)),
        LocationExclusionReason.invalidCoordinate,
      );

      expect(
        balanced.evaluate(fix(latitude: double.nan)),
        LocationExclusionReason.invalidCoordinate,
      );

      expect(
        balanced.evaluate(fix(accuracy: -1)),
        LocationExclusionReason.invalidCoordinate,
      );
    });
  });

  group('mock locations', () {
    test('are excluded even when otherwise perfect', () {
      // Kept and synchronised, never counted. A journey built from a mock provider has to stay
      // identifiable as such.
      expect(
        balanced.evaluate(fix(isMocked: true, accuracy: 3)),
        LocationExclusionReason.mockLocation,
      );
    });
  });

  group('timestamps', () {
    test('a fix at or before the previous accepted one is out of order', () {
      final first = fix(offset: const Duration(seconds: 30));

      expect(
        balanced.evaluate(fix(offset: const Duration(seconds: 10)), previousAccepted: first),
        LocationExclusionReason.outOfOrderTimestamp,
      );

      expect(
        balanced.evaluate(fix(offset: const Duration(seconds: 30)), previousAccepted: first),
        LocationExclusionReason.outOfOrderTimestamp,
      );
    });
  });

  group('accuracy', () {
    test('is judged against the active profile, not a fixed number', () {
      // The whole point of the profiles: 60 m is usable when sampling every 75 m and useless
      // when asking for 10 m precision. A single global threshold would either throw away most
      // battery-first data or accept noise on the accuracy-first profile.
      final poor = fix(accuracy: 100);

      expect(
        const LocationFilter(profile: TrackingProfile.batteryFirst).evaluate(poor),
        isNull,
      );

      expect(balanced.evaluate(poor), LocationExclusionReason.lowAccuracy);

      expect(
        const LocationFilter(profile: TrackingProfile.accuracyFirst).evaluate(poor),
        LocationExclusionReason.lowAccuracy,
      );
    });

    test('accepts a fix exactly at the profile threshold', () {
      final atLimit = fix(accuracy: TrackingProfile.balanced.maxAcceptableAccuracyMeters);

      expect(balanced.evaluate(atLimit), isNull);
    });
  });

  group('implausible speed', () {
    test('rejects a jump no vehicle could make', () {
      // Roughly 11 km in one second. The usual cause is the provider switching from a
      // cell-tower estimate to a satellite fix, not travel.
      final first = fix(accuracy: 5);
      final teleported = fix(
        latitude: 23.9103,
        accuracy: 5,
        offset: const Duration(seconds: 1),
      );

      expect(
        balanced.evaluate(teleported, previousAccepted: first),
        LocationExclusionReason.implausibleSpeed,
      );
    });

    test('accepts fast but possible travel', () {
      // About 111 m in 5 seconds: 22 m/s, or 80 km/h. A car on a road, and real data.
      final first = fix();
      final driving = fix(latitude: 23.8113, offset: const Duration(seconds: 5));

      expect(balanced.evaluate(driving, previousAccepted: first), isNull);
    });

    test('does not call noise a teleport when both fixes are uncertain', () {
      // Two fixes each uncertain by 70 m can sit far apart with nobody having moved. Treating
      // that as impossible would discard data in exactly the conditions where it is scarcest.
      final first = fix(accuracy: 70);
      final jittered = fix(
        latitude: 23.8113,
        accuracy: 70,
        offset: const Duration(seconds: 1),
      );

      expect(balanced.evaluate(jittered, previousAccepted: first), isNull);
    });

    test('still rejects a long jump even when accuracy is poor', () {
      // 11 km apart with 70 m of combined uncertainty on each side: the uncertainty allowance
      // must not become a licence for any jump at all.
      final first = fix(accuracy: 70);
      final teleported = fix(
        latitude: 23.9103,
        accuracy: 70,
        offset: const Duration(seconds: 1),
      );

      expect(
        balanced.evaluate(teleported, previousAccepted: first),
        LocationExclusionReason.implausibleSpeed,
      );
    });
  });

  group('profile settings', () {
    test('every profile has a usable, ordered set of values', () {
      // Guards against a later edit making, say, the battery profile sample more often than the
      // accuracy one, which would be invisible until someone compared two journeys.
      expect(
        TrackingProfile.batteryFirst.distanceFilterMeters,
        greaterThan(TrackingProfile.balanced.distanceFilterMeters),
      );

      expect(
        TrackingProfile.balanced.distanceFilterMeters,
        greaterThan(TrackingProfile.accuracyFirst.distanceFilterMeters),
      );

      expect(
        TrackingProfile.batteryFirst.interval,
        greaterThan(TrackingProfile.accuracyFirst.interval),
      );

      expect(
        TrackingProfile.batteryFirst.maxAcceptableAccuracyMeters,
        greaterThan(TrackingProfile.accuracyFirst.maxAcceptableAccuracyMeters),
      );
    });

    test('an unknown stored profile name falls back to the default', () {
      // A journey recorded by a build with a profile this one does not know must still open.
      expect(TrackingProfile.fromName('does-not-exist'), TrackingProfile.defaultProfile);
      expect(TrackingProfile.fromName(null), TrackingProfile.defaultProfile);
      expect(TrackingProfile.fromName('accuracyFirst'), TrackingProfile.accuracyFirst);
    });
  });
}
