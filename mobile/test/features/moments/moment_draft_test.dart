import 'package:flutter_test/flutter_test.dart';
import 'package:moment_path/features/moments/domain/moment.dart';
import 'package:moment_path/features/moments/domain/moment_draft.dart';
import 'package:moment_path/features/moments/domain/moment_limits.dart';

/// Tests for the checks the device applies before anything is written.
///
/// These checks exist to be kind, not to be authoritative: every one is also applied on the
/// server, and the server's answer is the one that counts. What they buy is a user who is told
/// their caption is too long while the text field is still open, instead of after a long upload.
void main() {
  MomentDraft draft({
    String? text = 'A quiet afternoon.',
    double latitude = 23.8103,
    double longitude = 90.4125,
    double accuracy = 8,
    String? mediaPath,
    MomentMediaKind? mediaKind,
    Duration? mediaDuration,
  }) {
    return MomentDraft(
      capturedAt: DateTime.utc(2026, 12, 11, 9),
      latitude: latitude,
      longitude: longitude,
      accuracyMeters: accuracy,
      visibility: MomentVisibility.onlyMe,
      text: text,
      mediaSourcePath: mediaPath,
      mediaKind: mediaKind,
      mediaDuration: mediaDuration,
    );
  }

  test('a draft with text alone is acceptable', () {
    expect(MomentDraftRules.firstProblem(draft()), isNull);
  });

  test('a draft with a photo and no text is acceptable', () {
    final subject = draft(
      text: null,
      mediaPath: '/tmp/photo.jpg',
      mediaKind: MomentMediaKind.photo,
    );

    expect(MomentDraftRules.firstProblem(subject), isNull);
  });

  test('a draft with neither text nor a file is nothing to save', () {
    expect(
      MomentDraftRules.firstProblem(draft(text: null)),
      MomentDraftProblem.nothingToSave,
    );

    // Whitespace is not text. The server normalises it away, so accepting it here would produce
    // a Moment the server then refuses as empty.
    expect(
      MomentDraftRules.firstProblem(draft(text: '   \n  ')),
      MomentDraftProblem.nothingToSave,
    );
  });

  test('text exactly at the limit is accepted and one character over is not', () {
    final atLimit = 'ক্ষ' * MomentLimits.maxTextGraphemes;

    expect(MomentDraftRules.firstProblem(draft(text: atLimit)), isNull);

    expect(
      MomentDraftRules.firstProblem(draft(text: '$atLimitক্ষ')),
      MomentDraftProblem.textTooLong,
    );
  });

  test('the limit is applied to the normalised text, not the raw text', () {
    // Trailing whitespace on every line is removed before the count, so text that is over the
    // limit only because of whitespace the server will strip is accepted. The alternative is
    // refusing something the server would have stored.
    final padded = '${'a' * MomentLimits.maxTextGraphemes}   \n\n\n';

    expect(MomentDraftRules.firstProblem(draft(text: padded)), isNull);
  });

  test('a place that is not a place is refused', () {
    for (final bad in [
      draft(latitude: 120),
      draft(longitude: -200),
      draft(latitude: double.nan),
      draft(accuracy: -1),
      draft(accuracy: double.infinity),
    ]) {
      expect(
        MomentDraftRules.firstProblem(bad),
        MomentDraftProblem.locationUnknown,
      );
    }
  });

  test('a video longer than the rule allows is refused before it is uploaded', () {
    final subject = draft(
      mediaPath: '/tmp/clip.mp4',
      mediaKind: MomentMediaKind.video,
      mediaDuration: const Duration(seconds: 16),
    );

    expect(
      MomentDraftRules.firstProblem(subject),
      MomentDraftProblem.videoTooLong,
    );
  });

  test('a video at exactly fifteen seconds is accepted', () {
    final subject = draft(
      mediaPath: '/tmp/clip.mp4',
      mediaKind: MomentMediaKind.video,
      mediaDuration: MomentLimits.maxVideoDuration,
    );

    expect(MomentDraftRules.firstProblem(subject), isNull);
  });

  test('a video whose length the camera did not report is left to the server', () {
    // The server reads the length out of the container itself (M-03), so a missing figure here
    // is not a reason to refuse. Guessing would either block a legitimate clip or wave through
    // one that is too long - and only one of those two is the server's job to catch.
    final subject = draft(
      mediaPath: '/tmp/clip.mp4',
      mediaKind: MomentMediaKind.video,
      mediaDuration: null,
    );

    expect(MomentDraftRules.firstProblem(subject), isNull);
  });

  test('the place is checked before anything else', () {
    // Order matters because the screen shows one message. A draft with no fix and no content has
    // two problems, and the one worth saying is the one the user can see is missing.
    final subject = draft(text: null, latitude: 120);

    expect(
      MomentDraftRules.firstProblem(subject),
      MomentDraftProblem.locationUnknown,
    );
  });
}
