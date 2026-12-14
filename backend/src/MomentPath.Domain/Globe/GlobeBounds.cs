using MomentPath.Domain.Common;
using MomentPath.Domain.Tracking;

namespace MomentPath.Domain.Globe;

/// <summary>
/// The rectangle of the world a Globe request is asking about (G-01).
/// </summary>
/// <remarks>
/// <para>
/// <strong>These bounds are tested against the published coordinate, never the real one.</strong>
/// That is the single most important sentence about this type. A box test against the true
/// coordinate would answer "is this Moment's real location inside this rectangle?" - and a client
/// free to choose the rectangle can ask that question repeatedly, halving the box each time, and
/// arrive at the true coordinate in about forty requests. The approximation would still be in every
/// response, intact and useless, while the *filter* leaked everything it was protecting.
/// </para>
/// <para>
/// So the rule is that the coordinate a request filters on and the coordinate it returns are the
/// same coordinate. An observer learns only that a published point is in the box, which they could
/// see from the response anyway.
/// </para>
/// </remarks>
public readonly record struct GlobeBounds
{
    /// <summary>
    /// The widest span, in degrees, a request for individual Moments may cover on either axis.
    /// </summary>
    /// <remarks>
    /// <para>
    /// About 1,100 km of latitude: a large region, not a continent. An engineering figure rather
    /// than a user's, like the media ceilings (I-35), and it exists for two reasons.
    /// </para>
    /// <para>
    /// The ordinary one is cost - an unbounded box is "send me every public Moment on Earth". The
    /// other is honesty: a wide box would have to return some capped subset, and a map showing
    /// forty Moments where there are forty thousand is a map that lies about how busy a place is. A
    /// refusal tells the client to zoom in or ask for clusters; a truncated answer tells it nothing
    /// and looks correct.
    /// </para>
    /// <para>
    /// <strong>It belongs to that one query rather than to the rectangle, which is why it is no
    /// longer checked in <see cref="Create"/>.</strong> Until clusters existed the distinction made
    /// no difference, because there was only one thing to do with a box. There are two now: this
    /// span bounds the query that must name every Moment it found, and <c>GlobeGrid</c>'s cell count
    /// bounds the one that counts them instead. A cell's own bounds are a rectangle too, and at the
    /// coarsest zoom one of them is 180 degrees wide - a value a span-checking constructor would
    /// have refused to describe.
    /// </para>
    /// </remarks>
    public const double MaxPointQuerySpanDegrees = 10;

    private GlobeBounds(double south, double north, double west, double east)
    {
        South = south;
        North = north;
        West = west;
        East = east;
    }

    public double South { get; }

    public double North { get; }

    public double West { get; }

    public double East { get; }

    /// <summary>
    /// Whether this box straddles the antimeridian, so that <see cref="West"/> is east of
    /// <see cref="East"/>.
    /// </summary>
    /// <remarks>
    /// A real and ordinary state, not an error: a map centred on Fiji has its left edge at 178 and
    /// its right edge at -178. A query must then match longitudes *outside* the interval rather
    /// than inside it, which is why this is asked rather than normalised away.
    /// </remarks>
    public bool CrossesAntimeridian => West > East;

    /// <summary>The height of the box in degrees.</summary>
    public double LatitudeSpan => North - South;

    /// <summary>
    /// The width of the box in degrees, measured the way the box actually runs.
    /// </summary>
    public double LongitudeSpan => CrossesAntimeridian
        ? East - West + 360
        : East - West;

    /// <summary>
    /// Builds the bounds, refusing a rectangle that is not one.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <strong>The two axes are treated differently, and deliberately.</strong> A box whose north
    /// edge is below its south edge is not a rectangle in any projection - there is no reading of it
    /// that means anything, so it is refused. A box whose west edge is east of its east edge is a
    /// perfectly ordinary box crossing the antimeridian, and is honoured as one.
    /// </para>
    /// <para>
    /// Refused rather than quietly swapped. The journey history's rule applies - answering a
    /// different question than the one asked is worse than answering nothing - and swapping would
    /// turn a client's off-by-one into a silently wrong map rather than a visible error.
    /// </para>
    /// </remarks>
    public static GlobeBounds Create(double south, double north, double west, double east)
    {
        if (!Geo.IsValidLatitude(south) || !Geo.IsValidLatitude(north))
        {
            throw new DomainException("Globe bounds need valid latitudes.");
        }

        if (!Geo.IsValidLongitude(west) || !Geo.IsValidLongitude(east))
        {
            throw new DomainException("Globe bounds need valid longitudes.");
        }

        if (north < south)
        {
            throw new DomainException(
                "The northern edge of the bounds is below the southern edge.");
        }

        return new GlobeBounds(south, north, west, east);
    }

    /// <summary>
    /// Refuses a box wider than a query can answer honestly, with advice the client can act on.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Enforced by the query that has the limit rather than by the constructor, so the rule has one
    /// definition and the rectangle keeps one meaning. A refusal a client cannot act on is just a
    /// failure, so the message says which of the two things to do about it.
    /// </para>
    /// </remarks>
    public void EnsureSpanAtMost(double maxSpanDegrees)
    {
        if (LatitudeSpan > maxSpanDegrees || LongitudeSpan > maxSpanDegrees)
        {
            throw new DomainException(
                $"Globe bounds may span at most {maxSpanDegrees} degrees on each axis. " +
                "Zoom in, or ask for clusters.");
        }
    }

    /// <summary>Whether a published point falls inside these bounds.</summary>
    /// <remarks>
    /// The same test the database performs, kept here so the rule has one definition and the SQL
    /// can be checked against it. Inclusive on every edge: a point exactly on a boundary belongs to
    /// both adjacent views, which draws it twice at worst and never drops it.
    /// </remarks>
    public bool Contains(double latitude, double longitude)
    {
        if (latitude < South || latitude > North)
        {
            return false;
        }

        return CrossesAntimeridian
            ? longitude >= West || longitude <= East
            : longitude >= West && longitude <= East;
    }
}
