using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using MomentPath.Application.Tracking;
using MomentPath.Domain.Tracking;

namespace MomentPath.Application.UnitTests.Tracking;

/// <summary>
/// Tests for reading a journey back as drawable geometry, and for the history filter.
/// </summary>
/// <remarks>
/// The rule these exist to protect is that simplification is a drawing concern and may never
/// reach a measurement. It is easy to satisfy by accident today and easy to break later, because
/// the obvious refactor - thin the points, then measure what you are about to draw - looks
/// tidier and silently shortens every journey.
/// </remarks>
public sealed class JourneyRouteServiceTests
{
    private static readonly DateTimeOffset ServerNow =
        new(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);

    private static readonly DateTimeOffset JourneyStart =
        new(2026, 12, 1, 9, 0, 0, TimeSpan.Zero);

    private const string ClientJourneyId = "journey-route-01";

    private readonly FakeTrackingStore _store = new();
    private readonly FakeTimeProvider _time = new(ServerNow);
    private readonly Guid _userId = Guid.CreateVersion7();

    private JourneyService CreateService() =>
        new(_store, _time, NullLogger<JourneyService>.Instance);

    private static LocationPointInput Point(
        string id,
        DateTimeOffset recordedAt,
        double latitude = 23.8103,
        double longitude = 90.4125,
        double accuracy = 8,
        LocationExclusionReason? exclusionReason = null) =>
        new(id, recordedAt, latitude, longitude, accuracy, null, null, null, false, exclusionReason);

    private async Task<JourneyService> ArrangeAsync(
        IReadOnlyList<LocationPointInput> points,
        IReadOnlyList<TrackingGapInput>? gaps = null,
        string clientJourneyId = ClientJourneyId)
    {
        var service = CreateService();

        await service.StartAsync(
            _userId,
            clientJourneyId,
            "balanced",
            JourneyStart,
            CancellationToken.None);

        if (points.Count > 0 || gaps is { Count: > 0 })
        {
            await service.AppendAsync(
                _userId,
                clientJourneyId,
                points,
                gaps ?? [],
                CancellationToken.None);
        }

        return service;
    }

    /// <summary>A straight run of fixes about 11 m apart, which is a slow walk.</summary>
    private static List<LocationPointInput> Walk(int count, int secondsApart = 10)
    {
        var points = new List<LocationPointInput>(count);

        for (var i = 0; i < count; i++)
        {
            points.Add(Point(
                $"p{i:0000}",
                JourneyStart.AddSeconds(i * secondsApart),
                latitude: 23.8103 + (i * 0.0001)));
        }

        return points;
    }

    [Fact]
    public async Task GetRouteAsync_ReportsNotFoundForAJourneyThatIsNotTheCallers()
    {
        await ArrangeAsync(Walk(3));

        var result = await CreateService().GetRouteAsync(
            Guid.CreateVersion7(),
            ClientJourneyId,
            null,
            CancellationToken.None);

        Assert.False(result.Succeeded);
        Assert.Equal(TrackingFailureReason.JourneyNotFound, result.FailureReason);
    }

    [Fact]
    public async Task GetRouteAsync_ReportsNotFoundForAnUnknownJourney()
    {
        var result = await CreateService().GetRouteAsync(
            _userId,
            "journey-does-not-exist",
            null,
            CancellationToken.None);

        Assert.False(result.Succeeded);
        Assert.Equal(TrackingFailureReason.JourneyNotFound, result.FailureReason);
    }

    [Fact]
    public async Task GetRouteAsync_ReturnsTheJourneyAlongsideItsGeometry()
    {
        var service = await ArrangeAsync(Walk(3));

        var result = await service.GetRouteAsync(_userId, ClientJourneyId, null, CancellationToken.None);

        Assert.True(result.Succeeded);
        Assert.Equal(ClientJourneyId, result.Value!.Journey.ClientJourneyId);
        Assert.Equal("balanced", result.Value.Journey.ProfileName);
        Assert.Single(result.Value.Route.Segments);
    }

    [Fact]
    public async Task GetRouteAsync_ReturnsAnEmptyRouteForAJourneyWithNoFixesYet()
    {
        // A journey started indoors with no signal. It exists, it is recording, and it has no
        // geometry - which is a real state and not an error.
        var service = await ArrangeAsync([]);

        var result = await service.GetRouteAsync(_userId, ClientJourneyId, null, CancellationToken.None);

        Assert.True(result.Succeeded);
        Assert.Empty(result.Value!.Route.Segments);
        Assert.Equal(0, result.Value.Route.Statistics.DistanceMeters);
        Assert.Null(result.Value.Route.Statistics.Bounds);
    }

