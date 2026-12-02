using MomentPath.Domain.Common;
using MomentPath.Domain.Tracking;

namespace MomentPath.Domain.UnitTests.Tracking;

public sealed class JourneyTests
{
    private static readonly DateTimeOffset Start = new(2026, 11, 26, 9, 0, 0, TimeSpan.Zero);

    private static Journey NewJourney(DateTimeOffset? startedAt = null) => Journey.Start(
        Guid.CreateVersion7(),
        "journey-0001",
        "balanced",
        startedAt ?? Start,
        startedAt ?? Start);

    [Fact]
    public void Start_BeginsRecordingWithNoData()
    {
        var journey = NewJourney();

        Assert.Equal(JourneyState.Recording, journey.State);
        Assert.Equal(Start, journey.StartedAt);
        Assert.Null(journey.EndedAt);
        Assert.Equal(0, journey.PointCount);
        Assert.Equal(0, journey.AcceptedPointCount);
        Assert.Equal(0, journey.GapCount);
        Assert.Equal(0, journey.DistanceMeters);
        Assert.True(journey.IsOpen);
    }

    [Fact]
    public void Start_RequiresAUser()
    {
        Assert.Throws<DomainException>(
            () => Journey.Start(Guid.Empty, "journey-1", "balanced", Start, Start));
    }

    [Fact]
    public void Start_RequiresTheActiveProfileToBeRecorded()
    {
        // A journey with no profile cannot be explained later: a sparse route would be
        // indistinguishable from lost data.
        Assert.Throws<DomainException>(
            () => Journey.Start(Guid.CreateVersion7(), "journey-1", "   ", Start, Start));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("has spaces")]
    [InlineData("slash/injected")]
    [InlineData("dot.separated")]
    public void NormaliseClientId_RejectsAnythingOutsideTheAllowedCharacterSet(string candidate)
    {
        // These identifiers go into URLs and a unique index, so the character set is enforced
        // rather than hoped for.
        Assert.Throws<DomainException>(() => Journey.NormaliseClientId(candidate, "journey"));
    }

    [Fact]
    public void NormaliseClientId_RejectsAnOverLongIdentifier()
    {
        var tooLong = new string('a', Journey.ClientIdMaxLength + 1);

        Assert.Throws<DomainException>(() => Journey.NormaliseClientId(tooLong, "journey"));
    }

    [Fact]
    public void NormaliseClientId_AcceptsAGuidInEitherFormat()
    {
        var hyphenated = Guid.CreateVersion7().ToString();
        var compact = Guid.CreateVersion7().ToString("N");

        Assert.Equal(hyphenated, Journey.NormaliseClientId($"  {hyphenated}  ", "journey"));
        Assert.Equal(compact, Journey.NormaliseClientId(compact, "journey"));
    }

    [Fact]
    public void Pause_AndResume_MoveBetweenOpenStates()
    {
        var journey = NewJourney();

        journey.Pause(Start.AddMinutes(5));
        Assert.Equal(JourneyState.Paused, journey.State);
        Assert.True(journey.IsOpen);

        journey.Resume(Start.AddMinutes(6));
        Assert.Equal(JourneyState.Recording, journey.State);
    }

    [Fact]
    public void Pause_IsIdempotent()
    {
        // The device retries this call. A second pause must not be an error, or a lost response
        // would strand a queue entry forever.
        var journey = NewJourney();

        journey.Pause(Start.AddMinutes(5));
        journey.Pause(Start.AddMinutes(7));

        Assert.Equal(JourneyState.Paused, journey.State);
    }

    [Fact]
    public void Resume_IsIdempotent()
    {
        var journey = NewJourney();

        journey.Resume(Start.AddMinutes(1));

        Assert.Equal(JourneyState.Recording, journey.State);
    }

    [Fact]
    public void Complete_StopsTheJourneyAtTheDeviceTime()
    {
        var journey = NewJourney();
        var endedAt = Start.AddMinutes(42);

        journey.Complete(endedAt, Start.AddHours(3));

        Assert.Equal(JourneyState.Completed, journey.State);
        Assert.Equal(endedAt, journey.EndedAt);
        Assert.False(journey.IsOpen);
    }

    [Fact]
    public void Complete_KeepsTheFirstEndTimeOnARetry()
    {
        // The first stop is when the user actually stopped. A retried request arriving later
        // must not rewrite that, or the journey would grow every time the queue retried.
        var journey = NewJourney();
        var firstEnd = Start.AddMinutes(42);

        journey.Complete(firstEnd, Start.AddHours(1));
        journey.Complete(Start.AddHours(5), Start.AddHours(5));

        Assert.Equal(firstEnd, journey.EndedAt);
    }

