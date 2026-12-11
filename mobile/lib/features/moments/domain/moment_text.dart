import 'package:characters/characters.dart';

import 'moment_limits.dart';

/// The text of a Moment, counted and normalised the way the server counts and normalises it.
///
/// **This file is one half of an agreement, and the agreement is the point.** The limit is 2,000
/// grapheme clusters (D-51), and the server enforces it by counting graphemes the way this package
/// counts them (D-57). If the two disagree, the user sees a counter that says the text fits and
/// then a rejection when they press save - which is worse than a lower limit honestly shown.
///
/// So the rule here is not "count characters sensibly"; it is "count exactly what the server
/// counts". Where the two implementations had to be checked against each other, the fixtures live
/// in this app's tests *and* in `MomentTextTests` on the server with the same expected numbers.
/// The server's implementation was written to match this one, because this is the one the user is
/// looking at while they type.
abstract final class MomentText {
  /// Counts text as a reader would: in grapheme clusters.
  ///
  /// Not `value.length`, which counts UTF-16 code units. The difference is not academic for this
  /// product: the Bengali conjunct "ক্ষ" is three code units and one character, and a family emoji
  /// can be eleven. A limit counted in code units would give Bengali users materially less room
  /// than English users for the same visible sentence, and truncating at that boundary would split
  /// a conjunct into nonsense.
  static int countGraphemes(String? value) =>
      value == null || value.isEmpty ? 0 : value.characters.length;

  /// How much room is left, as the user is shown it. Negative once they are over.
  static int remaining(String? value) =>
      MomentLimits.maxTextGraphemes - countGraphemes(value);

  /// Whether this text is within the limit. Blank text is "no text", which is not an error here.
  static bool isWithinLimit(String? value) =>
      countGraphemes(value) <= MomentLimits.maxTextGraphemes;

  /// Whether this text would be stored as something, rather than as nothing.
  static bool hasContent(String? value) => normalise(value).isNotEmpty;

  /// Brings text to the form the server will store.
  ///
  /// Mirrors `MomentText.Normalise` step for step, and is applied **before counting on the submit
  /// path** so the number the user was shown is the number the server will measure. It is
  /// deliberately *not* applied to the text field while someone is typing: rewriting what somebody
  /// is in the middle of writing - eating the blank line they just made, moving their cursor - is
  /// a worse experience than a counter that settles by one or two when they save.
  ///
  /// Four steps, each matching the server's:
  ///
  /// * **Line endings unified** to `\n`, so a count does not depend on the keyboard.
  /// * **Control characters removed**, except the newline and tab a person actually typed. Stray
  ///   control characters are invisible, survive every length check, and are a classic way to
  ///   smuggle direction overrides onto a public surface.
  /// * **Disguising format characters removed** - the bidirectional marks, embeddings, overrides
  ///   and isolates, and the byte-order mark. Zero-width joiners are **kept**, because they are
  ///   load-bearing in emoji sequences and in Indic scripts, where removing them would corrupt
  ///   real text.
  /// * **Runs of blank lines collapsed** to one, each line's trailing whitespace dropped, and the
  ///   whole trimmed, so a wall of whitespace cannot be used to take over a feed.
  ///
  /// Unicode NFC normalisation, which the server also applies, is the one step this cannot do:
  /// Dart has no normaliser in its core libraries and a correct one is a large table, not twenty
  /// lines. It is left out rather than approximated. The consequence is bounded and stated: for
  /// text in a decomposed form the server may store a string that differs from this one byte for
  /// byte, and may count a different number of graphemes. Both are legitimate readings of the same
  /// visible text, the server's is authoritative, and the gap is only reachable by text no mobile
  /// keyboard produces. If it ever matters, the fix is a normaliser here, not a looser server.
  static String normalise(String? value) {
    if (value == null || value.trim().isEmpty) {
      return '';
    }

    // Line endings first, so the control-character pass sees only '\n'.
    final unified = value.replaceAll('\r\n', '\n').replaceAll('\r', '\n');
    final kept = StringBuffer();

    for (final rune in unified.runes) {
      if (rune == 0x0A || rune == 0x09) {
        kept.writeCharCode(rune);
        continue;
      }

      if (_isControl(rune) || _isDisguisingFormat(rune)) {
        continue;
      }

      kept.writeCharCode(rune);
    }

    final lines = kept.toString().split('\n');
    final result = <String>[];
    var blankRun = 0;

    for (final line in lines) {
      final trimmed = _trimEnd(line);

      if (trimmed.isEmpty) {
        blankRun++;

        if (blankRun > 1) {
          continue;
        }
      } else {
        blankRun = 0;
      }

      result.add(trimmed);
    }

    return result.join('\n').trim();
  }

  /// C0 and C1 control characters, which is what `char.IsControl` covers on the server.
  static bool _isControl(int rune) =>
      rune <= 0x1F || (rune >= 0x7F && rune <= 0x9F);

  /// Format characters that exist to make text read as something other than what it is.
  ///
  /// The same list the server removes. The zero-width joiner (200D) and non-joiner (200C) are
  /// absent from it on purpose: they carry meaning rather than disguise it.
  static bool _isDisguisingFormat(int rune) =>
      rune == 0x200E || // left-to-right mark
      rune == 0x200F || // right-to-left mark
      (rune >= 0x202A && rune <= 0x202E) || // embeddings and overrides
      (rune >= 0x2066 && rune <= 0x2069) || // isolates
      rune == 0xFEFF; // zero-width no-break space, used as a byte-order mark

  static String _trimEnd(String line) {
    var end = line.length;

    while (end > 0 && _isWhitespace(line.codeUnitAt(end - 1))) {
      end--;
    }

    return line.substring(0, end);
  }

  /// Unicode's White_Space property, which is the set the server's `TrimEnd` uses.
  ///
  /// Spelled out rather than approximated as "space or tab". A line ending in an ideographic
  /// space would otherwise keep it here and lose it on the server, and the two counts would
  /// differ by one for text a Bengali or Japanese keyboard can produce without trying.
  static bool _isWhitespace(int unit) =>
      unit == 0x20 ||
      (unit >= 0x09 && unit <= 0x0D) ||
      unit == 0x85 ||
      unit == 0xA0 ||
      unit == 0x1680 ||
      (unit >= 0x2000 && unit <= 0x200A) ||
      unit == 0x2028 ||
      unit == 0x2029 ||
      unit == 0x202F ||
      unit == 0x205F ||
      unit == 0x3000;
}
