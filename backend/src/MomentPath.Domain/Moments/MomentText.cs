using System.Globalization;
using System.Text;
using MomentPath.Domain.Common;

namespace MomentPath.Domain.Moments;

/// <summary>
/// The text of a Moment: plain, normalised, and measured the way a person would measure it.
/// </summary>
/// <remarks>
/// <para>
/// A value object rather than a string field, because every rule in D-51 has to hold at the point
/// the text enters the system and nowhere else is reliable. Normalising in a controller and
/// counting in a validator is how a client and a server end up disagreeing about whether something
/// fits.
/// </para>
/// <para>
/// <strong>Plain text, and that is a security decision rather than a styling one.</strong> Public
/// Moments appear on Globe, so this is attacker-controlled content on a public surface. Plain text
/// has no sanitisation surface in any renderer, including ones not written yet. Markup would mean
/// links, and a clickable link on a public Moment is a spam and phishing vector that would pull the
/// moderation workload (I-14) forward before there is anyone to do it. **Nothing here may ever
/// auto-linkify**, at storage or at render.
/// </para>
/// </remarks>
public sealed class MomentText
{
    private MomentText(string value, int graphemeLength)
    {
        Value = value;
        GraphemeLength = graphemeLength;
    }

    /// <summary>The stored text: normalised, trimmed, newlines preserved, no markup.</summary>
    public string Value { get; }

    /// <summary>
    /// The length as a person would count it.
    /// </summary>
    /// <remarks>
    /// Stored alongside the text so that a client can be shown the same number the server
    /// enforced, rather than recomputing it with a different definition and disagreeing.
    /// </remarks>
    public int GraphemeLength { get; }

    /// <summary>
    /// Counts text in grapheme clusters - what a reader calls "characters".
    /// </summary>
    /// <remarks>
    /// <para>
    /// <strong>Not <c>string.Length</c>, and the difference is not academic here.</strong>
    /// <c>string.Length</c> counts UTF-16 code units, so a Bengali conjunct such as
    /// "ক্ষ" counts as three and an emoji with a skin-tone modifier can count as four or more.
    /// Enforcing a limit in those units gives Bengali users materially less room than English users
    /// for the same visible text, and truncating at that boundary splits a conjunct into
    /// nonsense.
    /// </para>
    /// <para>
    /// <see cref="StringInfo.GetTextElementEnumerator(string)"/> walks grapheme clusters, which is
    /// the same unit Dart's <c>characters</c> package uses on the device - so the counter in the app
    /// and the check on the server agree, which is the whole point of fixing the unit in the
    /// contract (D-51).
    /// </para>
    /// </remarks>
    public static int CountGraphemes(string value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return 0;
        }

        var count = 0;

        // Whether the previous text element ended in a virama, which can join it to what follows.
        var previousEndsWithLinker = false;

        var enumerator = StringInfo.GetTextElementEnumerator(value);

        while (enumerator.MoveNext())
        {
            var element = (string)enumerator.Current;

            // A virama joins only to a following consonant. A space, digit or punctuation mark
            // after one still starts a new cluster - verified against Dart, which counts
            // "ক্ ক" as three and "ক্7" as two. Joining unconditionally would merge two words
            // into one character on a stray virama.
            var joinsPrevious = previousEndsWithLinker && BeginsWithLetter(element);

            if (!joinsPrevious)
            {
                count++;
            }

            previousEndsWithLinker = EndsWithIndicLinker(element);
        }

