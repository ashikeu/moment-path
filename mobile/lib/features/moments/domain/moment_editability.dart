import '../../tracking/domain/geo.dart';
import '../../tracking/domain/location_fix.dart';
import 'moment_limits.dart';

/// Whether a Moment may be edited from where the user is standing (D-52).
///
/// **This is a mirror of the server's `Moment.EditVerdictFrom`, step for step, and it decides
/// nothing.** The server re-decides it on the request that would apply the edit, and refuses with
/// `outside_moment_radius` or `current_location_unknown` if the answer differs. What this exists
/// for is the screen: an edit button that is live when the edit will be refused is a button that
/// lies, and "nothing happened" is the worst possible explanation of a rule as unusual as this one.
///
/// Five outcomes rather than the server's four, because the device can see something the server
/// cannot: **no fix at all**. The server refuses a missing fix one tier up, where the absence is
/// visible in the request; here it is an ordinary state - a phone indoors, a permission not yet
/// granted - and it reads differently to a user than being in the wrong place.
enum MomentEditVerdict {
  /// Inside the Moment's radius, with a fix good enough to say so.
  permitted,

  /// This device does not know where it is yet. Not the user's fault, and not final.
  noFix,

  /// The numbers are not usable coordinates.
  invalidFix,

  /// A real fix, too vague to place anybody inside a 100 m circle.
  fixTooInaccurate,

  /// A good fix, somewhere else. The Moment is frozen to deletion (D-52).
  outsideRadius;

  bool get isPermitted => this == MomentEditVerdict.permitted;

  /// What to tell the user, in terms of what they can do about it.
  ///
  /// Each of these is a different situation with a different answer - wait, move, go back, or
  /// nothing - which is the whole reason the verdict is not a boolean. A single "you cannot edit
  /// this" would be true and useless.
  String get explanation => switch (this) {
        MomentEditVerdict.permitted =>
          'You are still at this place, so this Moment can be changed.',
        MomentEditVerdict.noFix =>
          'This device does not know where you are yet. A Moment can only be changed while you '
              'are at the place it records.',
        MomentEditVerdict.invalidFix =>
          'Where you are could not be established, so this Moment cannot be changed right now.',
        MomentEditVerdict.fixTooInaccurate =>
          'Your location is only known roughly, which is not precise enough to show you are '
              'still here. Moving into the open usually fixes it.',
        MomentEditVerdict.outsideRadius =>
          'You have left this place, so this Moment is now a record rather than a draft. You can '
              'still remove its words or its photo, change who sees it, or delete it.',
      };
}

/// Applies D-52 on the device.
abstract final class MomentEditability {
  /// Whether an edit to the Moment at ([momentLatitude], [momentLongitude]) is allowed from [fix].
  ///
  /// The order of the checks matches the server's, and so does each boundary. **The radius is
  /// measured from the Moment itself, never from the location anchor** - an anchor may sit a full
  /// 100 m away, so measuring from it would permit an edit 200 m from where the thing actually
  /// happened. Both boundaries are inclusive at exactly 100 m, which is where an ordinary urban
  /// fix sits and is therefore the case that must not be refused by a rounding choice.
  static MomentEditVerdict verdictFor({
    required double momentLatitude,
    required double momentLongitude,
    required LocationFix? fix,
  }) {
    if (fix == null) {
      return MomentEditVerdict.noFix;
    }

    if (!_isValidLatitude(fix.latitude) ||
        !_isValidLongitude(fix.longitude) ||
        !fix.accuracyMeters.isFinite ||
        fix.accuracyMeters < 0) {
      return MomentEditVerdict.invalidFix;
    }

    // A fix accurate to 400 m cannot place anybody inside a 100 m circle however close its
    // coordinates look, and accepting it would make the rule enforceable only against users whose
    // phones happen to know where they are.
    if (fix.accuracyMeters > MomentLimits.sameLocationRadiusMeters) {
      return MomentEditVerdict.fixTooInaccurate;
    }

    final distance = Geo.distanceMeters(
      momentLatitude,
      momentLongitude,
      fix.latitude,
      fix.longitude,
    );

    return distance <= MomentLimits.sameLocationRadiusMeters
        ? MomentEditVerdict.permitted
        : MomentEditVerdict.outsideRadius;
  }

  /// How far the user is from the Moment, or null without a usable fix.
  ///
  /// Shown rather than only used, because "you have left this place" is more convincing when it
  /// can say how far away the phone thinks it is - and because a user standing in the right place
  /// being told otherwise deserves to see the number that refused them.
  static double? distanceFrom({
    required double momentLatitude,
    required double momentLongitude,
    required LocationFix? fix,
  }) {
    if (fix == null || !_isValidLatitude(fix.latitude) || !_isValidLongitude(fix.longitude)) {
      return null;
    }

    return Geo.distanceMeters(
      momentLatitude,
      momentLongitude,
      fix.latitude,
      fix.longitude,
    );
  }

  static bool _isValidLatitude(double value) =>
      value.isFinite && value >= -90 && value <= 90;

  static bool _isValidLongitude(double value) =>
      value.isFinite && value >= -180 && value <= 180;
}
