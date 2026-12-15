using MomentPath.Domain.Common;
using MomentPath.Domain.Moments;

namespace MomentPath.Domain.Globe;

/// <summary>Which public Moments a Globe request wants, by the file attached to them.</summary>
/// <remarks>
/// <para>
/// <strong><see cref="TextOnly"/> means "no file", and it is worth saying that rather than "has
/// text".</strong> The two coincide only because capture refuses a Moment carrying neither text nor
/// media (D-52), so a Moment with no file necessarily has a caption. If that rule ever relaxes,
/// this member keeps its own meaning - the filter is about the file, which is the thing a user is
/// choosing between on a map, and the thing the moderation gap is about (I-14).
/// </para>
/// <para>
/// There is no member for "has text", with or without a file, because nothing on this surface
/// searches text and a filter that cannot be combined with a search is a filter for nothing.
/// </para>
/// </remarks>
public enum PublicMediaFilter
{
    /// <summary>Every public Moment, whatever is attached to it. The default.</summary>
    Any = 0,

    /// <summary>Only Moments with a file, of either kind.</summary>
    WithMedia = 1,

    /// <summary>Only Moments with a photograph.</summary>
    Photos = 2,

    /// <summary>Only Moments with a video.</summary>
    Videos = 3,

    /// <summary>Only Moments with no file at all.</summary>
    TextOnly = 4,
}

