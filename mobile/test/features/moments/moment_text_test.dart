import 'package:flutter_test/flutter_test.dart';
import 'package:moment_path/features/moments/domain/moment_limits.dart';
import 'package:moment_path/features/moments/domain/moment_text.dart';

/// Tests for the text of a Moment.
///
/// **Half of this file is a contract with the server, not a test of this file.** The limit is
/// 2,000 grapheme clusters, and the server enforces it by counting graphemes the way this app
/// counts them (D-57). The same fixtures with the same expected numbers appear in
/// `MomentTextTests` on the server. If one side changes, the other fails, and that is the entire
/// point: without it, a counter saying "fits" is followed by a rejection on submit, and nobody
/// finds out until a user with a Bengali keyboard reports it.
///
/// The Bengali cases are the subject rather than the edge case. This product is built for Bengali
/// users, and a limit counted in UTF-16 code units would give them materially less room than an
/// English user for the same visible sentence.
void main() {
  /// One Bengali conjunct, three UTF-16 code units.
  const bengaliConjunct = 'ক্ষ';

  /// A family emoji: several code points joined into one visible glyph.
  const joinedEmoji = '👨‍👩‍👧‍👦';

  group('countGraphemes', () {
    test('counts plain ASCII as expected', () {
      expect(MomentText.countGraphemes('hello'), 5);
      expect(MomentText.countGraphemes(''), 0);
      expect(MomentText.countGraphemes(null), 0);
    });

    test('counts a Bengali conjunct as one character', () {
      // `length` says 3. A reader says 1. The limit has to agree with the reader.
      expect(bengaliConjunct.length, 3);
      expect(MomentText.countGraphemes(bengaliConjunct), 1);
    });

    test('counts a joined emoji as one character', () {
      expect(joinedEmoji.length, 11);
      expect(MomentText.countGraphemes(joinedEmoji), 1);
    });

    test('agrees with the server on every fixture the server asserts', () {
      // These are the numbers in MomentTextTests on the server, one for one. The server's
      // implementation was written to match this one, because this is the count the user watches
      // while they type.
      expect(MomentText.countGraphemes(bengaliConjunct), 1);
      expect(MomentText.countGraphemes(joinedEmoji), 1);
      expect(MomentText.countGraphemes('আমার সোনার বাংলা'), 10);

      // A chain of conjuncts: two viramas, three consonants, one visible cluster.
      expect(MomentText.countGraphemes('ক্ষ্ম'), 1);

      // A trailing virama must not swallow what follows it. A space or a digit after one still
      // starts a new cluster - these two numbers are what forced the virama handling on the
      // server, where .NET's own enumerator disagreed.
      expect(MomentText.countGraphemes('ক্ ক'), 3);
      expect(MomentText.countGraphemes('ক্7'), 2);

      // And a virama at the very end is still one cluster.
      expect(MomentText.countGraphemes('ক্'), 1);
    });

    test('is not string length for real Bengali text', () {
      const sentence = 'আমার সোনার বাংলা';

      expect(sentence.length, greaterThan(MomentText.countGraphemes(sentence)));
    });

    test('counts 2,000 conjuncts as exactly the limit', () {
      // 6,000 UTF-16 units, and exactly at the limit as a person counts it. A UTF-16 limit would
      // reject this, which is the discrimination the grapheme rule prevents.
      final text = bengaliConjunct * MomentLimits.maxTextGraphemes;

      expect(text.length, 6000);
      expect(MomentText.countGraphemes(text), MomentLimits.maxTextGraphemes);
      expect(MomentText.isWithinLimit(text), isTrue);
      expect(MomentText.remaining(text), 0);
    });

    test('counts one conjunct over the limit as over', () {
      final text = bengaliConjunct * (MomentLimits.maxTextGraphemes + 1);

      expect(MomentText.isWithinLimit(text), isFalse);
      expect(MomentText.remaining(text), -1);
    });
  });

  group('normalise', () {
    test('keeps ordinary text as it is', () {
      expect(MomentText.normalise('A walk by the lake.'), 'A walk by the lake.');
    });

    test('preserves newlines because a person typed them', () {
      expect(
        MomentText.normalise('First line\nSecond line'),
        'First line\nSecond line',
      );
    });

    test('unifies line endings so a count does not depend on the keyboard', () {
      expect(MomentText.normalise('a\r\nb\rc'), 'a\nb\nc');
      expect(MomentText.countGraphemes(MomentText.normalise('a\r\nb')), 3);
    });

    test('collapses a wall of blank lines to one', () {
      expect(MomentText.normalise('a\n\n\n\n\nb'), 'a\n\nb');
    });

    test('trims trailing whitespace from every line', () {
      expect(MomentText.normalise('a   \nb\t\n'), 'a\nb');
    });

    test('trims an ideographic space the way the server does', () {
      // The case a narrower "space or tab" check would have missed, and the two counts would
      // then have differed by one for text a Japanese or Bengali keyboard produces.
      expect(MomentText.normalise('a\u3000\nb'), 'a\nb');
    });

    test('removes invisible control characters', () {
      // They survive every length check and are a classic way to smuggle something past a
      // reviewer. A tab is kept, because a person typed it.
      expect(MomentText.normalise('a\u0000\u0007b\tc'), 'ab\tc');
    });

    test('removes direction overrides and keeps zero-width joiners', () {
      // The overrides can make a public Moment read as something other than what it says. The
      // joiner is load-bearing in emoji sequences and in Indic scripts, so removing it would
      // corrupt real text - which is why the two are treated differently.
      expect(MomentText.normalise('a\u202Eb'), 'ab');
      expect(MomentText.normalise('a\u200Fb'), 'ab');
      expect(MomentText.normalise('a\uFEFFb'), 'ab');
      expect(MomentText.normalise(joinedEmoji), joinedEmoji);
      expect(MomentText.countGraphemes(MomentText.normalise(joinedEmoji)), 1);
    });

    test('treats whitespace-only text as nothing at all', () {
      expect(MomentText.normalise('   \n\t  '), '');
      expect(MomentText.normalise(null), '');
      expect(MomentText.hasContent('   '), isFalse);
      expect(MomentText.hasContent('.'), isTrue);
    });

    test('does not change a count it has no business changing', () {
      // Normalisation runs on submit, and the number the user was shown has to survive it. A
      // normaliser that quietly removed a character the counter had counted would make the
      // counter a lie at exactly the limit.
      const text = 'আমার সোনার বাংলা';

      expect(
        MomentText.countGraphemes(MomentText.normalise(text)),
        MomentText.countGraphemes(text),
      );
    });
  });
}
