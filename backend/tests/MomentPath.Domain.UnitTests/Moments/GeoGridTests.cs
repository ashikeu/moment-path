using MomentPath.Domain.Moments;
using MomentPath.Domain.Tracking;

namespace MomentPath.Domain.UnitTests.Moments;

/// <summary>
/// Tests for the candidate-lookup grid.
/// </summary>
/// <remarks>
/// The property that actually matters is the last group: **everything within the same-location
/// radius of a point must be findable in that point's nine neighbouring cells.** If it is not, the
/// lookup silently misses a nearby anchor, silently creates a second one a few metres away, and
/// silently hands the user a second free tier. That is a monetisation hole that would never show up
/// as an error.
/// </remarks>
public sealed class GeoGridTests
{
    private const double Latitude = 23.8103;
    private const double Longitude = 90.4125;

    [Fact]
    public void CellKey_IsStableForTheSamePoint()
    {
        Assert.Equal(
            GeoGrid.CellKey(Latitude, Longitude),
            GeoGrid.CellKey(Latitude, Longitude));
    }

    [Fact]
    public void CellKey_IsTheSameForTwoPointsInOneCell()
    {
        // A cell is about 111 m, so a few metres apart lands in the same one.
        Assert.Equal(
            GeoGrid.CellKey(Latitude, Longitude),
            GeoGrid.CellKey(Latitude + 0.00001, Longitude + 0.00001));
    }

    [Fact]
    public void CellKey_DiffersForPointsFarApart()
    {
        Assert.NotEqual(
            GeoGrid.CellKey(Latitude, Longitude),
            GeoGrid.CellKey(Latitude + 1, Longitude + 1));
    }

    [Fact]
    public void CellKey_RefusesAnInvalidCoordinate()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => GeoGrid.CellKey(91, Longitude));
        Assert.Throws<ArgumentOutOfRangeException>(() => GeoGrid.CellKey(Latitude, 181));
        Assert.Throws<ArgumentOutOfRangeException>(() => GeoGrid.CellKey(double.NaN, Longitude));
    }

    [Fact]
    public void CellKey_HandlesTheExtremesWithoutThrowing()
    {
        Assert.NotEmpty(GeoGrid.CellKey(90, 180));
        Assert.NotEmpty(GeoGrid.CellKey(-90, -180));
        Assert.NotEmpty(GeoGrid.CellKey(0, 0));
    }

    [Fact]
    public void Neighbours_IncludeTheCellItself()
    {
        var key = GeoGrid.CellKey(Latitude, Longitude);

        Assert.Contains(key, GeoGrid.NeighbouringCellKeys(Latitude, Longitude));
    }

    [Fact]
    public void Neighbours_AreNineCellsInTheOrdinaryCase()
    {
        Assert.Equal(9, GeoGrid.NeighbouringCellKeys(Latitude, Longitude).Count);
    }

    [Fact]
    public void Neighbours_AreDistinct()
    {
        var keys = GeoGrid.NeighbouringCellKeys(Latitude, Longitude);

        Assert.Equal(keys.Count, keys.Distinct().Count());
    }

    [Fact]
    public void Neighbours_WrapAcrossTheAntimeridian()
    {
        // Just west of +180. The cells just east of -180 are its true neighbours, and a search
        // that did not wrap would miss an anchor a few metres away across the line.
        var nearDateLine = GeoGrid.NeighbouringCellKeys(0, 179.9999);

        Assert.Equal(9, nearDateLine.Count);
        Assert.Contains(GeoGrid.CellKey(0, -179.9999), nearDateLine);
    }

    [Fact]
    public void Neighbours_ClampAtThePoleRatherThanFoldingOver()
    {
        // There is no cell above the pole. Folding over would return cells on the opposite side of
        // the planet, which would make two anchors 20,000 km apart look like candidates.
        var atPole = GeoGrid.NeighbouringCellKeys(90, Longitude);

        Assert.True(atPole.Count < 9);
        Assert.NotEmpty(atPole);
    }

    [Fact]
    public void CellSize_IsLargerThanTheSameLocationRadius()
    {
        // The invariant the nine-cell search depends on. A cell smaller than the radius would put
        // some in-radius points two cells away, outside the block that gets searched.
        var cellHeightMeters = Geo.DistanceMeters(0, 0, GeoGrid.CellSizeDegrees, 0);

        Assert.True(
            cellHeightMeters > MomentLimits.SameLocationRadiusMeters,
            $"a cell is {cellHeightMeters:0} m but the radius is " +
            $"{MomentLimits.SameLocationRadiusMeters} m");
    }

    [Fact]
    public void Neighbours_ContainEveryPointInsideTheRadius()
    {
        // The property the whole hybrid approach rests on, checked by brute force rather than by
        // argument: walk a ring of points at the radius in every direction and assert each one's
        // cell is in the nine being searched.
        var neighbours = GeoGrid.NeighbouringCellKeys(Latitude, Longitude).ToHashSet();

        var metresPerDegreeLatitude = Geo.DistanceMeters(Latitude, Longitude, Latitude + 1, Longitude);
        var metresPerDegreeLongitude = Geo.DistanceMeters(Latitude, Longitude, Latitude, Longitude + 1);

        for (var bearing = 0; bearing < 360; bearing++)
        {
            var radians = bearing * Math.PI / 180;

            // Step to exactly the radius in this direction.
            var offsetLatitude =
                MomentLimits.SameLocationRadiusMeters * Math.Cos(radians) / metresPerDegreeLatitude;
            var offsetLongitude =
                MomentLimits.SameLocationRadiusMeters * Math.Sin(radians) / metresPerDegreeLongitude;

            var key = GeoGrid.CellKey(Latitude + offsetLatitude, Longitude + offsetLongitude);

            Assert.Contains(key, neighbours);
        }
    }

    [Fact]
    public void Neighbours_ContainEveryInRadiusPointFromACellCorner()
    {
        // The hardest position for the search: a point as close to a cell boundary as the grid
        // allows, where the radius spills furthest into adjacent cells.
        var cornerLatitude = Math.Floor(Latitude / GeoGrid.CellSizeDegrees) * GeoGrid.CellSizeDegrees;
        var cornerLongitude =
            (Math.Floor((Longitude + 180) / GeoGrid.CellSizeDegrees) * GeoGrid.CellSizeDegrees) - 180;

        var neighbours = GeoGrid.NeighbouringCellKeys(cornerLatitude, cornerLongitude).ToHashSet();

        var metresPerDegreeLatitude =
            Geo.DistanceMeters(cornerLatitude, cornerLongitude, cornerLatitude + 1, cornerLongitude);
        var metresPerDegreeLongitude =
            Geo.DistanceMeters(cornerLatitude, cornerLongitude, cornerLatitude, cornerLongitude + 1);

        for (var bearing = 0; bearing < 360; bearing++)
        {
            var radians = bearing * Math.PI / 180;

            var offsetLatitude =
                MomentLimits.SameLocationRadiusMeters * Math.Cos(radians) / metresPerDegreeLatitude;
            var offsetLongitude =
                MomentLimits.SameLocationRadiusMeters * Math.Sin(radians) / metresPerDegreeLongitude;

            var key = GeoGrid.CellKey(
                cornerLatitude + offsetLatitude,
                cornerLongitude + offsetLongitude);

            Assert.Contains(key, neighbours);
        }
    }
}