/// <summary>
/// What a Globe request wants out of the box it is asking about, beyond the box itself (G-01).
/// </summary>
/// <remarks>
/// <para>
/// <strong>A filter narrows a set. It does not narrow a coordinate, and that is the whole privacy
/// argument for this type.</strong> <see cref="GlobeBounds"/> needs its long warning because a box
/// is a question *about a position*: left free to choose the rectangle and have it tested against
/// the real coordinate, an observer halves the box forty times and arrives at a home address. There
/// is no such attack here, because capture time and media kind are not positions - no sequence of
/// answers about them converges on anything, however the windows are chosen.
/// </para>
/// <para>
/// <strong>What filters do change is that a single place's published point becomes readable at any
/// zoom, and that is a disclosure rather than a leak.</strong> Narrow a window until one Moment
/// survives in a cell and that cell's centroid is exactly one place's published point - including
/// at zooms where the point query is refused outright. The point is public by construction: it is
/// what <c>GET /globe/moments</c> returns for that place, in that cell, every time. The protection
/// was never that the point is hard to obtain; it is the kilometre of offset, and the offset is
/// unchanged by any question asked here.
/// </para>
/// <para>
/// <strong>That is only true because the offset is keyed on the place.</strong> Under A-02 as
/// originally written - an independent offset per Moment - this type would have been the attack
/// rather than a feature. A time window that isolates one Moment at a time at one place yields a
/// fresh independent sample of the same truth on each request, and the cluster query computes the
/// running mean on the observer's behalf, which converges on the capture at a rate of the radius
/// over the root of n. D-72 corrected the keying before any filter existed; this file is what the
/// correction bought, and the first thing that would have exploited it had it not been made.
/// </para>
/// <para>
/// <strong>One definition, applied to both queries.</strong> Globe's client asks for counts first
/// and asks for Moments only when the count says the answer will be complete. A filter honoured by
/// one query and not the other would break that protocol at its hinge - the client would decide from
/// an unfiltered count and then draw a filtered list, or the reverse - so the predicate exists once
/// in the store and both queries are built from it. That is a structural guarantee rather than a
/// matching pair of implementations, and it is why this type has no echo on either response: the
/// meaning of an answer here does not depend on knowing the filter back, unlike the zoom, which the
/// cell indices are meaningless without.
/// </para>
/// </remarks>
public readonly record struct GlobeFilter
{
    private GlobeFilter(
        DateTimeOffset? capturedAfter,
        DateTimeOffset? capturedBefore,
        PublicMediaFilter media)
    {
        CapturedAfter = capturedAfter;
        CapturedBefore = capturedBefore;
        Media = media;
    }

    /// <summary>Everything public in the box: what a request that asks for nothing else gets.</summary>
    public static readonly GlobeFilter Unfiltered = new(null, null, PublicMediaFilter.Any);

    /// <summary>The earliest capture time a Moment may have, inclusive. Null for no floor.</summary>
    public DateTimeOffset? CapturedAfter { get; }

    /// <summary>The latest capture time a Moment may have, inclusive. Null for no ceiling.</summary>
    public DateTimeOffset? CapturedBefore { get; }

    /// <summary>Which files qualify.</summary>
    public PublicMediaFilter Media { get; }

    /// <summary>Whether this asks for anything at all beyond the box.</summary>
    /// <remarks>
    /// Asked by the store so that an unfiltered request produces the query it produced before
    /// filters existed, predicate for predicate - a new filter must not change the plan of the view
    /// almost every request asks for.
    /// </remarks>
    public bool IsUnfiltered =>
        CapturedAfter is null && CapturedBefore is null && Media == PublicMediaFilter.Any;

    /// <summary>Builds the filter, refusing a window that is not one.</summary>
    /// <remarks>
    /// <para>
    /// <strong>A window given the wrong way round is refused, and the journey list - which returns
    /// an empty list for the same mistake - is not the precedent to follow here.</strong> The
    /// difference is what an empty answer claims. A user looking at their own journeys and seeing
    /// none knows what they have; an empty Globe says *nothing has been shared publicly in this part
    /// of the world*, which is a claim about everybody else. This surface already carries
    /// <c>Truncated</c> because a misleading emptiness is its characteristic failure, and silently
    /// answering a question nobody asked with a confident nothing is that failure exactly.
    /// </para>
    /// <para>
    /// Refused rather than swapped, for the reason <see cref="GlobeBounds.Create"/> gives: swapping
    /// turns a client's off-by-one into a quietly wrong map instead of a visible error.
    /// </para>
    /// <para>
    /// An equal pair is allowed. It is an instant rather than a window, both edges are inclusive,
    /// and a Moment captured at exactly that instant is in it - which is a strange thing to ask for
    /// and a coherent one.
    /// </para>
    /// </remarks>
    public static GlobeFilter Create(
        DateTimeOffset? capturedAfter,
        DateTimeOffset? capturedBefore,
        PublicMediaFilter media)
    {
        if (!Enum.IsDefined(media))
        {
            throw new DomainException("That is not a media filter Globe knows.");
        }

        if (capturedAfter is { } after && capturedBefore is { } before && before < after)
        {
            throw new DomainException(
                "The end of the capture window is before its start.");
        }

        return new GlobeFilter(capturedAfter, capturedBefore, media);
    }

    /// <summary>Whether a public Moment qualifies.</summary>
    /// <remarks>
    /// <para>
    /// The same test the database performs, kept here for the reason
    /// <see cref="GlobeBounds.Contains"/> is: the rule has one definition and the SQL can be checked
    /// against it. Unlike that one it is also the rule the cluster query counts by, so a divergence
    /// would show up as counts that disagree with the Moments they are counts of.
    /// </para>
    /// <para>
    /// <strong>Inclusive on both edges, as the box is on all four.</strong> A Moment captured at
    /// exactly the boundary belongs to both adjacent windows, which shows it twice across two
    /// requests at worst and never drops it. The opposite convention - half-open, so adjacent
    /// windows tile - loses a Moment whenever a client computes its own boundary a microsecond out,
    /// and a Moment missing from a map is invisible in a way a Moment shown twice is not.
    /// </para>
    /// </remarks>
    public bool Matches(DateTimeOffset capturedAt, MomentMediaKind? mediaKind)
    {
        if (CapturedAfter is { } after && capturedAt < after)
        {
            return false;
        }

        if (CapturedBefore is { } before && capturedAt > before)
        {
            return false;
        }

        return Media switch
        {
            PublicMediaFilter.Any => true,
            PublicMediaFilter.WithMedia => mediaKind is not null,
            PublicMediaFilter.Photos => mediaKind == MomentMediaKind.Photo,
            PublicMediaFilter.Videos => mediaKind == MomentMediaKind.Video,
            PublicMediaFilter.TextOnly => mediaKind is null,
            _ => throw new ArgumentOutOfRangeException(nameof(Media), Media, null),
        };
    }
}
