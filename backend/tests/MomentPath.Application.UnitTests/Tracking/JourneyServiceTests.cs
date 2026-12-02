using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using MomentPath.Application.Tracking;
using MomentPath.Domain.Tracking;

namespace MomentPath.Application.UnitTests.Tracking;

/// <summary>
/// Journey lifecycle and ingestion tests.
/// </summary>
/// <remarks>
/// The theme running through these is idempotency. The device records offline and queues the
/// result; the queue retries; a retry cannot tell a lost request from a lost response. So almost
/// every test here asks what happens the second time, which is the case that actually occurs in
/// the field and the one a happy-path test never reaches.
/// </remarks>
public sealed class JourneyServiceTests
{
    private static readonly DateTimeOffset ServerNow =
        new(2026, 11, 26, 10, 0, 0, TimeSpan.Zero);

    private static readonly DateTimeOffset JourneyStart =
        new(2026, 11, 26, 9, 0, 0, TimeSpan.Zero);

    private const string ClientJourneyId = "journey-abc123";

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

    private async Task<Journey> ArrangeJourneyAsync()
    {
        var result = await CreateService().StartAsync(
            _userId,
            ClientJourneyId,
            "balanced",
            JourneyStart,
            CancellationToken.None);

        return result.Value!.Journey;
    }

    [Fact]
    public async Task StartAsync_CreatesTheJourneyOnFirstCall()
    {
        var result = await CreateService().StartAsync(
            _userId,
            ClientJourneyId,
            "balanced",
            JourneyStart,
            CancellationToken.None);

        Assert.True(result.Succeeded);
        Assert.True(result.Value!.WasCreated);
        Assert.Equal(ClientJourneyId, result.Value.Journey.ClientJourneyId);
        Assert.Equal(JourneyStart, result.Value.Journey.StartedAt);
        Assert.Equal(JourneyState.Recording, result.Value.Journey.State);
    }

    [Fact]
    public async Task StartAsync_IsIdempotentOnTheDeviceIdentifier()
    {
        var service = CreateService();

        var first = await service.StartAsync(
            _userId,
            ClientJourneyId,
            "balanced",
            JourneyStart,
            CancellationToken.None);

        // A retry after a lost response, reporting a later start time. One journey must exist,
        // and it must keep the time the user actually pressed start.
        var second = await service.StartAsync(
            _userId,
            ClientJourneyId,
            "accuracyFirst",
            JourneyStart.AddMinutes(5),
            CancellationToken.None);

        Assert.True(first.Value!.WasCreated);
        Assert.False(second.Value!.WasCreated);
        Assert.Equal(first.Value.Journey.Id, second.Value.Journey.Id);
        Assert.Equal(JourneyStart, second.Value.Journey.StartedAt);
        Assert.Equal("balanced", second.Value.Journey.ProfileName);
    }

    [Fact]
    public async Task StartAsync_AdoptsTheJourneyAnotherSyncRunCreatedFirst()
    {
        _store.ConcurrentStartWinner = Journey.Start(
            _userId,
            ClientJourneyId,
            "balanced",
            JourneyStart,
            ServerNow);

        var result = await CreateService().StartAsync(
            _userId,
            ClientJourneyId,
            "balanced",
            JourneyStart,
            CancellationToken.None);

        Assert.True(result.Succeeded);
        Assert.False(result.Value!.WasCreated);
    }

    [Fact]
    public async Task StartAsync_RejectsAnIdentifierThatBreaksTheDomainRules()
    {
        var result = await CreateService().StartAsync(
            _userId,
            "has spaces",
            "balanced",
            JourneyStart,
            CancellationToken.None);

        Assert.False(result.Succeeded);
        Assert.Equal(TrackingFailureReason.InvalidRequest, result.FailureReason);
        Assert.NotNull(result.Message);
    }

    [Fact]
    public async Task AppendAsync_StoresPointsAndUpdatesTheJourney()
    {
        await ArrangeJourneyAsync();

        var result = await CreateService().AppendAsync(
            _userId,
            ClientJourneyId,
            [
                Point("p1", JourneyStart.AddSeconds(10)),
                Point("p2", JourneyStart.AddSeconds(30), latitude: 23.8113),
            ],
            [],
            CancellationToken.None);

        Assert.True(result.Succeeded);
        Assert.Equal(2, result.Value!.PointsStored);
        Assert.Equal(0, result.Value.PointsDuplicate);
        Assert.Empty(result.Value.PointsRejected);
        Assert.Equal(2, result.Value.Journey.PointCount);
        Assert.Equal(2, result.Value.Journey.AcceptedPointCount);
        Assert.InRange(result.Value.Journey.DistanceMeters, 105, 118);
        Assert.Equal(2, _store.Points.Count);
    }

