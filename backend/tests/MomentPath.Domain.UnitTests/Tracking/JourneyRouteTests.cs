using MomentPath.Domain.Tracking;

namespace MomentPath.Domain.UnitTests.Tracking;

/// <summary>
/// Tests for the derived geometry tier.
/// </summary>
/// <remarks>
/// The rules under test here are mostly honesty rules rather than arithmetic ones: a gap is never
/// bridged (P-08), a rejected fix shapes nothing but is still accounted for (P-07), and no figure
/// is derived from the server's clock (P-10). Each of those is a property a plausible
/// implementation gets wrong while still producing a map that looks fine.
/// </remarks>
public sealed class JourneyRouteTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 1, 9, 0, 0, TimeSpan.Zero);

    private static readonly Guid UserId = Guid.CreateVersion7();
    private static readonly Guid JourneyId = Guid.CreateVersion7();

    private static Journey OpenJourney() =>
        Journey.Start(UserId, "journey-0001", "balanced", Start, Start);

    private static Journey CompletedJourney(DateTimeOffset endedAt)
    {
        var journey = OpenJourney();
        journey.Complete(endedAt, endedAt);

        return journey;
    }

    private static RawLocationPoint Point(
        int secondsFromStart,
        double latitude = 23.8103,
        double longitude = 90.4125,
        LocationExclusionReason? exclusionReason = null,
        double? speed = null,
        double accuracy = 8,
        string? clientPointId = null) =>
        RawLocationPoint.Create(
            JourneyId,
            UserId,
            clientPointId ?? $"point-{secondsFromStart:0000}",
            Start.AddSeconds(secondsFromStart),
            latitude,
            longitude,
            accuracy,
            null,
            speed,
            null,
            false,
            exclusionReason,
            Start.AddSeconds(secondsFromStart + 1));

    private static TrackingGap Gap(
        int startSecondsFromStart,
        int? endSecondsFromStart,
        TrackingGapReason reason = TrackingGapReason.UserPaused,
        string? clientGapId = null) =>
        TrackingGap.Create(
            JourneyId,
            UserId,
            clientGapId ?? $"gap-{startSecondsFromStart:0000}",
            Start.AddSeconds(startSecondsFromStart),
            endSecondsFromStart is { } end ? Start.AddSeconds(end) : null,
            reason,
            Start.AddSeconds(startSecondsFromStart + 1));

    [Fact]
    public void Build_WithNoPointsProducesNoGeometryRatherThanAnEmptyLine()
    {
        var route = JourneyRoute.Build(OpenJourney(), [], []);

        Assert.Empty(route.Segments);
        Assert.Equal(0, route.Statistics.DistanceMeters);
        Assert.Equal(0, route.Statistics.AcceptedPointCount);

        // Null rather than a zero-sized box, which would frame the map on the Gulf of Guinea.
        Assert.Null(route.Statistics.Bounds);
        Assert.Null(route.Statistics.AverageSpeedMetersPerSecond);
    }

    [Fact]
    public void Build_WithNoGapsProducesOneSegment()
    {
        var points = new[]
        {
            Point(0, 23.8103, 90.4125),
            Point(10, 23.8104, 90.4125),
            Point(20, 23.8105, 90.4125),
        };

        var route = JourneyRoute.Build(OpenJourney(), points, []);

        var segment = Assert.Single(route.Segments);
        Assert.Equal(3, segment.Points.Count);
        Assert.Equal(Start, segment.StartedAt);
        Assert.Equal(Start.AddSeconds(20), segment.EndedAt);
        Assert.False(segment.IsSinglePoint);
    }

    [Fact]
    public void Build_SplitsAtAGapInsteadOfBridgingIt()
    {
        // The requirement this whole type exists for (P-08). Two stretches of recording with a
        // pause between them are two lines, not one.
        var points = new[]
        {
            Point(0, 23.8103, 90.4125),
            Point(10, 23.8104, 90.4125),
            Point(600, 23.8200, 90.4125),
            Point(610, 23.8201, 90.4125),
        };

        var gaps = new[] { Gap(10, 600) };

        var route = JourneyRoute.Build(OpenJourney(), points, gaps);

        Assert.Equal(2, route.Segments.Count);
        Assert.Equal(2, route.Segments[0].Points.Count);
        Assert.Equal(2, route.Segments[1].Points.Count);

        // Indices are assigned in order, so a client can label them without re-deriving anything.
        Assert.Equal(0, route.Segments[0].Index);
        Assert.Equal(1, route.Segments[1].Index);
    }

    [Fact]
    public void Build_DoesNotCountTheDistanceAcrossAGap()
    {
        // The arithmetic consequence of not bridging, and the reason this figure is authoritative
        // while the running total on Journey is not. The jump across the gap here is about a
        // kilometre; none of it was travelled under observation, so none of it is reported.
        var points = new[]
        {
            Point(0, 23.8103, 90.4125),
            Point(10, 23.8104, 90.4125),
            Point(600, 23.8200, 90.4125),
            Point(610, 23.8201, 90.4125),
        };

        var withGap = JourneyRoute.Build(OpenJourney(), points, [Gap(10, 600)]);
        var withoutGap = JourneyRoute.Build(OpenJourney(), points, []);

        var acrossTheGap = Geo.DistanceMeters(23.8104, 90.4125, 23.8200, 90.4125);

        Assert.True(acrossTheGap > 900, "the fixture should straddle a real distance");

        // Each segment contributes only its own internal distance.
        Assert.Equal(
            withoutGap.Statistics.DistanceMeters - acrossTheGap,
            withGap.Statistics.DistanceMeters,
            6);

        Assert.True(withGap.Statistics.DistanceMeters < withoutGap.Statistics.DistanceMeters);
    }

    [Fact]
    public void Build_TreatsAnOpenGapAsSplittingEverythingAfterIt()
    {
        var points = new[] { Point(0), Point(10, 23.8104), Point(600, 23.8200) };

        var route = JourneyRoute.Build(OpenJourney(), points, [Gap(20, null, TrackingGapReason.NoFixAvailable)]);

        Assert.Equal(2, route.Segments.Count);
        Assert.Equal(1, route.Statistics.OpenGapCount);

        // An open gap has no measurable length, so it contributes nothing rather than a guess.
        Assert.Equal(TimeSpan.Zero, route.Statistics.ClosedGapDuration);
    }

    [Fact]
    public void Build_IgnoresAGapThatDoesNotFallBetweenTwoFixes()
    {
        // A gap recorded before the first fix - the usual shape of a journey that began indoors
        // waiting for a signal. It is a real gap and is still reported, but it breaks no line
        // because there is no line there to break.
        var points = new[] { Point(300), Point(310, 23.8104), Point(320, 23.8105) };

        var route = JourneyRoute.Build(OpenJourney(), points, [Gap(0, 300, TrackingGapReason.NoFixAvailable)]);

        Assert.Single(route.Segments);
        Assert.Single(route.Gaps);
    }

    [Fact]
    public void Build_KeepsASinglePointSegmentRatherThanDiscardingIt()
    {
        // One fix between two gaps. There is no line to draw, but "the user was certainly here"
        // is a true statement about the journey and is not thrown away for being inconvenient.
        var points = new[] { Point(0), Point(300, 23.8200), Point(600, 23.8300) };

        var gaps = new[] { Gap(10, 300), Gap(310, 600) };

        var route = JourneyRoute.Build(OpenJourney(), points, gaps);

        Assert.Equal(3, route.Segments.Count);
        Assert.All(route.Segments, segment => Assert.True(segment.IsSinglePoint));
        Assert.Equal(0, route.Statistics.DistanceMeters);
    }

    [Fact]
    public void Build_ExcludesRejectedFixesFromGeometryButStillAccountsForThem()
    {
        // P-07. The rejected fix sits far off the route; if it shaped geometry the line would
        // visibly detour to it, and the distance would jump.
        var points = new[]
        {
            Point(0, 23.8103, 90.4125),
            Point(10, 29.0000, 90.4125, LocationExclusionReason.LowAccuracy, accuracy: 900),
            Point(20, 23.8105, 90.4125),
        };

        var route = JourneyRoute.Build(OpenJourney(), points, []);

        var segment = Assert.Single(route.Segments);

        Assert.Equal(2, segment.Points.Count);
        Assert.Equal(2, route.Statistics.AcceptedPointCount);
        Assert.Equal(1, route.Statistics.ExcludedPointCount);
        Assert.DoesNotContain(segment.Points, point => point.Latitude > 24);

        // A short walk, not the hundreds of kilometres the rejected fix would have added.
        Assert.InRange(route.Statistics.DistanceMeters, 20, 25);
    }

    [Fact]
    public void Build_OrdersFixesByWhenTheyWereRecordedNotByHowTheyArrived()
    {
        // Storage order is arrival order, and a retried batch lands out of order routinely.
        var points = new[]
        {
            Point(20, 23.8105, 90.4125),
            Point(0, 23.8103, 90.4125),
            Point(10, 23.8104, 90.4125),
        };

        var route = JourneyRoute.Build(OpenJourney(), points, []);

        var segment = Assert.Single(route.Segments);

        Assert.Equal(
            [Start, Start.AddSeconds(10), Start.AddSeconds(20)],
            segment.Points.Select(point => point.RecordedAt));
    }

    [Fact]
    public void Build_IsDeterministicForFixesSharingATimestamp()
    {
        // Two fixes at the same reported instant. Without a tie-break the same stored data could
        // render in a different order on two reads, and the distance would wobble with it.
        var points = new[]
        {
            Point(10, 23.8105, 90.4125, clientPointId: "point-b"),
            Point(10, 23.8104, 90.4125, clientPointId: "point-a"),
            Point(0, 23.8103, 90.4125, clientPointId: "point-0"),
        };

        var first = JourneyRoute.Build(OpenJourney(), points, []);
        var second = JourneyRoute.Build(OpenJourney(), points.Reverse().ToArray(), []);

        Assert.Equal(
            first.Segments[0].Points.Select(point => point.Latitude),
            second.Segments[0].Points.Select(point => point.Latitude));

        Assert.Equal(first.Statistics.DistanceMeters, second.Statistics.DistanceMeters, 9);
    }

    [Fact]
    public void Build_SumsOnlyClosedGapDurations()
    {
        var points = new[] { Point(0), Point(1000, 23.8200) };

        var gaps = new[]
        {
            Gap(10, 130),
            Gap(200, null, TrackingGapReason.PermissionRevoked),
        };

        var route = JourneyRoute.Build(OpenJourney(), points, gaps);

        Assert.Equal(TimeSpan.FromSeconds(120), route.Statistics.ClosedGapDuration);
        Assert.Equal(1, route.Statistics.OpenGapCount);
    }

    [Fact]
    public void Build_MeasuresRecordedTimeAsTheSumOfSegmentsRatherThanTheWholeSpan()
    {
        var points = new[]
        {
            Point(0),
            Point(60, 23.8104),
            Point(3660, 23.8200),
            Point(3720, 23.8201),
        };

        var route = JourneyRoute.Build(OpenJourney(), points, [Gap(60, 3660)]);

        // Two minutes of recording inside a journey that spans just over an hour.
        Assert.Equal(TimeSpan.FromMinutes(2), route.Statistics.RecordedDuration);
        Assert.Equal(TimeSpan.FromSeconds(3720), route.Statistics.ObservedDuration);
    }

    [Fact]
    public void Build_AveragesSpeedOverRecordedTimeNotOverTheWholeJourney()
    {
        // 0.0009 degrees of latitude is roughly 100 m, covered in 100 seconds of recording, with
        // an hour-long gap in the middle of the journey. Averaging over the observed span would
        // report about 0.03 m/s; averaging over recorded time reports about 1 m/s, which is what
        // actually happened.
        var points = new[]
        {
            Point(0, 23.8103),
            Point(50, 23.80985),
            Point(3600, 23.8200),
            Point(3650, 23.81955),
        };

        var route = JourneyRoute.Build(OpenJourney(), points, [Gap(50, 3600)]);

        Assert.NotNull(route.Statistics.AverageSpeedMetersPerSecond);
        Assert.InRange(route.Statistics.AverageSpeedMetersPerSecond!.Value, 0.8, 1.2);
    }

    [Fact]
    public void Build_ReportsTheDeviceSpeedAndNeverOneDerivedFromTwoFixes()
    {
        var points = new[]
        {
            Point(0, 23.8103, speed: 1.2),
            Point(10, 23.8104, speed: 3.4),
            Point(20, 23.8105, speed: null),
        };

        var route = JourneyRoute.Build(OpenJourney(), points, []);

        Assert.Equal(3.4, route.Statistics.MaxReportedSpeedMetersPerSecond);
    }

    [Fact]
    public void Build_ReportsNoMaximumSpeedWhenThePlatformNeverGaveOne()
    {
        var route = JourneyRoute.Build(OpenJourney(), [Point(0), Point(10, 23.8104)], []);

        // Absent rather than zero. The device not reporting speed is not the same as standing
        // still, and a zero here would be displayed as a measurement.
        Assert.Null(route.Statistics.MaxReportedSpeedMetersPerSecond);
    }

    [Fact]
    public void Build_BoundsCoverEveryAcceptedFix()
    {
        var points = new[]
        {
            Point(0, 23.8103, 90.4125),
            Point(10, 23.7805, 90.4199),
            Point(20, 23.8201, 90.4000),
        };

        var bounds = JourneyRoute.Build(OpenJourney(), points, []).Statistics.Bounds;

        Assert.NotNull(bounds);
        Assert.Equal(23.7805, bounds!.MinLatitude, 6);
        Assert.Equal(23.8201, bounds.MaxLatitude, 6);
        Assert.Equal(90.4000, bounds.MinLongitude, 6);
        Assert.Equal(90.4199, bounds.MaxLongitude, 6);
    }

    [Fact]
    public void Build_BoundsIgnoreRejectedFixes()
    {
        // A wild fix is exactly what rejection is for; letting it set the bounds would zoom the
        // map out to include somewhere the user never was.
        var points = new[]
        {
            Point(0, 23.8103, 90.4125),
            Point(10, 23.8104, 90.4125),
            Point(20, 55.0000, 12.0000, LocationExclusionReason.ImplausibleSpeed),
        };

        var bounds = JourneyRoute.Build(OpenJourney(), points, []).Statistics.Bounds;

        Assert.NotNull(bounds);
        Assert.Equal(23.8104, bounds!.MaxLatitude, 6);
    }

    [Fact]
    public void Build_UsesTheDeviceClockSoTwoReadsOfOneJourneyAgree()
    {
        // No part of the statistics may come from DateTimeOffset.UtcNow. If any did, an open
        // journey's observed duration would grow between two reads of identical stored data.
        var journey = OpenJourney();
        var points = new[] { Point(0), Point(600, 23.8200) };

        var first = JourneyRoute.Build(journey, points, []);
        var second = JourneyRoute.Build(journey, points, []);

        Assert.Equal(first.Statistics.ObservedDuration, second.Statistics.ObservedDuration);
        Assert.Equal(TimeSpan.FromSeconds(600), first.Statistics.ObservedDuration);
    }

    [Fact]
    public void Build_MeasuresACompletedJourneyToWhenTheUserStopped()
    {
        // Stop is a user action with its own timestamp, and it is later than the last fix
        // whenever the signal was lost before the user pressed it.
        var journey = CompletedJourney(Start.AddSeconds(900));
        var points = new[] { Point(0), Point(600, 23.8200) };

        var route = JourneyRoute.Build(journey, points, []);

        Assert.Equal(TimeSpan.FromSeconds(900), route.Statistics.ObservedDuration);
    }

    [Fact]
    public void Build_ReportsGapsInStartOrderWhateverOrderTheyWereStoredIn()
    {
        var gaps = new[] { Gap(600, 700), Gap(10, 100), Gap(200, 300) };

        var route = JourneyRoute.Build(OpenJourney(), [Point(0)], gaps);

        Assert.Equal(
            [Start.AddSeconds(10), Start.AddSeconds(200), Start.AddSeconds(600)],
            route.Gaps.Select(gap => gap.StartedAt));
    }

    [Fact]
    public void Build_CountsSegmentsInTheStatistics()
    {
        var points = new[] { Point(0), Point(10, 23.8104), Point(600, 23.8200), Point(610, 23.8201) };

        var route = JourneyRoute.Build(OpenJourney(), points, [Gap(10, 600)]);

        Assert.Equal(2, route.Statistics.SegmentCount);
        Assert.Equal(route.Segments.Count, route.Statistics.SegmentCount);
    }

    [Fact]
    public void Build_SegmentDistanceSumsToTheJourneyDistance()
    {
        var points = new[]
        {
            Point(0, 23.8103, 90.4125),
            Point(10, 23.8104, 90.4126),
            Point(600, 23.8200, 90.4130),
            Point(610, 23.8201, 90.4131),
            Point(620, 23.8202, 90.4132),
        };

        var route = JourneyRoute.Build(OpenJourney(), points, [Gap(10, 600)]);

        Assert.Equal(
            route.Segments.Sum(segment => segment.DistanceMeters),
            route.Statistics.DistanceMeters,
            9);
    }
}