    [Fact]
    public async Task GetRouteAsync_SimplificationNeverChangesTheDistance()
    {
        // The rule this file exists for. The same journey read at four tolerances must report one
        // distance, because distance comes from the stored fixes and not from the drawn line.
        var service = await ArrangeAsync(Walk(120));

        var full = await service.GetRouteAsync(_userId, ClientJourneyId, null, CancellationToken.None);
        var fine = await service.GetRouteAsync(_userId, ClientJourneyId, 2, CancellationToken.None);
        var coarse = await service.GetRouteAsync(_userId, ClientJourneyId, 50, CancellationToken.None);
        var coarser = await service.GetRouteAsync(_userId, ClientJourneyId, 5_000, CancellationToken.None);

        var distance = full.Value!.Route.Statistics.DistanceMeters;

        Assert.True(distance > 0, "the fixture should cover a real distance");
        Assert.Equal(distance, fine.Value!.Route.Statistics.DistanceMeters, 9);
        Assert.Equal(distance, coarse.Value!.Route.Statistics.DistanceMeters, 9);
        Assert.Equal(distance, coarser.Value!.Route.Statistics.DistanceMeters, 9);
    }

    [Fact]
    public async Task GetRouteAsync_SimplificationNeverChangesASegmentsOwnDistance()
    {
        // Each segment keeps its measured length even when its drawn geometry is thinned, so the
        // per-segment figures still add up to the journey total.
        var service = await ArrangeAsync(Walk(80));

        var full = await service.GetRouteAsync(_userId, ClientJourneyId, null, CancellationToken.None);
        var coarse = await service.GetRouteAsync(_userId, ClientJourneyId, 500, CancellationToken.None);

        Assert.Equal(
            full.Value!.Route.Segments[0].DistanceMeters,
            coarse.Value!.Route.Segments[0].DistanceMeters,
            9);

        Assert.True(
            coarse.Value.Route.Segments[0].Points.Count <
            full.Value.Route.Segments[0].Points.Count,
            "a coarse tolerance should actually have removed points");
    }

    [Fact]
    public async Task GetRouteAsync_SimplificationNeverChangesTheStatedTimes()
    {
        var service = await ArrangeAsync(Walk(80));

        var full = await service.GetRouteAsync(_userId, ClientJourneyId, null, CancellationToken.None);
        var coarse = await service.GetRouteAsync(_userId, ClientJourneyId, 500, CancellationToken.None);

        Assert.Equal(
            full.Value!.Route.Statistics.RecordedDuration,
            coarse.Value!.Route.Statistics.RecordedDuration);

        Assert.Equal(
            full.Value.Route.Segments[0].StartedAt,
            coarse.Value.Route.Segments[0].StartedAt);

        Assert.Equal(
            full.Value.Route.Segments[0].EndedAt,
            coarse.Value.Route.Segments[0].EndedAt);
    }

    [Fact]
    public async Task GetRouteAsync_SimplificationNeverChangesTheAcceptedPointCount()
    {
        // The count is what was recorded, not what is being drawn. A client showing "412 points"
        // beside a thinned line is reporting the journey, not the picture.
        var service = await ArrangeAsync(Walk(100));

        var coarse = await service.GetRouteAsync(_userId, ClientJourneyId, 1_000, CancellationToken.None);

        Assert.Equal(100, coarse.Value!.Route.Statistics.AcceptedPointCount);
        Assert.True(coarse.Value.Route.Segments[0].Points.Count < 100);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(0.5)]
    [InlineData(-1)]
    public async Task GetRouteAsync_IgnoresAToleranceBelowTheMinimum(double tolerance)
    {
        var service = await ArrangeAsync(Walk(40));

        var full = await service.GetRouteAsync(_userId, ClientJourneyId, null, CancellationToken.None);
        var requested = await service.GetRouteAsync(
            _userId,
            ClientJourneyId,
            tolerance,
            CancellationToken.None);

        Assert.Equal(
            full.Value!.Route.Segments[0].Points.Count,
            requested.Value!.Route.Segments[0].Points.Count);
    }

