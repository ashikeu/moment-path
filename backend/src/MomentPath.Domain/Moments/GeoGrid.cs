using MomentPath.Domain.Tracking;

namespace MomentPath.Domain.Moments;

/// <summary>
/// A coarse grid over the Earth, used only to find candidate locations cheaply.
/// </summary>
/// <remarks>
/// <para>
/// <strong>This grid never decides anything.</strong> It narrows a lookup to a handful of rows so
/// that "is there already a location near here?" is an indexed equality match rather than a
/// distance computation across every location the user has ever recorded. The decision itself is
/// always the radius test in <see cref="MomentLocation.IsWithinRadiusOf"/>.
/// </para>
/// <para>
/// That separation is the whole point of the hybrid approach (D-49). Grouping *by* grid cell would
/// be cheaper still, and wrong: standing where four cells meet, a user would get a fresh free tier
/// in each by stepping a metre, while two captures 10 m apart could land in different cells and two
/// 140 m apart could share one diagonally. Using the grid only as a search hint removes the cliff
/// entirely, because membership is decided by distance.
/// </para>
/// <para>
/// No spatial index is needed as a result, which is why Phase 5 adds none - consistent with
/// Phase 3 and Phase 4 declining to add one before a query needed it.
/// </para>
/// </remarks>
public static class GeoGrid
{
    /// <summary>
    /// The grid step in degrees of latitude, about 111 m at the equator.
    /// </summary>
    /// <remarks>
    /// Deliberately a little larger than <see cref="MomentLimits.SameLocationRadiusMeters"/>, so
    /// that a point and everything within the radius of it always lie inside the 3x3 block of
    /// cells around it. If the step were smaller than the radius, a neighbour could sit two cells
    /// away and be missed by the search - which would silently create a second location a few
    /// metres from the first, and silently hand the user a second free tier.
    /// </remarks>
    public const double CellSizeDegrees = 0.001;

    /// <summary>
    /// The cell containing a coordinate, as a stable string key.
    /// </summary>
    /// <remarks>
    /// A string rather than two integers because it is stored as one indexed column and compared
    /// with a single equality. Formatted with an invariant culture and a sign, so the key for a
    /// place never depends on the server's locale.
    /// </remarks>
    public static string CellKey(double latitude, double longitude)
    {
        if (!Geo.IsValidLatitude(latitude) || !Geo.IsValidLongitude(longitude))
        {
            throw new ArgumentOutOfRangeException(
                nameof(latitude),
                "A grid cell needs a valid coordinate.");
        }

        var (latitudeIndex, longitudeIndex) = CellIndex(latitude, longitude);

        return FormatKey(latitudeIndex, longitudeIndex);
    }

    /// <summary>
    /// The nine cells covering a coordinate and everything within the same-location radius of it.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Nine rather than one, because a coordinate near a cell edge has neighbours in the adjacent
    /// cells, and a search that looked only in its own cell would miss them. Nine is sufficient
    /// precisely because <see cref="CellSizeDegrees"/> exceeds the radius.
    /// </para>
    /// <para>
    /// Longitude wraps at the antimeridian, so the keys either side of +/-180 are neighbours and are
    /// returned as such. Latitude does not wrap: there is no cell above the pole, so the block is
    /// clamped there rather than folded over, which would return cells on the opposite side of the
    /// planet.
    /// </para>
    /// </remarks>
    public static IReadOnlyList<string> NeighbouringCellKeys(double latitude, double longitude)
    {
        var (latitudeIndex, longitudeIndex) = CellIndex(latitude, longitude);

        var longitudeCells = (int)Math.Round(360 / CellSizeDegrees);
        var maxLatitudeIndex = (int)Math.Floor(90 / CellSizeDegrees);
        var minLatitudeIndex = (int)Math.Floor(-90 / CellSizeDegrees);

        var keys = new List<string>(9);

        for (var latitudeOffset = -1; latitudeOffset <= 1; latitudeOffset++)
        {
            var neighbourLatitude = latitudeIndex + latitudeOffset;

            if (neighbourLatitude < minLatitudeIndex || neighbourLatitude > maxLatitudeIndex)
            {
                continue;
            }

            for (var longitudeOffset = -1; longitudeOffset <= 1; longitudeOffset++)
            {
                // Modulo arithmetic that stays positive, so a cell just west of -180 wraps to the
                // far east rather than producing a negative index that matches nothing.
                var neighbourLongitude =
                    ((longitudeIndex + longitudeOffset) % longitudeCells + longitudeCells) %
                    longitudeCells;

                keys.Add(FormatKey(neighbourLatitude, neighbourLongitude));
            }
        }

        return keys;
    }

    private static (int Latitude, int Longitude) CellIndex(double latitude, double longitude)
    {
        var latitudeIndex = (int)Math.Floor(latitude / CellSizeDegrees);

        // Longitude is normalised into [0, 360) before being divided, so that the index is
        // non-negative and the wrap at the antimeridian is arithmetic rather than a special case.
        var normalisedLongitude = longitude + 180;
        var longitudeIndex = (int)Math.Floor(normalisedLongitude / CellSizeDegrees);

        var longitudeCells = (int)Math.Round(360 / CellSizeDegrees);

        // A longitude of exactly +180 normalises to 360 and would index one cell past the end.
        longitudeIndex = Math.Clamp(longitudeIndex, 0, longitudeCells - 1);

        return (latitudeIndex, longitudeIndex);
    }

    private static string FormatKey(int latitudeIndex, int longitudeIndex) =>
        string.Create(
            System.Globalization.CultureInfo.InvariantCulture,
            $"{latitudeIndex}:{longitudeIndex}");
}