    [Fact]
    public void Complete_RejectsAnEndBeforeTheStart()
    {
        var journey = NewJourney();

        Assert.Throws<DomainException>(
            () => journey.Complete(Start.AddMinutes(-1), Start));
    }

    [Fact]
    public void CompletedJourney_CannotBePausedOrResumed()
    {
        var journey = NewJourney();
        journey.Complete(Start.AddMinutes(10), Start.AddMinutes(10));

        Assert.Throws<DomainException>(() => journey.Pause(Start.AddMinutes(11)));
        Assert.Throws<DomainException>(() => journey.Resume(Start.AddMinutes(11)));
    }

    [Fact]
    public void AcceptsPointRecordedAt_RefusesAPointFromBeforeTheJourneyStarted()
    {
        var journey = NewJourney();

        Assert.False(journey.AcceptsPointRecordedAt(Start.AddSeconds(-1)));
        Assert.True(journey.AcceptsPointRecordedAt(Start));
    }

    [Fact]
    public void AcceptsPointRecordedAt_AllowsLatePointsWithinTheGraceWindow()
    {
        // The outbox is not ordered by success: a batch that failed can arrive after the stop
        // that succeeded. Those are real recorded fixes and must not be stranded.
        var journey = NewJourney();
        var endedAt = Start.AddMinutes(30);

        journey.Complete(endedAt, endedAt);

        Assert.True(journey.AcceptsPointRecordedAt(endedAt));
        Assert.True(journey.AcceptsPointRecordedAt(endedAt.Add(Journey.LatePointGrace)));
        Assert.False(journey.AcceptsPointRecordedAt(
            endedAt.Add(Journey.LatePointGrace).AddSeconds(1)));
    }

    [Fact]
    public void RegisterStoredPoint_CountsEveryPointButOnlyMeasuresAcceptedOnes()
    {
        var journey = NewJourney();

        journey.RegisterStoredPoint(Start, 23.8103, 90.4125, isAccepted: true, Start);
        journey.RegisterStoredPoint(Start.AddSeconds(20), 23.8200, 90.4125, isAccepted: false, Start);

        Assert.Equal(2, journey.PointCount);
        Assert.Equal(1, journey.AcceptedPointCount);

        // The excluded fix is a kilometre away. If it had contributed, the distance would not be
        // zero — which is the whole point of storing the judgement alongside the raw fix.
        Assert.Equal(0, journey.DistanceMeters);
    }

    [Fact]
    public void RegisterStoredPoint_AccumulatesDistanceBetweenConsecutiveAcceptedFixes()
    {
        var journey = NewJourney();

        journey.RegisterStoredPoint(Start, 23.8103, 90.4125, isAccepted: true, Start);
        journey.RegisterStoredPoint(
            Start.AddSeconds(20),
            23.8113,
            90.4125,
            isAccepted: true,
            Start);

        // 0.001 degrees of latitude: about 111 metres.
        Assert.InRange(journey.DistanceMeters, 105, 118);
        Assert.Equal(Start.AddSeconds(20), journey.LastAcceptedAt);
    }

    [Fact]
    public void RegisterStoredPoint_DoesNotLetALatePointStretchTheRunningDistance()
    {
        // A point that syncs out of order is counted, but it cannot extend a running total
        // without reordering the journey, which is the derived tier's job. The alternative is a
        // distance that jumps wildly as a backlog drains.
        var journey = NewJourney();

        journey.RegisterStoredPoint(Start, 23.8103, 90.4125, isAccepted: true, Start);
        journey.RegisterStoredPoint(
            Start.AddSeconds(60),
            23.8113,
            90.4125,
            isAccepted: true,
            Start);

        var distanceAfterInOrder = journey.DistanceMeters;

        journey.RegisterStoredPoint(
            Start.AddSeconds(30),
            23.9000,
            90.4125,
            isAccepted: true,
            Start);

        Assert.Equal(distanceAfterInOrder, journey.DistanceMeters);
        Assert.Equal(3, journey.AcceptedPointCount);
        Assert.Equal(Start.AddSeconds(60), journey.LastAcceptedAt);
    }

    [Fact]
    public void RegisterStoredPoint_IgnoresADuplicateTimestampForDistance()
    {
        var journey = NewJourney();

        journey.RegisterStoredPoint(Start, 23.8103, 90.4125, isAccepted: true, Start);
        journey.RegisterStoredPoint(Start, 23.9103, 90.4125, isAccepted: true, Start);

        Assert.Equal(0, journey.DistanceMeters);
    }

    [Fact]
    public void RegisterStoredGap_CountsGaps()
    {
        var journey = NewJourney();

        journey.RegisterStoredGap(Start);
        journey.RegisterStoredGap(Start.AddMinutes(1));

        Assert.Equal(2, journey.GapCount);
    }
}
