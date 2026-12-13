using MomentPath.Domain.Common;
using MomentPath.Domain.Tracking;

namespace MomentPath.Domain.Privacy;

/// <summary>
/// A coordinate that may be shown on a public surface: approximate, and known to be approximate.
/// </summary>
/// <remarks>
/// <para>
/// <strong>A separate type from a latitude and a longitude, because the whole privacy model rests
/// on the two never being interchangeable.</strong> Privacy by type (A-01) puts exact coordinates
/// outside any contract a public endpoint can reach, and a pair of bare doubles would defeat that
/// the first time somebody assigned the wrong pair to the right field. A compiler error is the only
/// review that happens every time.
/// </para>
/// <para>
/// <strong>Stored to three decimal places, deliberately coarser than the data it comes from.</strong>
/// The derived and public tiers were specified as <c>decimal(9,6)</c> (A-03), which resolves to
/// about 0.11 m - and publishing a point that is a kilometre out to a tenth of a metre states a
/// precision the value does not have. Three places is about 111 m, which is still finer than the
/// error it carries, and it also discards the low-order digits where any residual correlation with
/// the true coordinate would live.
/// </para>
/// </remarks>
public readonly record struct PublicCoordinate
{
    /// <summary>How many decimal places a published coordinate keeps.</summary>
    public const int DecimalPlaces = 3;

    /// <summary>
    /// The furthest rounding alone can move a point, in metres.
    /// </summary>
    /// <remarks>
    /// Half a step in each axis is about 55.6 m at the equator and less elsewhere, so the diagonal
    /// is under 79 m. Rounded up to 80. It is a named constant because the published error is the
    /// sum of this and the offset, and a caller reasoning about "how far out is this?" should not
    /// have to rediscover the arithmetic.
    /// </remarks>
    public const double RoundingSlackMeters = 80;

    private PublicCoordinate(double latitude, double longitude)
    {
        Latitude = latitude;
        Longitude = longitude;
    }

    public double Latitude { get; }

    public double Longitude { get; }

    /// <summary>
    /// Rounds a coordinate to publishable precision, refusing one that is not on the Earth.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The only way to make one. There is deliberately no constructor that takes an exact
    /// coordinate and keeps it: every value of this type has been through the rounding, so no
    /// instance can carry a coordinate at full precision even if one were handed in.
    /// </para>
    /// <para>
    /// <see cref="MidpointRounding.ToEven"/> is stated rather than left to the default, because
    /// this value is computed once and stored for ever (A-02) and a test that recomputes it has to
    /// agree with what was written years earlier.
    /// </para>
    /// </remarks>
    public static PublicCoordinate Round(double latitude, double longitude)
    {
        if (!Geo.IsValidLatitude(latitude) || !Geo.IsValidLongitude(longitude))
        {
            throw new DomainException("A public coordinate needs a valid coordinate.");
        }

        return new PublicCoordinate(
            Math.Round(latitude, DecimalPlaces, MidpointRounding.ToEven),
            Math.Round(longitude, DecimalPlaces, MidpointRounding.ToEven));
    }
}
