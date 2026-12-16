using System.Security.Cryptography;
using MomentPath.Domain.Common;
using MomentPath.Domain.Tracking;

namespace MomentPath.Domain.Privacy;

/// <summary>
/// Turns a real place into the point Globe is allowed to show (A-02).
/// </summary>
/// <remarks>
/// <para>
/// A deterministic offset keyed on a server secret moves the published point up to a kilometre
/// from the real one. Deterministic, because re-randomising per request would let an observer
/// average repeated reads and recover the true centre; keyed on a secret, because an offset
/// anybody can recompute is not an offset.
/// </para>
/// <para>
/// <strong>The offset is derived from the place, not from the Moment, and that is a correction to
/// the design as written.</strong> A-02 specifies <c>HMAC(serverSecret, momentId)</c>. Keyed on the
/// Moment, every Moment captured at one place gets its own independent offset around the same true
/// point - and the mean of n independent offsets converges on that point, with the error falling as
/// the radius over the square root of n. Twenty public Moments taken at home would locate it to
/// about 220 m, a hundred to about 100 m. The attack needs no cleverness and no extra data,
/// because Globe's purpose is to publish exactly those points, and **clustering performs the
/// averaging on the observer's behalf** - which is the leakage surface R-04 already names as
/// "cluster centroids at high zoom", without connecting it to this.
/// </para>
/// <para>
/// Keyed on the location anchor instead, every Moment at one place publishes the *same* point. The
/// mean of n identical points is that point, which was already public, so repetition reveals
/// nothing at all. An observer learns "somewhere within a kilometre of here" from one Moment and
/// learns exactly that from a thousand. The product already has the right object for this: the
/// anchor is the product's own notion of a place (D-49), and one anchor commonly carries several
/// Moments.
/// </para>
/// <para>
/// <strong>What this does not protect against, stated plainly.</strong> If the server secret
/// leaks, every published point can be turned back into its true one - the offset is reversible to
/// anybody holding the key, which is what makes it a secret rather than a parameter. Anchors belong
/// to a user, so two people capturing at the same place publish two different points; that keeps
/// the surface from cross-linking them, at the cost of one real place appearing twice on the map.
/// And a user who publishes from a place visited once still publishes a point within a kilometre of
/// it, which is the protection the approved rules ask for and not more.
/// </para>
/// </remarks>
public static class PublicLocationProjector
{
    /// <summary>
    /// How far a published point may be moved from the real one, in metres.
    /// </summary>
    /// <remarks>
    /// "Approximately one kilometre" (A-02), taken literally as a disc of this radius. An
    /// engineering figure rather than a user's, like the media ceilings (I-35): the approved rules
    /// say public location is approximated, not by how much.
    /// </remarks>
    public const double OffsetRadiusMeters = 1_000;

    /// <summary>
    /// The side of the privacy cell, in degrees. About 445 m of latitude.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <strong>Every place of one user inside one cell publishes the same point (D-84).</strong>
    /// Keying the offset on the anchor stopped repetition at <em>one</em> place from averaging away
    /// (D-72), but two anchors are two independent offsets, so a home, a cafe and a gym within a
    /// few hundred metres were three independent samples around that cluster - averaging down as
    /// roughly the radius over the square root of the count, about 500 m for four of them. Cells
    /// collapse them to one point, and the mean of identical points is that point.
    /// </para>
    /// <para>
    /// Not <see cref="GeoGrid.CellSizeDegrees"/>, which is four times finer and exists for an
    /// entirely different job: that grid "never decides anything" and only narrows a lookup, while
    /// this one decides what is published. Sharing a constant between them would tie a privacy
    /// boundary to a query optimisation.
    /// </para>
    /// <para>
    /// The size is a judgement, not a derivation: large enough to hold the handful of places a
    /// person has around one neighbourhood, small enough that the bound below stays the "about a
    /// kilometre" every screen states. A cell has edges, so two places either side of one publish
    /// independently - the protection is uneven in a way a radius would not be, which D-84 records
    /// as a cost rather than hiding.
    /// </para>
    /// </remarks>
    public const double PrivacyCellDegrees = 0.004;

