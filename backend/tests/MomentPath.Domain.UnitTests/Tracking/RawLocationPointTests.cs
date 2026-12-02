using MomentPath.Domain.Common;
using MomentPath.Domain.Tracking;

namespace MomentPath.Domain.UnitTests.Tracking;

public sealed class RawLocationPointTests
{
    private static readonly DateTimeOffset Recorded = new(2026, 11, 26, 9, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Received = Recorded.AddMinutes(2);

    private static RawLocationPoint Create(
        double latitude = 23.8103,
        double longitude = 90.4125,
        double accuracy = 8,
        double? altitude = 12.5,
        double? speed = 1.4,
        double? heading = 275,
        bool isMocked = false,
        LocationExclusionReason? exclusionReason = null,
        DateTimeOffset? recordedAt = null) =>
        RawLocationPoint.Create(
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            "point-0001",
            recordedAt ?? Recorded,
            latitude,
            longitude,
            accuracy,
            altitude,
            speed,
            heading,
            isMocked,
            exclusionReason,
            Received);

    [Fact]
    public void Create_StoresTheFixExactlyAsSampled()
    {
        var point = Create();

        Assert.Equal(23.8103, point.Latitude);
        Assert.Equal(90.4125, point.Longitude);
        Assert.Equal(8, point.AccuracyMeters);
        Assert.Equal(12.5, point.AltitudeMeters);
        Assert.Equal(1.4, point.SpeedMetersPerSecond);
        Assert.Equal(275, point.HeadingDegrees);
        Assert.Equal(Recorded, point.RecordedAt);
        Assert.Equal(Received, point.ReceivedAt);
        Assert.True(point.IsAccepted);
    }

    [Fact]
    public void Create_KeepsAnExcludedFixRatherThanDiscardingIt()
    {
        // The raw tier is append-only and exact. An excluded fix is stored with its original
        // coordinates and the reason it was excluded, so a route that looks wrong can be
        // explained instead of guessed at.
        var point = Create(accuracy: 400, exclusionReason: LocationExclusionReason.LowAccuracy);

        Assert.False(point.IsAccepted);
        Assert.Equal(LocationExclusionReason.LowAccuracy, point.ExclusionReason);
        Assert.Equal(400, point.AccuracyMeters);
    }

    [Fact]
    public void Create_KeepsAMockedFixAndFlagsIt()
    {
        var point = Create(isMocked: true, exclusionReason: LocationExclusionReason.MockLocation);

        Assert.True(point.IsMocked);
        Assert.False(point.IsAccepted);
    }

    [Theory]
    [InlineData(90.1, 0)]
    [InlineData(-90.1, 0)]
    [InlineData(0, 180.1)]
    [InlineData(0, -180.1)]
    [InlineData(double.NaN, 0)]
    [InlineData(0, double.NaN)]
    public void Create_RejectsCoordinatesOutsideTheValidRange(double latitude, double longitude)
    {
        Assert.Throws<DomainException>(() => Create(latitude: latitude, longitude: longitude));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    public void Create_RejectsAnImpossibleAccuracy(double accuracy)
    {
        Assert.Throws<DomainException>(() => Create(accuracy: accuracy));
    }

    [Fact]
    public void Create_RejectsATimestampFarAheadOfServerTime()
    {
        // Device clocks drift and time zones get confused, so a generous window is allowed. A
        // wildly future timestamp is refused outright: it would place the fix beyond the range
        // of every query that will ever look for it.
        Assert.Throws<DomainException>(
            () => Create(recordedAt: Received.Add(RawLocationPoint.MaxClockSkewAhead).AddMinutes(1)));
    }

    [Fact]
    public void Create_AllowsATimestampWithinTheClockSkewWindow()
    {
        var point = Create(recordedAt: Received.AddHours(2));

        Assert.Equal(Received.AddHours(2), point.RecordedAt);
    }

    [Fact]
    public void Create_DropsANegativeSpeedInsteadOfFailingTheFix()
    {
        // Android reports -1 when it has no speed estimate. One absent optional field is no
        // reason to refuse a real fix.
        var point = Create(speed: -1);

        Assert.Null(point.SpeedMetersPerSecond);
    }

    [Fact]
    public void Create_DropsNonFiniteOptionalFields()
    {
        var point = Create(
            altitude: double.NaN,
            speed: double.PositiveInfinity,
            heading: double.NaN);

        Assert.Null(point.AltitudeMeters);
        Assert.Null(point.SpeedMetersPerSecond);
        Assert.Null(point.HeadingDegrees);
    }

    [Theory]
    [InlineData(360, 0)]
    [InlineData(450, 90)]
    [InlineData(-90, 270)]
    public void Create_WrapsAHeadingIntoZeroToThreeSixty(double given, double expected)
    {
        var point = Create(heading: given);

        Assert.Equal(expected, point.HeadingDegrees);
    }

    [Fact]
    public void Create_RequiresAJourneyAndAUser()
    {
        Assert.Throws<DomainException>(() => RawLocationPoint.Create(
            Guid.Empty,
            Guid.CreateVersion7(),
            "point-1",
            Recorded,
            0,
            0,
            5,
            null,
            null,
            null,
            false,
            null,
            Received));

        Assert.Throws<DomainException>(() => RawLocationPoint.Create(
            Guid.CreateVersion7(),
            Guid.Empty,
            "point-1",
            Recorded,
            0,
            0,
            5,
            null,
            null,
            null,
            false,
            null,
            Received));
    }
}
