import 'package:flutter_test/flutter_test.dart';
import 'package:moment_path/features/moments/domain/moment_editability.dart';
import 'package:moment_path/features/moments/domain/moment_limits.dart';
import 'package:moment_path/features/tracking/domain/location_fix.dart';

/// Tests for D-52 on the device.
///
/// **These are the same fixtures as `MomentTests.EvaluateEditLocation_*` on the server, with the
/// same expected verdicts**, for the reason `moment_text_test.dart` mirrors `MomentTextTests`:
/// this rule is the one place in the product where a user is told they *cannot* do something, and
/// the explanation is unusual enough that getting it wrong would look like a bug in the app rather
/// than a rule. If the two sides disagree, a user is either shown a live button that the server
/// refuses, or a frozen screen while the server would have accepted the change.
void main() {
  // The same coordinates the server's tests use.
  const latitude = 23.8103;
  const longitude = 90.4125;
  const goodAccuracy = 8.0;

  /// A point [metres] north of the Moment, the way the server's `North` helper computes it.
  ///
  /// A degree of latitude is about 111,320 m everywhere, which makes a northward offset the one
  /// direction that needs no cosine and cannot drift between the two implementations.
  LocationFix north(double metres, {double accuracyMeters = goodAccuracy}) => LocationFix(
        recordedAt: DateTime.utc(2026, 12, 12, 9),
        latitude: latitude + metres / 111320,
        longitude: longitude,
        accuracyMeters: accuracyMeters,
      );

  MomentEditVerdict verdict(LocationFix? fix) => MomentEditability.verdictFor(
        momentLatitude: latitude,
        momentLongitude: longitude,
        fix: fix,
      );

  test('standing on the capture point is permitted', () {
    expect(verdict(north(0)), MomentEditVerdict.permitted);
  });

  test('just inside the radius is permitted', () {
    expect(
      verdict(north(MomentLimits.sameLocationRadiusMeters - 2)),
      MomentEditVerdict.permitted,
    );
  });

  test('just outside the radius is refused', () {
    expect(
      verdict(north(MomentLimits.sameLocationRadiusMeters + 2)),
      MomentEditVerdict.outsideRadius,
    );
  });

  test('exactly at the radius is permitted, because the boundary is inclusive', () {
    // The case a rounding choice would get wrong in the direction that costs the user something.
    expect(
      verdict(north(MomentLimits.sameLocationRadiusMeters)),
      MomentEditVerdict.permitted,
    );
  });

  test('a fix as vague as the radius itself is still accepted', () {
    // The worst fix that can still mean anything, and where urban fixes sit.
    expect(
      verdict(north(0, accuracyMeters: MomentLimits.sameLocationRadiusMeters)),
      MomentEditVerdict.permitted,
    );
  });

  test('a fix vaguer than the radius is refused even standing on the spot', () {
    // The coordinates say yes and they are worth nothing: a fix accurate to 400 m cannot place
    // anybody inside a 100 m circle, and accepting it would make the rule enforceable only
    // against users whose phones happen to know where they are.
    expect(
      verdict(north(0, accuracyMeters: 400)),
      MomentEditVerdict.fixTooInaccurate,
    );
  });

  test('a fix a hair vaguer than the radius is refused', () {
    expect(
      verdict(north(0, accuracyMeters: MomentLimits.sameLocationRadiusMeters + 0.1)),
      MomentEditVerdict.fixTooInaccurate,
    );
  });

  group('a fix that is not usable numbers', () {
    test('coordinates off the globe', () {
      expect(
        MomentEditability.verdictFor(
          momentLatitude: latitude,
          momentLongitude: longitude,
          fix: LocationFix(
            recordedAt: DateTime.utc(2026, 12, 12, 9),
            latitude: 200,
            longitude: 0,
            accuracyMeters: goodAccuracy,
          ),
        ),
        MomentEditVerdict.invalidFix,
      );
    });

    test('an accuracy that is not a number', () {
      expect(
        MomentEditability.verdictFor(
          momentLatitude: latitude,
          momentLongitude: longitude,
          fix: LocationFix(
            recordedAt: DateTime.utc(2026, 12, 12, 9),
            latitude: 0,
            longitude: 0,
            accuracyMeters: double.nan,
          ),
        ),
        MomentEditVerdict.invalidFix,
      );
    });

    test('a negative accuracy', () {
      expect(
        MomentEditability.verdictFor(
          momentLatitude: latitude,
          momentLongitude: longitude,
          fix: LocationFix(
            recordedAt: DateTime.utc(2026, 12, 12, 9),
            latitude: 0,
            longitude: 0,
            accuracyMeters: -5,
          ),
        ),
        MomentEditVerdict.invalidFix,
      );
    });
  });

  test('no fix at all is its own verdict, not an invalid one', () {
    // The server refuses a missing fix one tier up, where the absence is visible in the request.
    // Here it is an ordinary state - indoors, or a permission not yet granted - and it reads
    // completely differently to a user than being told they are in the wrong place.
    expect(verdict(null), MomentEditVerdict.noFix);
  });

  test('every verdict says something different about what to do next', () {
    // The reason this is not a boolean. Four of these are refusals and the answer to each is
    // different: wait, move into the open, go back, or nothing.
    final explanations = {
      for (final value in MomentEditVerdict.values) value.explanation,
    };

    expect(explanations, hasLength(MomentEditVerdict.values.length));

    for (final value in MomentEditVerdict.values) {
      expect(value.explanation, isNotEmpty);
    }
  });

  group('the distance it reports', () {
    test('is measured from the Moment, not from anything else', () {
      final distance = MomentEditability.distanceFrom(
        momentLatitude: latitude,
        momentLongitude: longitude,
        fix: north(250),
      );

      expect(distance, closeTo(250, 1));
    });

    test('is absent when there is no usable fix to measure from', () {
      expect(
        MomentEditability.distanceFrom(
          momentLatitude: latitude,
          momentLongitude: longitude,
          fix: null,
        ),
        isNull,
      );
    });
  });
}
