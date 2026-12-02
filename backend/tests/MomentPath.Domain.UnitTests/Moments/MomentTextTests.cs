using MomentPath.Domain.Common;
using MomentPath.Domain.Moments;

namespace MomentPath.Domain.UnitTests.Moments;

/// <summary>
/// Tests for the text of a Moment.
/// </summary>
/// <remarks>
/// The Bengali cases are the point of this file rather than an edge case in it. This product is
/// built for Bengali users, and a limit counted in UTF-16 code units would give them materially
/// less room than an English user for the same visible text - so the counting unit is a
/// correctness property, not a detail.
/// </remarks>
public sealed class MomentTextTests
{
    /// <summary>"ক্ষ" - one Bengali conjunct, three UTF-16 code units.</summary>
    private const string BengaliConjunct = "ক্ষ";

    /// <summary>A family emoji: several code points joined into one visible glyph.</summary>
    private const string JoinedEmoji = "\U0001F468‍\U0001F469‍\U0001F467";

    [Fact]
    public void CountGraphemes_CountsPlainAsciiAsExpected()
    {
        Assert.Equal(5, MomentText.CountGraphemes("hello"));
        Assert.Equal(0, MomentText.CountGraphemes(string.Empty));
    }

    [Fact]
    public void CountGraphemes_CountsABengaliConjunctAsOneCharacter()
    {
        // string.Length says 3. A reader says 1. The limit has to agree with the reader, or the
        // same visible sentence fits in English and does not in Bengali.
        Assert.Equal(3, BengaliConjunct.Length);
        Assert.Equal(1, MomentText.CountGraphemes(BengaliConjunct));
    }

    [Fact]
    public void CountGraphemes_CountsAJoinedEmojiAsOneCharacter()
    {
        Assert.True(JoinedEmoji.Length > 1);
        Assert.Equal(1, MomentText.CountGraphemes(JoinedEmoji));
    }

    [Fact]
    public void CountGraphemes_MatchesWhatTheFlutterClientCounts()
    {
        // These figures were measured on the device side with Dart's `characters` package, not
        // assumed. They are the numbers the app shows the user, and the server has to agree with
        // them or a counter that says "fits" is followed by a rejection on submit.
        //
        // This is what forced the virama handling in MomentText: .NET's StringInfo counts the
        // conjunct as 2, Dart counts 1, and the user's count is the one that must be true.
        Assert.Equal(1, MomentText.CountGraphemes(BengaliConjunct));
        Assert.Equal(1, MomentText.CountGraphemes(JoinedEmoji));
        Assert.Equal(10, MomentText.CountGraphemes("আমার সোনার বাংলা"));
    }

    [Fact]
    public void CountGraphemes_JoinsAChainOfConjuncts()
    {
        // ক্ষ্ম - two viramas, three consonants, one visible cluster. The merge has to carry across
        // the whole chain rather than only the first join.
        const string chain = "ক্ষ্ম";

        Assert.Equal(1, MomentText.CountGraphemes(chain));
    }

    [Fact]
    public void CountGraphemes_ATrailingViramaDoesNotSwallowTheNextWord()
    {
        // A cluster ending in a virama followed by a space: the space must still begin a new
        // cluster, or one stray virama would merge two words into a single character. Both of
        // these were measured against Dart - 3 and 2 - before being asserted here.
        Assert.Equal(3, MomentText.CountGraphemes("ক্ ক"));
        Assert.Equal(2, MomentText.CountGraphemes("ক্7"));
    }

    [Fact]
    public void CountGraphemes_ATrailingViramaAtTheEndOfTextIsOneCluster()
    {
        Assert.Equal(1, MomentText.CountGraphemes("ক্"));
    }

    [Fact]
    public void CountGraphemes_IsNotStringLengthForRealBengaliText()
    {
        // "আমার সোনার বাংলা" - a sentence a user would plausibly write.
        const string sentence = "আমার সোনার বাংলা";

        Assert.True(
            MomentText.CountGraphemes(sentence) < sentence.Length,
            "Bengali text should count fewer graphemes than UTF-16 units");
    }

    [Fact]
    public void Create_KeepsOrdinaryTextAsItIs()
    {
        var text = MomentText.Create("A walk by the lake.");

        Assert.Equal("A walk by the lake.", text.Value);
        Assert.Equal(19, text.GraphemeLength);
    }

    [Fact]
    public void Create_PreservesNewlinesBecauseAPersonTypedThem()
    {
        var text = MomentText.Create("First line\nSecond line");

        Assert.Equal("First line\nSecond line", text.Value);
    }

    [Fact]
    public void Create_RefusesTextThatIsOnlyWhitespace()
    {
        Assert.Throws<DomainException>(() => MomentText.Create("   \n\n  \t "));
        Assert.Throws<DomainException>(() => MomentText.Create(string.Empty));
        Assert.Throws<DomainException>(() => MomentText.Create(null));
    }

    [Fact]
    public void Create_AcceptsTextExactlyAtTheLimit()
    {
        var atLimit = new string('a', MomentLimits.MaxTextGraphemes);

        var text = MomentText.Create(atLimit);

        Assert.Equal(MomentLimits.MaxTextGraphemes, text.GraphemeLength);
    }