    [Fact]
    public async Task GetRouteAsync_SplitsAtAGapAndDoesNotCountTheJumpAcrossIt()
    {
        var points = new List<LocationPointInput>
        {
            Point("p1", JourneyStart, latitude: 23.8103),
            Point("p2", JourneyStart.AddSeconds(10), latitude: 23.8104),
            Point("p3", JourneyStart.AddSeconds(600), latitude: 23.8200),
            Point("p4", JourneyStart.AddSeconds(610), latitude: 23.8201),
        };

        var gaps = new List<TrackingGapInput>
        {
            new(
                "gap-1",
                JourneyStart.AddSeconds(10),
                JourneyStart.AddSeconds(600),
                TrackingGapReason.UserPaused),
        };

        var service = await ArrangeAsync(points, gaps);

        var result = await service.GetRouteAsync(_userId, ClientJourneyId, null, CancellationToken.None);
        var route = result.Value!.Route;

        Assert.Equal(2, route.Segments.Count);
        Assert.Single(route.Gaps);

        // Two short hops of roughly 11 m each, and nothing of the kilometre between them.
        Assert.InRange(route.Statistics.DistanceMeters, 15, 30);
    }

    [Fact]
    public async Task GetRouteAsync_StatisticsDisagreeWithTheRunningTotalWhenAGapWasBridged()
    {
        // Documenting a real difference rather than asserting the two agree. The running total on
        // the journey row adds the straight line across the gap, because when the fix after the
        // gap arrived the recorder could not know a gap preceded it. The route figure is computed
        // with the gaps known, so it is smaller - and it is the one shown to the user.
        var points = new List<LocationPointInput>
        {
            Point("p1", JourneyStart, latitude: 23.8103),
            Point("p2", JourneyStart.AddSeconds(10), latitude: 23.8104),
            Point("p3", JourneyStart.AddSeconds(600), latitude: 23.8200),
        };

        var gaps = new List<TrackingGapInput>
        {
            new(
                "gap-1",
                JourneyStart.AddSeconds(10),
                JourneyStart.AddSeconds(600),
                TrackingGapReason.UserPaused),
        };

        var service = await ArrangeAsync(points, gaps);

        var result = await service.GetRouteAsync(_userId, ClientJourneyId, null, CancellationToken.None);

        var runningTotal = result.Value!.Journey.DistanceMeters;
        var authoritative = result.Value.Route.Statistics.DistanceMeters;

        Assert.True(
            authoritative < runningTotal,
            $"expected the gap-aware figure ({authoritative:0.0} m) to be below the running total ({runningTotal:0.0} m)");
    }

    [Fact]
    public async Task GetRouteAsync_ExcludedFixesAreCountedButShapeNothing()
    {
        var points = new List<LocationPointInput>
        {
            Point("p1", JourneyStart, latitude: 23.8103),
            Point(
                "p2",
                JourneyStart.AddSeconds(10),
                latitude: 28.0000,
                accuracy: 1_200,
                exclusionReason: LocationExclusionReason.LowAccuracy),
            Point("p3", JourneyStart.AddSeconds(20), latitude: 23.8105),
        };

        var service = await ArrangeAsync(points);

        var result = await service.GetRouteAsync(_userId, ClientJourneyId, null, CancellationToken.None);
        var route = result.Value!.Route;

        Assert.Equal(2, route.Statistics.AcceptedPointCount);
        Assert.Equal(1, route.Statistics.ExcludedPointCount);
        Assert.DoesNotContain(route.Segments[0].Points, point => point.Latitude > 24);
    }

    [Fact]
    public async Task ListAsync_WithNoFilterReturnsEverything()
    {
        var service = CreateService();

        foreach (var day in new[] { 1, 2, 3 })
        {
            await service.StartAsync(
                _userId,
                $"journey-day-{day}",
                "balanced",
                new DateTimeOffset(2026, 12, day, 9, 0, 0, TimeSpan.Zero),
                CancellationToken.None);
        }

        var all = await service.ListAsync(_userId, null, null, CancellationToken.None);

        Assert.Equal(3, all.Count);
    }

    [Fact]
    public async Task ListAsync_NarrowsToTheRequestedWindow()
    {
        var service = CreateService();

        foreach (var day in new[] { 1, 5, 9 })
        {
            var start = new DateTimeOffset(2026, 12, day, 9, 0, 0, TimeSpan.Zero);

            await service.StartAsync(
                _userId,
                $"journey-day-{day:00}",
                "balanced",
                start,
                CancellationToken.None);

            await service.CompleteAsync(
                _userId,
                $"journey-day-{day:00}",
                start.AddHours(1),
                CancellationToken.None);
        }

        var window = await service.ListAsync(
            _userId,
            new JourneyListFilter(
                new DateTimeOffset(2026, 12, 4, 0, 0, 0, TimeSpan.Zero),
                new DateTimeOffset(2026, 12, 6, 0, 0, 0, TimeSpan.Zero)),
            null,
            CancellationToken.None);

        var only = Assert.Single(window);
        Assert.Equal("journey-day-05", only.ClientJourneyId);
    }