    /// <summary>
    /// How far a place can sit from the centre of its own cell, in metres.
    /// </summary>
    /// <remarks>
    /// Half the diagonal, at the equator, where a degree of longitude is widest - so it is the
    /// worst case everywhere. The published point is computed from the cell's centre rather than
    /// from the place, which is what makes the points identical, so this distance is added to the
    /// error the offset already carries.
    /// </remarks>
    public const double CellHalfDiagonalMeters =
        PrivacyCellDegrees * MetersPerDegreeLatitude * 0.70710678118654752;

    /// <summary>
    /// The furthest a published point can be from the truth: offset, cell and rounding together.
    /// </summary>
    /// <remarks>
    /// <strong>This grew from 1,080 m to about 1,395 m when cells arrived (D-84)</strong>, because
    /// the point is now a cell's point rather than a place's. The offset is unchanged at a
    /// kilometre; the extra is how far a place can be from the centre it is published from. Stated
    /// honestly and drawn to scale rather than kept tidy: a circle smaller than the real error is a
    /// map that lies about itself. Points published before cells keep their old, smaller error, and
    /// a maximum remains true of them.
    /// </remarks>
    public const double MaxPublishedErrorMeters =
        OffsetRadiusMeters + CellHalfDiagonalMeters + PublicCoordinate.RoundingSlackMeters;

    /// <summary>The shortest server secret this will accept, in bytes.</summary>
    /// <remarks>
    /// Thirty-two, matching the output of the hash it keys. A short key here does not fail loudly
    /// the way a short signing key fails a handshake - it silently produces offsets somebody could
    /// search - so the floor is enforced rather than documented.
    /// </remarks>
    public const int MinimumSecretBytes = 32;

    /// <summary>
    /// Metres per degree of latitude, from the same sphere the distance function uses.
    /// </summary>
    /// <remarks>
    /// Derived from <see cref="Geo.EarthRadiusMeters"/> rather than written as 111,320, so that a
    /// point this places at 1,000 m is 1,000 m according to <see cref="Geo.DistanceMeters"/>. Two
    /// different Earths in one codebase is how a boundary test passes while being wrong.
    /// </remarks>
    private const double MetersPerDegreeLatitude = Math.PI * Geo.EarthRadiusMeters / 180;

    /// <summary>
    /// The smallest cosine of latitude used when converting metres east to degrees.
    /// </summary>
    /// <remarks>
    /// Degrees of longitude collapse towards the poles, so the conversion divides by a number
    /// approaching zero and the offset explodes. Clamped at a latitude of about 89.4 degrees, past
    /// which the longitude offset stops being meaningful anyway - every longitude is within a few
    /// kilometres of every other. Nobody captures a Moment there; it is clamped because an
    /// unclamped divide produces an infinity that fails a validity check far from here.
    /// </remarks>
    private const double MinimumLatitudeCosine = 0.01;

