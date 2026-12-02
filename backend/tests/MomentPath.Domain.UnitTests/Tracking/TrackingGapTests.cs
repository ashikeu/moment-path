using MomentPath.Domain.Common;
using MomentPath.Domain.Tracking;

namespace MomentPath.Domain.UnitTests.Tracking;

public sealed class TrackingGapTests
{
    private static readonly DateTimeOffset Started = new(2026, 11, 26, 9, 30, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Received = Started.AddMinutes(10);

    private static TrackingGap Create(
        DateTimeOffset? endedAt = null,
        TrackingGapReason reason = TrackingGapReason.NoFixAvailable) =>
        TrackingGap.Create(
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            "gap-0001",
            Started,
            endedAt,
            reason,
            Received);

    [Fact]
    public void Create_AllowsAnOpenGap()
    {
        // A gap that is still in progress is represented honestly as one with no end, rather
        // than being given a provisional end that would later have to be corrected.
        var gap = Create();

        Assert.True(gap.IsOpen);
        Assert.Null(gap.EndedAt);
        Assert.Null(gap.Duration);
    }

    [Fact]
    public void Create_RecordsADuration()
    {
        var gap = Create(endedAt: Started.AddMinutes(7));

        Assert.False(gap.IsOpen);
        Assert.Equal(TimeSpan.FromMinutes(7), gap.Duration);
    }

    [Fact]
    public void Create_RejectsAnEndBeforeTheStart()
    {
        Assert.Throws<DomainException>(() => Create(endedAt: Started.AddSeconds(-1)));
    }

    [Fact]
    public void Close_ClosesAnOpenGap()
    {
        var gap = Create();

        gap.Close(Started.AddMinutes(4));

        Assert.Equal(Started.AddMinutes(4), gap.EndedAt);
    }

    [Fact]
    public void Close_KeepsTheFirstEndTimeOnARetry()
    {
        // The device re-sends a gap it has already synchronised. A retry must not stretch a gap
        // that is already recorded, because the user has already been shown its length.
        var gap = Create(endedAt: Started.AddMinutes(4));

        gap.Close(Started.AddMinutes(30));

        Assert.Equal(Started.AddMinutes(4), gap.EndedAt);
    }

    [Fact]
    public void Close_RejectsAnEndBeforeTheStart()
    {
        var gap = Create();

        Assert.Throws<DomainException>(() => gap.Close(Started.AddSeconds(-1)));
    }

    [Fact]
    public void ClarifyReason_ReplacesOnlyAnUnknownReason()
    {
        var unknown = Create(reason: TrackingGapReason.Unknown);

        unknown.ClarifyReason(TrackingGapReason.PermissionRevoked);

        Assert.Equal(TrackingGapReason.PermissionRevoked, unknown.Reason);
    }

    [Fact]
    public void ClarifyReason_NeverOverwritesAKnownReason()
    {
        // Only ever narrows uncertainty. Rewriting one known reason with another would quietly
        // change what the user was already told about this gap.
        var known = Create(reason: TrackingGapReason.UserPaused);

        known.ClarifyReason(TrackingGapReason.ServiceStopped);

        Assert.Equal(TrackingGapReason.UserPaused, known.Reason);
    }

    [Fact]
    public void ClarifyReason_IgnoresAnUnknownUpdate()
    {
        var known = Create(reason: TrackingGapReason.UserPaused);

        known.ClarifyReason(TrackingGapReason.Unknown);

        Assert.Equal(TrackingGapReason.UserPaused, known.Reason);
    }

    [Fact]
    public void Create_RequiresAJourneyAndAUser()
    {
        Assert.Throws<DomainException>(() => TrackingGap.Create(
            Guid.Empty,
            Guid.CreateVersion7(),
            "gap-1",
            Started,
            null,
            TrackingGapReason.Unknown,
            Received));

        Assert.Throws<DomainException>(() => TrackingGap.Create(
            Guid.CreateVersion7(),
            Guid.Empty,
            "gap-1",
            Started,
            null,
            TrackingGapReason.Unknown,
            Received));
    }
}