    [Fact]
    public async Task ListAsync_FindsAJourneyThatCrossedMidnightFromEitherDay()
    {
        // The reason the filter matches on overlap. A walk from 23:40 to 00:20 belongs to both
        // days, and a history screen that hid it from one of them would look like lost data.
        var service = CreateService();
        var start = new DateTimeOffset(2026, 12, 4, 23, 40, 0, TimeSpan.Zero);

        await service.StartAsync(_userId, "journey-midnight", "balanced", start, CancellationToken.None);
        await service.CompleteAsync(
            _userId,
            "journey-midnight",
            start.AddMinutes(40),
            CancellationToken.None);

        var firstDay = await service.ListAsync(
            _userId,
            new JourneyListFilter(
                new DateTimeOffset(2026, 12, 4, 0, 0, 0, TimeSpan.Zero),
                new DateTimeOffset(2026, 12, 5, 0, 0, 0, TimeSpan.Zero)),
            null,
            CancellationToken.None);

        var secondDay = await service.ListAsync(
            _userId,
            new JourneyListFilter(
                new DateTimeOffset(2026, 12, 5, 0, 0, 0, TimeSpan.Zero),
                new DateTimeOffset(2026, 12, 6, 0, 0, 0, TimeSpan.Zero)),
            null,
            CancellationToken.None);

        Assert.Single(firstDay);
        Assert.Single(secondDay);
    }

    [Fact]
    public async Task ListAsync_IncludesAStillRecordingJourneyInALaterWindow()
    {
        // An open journey has no end, so it overlaps any window that has not finished before it
        // began. Treating a missing end as "ended at the start" would hide the journey the user
        // is recording right now.
        var service = CreateService();

        await service.StartAsync(
            _userId,
            "journey-open",
            "balanced",
            new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.Zero),
            CancellationToken.None);

        var later = await service.ListAsync(
            _userId,
            new JourneyListFilter(
                new DateTimeOffset(2026, 12, 20, 0, 0, 0, TimeSpan.Zero),
                null),
            null,
            CancellationToken.None);

        Assert.Single(later);
    }

    [Fact]
    public async Task ListAsync_AcceptsAnOpenEndedWindow()
    {
        var service = CreateService();

        foreach (var day in new[] { 1, 9 })
        {
            var start = new DateTimeOffset(2026, 12, day, 9, 0, 0, TimeSpan.Zero);

            await service.StartAsync(
                _userId,
                $"journey-day-{day:00}",
                "balanced",
                start,
                CancellationToken.None);

            await service.CompleteAsync(
                _userId,
                $"journey-day-{day:00}",
                start.AddHours(1),
                CancellationToken.None);
        }

        var fromOnly = await service.ListAsync(
            _userId,
            new JourneyListFilter(new DateTimeOffset(2026, 12, 5, 0, 0, 0, TimeSpan.Zero), null),
            null,
            CancellationToken.None);

        var toOnly = await service.ListAsync(
            _userId,
            new JourneyListFilter(null, new DateTimeOffset(2026, 12, 5, 0, 0, 0, TimeSpan.Zero)),
            null,
            CancellationToken.None);

        Assert.Single(fromOnly);
        Assert.Equal("journey-day-09", fromOnly[0].ClientJourneyId);

        Assert.Single(toOnly);
        Assert.Equal("journey-day-01", toOnly[0].ClientJourneyId);
    }

    [Fact]
    public async Task ListAsync_ReturnsNothingForABackwardsWindow()
    {
        // Reversed rather than rejected would answer a question the caller did not ask. An empty
        // list is at least visibly wrong to whoever built the request.
        var service = await ArrangeAsync(Walk(3));

        var backwards = await service.ListAsync(
            _userId,
            new JourneyListFilter(
                new DateTimeOffset(2026, 12, 9, 0, 0, 0, TimeSpan.Zero),
                new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero)),
            null,
            CancellationToken.None);

        Assert.Empty(backwards);
    }

    [Fact]
    public async Task ListAsync_StillClampsTheLimitWhenFiltering()
    {
        var service = CreateService();

        for (var i = 0; i < 4; i++)
        {
            await service.StartAsync(
                _userId,
                $"journey-{i}",
                "balanced",
                JourneyStart.AddHours(i),
                CancellationToken.None);
        }

        var clamped = await service.ListAsync(
            _userId,
            new JourneyListFilter(JourneyStart.AddHours(-1), null),
            0,
            CancellationToken.None);

        Assert.Single(clamped);
    }
}