    /// <summary>
    /// The point to publish for a place, computed once and then stored for ever.
    /// </summary>
    /// <param name="serverSecret">
    /// The key. Never derived from anything a client sends, and never stored next to the published
    /// points it protects.
    /// </param>
    /// <param name="userId">
    /// The owner. Keyed per user so that two people capturing at one place still publish two
    /// different points, which is what keeps this surface from cross-linking them - unchanged from
    /// when the key was the anchor, and the reason the key is not the cell alone.
    /// </param>
    /// <param name="latitude">The anchor's true latitude.</param>
    /// <param name="longitude">The anchor's true longitude.</param>
    /// <remarks>
    /// <para>
    /// The offset is uniform over the disc, which takes one detail that is easy to get wrong: the
    /// radius is scaled by the <em>square root</em> of a uniform value, not by the value itself.
    /// Scaling linearly would concentrate the published point near the centre - half of them inside
    /// half the radius instead of a quarter - which is to say it would make the published point a
    /// better estimate of the truth than it is supposed to be. There is a test whose only job is to
    /// catch that.
    /// </para>
    /// <para>
    /// Pure, so it can be recomputed and checked years later against what was stored, and so the
    /// domain keeps no dependency on where the secret comes from.
    /// </para>
    /// </remarks>
    public static PublicCoordinate Project(
        ReadOnlySpan<byte> serverSecret,
        Guid userId,
        double latitude,
        double longitude)
    {
        if (serverSecret.Length < MinimumSecretBytes)
        {
            throw new DomainException(
                $"A public location secret must be at least {MinimumSecretBytes} bytes.");
        }

        if (userId == Guid.Empty)
        {
            throw new DomainException("A public location needs the user it belongs to.");
        }

        if (!Geo.IsValidLatitude(latitude) || !Geo.IsValidLongitude(longitude))
        {
            throw new DomainException("A public location needs a valid coordinate.");
        }

        // The cell the place falls in, and the centre it will be published from. Both axes are
        // floored, so a cell owns its south-west corner and the arithmetic is the same either side
        // of zero - a `(int)` cast would round towards zero instead and make the cells straddling
        // the equator and the prime meridian twice the size of every other.
        var latitudeIndex = (long)Math.Floor(latitude / PrivacyCellDegrees);
        var longitudeIndex = (long)Math.Floor(longitude / PrivacyCellDegrees);

        var cellLatitude = (latitudeIndex + 0.5) * PrivacyCellDegrees;
        var cellLongitude = (longitudeIndex + 0.5) * PrivacyCellDegrees;

        // User and cell, never the place: two places in one cell must produce identical bytes here,
        // which is the whole mechanism. Thirty-two bytes, written big-endian so the key does not
        // depend on the machine's byte order.
        Span<byte> key = stackalloc byte[32];

        userId.TryWriteBytes(key);
        System.Buffers.Binary.BinaryPrimitives.WriteInt64BigEndian(key[16..24], latitudeIndex);
        System.Buffers.Binary.BinaryPrimitives.WriteInt64BigEndian(key[24..32], longitudeIndex);

        Span<byte> digest = stackalloc byte[HMACSHA256.HashSizeInBytes];

        HMACSHA256.HashData(serverSecret, key, digest);

        // Two independent uniforms, taken from halves of the digest that do not overlap. Deriving
        // both from the same bytes would correlate the angle with the distance and carve the disc
        // into a spiral.
        var radiusFraction = UnitInterval(digest[..8]);
        var angleFraction = UnitInterval(digest[8..16]);

        var radius = OffsetRadiusMeters * Math.Sqrt(radiusFraction);
        var angle = 2 * Math.PI * angleFraction;

        var northMeters = radius * Math.Cos(angle);
        var eastMeters = radius * Math.Sin(angle);

        // From the cell's centre, not from the place. This is what makes every place in the cell
        // publish one point; publishing from each place's own coordinate would share the offset
        // *vector* instead, which keeps the points near their places but leaves their differences
        // exactly equal to the true differences - the shape of a user's neighbourhood, published.
        var offsetLatitude = cellLatitude + (northMeters / MetersPerDegreeLatitude);

        // Clamped rather than wrapped: a point pushed past a pole has not arrived on the other
        // side of the Earth, it has run out of latitude.
        offsetLatitude = Math.Clamp(offsetLatitude, Geo.MinLatitude, Geo.MaxLatitude);

        var cosine = Math.Max(
            Math.Abs(Math.Cos(cellLatitude * Math.PI / 180)),
            MinimumLatitudeCosine);

        var offsetLongitude =
            cellLongitude + (eastMeters / (MetersPerDegreeLatitude * cosine));

        return PublicCoordinate.Round(offsetLatitude, WrapLongitude(offsetLongitude));
    }

    /// <summary>Eight bytes read as a value in [0, 1).</summary>
    /// <remarks>
    /// The top 53 bits only, which is every bit a double can hold without rounding. Dividing the
    /// full 64 would round to exactly 1 for the largest inputs, and a radius fraction of 1 is
    /// outside the half-open interval the geometry assumes.
    /// </remarks>
    private static double UnitInterval(ReadOnlySpan<byte> bytes)
    {
        var value = System.Buffers.Binary.BinaryPrimitives.ReadUInt64BigEndian(bytes);

        return (value >> 11) * (1.0 / (1UL << 53));
    }

    /// <summary>Brings a longitude back inside [-180, 180].</summary>
    /// <remarks>
    /// Wrapped rather than clamped, because longitude does meet itself: a place just east of the
    /// antimeridian offset further east is just west of it, and clamping would pin a published
    /// point to the line itself and mark every Moment near it as being in the same place.
    /// </remarks>
    private static double WrapLongitude(double longitude)
    {
        var wrapped = (longitude + 180) % 360;

        if (wrapped < 0)
        {
            wrapped += 360;
        }

        return wrapped - 180;
    }
}
