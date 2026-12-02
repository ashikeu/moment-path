using MomentPath.Domain.Tracking;

namespace MomentPath.Domain.UnitTests.Tracking;

public sealed class RouteSimplifierTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 1, 9, 0, 0, TimeSpan.Zero);

    private static RoutePoint Point(int secondsFromStart, double latitude, double longitude) =>
        new(Start.AddSeconds(secondsFromStart), latitude, longitude, 8);

    /// <summary>
    /// A straight north-south run with evenly spaced fixes, every one of them on the line.
    /// </summary>
    private static List<RoutePoint> StraightLine(int count)
    {
        var points = new List<RoutePoint>(count);

        for (var i = 0; i < count; i++)
        {
            points.Add(Point(i * 10, 23.8103 + (i * 0.0001), 90.4125));
        }

        return points;
    }

    [Fact]
    public void Simplify_LeavesTwoPointsAlone()
    {
        var points = StraightLine(2);

        Assert.Same(points, RouteSimplifier.Simplify(points, 10));
    }

    [Fact]
    public void Simplify_LeavesASinglePointAlone()
    {
        var points = StraightLine(1);

        Assert.Same(points, RouteSimplifier.Simplify(points, 10));
    }

    [Fact]
    public void Simplify_DoesNothingBelowTheMinimumTolerance()
    {
        // A sub-metre tolerance is below GPS accuracy and can remove nothing meaningful, so it is
        // treated as no request rather than as a full pass over every point.
        var points = StraightLine(50);

        Assert.Same(points, RouteSimplifier.Simplify(points, 0.5));
        Assert.Same(points, RouteSimplifier.Simplify(points, 0));
    }

    [Fact]
    public void Simplify_IgnoresANonFiniteTolerance()
    {
        var points = StraightLine(20);

        Assert.Same(points, RouteSimplifier.Simplify(points, double.NaN));
    }

    [Fact]
    public void Simplify_ReducesAStraightLineToItsEndpoints()
    {
        var points = StraightLine(40);

        var simplified = RouteSimplifier.Simplify(points, 5);

        Assert.Equal(2, simplified.Count);
        Assert.Equal(points[0], simplified[0]);
        Assert.Equal(points[^1], simplified[^1]);
    }

    [Fact]
    public void Simplify_KeepsACornerThatCarriesTheShape()
    {
        // A right-angle turn. Dropping the corner would redraw the route as the diagonal and show
        // the user walking through whatever the corner went around.
        var points = new List<RoutePoint>
        {
            Point(0, 23.8100, 90.4125),
            Point(10, 23.8110, 90.4125),
            Point(20, 23.8110, 90.4135),
        };

        var simplified = RouteSimplifier.Simplify(points, 10);

        Assert.Equal(3, simplified.Count);
    }

    [Fact]
    public void Simplify_DropsADetourSmallerThanTheTolerance()
    {
        // About a 1 m wobble off a straight line: inside GPS noise, and nothing a map should show.
        var points = new List<RoutePoint>
        {
            Point(0, 23.8100, 90.4125),
            Point(10, 23.8105, 90.41251),
            Point(20, 23.8110, 90.4125),
        };

        var simplified = RouteSimplifier.Simplify(points, 10);

        Assert.Equal(2, simplified.Count);
    }

    [Fact]
    public void Simplify_KeepsADetourLargerThanTheTolerance()
    {
        // The same shape as above, with the middle fix pushed about 100 m off the line.
        var points = new List<RoutePoint>
        {
            Point(0, 23.8100, 90.4125),
            Point(10, 23.8105, 90.4135),
            Point(20, 23.8110, 90.4125),
        };

        var simplified = RouteSimplifier.Simplify(points, 10);

        Assert.Equal(3, simplified.Count);
    }

    [Fact]
    public void Simplify_AlwaysKeepsTheFirstAndLastFix()
    {
        // The endpoints are where a journey, a pause or a gap begins and ends. If simplification
        // could move them, a segment would stop reporting the times it says it covers.
        var points = StraightLine(100);

        foreach (var tolerance in new[] { 1d, 10d, 100d, 100_000d })
        {
            var simplified = RouteSimplifier.Simplify(points, tolerance);

            Assert.Equal(points[0], simplified[0]);
            Assert.Equal(points[^1], simplified[^1]);
            Assert.True(simplified.Count >= 2);
        }
    }

    [Fact]
    public void Simplify_KeepsPointsInTheirOriginalOrder()
    {
        var points = new List<RoutePoint>
        {
            Point(0, 23.8100, 90.4125),
            Point(10, 23.8105, 90.4135),
            Point(20, 23.8110, 90.4125),
            Point(30, 23.8115, 90.4140),
            Point(40, 23.8120, 90.4125),
        };

        var simplified = RouteSimplifier.Simplify(points, 5);

        Assert.Equal(
            simplified.Select(point => point.RecordedAt).OrderBy(recordedAt => recordedAt),
            simplified.Select(point => point.RecordedAt));
    }

    [Fact]
    public void Simplify_KeepsFewerPointsAsTheToleranceGrows()
    {
        var points = new List<RoutePoint>();

        // A zigzag, so that there is genuinely something to remove at each tolerance.
        for (var i = 0; i < 80; i++)
        {
            var wobble = i % 2 == 0 ? 0.0003 : -0.0003;
            points.Add(Point(i * 10, 23.8103 + (i * 0.0002), 90.4125 + wobble));
        }

        var fine = RouteSimplifier.Simplify(points, 2);
        var coarse = RouteSimplifier.Simplify(points, 50);
        var coarser = RouteSimplifier.Simplify(points, 500);

        Assert.True(fine.Count >= coarse.Count);
        Assert.True(coarse.Count >= coarser.Count);
        Assert.Equal(2, coarser.Count);
    }

    [Fact]
    public void Simplify_HandlesAStationaryDeviceReportingTheSamePositionRepeatedly()
    {
        // A zero-length line between the endpoints: the perpendicular-distance formula divides by
        // the line's length, so without the degenerate case every comparison here is against NaN
        // and the result depends on operator ordering.
        var points = new List<RoutePoint>
        {
            Point(0, 23.8103, 90.4125),
            Point(10, 23.8103, 90.4125),
            Point(20, 23.8103, 90.4125),
            Point(30, 23.8103, 90.4125),
        };

        var simplified = RouteSimplifier.Simplify(points, 10);

        Assert.Equal(2, simplified.Count);
        Assert.Equal(points[0], simplified[0]);
        Assert.Equal(points[^1], simplified[^1]);
    }

    [Fact]
    public void Simplify_KeepsAnExcursionFromAStationaryStartAndEnd()
    {
        // Out and back to the same spot. The endpoints coincide, so the line through them has no
        // length, and the walk is only visible if the degenerate case still measures distance
        // from that point rather than giving up.
        var points = new List<RoutePoint>
        {
            Point(0, 23.8103, 90.4125),
            Point(10, 23.8150, 90.4125),
            Point(20, 23.8103, 90.4125),
        };

        var simplified = RouteSimplifier.Simplify(points, 10);

        Assert.Equal(3, simplified.Count);
    }

    /// <summary>
    /// A route built to hit Douglas-Peucker's worst case, which is the reason the stride bound
    /// exists.
    /// </summary>
    /// <remarks>
    /// Every fix sits on the opposite side of the chord from its neighbour, so almost none can be
    /// discarded and the recursion splits as unevenly as it can. Before the bound was added this
    /// shape at 20,000 points - about a day of accuracy-first sampling in poor conditions - took
    /// roughly twenty seconds.
    /// </remarks>
    private static List<RoutePoint> Zigzag(int count)
    {
        var points = new List<RoutePoint>(count);

        for (var i = 0; i < count; i++)
        {
            var wobble = i % 2 == 0 ? 0.0005 : -0.0005;
            points.Add(Point(i * 5, 23.8103 + (i * 0.00002), 90.4125 + wobble));
        }

        return points;
    }

    [Fact]
    public void Simplify_HandlesALongRouteWithoutRecursingOnEveryPoint()
    {
        var points = Zigzag(20_000);

        var simplified = RouteSimplifier.Simplify(points, 1.5);

        Assert.True(simplified.Count >= 2);

        // Striding keeps the endpoints, so a journey still begins and ends where it says it does.
        Assert.Equal(points[0], simplified[0]);
        Assert.Equal(points[^1], simplified[^1]);
    }

    [Fact]
    public void Simplify_NeverRecursesOverMoreThanTheStrideBound()
    {
        var points = Zigzag(20_000);

        var simplified = RouteSimplifier.Simplify(points, 1.5);

        Assert.True(
            simplified.Count <= RouteSimplifier.MaxPointsForSimplification,
            $"expected at most {RouteSimplifier.MaxPointsForSimplification} points, got {simplified.Count}");
    }

    [Fact]
    public void Simplify_StaysFastOnItsWorstCase()
    {
        // The bound is a response-time promise, so it is tested as one. The threshold is
        // deliberately loose - the measured figure is well under a second, and twenty seconds was
        // what provoked this - so that a loaded build machine cannot make it flaky while a
        // genuine regression to quadratic cost still fails it.
        var points = Zigzag(20_000);

        var started = System.Diagnostics.Stopwatch.StartNew();

        RouteSimplifier.Simplify(points, 1.5);

        started.Stop();

        Assert.True(
            started.Elapsed < TimeSpan.FromSeconds(5),
            $"simplifying 20,000 zigzag points took {started.Elapsed.TotalSeconds:0.00}s");
    }

    [Fact]
    public void Simplify_StridesEvenlyRatherThanTruncating()
    {
        // Striding must sample the whole route. Taking the first 6,000 points instead would drop
        // the rest of the journey off the map entirely, which is the one failure mode here that
        // would be invisible in a count-based assertion.
        var points = Zigzag(20_000);

        var simplified = RouteSimplifier.Simplify(points, 1.5);

        var midpoint = points[points.Count / 2].RecordedAt;

        Assert.Contains(simplified, point => point.RecordedAt >= midpoint);
    }

    [Fact]
    public void Simplify_IsStableForTheSameInputAndTolerance()
    {
        var points = StraightLine(60);

        var first = RouteSimplifier.Simplify(points, 7);
        var second = RouteSimplifier.Simplify(points, 7);

        Assert.Equal(
            first.Select(point => point.RecordedAt),
            second.Select(point => point.RecordedAt));
    }

    [Fact]
    public void Simplify_DoesNotMutateTheInput()
    {
        var points = StraightLine(30);
        var originalCount = points.Count;

        RouteSimplifier.Simplify(points, 25);

        Assert.Equal(originalCount, points.Count);
    }
}