        return count;
    }

    /// <summary>
    /// Whether a text element begins with a letter, standing in for Unicode's
    /// <c>InCB=Consonant</c>.
    /// </summary>
    /// <remarks>
    /// An approximation, and a deliberate one: the exact property is a large table that .NET does
    /// not expose, while "is it a letter" separates a consonant from the space, digit and
    /// punctuation cases that actually occur in text and that were checked against the client.
    /// If a script is ever found where this diverges, the fixtures in <c>MomentTextTests</c> are
    /// where it will show.
    /// </remarks>
    private static bool BeginsWithLetter(string element) =>
        element.Length > 0 && char.IsLetter(element[0]);

    /// <summary>
    /// Whether a text element ends in a virama, which joins it to whatever follows.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <strong>This exists because .NET and Dart disagree, and it was found by a test rather than
    /// by reading documentation.</strong> <see cref="StringInfo"/> implements the older text-element
    /// rules, which break a cluster after a virama: it counts the Bengali conjunct "ক্ষ" as
    /// <em>two</em>. Dart's <c>characters</c> package implements Unicode 15.1, whose rule GB9c keeps
    /// an Indic conjunct together, and counts it as <em>one</em> - measured, not assumed.
    /// </para>
    /// <para>
    /// Left alone, the app would show a Bengali user "1 character" while the server charged them
    /// two, so conjunct-heavy text would be refused at roughly half the stated limit. That is
    /// precisely the discrimination D-51 fixed the counting unit to prevent, so the server follows
    /// the client here: the user's count is the one that must be true.
    /// </para>
    /// <para>
    /// The set is Unicode 15.1's <c>InCB=Linker</c> characters. Tamil is deliberately absent - its
    /// virama is not a linker under that rule, because Tamil does not form conjuncts the same way.
    /// </para>
    /// </remarks>
    private static bool EndsWithIndicLinker(string element) =>
        element.Length > 0 && element[^1] switch
        {
            '्' => true, // Devanagari
            '্' => true, // Bengali
            '੍' => true, // Gurmukhi
            '્' => true, // Gujarati
            '୍' => true, // Oriya
            '్' => true, // Telugu
            '್' => true, // Kannada
            '്' => true, // Malayalam
            _ => false,
        };

    /// <summary>
    /// Normalises and validates text, or explains why it cannot be stored.
    /// </summary>
    /// <remarks>
    /// The normalisation happens <em>before</em> the length check, deliberately. Measuring the raw
    /// input would reject text that fits once its trailing blank lines are gone, which from the
    /// user's side is a limit that counts things they cannot see.
    /// </remarks>
    public static MomentText Create(string? value)
    {
        var normalised = Normalise(value);

        if (normalised.Length == 0)
        {
            throw new DomainException("A text Moment needs some text.");
        }

        var graphemes = CountGraphemes(normalised);

        if (graphemes > MomentLimits.MaxTextGraphemes)
        {
            throw new DomainException(
                $"A Moment's text may be at most {MomentLimits.MaxTextGraphemes} characters; " +
                $"this one is {graphemes}.");
        }

        return new MomentText(normalised, graphemes);
    }

    /// <summary>Whether text would be accepted, without throwing.</summary>
    public static bool IsAcceptable(string? value)
    {
        var normalised = Normalise(value);

        return normalised.Length > 0 &&
               CountGraphemes(normalised) <= MomentLimits.MaxTextGraphemes;
    }

    /// <summary>
    /// Brings text to its stored form.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Four steps, each for a stated reason:
    /// </para>
    /// <list type="bullet">
    /// <item><description><strong>Unicode to NFC</strong>, so that the same visible text has one
    /// stored representation. Without it, two identical-looking strings can differ byte for byte
    /// and compare unequal - and a grapheme count can differ between a composed and a decomposed
    /// form.</description></item>
    /// <item><description><strong>Control characters removed</strong>, except the newline and tab a
    /// person actually typed. Stray control characters are invisible, survive every length check,
    /// and are a classic way to smuggle direction overrides into a public surface.</description></item>
    /// <item><description><strong>Line endings unified</strong> to <c>\n</c>, so a count does not
    /// depend on which keyboard produced the text.</description></item>
    /// <item><description><strong>Runs of blank lines collapsed</strong> to one, and the whole
    /// trimmed, so a wall of whitespace cannot be used to take over a feed.</description></item>
    /// </list>
    /// </remarks>
    public static string Normalise(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        var normalised = value.Normalize(NormalizationForm.FormC);
        var builder = new StringBuilder(normalised.Length);

        // Line endings first, so the control-character pass sees only '\n'.
        normalised = normalised.Replace("\r\n", "\n").Replace('\r', '\n');

        foreach (var character in normalised)
        {
            if (character is '\n' or '\t')
            {
                builder.Append(character);

                continue;
            }

            // Format characters (Cf) include the bidirectional overrides and zero-width joiners
            // used to disguise text. Zero-width joiners are load-bearing in emoji sequences, so
            // they are kept; the overrides are not.
            if (char.IsControl(character) || IsDisguisingFormatCharacter(character))
            {
                continue;
            }

            builder.Append(character);
        }

        var lines = builder.ToString().Split('\n');
        var kept = new List<string>(lines.Length);
        var blankRun = 0;

        foreach (var line in lines)
        {
            var trimmedLine = line.TrimEnd();

            if (trimmedLine.Length == 0)
            {
                blankRun++;

                if (blankRun > 1)
                {
                    continue;
                }
            }
            else
            {
                blankRun = 0;
            }

            kept.Add(trimmedLine);
        }

        return string.Join('\n', kept).Trim();
    }

    /// <summary>
    /// Format characters that exist to make text read as something other than what it is.
    /// </summary>
    /// <remarks>
    /// The bidirectional overrides and isolates can reverse the apparent order of a string, which
    /// on a public surface is a way to make a link or a name appear to say something else. The
    /// zero-width joiner and non-joiner are excluded from this list because they carry meaning in
    /// emoji sequences and in Indic scripts, where removing them would corrupt real text.
    /// </remarks>
    private static bool IsDisguisingFormatCharacter(char character) => character switch
    {
        '‎' or '‏' => true, // left-to-right / right-to-left marks
        >= '‪' and <= '‮' => true, // embeddings and overrides
        >= '⁦' and <= '⁩' => true, // isolates
        '﻿' => true, // zero-width no-break space, used as a byte-order mark
        _ => false,
    };

    public override string ToString() => Value;
}