    [Fact]
    public async Task AppendAsync_ReportsAReSentBatchAsDuplicatesRatherThanStoringItTwice()
    {
        await ArrangeJourneyAsync();
        var service = CreateService();

        LocationPointInput[] batch =
        [
            Point("p1", JourneyStart.AddSeconds(10)),
            Point("p2", JourneyStart.AddSeconds(30)),
        ];

        await service.AppendAsync(_userId, ClientJourneyId, batch, [], CancellationToken.None);

        var second = await service.AppendAsync(
            _userId,
            ClientJourneyId,
            batch,
            [],
            CancellationToken.None);

        Assert.True(second.Succeeded);
        Assert.Equal(0, second.Value!.PointsStored);
        Assert.Equal(2, second.Value.PointsDuplicate);
        Assert.Equal(2, _store.Points.Count);
        Assert.Equal(2, second.Value.Journey.PointCount);
    }

    [Fact]
    public async Task AppendAsync_CollapsesAnIdentifierRepeatedWithinOneBatch()
    {
        // The database index would catch this too, but only at save time, after the journey
        // counters had already been incremented for both copies.
        await ArrangeJourneyAsync();

        var result = await CreateService().AppendAsync(
            _userId,
            ClientJourneyId,
            [
                Point("p1", JourneyStart.AddSeconds(10)),
                Point("p1", JourneyStart.AddSeconds(10)),
            ],
            [],
            CancellationToken.None);

        Assert.Equal(1, result.Value!.PointsStored);
        Assert.Equal(1, result.Value.PointsDuplicate);
        Assert.Equal(1, result.Value.Journey.PointCount);
    }

    [Fact]
    public async Task AppendAsync_StoresAnExcludedFixWithoutCountingItTowardsTheRoute()
    {
        await ArrangeJourneyAsync();

        var result = await CreateService().AppendAsync(
            _userId,
            ClientJourneyId,
            [
                Point("p1", JourneyStart.AddSeconds(10)),
                Point(
                    "p2",
                    JourneyStart.AddSeconds(20),
                    latitude: 23.9103,
                    accuracy: 450,
                    exclusionReason: LocationExclusionReason.LowAccuracy),
            ],
            [],
            CancellationToken.None);

        Assert.Equal(2, result.Value!.PointsStored);
        Assert.Equal(2, result.Value.Journey.PointCount);
        Assert.Equal(1, result.Value.Journey.AcceptedPointCount);
        Assert.Equal(0, result.Value.Journey.DistanceMeters);

        // The raw row still holds the original coordinates and accuracy.
        var excluded = _store.Points.Single(p => p.ClientPointId == "p2");
        Assert.Equal(450, excluded.AccuracyMeters);
        Assert.Equal(23.9103, excluded.Latitude);
    }

    [Fact]
    public async Task AppendAsync_RejectsPointsOutsideTheJourneyWindowWithoutFailingTheBatch()
    {
        var journey = await ArrangeJourneyAsync();
        journey.Complete(JourneyStart.AddMinutes(30), ServerNow);

        var result = await CreateService().AppendAsync(
            _userId,
            ClientJourneyId,
            [
                // Late, but inside the grace window: a real fix whose batch failed first.
                Point("late", JourneyStart.AddMinutes(31)),

                // Far outside: the device cannot usefully retry this, so it is reported back.
                Point("stale", JourneyStart.AddHours(5)),

                // Before the journey began.
                Point("early", JourneyStart.AddSeconds(-5)),
            ],
            [],
            CancellationToken.None);

        Assert.True(result.Succeeded);
        Assert.Equal(1, result.Value!.PointsStored);
        Assert.Equal(2, result.Value.PointsRejected.Count);
        Assert.All(
            result.Value.PointsRejected,
            rejected => Assert.Equal(
                PointRejectionReason.OutsideJourneyWindow,
                rejected.Reason));
        Assert.Contains(result.Value.PointsRejected, r => r.ClientPointId == "stale");
        Assert.Contains(result.Value.PointsRejected, r => r.ClientPointId == "early");
    }

    [Fact]
    public async Task AppendAsync_ReportsAnInvalidPointAndKeepsTheRestOfTheBatch()
    {
        await ArrangeJourneyAsync();

        var result = await CreateService().AppendAsync(
            _userId,
            ClientJourneyId,
            [
                Point("good", JourneyStart.AddSeconds(10)),
                Point("bad", JourneyStart.AddSeconds(20), latitude: 120),
            ],
            [],
            CancellationToken.None);

        Assert.Equal(1, result.Value!.PointsStored);
        var rejected = Assert.Single(result.Value.PointsRejected);
        Assert.Equal("bad", rejected.ClientPointId);
        Assert.Equal(PointRejectionReason.Invalid, rejected.Reason);
    }