    [Fact]
    public void Create_RefusesTextOneCharacterOverTheLimit()
    {
        var overLimit = new string('a', MomentLimits.MaxTextGraphemes + 1);

        Assert.Throws<DomainException>(() => MomentText.Create(overLimit));
    }

    [Fact]
    public void Create_MeasuresBengaliTextByWhatTheUserSees()
    {
        // 2,000 conjuncts: 6,000 UTF-16 units, and exactly at the limit as a person counts it. A
        // UTF-16 limit would reject this, which is the discrimination the grapheme rule prevents.
        var atLimit = string.Concat(
            Enumerable.Repeat(BengaliConjunct, MomentLimits.MaxTextGraphemes));

        var text = MomentText.Create(atLimit);

        Assert.Equal(MomentLimits.MaxTextGraphemes, text.GraphemeLength);
        Assert.True(atLimit.Length > MomentLimits.MaxTextGraphemes * 2);
    }

    [Fact]
    public void Create_NormalisesBeforeMeasuring()
    {
        // Trailing blank lines are invisible. Counting them would be a limit that rejects text on
        // the strength of characters the user cannot see.
        var padded = new string('a', MomentLimits.MaxTextGraphemes) + "\n\n\n\n   ";

        var text = MomentText.Create(padded);

        Assert.Equal(MomentLimits.MaxTextGraphemes, text.GraphemeLength);
    }

    [Fact]
    public void Normalise_UnifiesLineEndings()
    {
        Assert.Equal("a\nb\nc", MomentText.Normalise("a\r\nb\rc"));
    }

    [Fact]
    public void Normalise_CollapsesRunsOfBlankLines()
    {
        // A wall of whitespace is how one Moment takes over a feed.
        Assert.Equal("a\n\nb", MomentText.Normalise("a\n\n\n\n\nb"));
    }

    [Fact]
    public void Normalise_TrimsLineEndsAndTheWholeButKeepsIndentation()
    {
        // Trailing whitespace on a line is always accidental; leading whitespace may be a list or
        // deliberate indentation, so only line *ends* are trimmed. The outer trim removes the
        // blank first and last lines.
        Assert.Equal("a\n b", MomentText.Normalise("  \n a   \n b  \n  "));
    }

    [Fact]
    public void Normalise_KeepsTabsBecauseAPersonTypedThem()
    {
        Assert.Equal("a\tb", MomentText.Normalise("a\tb"));
    }

    [Fact]
    public void Normalise_StripsInvisibleControlCharacters()
    {
        // Invisible, survives every length check, and a classic way to smuggle something into a
        // public surface.
        var withControls = "hello\u0000\u0007\u001Bworld";

        Assert.Equal("helloworld", MomentText.Normalise(withControls));
    }

    [Fact]
    public void Normalise_StripsBidirectionalOverrides()
    {
        // These can reverse the apparent order of a string, which on a public surface is a way to
        // make text appear to say something it does not.
        var spoofed = "safe‮evil‬text";

        var normalised = MomentText.Normalise(spoofed);

        Assert.DoesNotContain('‮', normalised);
        Assert.DoesNotContain('‬', normalised);
        Assert.Equal("safeeviltext", normalised);
    }

    [Fact]
    public void Normalise_KeepsZeroWidthJoinersBecauseRealTextNeedsThem()
    {
        // A zero-width joiner is load-bearing in emoji sequences and in Indic scripts. Stripping
        // it with the other format characters would corrupt text a user legitimately typed.
        var normalised = MomentText.Normalise(JoinedEmoji);

        Assert.Contains('‍', normalised);
        Assert.Equal(1, MomentText.CountGraphemes(normalised));
    }

    [Fact]
    public void Normalise_ComposesToASingleRepresentation()
    {
        // The same visible text decomposed and composed must store identically, or two identical
        // strings compare unequal and count differently.
        const string composed = "é";          // é
        const string decomposed = "é";        // e + combining acute

        Assert.Equal(
            MomentText.Normalise(composed),
            MomentText.Normalise(decomposed));

        Assert.Equal(1, MomentText.CountGraphemes(MomentText.Normalise(decomposed)));
    }

    [Fact]
    public void Normalise_IsIdempotent()
    {
        const string messy = "  a\r\n\n\n\nb\u0000  \n ";

        var once = MomentText.Normalise(messy);
        var twice = MomentText.Normalise(once);

        Assert.Equal(once, twice);
    }

    [Fact]
    public void Normalise_LeavesUrlsAsPlainTextWithoutLinkifying()
    {
        // Plain text means plain text. Nothing here may turn a URL into a link - that is the
        // prohibition that keeps a public Moment from being a phishing surface.
        const string withUrl = "see https://example.com for more";

        Assert.Equal(withUrl, MomentText.Normalise(withUrl));
    }

    [Fact]
    public void Normalise_LeavesMarkdownAsLiteralCharacters()
    {
        // No markup means the asterisks are asterisks, not emphasis.
        const string markdown = "**bold** and _italic_ and [link](https://example.com)";

        Assert.Equal(markdown, MomentText.Normalise(markdown));
    }

    [Fact]
    public void IsAcceptable_AgreesWithCreate()
    {
        Assert.True(MomentText.IsAcceptable("fine"));
        Assert.False(MomentText.IsAcceptable("   "));
        Assert.False(
            MomentText.IsAcceptable(new string('a', MomentLimits.MaxTextGraphemes + 1)));
    }
}
