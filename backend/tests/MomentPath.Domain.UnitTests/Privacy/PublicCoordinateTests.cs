using MomentPath.Domain.Common;
using MomentPath.Domain.Privacy;

namespace MomentPath.Domain.UnitTests.Privacy;

/// <summary>Tests for the publishable coordinate type itself (A-01).</summary>
/// <remarks>
/// Short, because the type's value is mostly in existing at all: a public surface that cannot be
/// handed a bare latitude and longitude cannot be handed the exact ones. What is worth asserting is
/// that there is no way to make one that keeps full precision, and no way to make one that is not
/// on the Earth.
/// </remarks>
public sealed class PublicCoordinateTests
{
    [Theory]
    [InlineData(23.810312, 90.412587, 23.81, 90.413)]
    [InlineData(-33.868820, 151.209290, -33.869, 151.209)]
    [InlineData(0.000499, -0.000501, 0.0, -0.001)]
    public void RoundingKeepsThreeDecimalPlaces(
        double latitude,
        double longitude,
        double expectedLatitude,
        double expectedLongitude)
    {
        var coordinate = PublicCoordinate.Round(latitude, longitude);

        Assert.Equal(expectedLatitude, coordinate.Latitude);
        Assert.Equal(expectedLongitude, coordinate.Longitude);
    }

    [Fact]
    public void ThereIsNoWayToKeepAnExactCoordinate()
    {
        // The only constructor rounds. An exact coordinate handed in does not survive being put in
        // one of these, which is the point of the type rather than a side effect.
        var coordinate = PublicCoordinate.Round(23.8103217, 90.4125894);

        Assert.NotEqual(23.8103217, coordinate.Latitude);
        Assert.NotEqual(90.4125894, coordinate.Longitude);
    }

    [Theory]
    [InlineData(91, 0)]
    [InlineData(0, 181)]
    [InlineData(double.NaN, 0)]
    [InlineData(0, double.PositiveInfinity)]
    public void ACoordinateThatIsNotOnTheEarthIsRefused(double latitude, double longitude)
    {
        Assert.Throws<DomainException>(() => PublicCoordinate.Round(latitude, longitude));
    }

    [Fact]
    public void TwoCoordinatesWithTheSameValueAreTheSameValue()
    {
        // A record struct, so equality is by value. The projector's "one place, one point" test
        // compares published points directly and depends on this.
        Assert.Equal(
            PublicCoordinate.Round(23.8103, 90.4124),
            PublicCoordinate.Round(23.81032, 90.41239));
    }
}