    [Fact]
    public async Task AppendAsync_ReturnsNotFoundWhenTheJourneyHasNotSyncedYet()
    {
        var result = await CreateService().AppendAsync(
            _userId,
            "never-started",
            [Point("p1", JourneyStart)],
            [],
            CancellationToken.None);

        Assert.False(result.Succeeded);
        Assert.Equal(TrackingFailureReason.JourneyNotFound, result.FailureReason);
    }

    [Fact]
    public async Task AppendAsync_WillNotReachAnotherUsersJourney()
    {
        await ArrangeJourneyAsync();

        var result = await CreateService().AppendAsync(
            Guid.CreateVersion7(),
            ClientJourneyId,
            [Point("p1", JourneyStart)],
            [],
            CancellationToken.None);

        Assert.False(result.Succeeded);
        Assert.Equal(TrackingFailureReason.JourneyNotFound, result.FailureReason);
        Assert.Empty(_store.Points);
    }

    [Fact]
    public async Task AppendAsync_ReportsAConcurrentWriteAsRetryable()
    {
        await ArrangeJourneyAsync();
        _store.FailNextSaveWithDuplicate = true;

        var result = await CreateService().AppendAsync(
            _userId,
            ClientJourneyId,
            [Point("p1", JourneyStart.AddSeconds(5))],
            [],
            CancellationToken.None);

        Assert.False(result.Succeeded);
        Assert.Equal(TrackingFailureReason.ConcurrentWrite, result.FailureReason);
    }

    [Fact]
    public async Task AppendAsync_StoresAnOpenGapAndClosesItOnTheSecondReport()
    {
        await ArrangeJourneyAsync();
        var service = CreateService();

        var opened = await service.AppendAsync(
            _userId,
            ClientJourneyId,
            [],
            [
                new TrackingGapInput(
                    "gap-1",
                    JourneyStart.AddMinutes(5),
                    null,
                    TrackingGapReason.NoFixAvailable),
            ],
            CancellationToken.None);

        Assert.Equal(1, opened.Value!.GapsStored);
        Assert.True(_store.Gaps.Single().IsOpen);

        var closed = await service.AppendAsync(
            _userId,
            ClientJourneyId,
            [],
            [
                new TrackingGapInput(
                    "gap-1",
                    JourneyStart.AddMinutes(5),
                    JourneyStart.AddMinutes(9),
                    TrackingGapReason.NoFixAvailable),
            ],
            CancellationToken.None);

        Assert.Equal(0, closed.Value!.GapsStored);
        Assert.Equal(1, closed.Value.GapsUpdated);

        var gap = Assert.Single(_store.Gaps);
        Assert.False(gap.IsOpen);
        Assert.Equal(TimeSpan.FromMinutes(4), gap.Duration);

        // Still one gap on the journey, not two covering the same minutes.
        Assert.Equal(1, closed.Value.Journey.GapCount);
    }

    [Fact]
    public async Task AppendAsync_SkipsAnImpossibleGapWithoutFailingTheBatch()
    {
        await ArrangeJourneyAsync();

        var result = await CreateService().AppendAsync(
            _userId,
            ClientJourneyId,
            [Point("p1", JourneyStart.AddSeconds(10))],
            [
                new TrackingGapInput(
                    "gap-bad",
                    JourneyStart.AddMinutes(10),
                    JourneyStart.AddMinutes(5),
                    TrackingGapReason.Unknown),
            ],
            CancellationToken.None);

        Assert.True(result.Succeeded);
        Assert.Equal(1, result.Value!.PointsStored);
        Assert.Equal(0, result.Value.GapsStored);
        Assert.Empty(_store.Gaps);
    }

    [Fact]
    public async Task PauseAndResume_AreIdempotentAndUserScoped()
    {
        await ArrangeJourneyAsync();
        var service = CreateService();

        var paused = await service.PauseAsync(_userId, ClientJourneyId, CancellationToken.None);
        var pausedAgain = await service.PauseAsync(_userId, ClientJourneyId, CancellationToken.None);

        Assert.Equal(JourneyState.Paused, paused.Value!.State);
        Assert.Equal(JourneyState.Paused, pausedAgain.Value!.State);

        var resumed = await service.ResumeAsync(_userId, ClientJourneyId, CancellationToken.None);
        Assert.Equal(JourneyState.Recording, resumed.Value!.State);

        var otherUser = await service.PauseAsync(
            Guid.CreateVersion7(),
            ClientJourneyId,
            CancellationToken.None);

        Assert.Equal(TrackingFailureReason.JourneyNotFound, otherUser.FailureReason);
    }

