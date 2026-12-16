import 'moment.dart';
import 'moment_limits.dart';
import 'moment_text.dart';

/// What the capture screen has assembled, before anything has been stored.
///
/// A value rather than a set of arguments, so the local checks can be applied to it once and
/// tested without a database, a camera or a network.
class MomentDraft {
  const MomentDraft({
    required this.capturedAt,
    required this.latitude,
    required this.longitude,
    required this.accuracyMeters,
    required this.visibility,
    this.placeNeverPublic = false,
    this.isMocked = false,
    this.text,
    this.mediaSourcePath,
    this.mediaKind,
    this.mediaDuration,
  });

  /// When the shutter was pressed, or when the user started writing. The device's own clock.
  final DateTime capturedAt;

  final double latitude;
  final double longitude;
  final double accuracyMeters;
  final bool isMocked;
  final MomentVisibility visibility;

  /// Whether this capture should mark its **place** never-public (D-84, option B).
  ///
  /// Never true alongside [MomentVisibility.public]: the server refuses that pair outright rather
  /// than resolving it, so the capture screen stands the visibility down when the switch goes on
  /// and this draft can never carry the contradiction.
  final bool placeNeverPublic;

  final String? text;

  /// Where the camera left the file, before the app takes ownership of it.
  final String? mediaSourcePath;

  final MomentMediaKind? mediaKind;

  /// The length the camera reported, for a video. Checked here so an over-long clip is refused
  /// before it is uploaded; the server still measures the file itself and its answer is the one
  /// that counts (M-03).
  final Duration? mediaDuration;

  bool get hasMedia => mediaSourcePath != null && mediaKind != null;

  String get normalisedText => MomentText.normalise(text);

  int get textGraphemeLength => MomentText.countGraphemes(normalisedText);
}

/// Why a draft cannot be stored, decided on the device.
///
/// **Every one of these is also checked on the server, and these checks exist to be kind rather
/// than to be authoritative.** Refusing a 70 MiB video here saves the user a long upload that
/// would end in a refusal; telling them the caption is over the limit while they can still see
/// the text field is better than telling them after it has closed.
///
/// What this must never become is the place where a rule *lives*. If one of these checks is ever
/// relaxed by accident, the server refuses the request and the user sees an error - which is the
/// right failure mode. If the server's checks were relaxed instead, nothing would stop anybody
/// holding a phone.
enum MomentDraftProblem {
  /// Neither text nor a file: there is no Moment here to store.
  nothingToSave,

  /// Over 2,000 grapheme clusters (D-51).
  textTooLong,

  /// The coordinates are not coordinates, or there is no fix at all. A Moment without a place is
  /// not a Moment this product stores.
  locationUnknown,

  /// The camera's file is not where it said it would be.
  mediaMissing,

  /// Over the size ceiling for its kind.
  mediaTooLarge,

  /// Longer than 15 seconds, by the length the camera reported.
  videoTooLong,
}

/// Checks a draft the way the server will, as far as the device can.
abstract final class MomentDraftRules {
  /// The first problem with this draft, or null if there is none.
  ///
  /// One problem rather than a list, because the capture screen shows one message: the user fixes
  /// it and asks again. A list would invite a dialog nobody reads.
  static MomentDraftProblem? firstProblem(MomentDraft draft) {
    if (!_isValidLatitude(draft.latitude) ||
        !_isValidLongitude(draft.longitude) ||
        !draft.accuracyMeters.isFinite ||
        draft.accuracyMeters < 0) {
      return MomentDraftProblem.locationUnknown;
    }

    if (draft.normalisedText.isEmpty && !draft.hasMedia) {
      return MomentDraftProblem.nothingToSave;
    }

    if (draft.textGraphemeLength > MomentLimits.maxTextGraphemes) {
      return MomentDraftProblem.textTooLong;
    }

    if (draft.mediaKind == MomentMediaKind.video &&
        draft.mediaDuration != null &&
        draft.mediaDuration! > MomentLimits.maxVideoDuration) {
      return MomentDraftProblem.videoTooLong;
    }

    return null;
  }

  static bool _isValidLatitude(double value) =>
      value.isFinite && value >= -90 && value <= 90;

  static bool _isValidLongitude(double value) =>
      value.isFinite && value >= -180 && value <= 180;
}
