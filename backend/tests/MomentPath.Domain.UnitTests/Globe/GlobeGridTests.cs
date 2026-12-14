using MomentPath.Domain.Common;
using MomentPath.Domain.Globe;
using MomentPath.Domain.Privacy;

namespace MomentPath.Domain.UnitTests.Globe;

/// <summary>
/// The lattice Globe counts on (G-01, D-75).
/// </summary>
/// <remarks>
/// <para>
/// Two of these are worth reading before the rest. <see cref="TheFinestGridIsTheOneThePublishedPrecisionSupports"/>
/// is the derivation of the zoom range from the published coordinate's own precision, which is the
/// reason there is a maximum at all. <see cref="EveryBoxIsAnswerableBySomeQueryAtSomeZoom"/> is the
/// property that makes two queries with two different brakes into one usable surface rather than a
/// pair with a gap between them.
/// </para>
/// </remarks>
public sealed class GlobeGridTests
{
    /// <summary>The smallest difference two published coordinates can have.</summary>
    private static double CoordinateStep => Math.Pow(10, -PublicCoordinate.DecimalPlaces);

    [Fact]
    public void TheFinestGridIsTheOneThePublishedPrecisionSupports()
    {
        // **The derivation, asserted both ways.** A cell at the finest zoom is still wider than the
        // step between two published coordinates, and one zoom finer would not be - at which point
        // every cell holds at most one distinct published value and clustering groups nothing. The
        // constant is computed from PublicCoordinate.DecimalPlaces rather than written down, so
        // publishing to four places one day would move it on its own.
        Assert.True(
            GlobeGrid.CellSizeAt(GlobeGrid.MaxZoom) >= CoordinateStep,
            "The finest cell is narrower than the step between two published points.");

        Assert.True(
            GlobeGrid.CellSizeAt(GlobeGrid.MaxZoom + 1) < CoordinateStep,
            "There is a finer grid that would still group something, so MaxZoom is too shallow.");
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(100)]
    public void AZoomOutsideTheRangeIsRefusedWithAdvice(int zoom)
    {
        var refusal = Record.Exception(() => GlobeGrid.AtZoom(zoom));

        Assert.IsType<DomainException>(refusal);

        // A limit a client cannot act on is just a failure. This one names the alternative.
        Assert.Contains("Moments themselves", refusal.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void TheCoarsestGridIsFourCellsAndTheWorldFitsInThem()
    {
        var grid = GlobeGrid.AtZoom(GlobeGrid.MinZoom);

        Assert.Equal(180, grid.CellSizeDegrees, 9);
        Assert.Equal(2, grid.ColumnCount);
        Assert.Equal(1, grid.RowCount);

        // Latitude spans half as far as longitude, so the coarsest grid is two cells wide and one
        // tall rather than square in count.
        Assert.Equal(2, grid.CellsWithin(GlobeBounds.Create(-90, 90, -180, 180)));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(7)]
    [InlineData(14)]
    public void ACellIsHalfTheWidthOfTheOneAZoomAbove(int zoom)
    {
        Assert.Equal(
            GlobeGrid.CellSizeAt(zoom) / 2,
            GlobeGrid.CellSizeAt(zoom + 1),
            12);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    [InlineData(9)]
    [InlineData(16)]
    public void TheLatticeCoversTheWholeWorldAtEveryZoom(int zoom)
    {
        var grid = GlobeGrid.AtZoom(zoom);

        Assert.Equal(360, grid.ColumnCount * grid.CellSizeDegrees, 9);
        Assert.Equal(180, grid.RowCount * grid.CellSizeDegrees, 9);
    }

    [Theory]
    [InlineData(23.777, 90.404, 6)]
    [InlineData(-33.9, 151.2, 11)]
    [InlineData(64.1, -21.9, 4)]
    [InlineData(-54.8, -68.3, 9)]
    public void ACoordinateLandsInACellWhoseBoundsContainIt(
        double latitude,
        double longitude,
        int zoom)
    {
        // The two halves of the grid agreeing: the cell a point is assigned to is the cell whose
        // rectangle holds it. An off-by-one in either would draw a cluster next door to its Moments.
        var grid = GlobeGrid.AtZoom(zoom);

        var cell = grid.CellBounds(grid.ColumnOf(longitude), grid.RowOf(latitude));

        Assert.True(
            cell.Contains(latitude, longitude),
            $"Zoom {zoom} put ({latitude}, {longitude}) in a cell that does not contain it.");
    }

    [Fact]
    public void TheSouthWestCornerOfTheWorldIsTheFirstCell()
    {
        var grid = GlobeGrid.AtZoom(5);

        Assert.Equal(0, grid.ColumnOf(-180));
        Assert.Equal(0, grid.RowOf(-90));
    }

    [Fact]
    public void TheLastCellIsClosedAtBothEndsRatherThanLettingAPointFallOffTheGrid()
    {
        // **A published point can be exactly 180 or exactly 90**: rounding to three places lands
        // there about once in three hundred thousand places. Half-open cells cannot cover a closed
        // interval, so the outermost cell owns its far edge. The database's FLOOR has no such
        // clamp, which is why the store merges the overflow after reading - and why this is
        // asserted here, as the definition the store is matching.
        var grid = GlobeGrid.AtZoom(5);

        Assert.Equal(grid.ColumnCount - 1, grid.ColumnOf(180));
        Assert.Equal(grid.RowCount - 1, grid.RowOf(90));

        Assert.Equal(grid.ColumnCount - 1, grid.ClampColumn(grid.ColumnCount));
        Assert.Equal(grid.RowCount - 1, grid.ClampRow(grid.RowCount));
    }

    [Fact]
    public void TheOutermostCellsDoNotClaimGroundBeyondTheWorld()
    {
        var grid = GlobeGrid.AtZoom(6);

        var northEast = grid.CellBounds(grid.ColumnCount - 1, grid.RowCount - 1);

        Assert.Equal(90, northEast.North, 9);
        Assert.Equal(180, northEast.East, 9);

        var southWest = grid.CellBounds(0, 0);

        Assert.Equal(-90, southWest.South, 9);
        Assert.Equal(-180, southWest.West, 9);
    }

    [Theory]
    [InlineData(-1, 0)]
    [InlineData(0, -1)]
    [InlineData(64, 0)]
    [InlineData(0, 32)]
    public void ACellThatIsNotOnTheGridIsRefused(int column, int row)
    {
        // Zoom 5 is 64 columns by 32 rows, so each of these is exactly one past an edge.
        Assert.Throws<DomainException>(() => GlobeGrid.AtZoom(5).CellBounds(column, row));
    }

    [Fact]
    public void AdjacentCellsMeetExactlyRatherThanOverlappingOrLeavingAGap()
    {
        // Tiling, checked on the seam: the east edge of one cell is the west edge of the next, to
        // the last bit. A gap would drop Moments from every view; an overlap would double-count
        // them. Inclusive bounds mean a point exactly on the seam is in both cells, which draws it
        // twice at worst - but the grid assigns it to exactly one, which is what ColumnOf settles.
        var grid = GlobeGrid.AtZoom(8);

        foreach (var column in new[] { 0, 1, 127, 254 })
        {
            Assert.Equal(
                grid.CellBounds(column, 10).East,
                grid.CellBounds(column + 1, 10).West,
                12);
        }

        foreach (var row in new[] { 0, 1, 63, 126 })
        {
            Assert.Equal(
                grid.CellBounds(10, row).North,
                grid.CellBounds(10, row + 1).South,
                12);
        }
    }

    [Fact]
    public void ABoxCoveringOneCellCountsAsOne()
    {
        var grid = GlobeGrid.AtZoom(10);
        var cell = grid.CellBounds(500, 300);

        // The cell's own rectangle, asked about at its own zoom. Inclusive edges mean this touches
        // the neighbours' boundaries, so the answer is the 2 by 2 block the seams belong to - the
        // honest count, since a client drawing that box does need those cells.
        Assert.Equal(4, grid.CellsWithin(cell));

        // Shrunk inside the seams, it is the one cell it looks like.
        var inside = GlobeBounds.Create(
            cell.South + (grid.CellSizeDegrees / 4),
            cell.North - (grid.CellSizeDegrees / 4),
            cell.West + (grid.CellSizeDegrees / 4),
            cell.East - (grid.CellSizeDegrees / 4));

        Assert.Equal(1, grid.CellsWithin(inside));
    }

    [Fact]
    public void TheWholeWorldFitsTheCapAtZoomFourAndNotAtZoomFive()
    {
        // The figure the cluster cap is justified by, asserted so the justification cannot quietly
        // stop being true. 32 by 16 at zoom 4, twice that each way at zoom 5.
        var world = GlobeBounds.Create(-90, 90, -180, 180);

        Assert.Equal(512, GlobeGrid.AtZoom(4).CellsWithin(world));
        Assert.Equal(2048, GlobeGrid.AtZoom(5).CellsWithin(world));
    }

    [Fact]
    public void ABoxAcrossTheAntimeridianCountsTheColumnsItActuallyTouches()
    {
        // The wrap, which a naive subtraction would report as nearly the whole world. This box is
        // two degrees wide; at zoom 6 a cell is 2.8125 degrees, so it touches two columns - the
        // last and the first - and the count must say two rather than 128.
        var grid = GlobeGrid.AtZoom(6);

        var crossing = GlobeBounds.Create(0, 1, 179, -179);

        Assert.True(crossing.CrossesAntimeridian);
        Assert.Equal(2, grid.CellsWithin(crossing));
    }

    [Fact]
    public void NoBoxCountsMoreCellsThanTheWorldHas()
    {
        // The guard behind the wrap arithmetic: a crossing box whose edges are far apart could
        // otherwise be counted as more columns than exist.
        var grid = GlobeGrid.AtZoom(3);

        var almostEverything = GlobeBounds.Create(-90, 90, -170, 170);
        var crossing = GlobeBounds.Create(-90, 90, 170, -170);

        var world = (long)grid.ColumnCount * grid.RowCount;

        Assert.True(grid.CellsWithin(almostEverything) <= world);
        Assert.True(grid.CellsWithin(crossing) <= world);
    }

    [Fact]
    public void EveryBoxIsAnswerableBySomeQueryAtSomeZoom()
    {
        // **Two queries, two different brakes, and no gap between them.** The point query refuses a
        // box wider than ten degrees; the cluster query refuses a lattice of more than a thousand
        // cells. If those two rules left a box that neither could answer, a client would reach a
        // zoom level at which the map simply stopped - so the overlap is asserted rather than
        // assumed.
        double[] spans = [0.001, 0.01, 0.2, 1, 9.99, 10, 11, 45, 180, 360];

        foreach (var span in spans)
        {
            var west = Math.Max(-180, -span / 2);

            var bounds = GlobeBounds.Create(
                Math.Max(-90, -Math.Min(span, 180) / 2),
                Math.Min(90, Math.Min(span, 180) / 2),
                west,
                west + Math.Min(span, 360));

            var answerable = Enumerable
                .Range(GlobeGrid.MinZoom, GlobeGrid.MaxZoom - GlobeGrid.MinZoom + 1)
                .Any(zoom => GlobeGrid.AtZoom(zoom).CellsWithin(bounds) <= 1024);

            Assert.True(answerable, $"No zoom can cluster a box spanning {span} degrees.");
        }
    }

    [Fact]
    public void EveryBoxThePointQueryAcceptsHasAUsefulZoomRatherThanOnlyACoarseOne()
    {
        // The overlap is not only non-empty, it is wide: a ten-degree box - the widest the point
        // query takes - still clusters at a zoom whose cells are a few tens of kilometres, which is
        // a useful map rather than a formality.
        var widest = GlobeBounds.Create(0, GlobeBounds.MaxPointQuerySpanDegrees, 0, GlobeBounds.MaxPointQuerySpanDegrees);

        var finest = Enumerable
            .Range(GlobeGrid.MinZoom, GlobeGrid.MaxZoom - GlobeGrid.MinZoom + 1)
            .Where(zoom => GlobeGrid.AtZoom(zoom).CellsWithin(widest) <= 1024)
            .Max();

        Assert.True(finest >= 8, $"The widest point-query box only clusters down to zoom {finest}.");
    }
}