    [Fact]
    public async Task CompleteAsync_IsIdempotentAndKeepsTheFirstEndTime()
    {
        await ArrangeJourneyAsync();
        var service = CreateService();
        var firstEnd = JourneyStart.AddMinutes(25);

        var first = await service.CompleteAsync(
            _userId,
            ClientJourneyId,
            firstEnd,
            CancellationToken.None);

        var second = await service.CompleteAsync(
            _userId,
            ClientJourneyId,
            JourneyStart.AddHours(4),
            CancellationToken.None);

        Assert.Equal(JourneyState.Completed, first.Value!.State);
        Assert.True(second.Succeeded);
        Assert.Equal(firstEnd, second.Value!.EndedAt);
    }

    [Fact]
    public async Task PauseAsync_ReportsAConflictForAStoppedJourney()
    {
        await ArrangeJourneyAsync();
        var service = CreateService();

        await service.CompleteAsync(
            _userId,
            ClientJourneyId,
            JourneyStart.AddMinutes(25),
            CancellationToken.None);

        var result = await service.PauseAsync(_userId, ClientJourneyId, CancellationToken.None);

        Assert.False(result.Succeeded);
        Assert.Equal(TrackingFailureReason.JourneyCompleted, result.FailureReason);
    }

    [Fact]
    public async Task CompleteAsync_RejectsAnEndBeforeTheStart()
    {
        await ArrangeJourneyAsync();

        var result = await CreateService().CompleteAsync(
            _userId,
            ClientJourneyId,
            JourneyStart.AddMinutes(-1),
            CancellationToken.None);

        Assert.False(result.Succeeded);
        Assert.Equal(TrackingFailureReason.InvalidRequest, result.FailureReason);
    }

    [Fact]
    public async Task ListAsync_ReturnsNewestFirstAndClampsTheLimit()
    {
        var service = CreateService();

        for (var index = 0; index < 5; index++)
        {
            await service.StartAsync(
                _userId,
                $"journey-{index}",
                "balanced",
                JourneyStart.AddHours(index),
                CancellationToken.None);
        }

        var all = await service.ListAsync(_userId, null, null, CancellationToken.None);
        Assert.Equal(5, all.Count);
        Assert.Equal("journey-4", all[0].ClientJourneyId);

        var limited = await service.ListAsync(_userId, null, 2, CancellationToken.None);
        Assert.Equal(2, limited.Count);

        // A nonsensical limit is clamped rather than rejected: a device asking for zero or a
        // million is a client bug, not a reason to fail the user's history screen.
        var clampedLow = await service.ListAsync(_userId, null, 0, CancellationToken.None);
        Assert.Single(clampedLow);

        var clampedHigh = await service.ListAsync(_userId, null, 10_000, CancellationToken.None);
        Assert.Equal(5, clampedHigh.Count);
    }

    [Fact]
    public async Task ListAsync_ShowsOnlyTheCallersJourneys()
    {
        await ArrangeJourneyAsync();

        var others = await CreateService().ListAsync(
            Guid.CreateVersion7(),
            null,
            null,
            CancellationToken.None);

        Assert.Empty(others);
    }

    [Fact]
    public async Task GetAsync_ReturnsTheJourneyWithItsGaps()
    {
        await ArrangeJourneyAsync();
        var service = CreateService();

        await service.AppendAsync(
            _userId,
            ClientJourneyId,
            [Point("p1", JourneyStart.AddSeconds(10))],
            [
                new TrackingGapInput(
                    "gap-1",
                    JourneyStart.AddMinutes(2),
                    JourneyStart.AddMinutes(4),
                    TrackingGapReason.ServiceStopped),
            ],
            CancellationToken.None);

        var result = await service.GetAsync(_userId, ClientJourneyId, CancellationToken.None);

        Assert.True(result.Succeeded);
        Assert.Equal(1, result.Value!.Journey.PointCount);
        var gap = Assert.Single(result.Value.Gaps);
        Assert.Equal(TrackingGapReason.ServiceStopped, gap.Reason);
    }

    [Fact]
    public async Task GetAsync_ReturnsNotFoundForAnotherUsersJourney()
    {
        await ArrangeJourneyAsync();

        var result = await CreateService().GetAsync(
            Guid.CreateVersion7(),
            ClientJourneyId,
            CancellationToken.None);

        Assert.False(result.Succeeded);
        Assert.Equal(TrackingFailureReason.JourneyNotFound, result.FailureReason);
    }
}
