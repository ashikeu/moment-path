using MomentPath.Domain.Tracking;

namespace MomentPath.Domain.UnitTests.Tracking;

public sealed class GeoTests
{
    [Fact]
    public void DistanceMeters_IsZeroForTheSamePoint()
    {
        Assert.Equal(0, Geo.DistanceMeters(51.5074, -0.1278, 51.5074, -0.1278), 6);
    }

    [Fact]
    public void DistanceMeters_MatchesAKnownSeparation()
    {
        // One degree of latitude at the equator is very close to 111.2 km on a sphere of the
        // radius used here. A real reference value, so an arithmetic slip cannot pass.
        var distance = Geo.DistanceMeters(0, 0, 1, 0);

        Assert.InRange(distance, 111_100, 111_300);
    }

    [Fact]
    public void DistanceMeters_HandlesAShortWalkingSegment()
    {
        // Roughly 0.0001 degrees of latitude: about 11 metres, the scale this is actually used
        // at when adding up consecutive GPS fixes.
        var distance = Geo.DistanceMeters(23.8103, 90.4125, 23.8104, 90.4125);

        Assert.InRange(distance, 10, 12);
    }

    [Fact]
    public void DistanceMeters_IsSymmetric()
    {
        var forward = Geo.DistanceMeters(23.8103, 90.4125, 23.7805, 90.4199);
        var backward = Geo.DistanceMeters(23.7805, 90.4199, 23.8103, 90.4125);

        Assert.Equal(forward, backward, 6);
    }

    [Fact]
    public void DistanceMeters_CrossesTheAntimeridianWithoutGoingTheLongWayRound()
    {
        // 0.02 degrees apart, either side of ±180. A naive subtraction of longitudes would
        // compute almost half the planet instead of roughly two kilometres.
        var distance = Geo.DistanceMeters(0, 179.99, 0, -179.99);

        Assert.InRange(distance, 2_000, 2_300);
    }

    [Fact]
    public void DistanceMeters_ReturnsAntipodalDistanceWithoutProducingNaN()
    {
        // The clamp inside the haversine exists for this case: accumulated rounding can push the
        // intermediate value just above 1, where Asin yields NaN and poisons every later total.
        var distance = Geo.DistanceMeters(0, 0, 0, 180);

        Assert.False(double.IsNaN(distance));
        Assert.InRange(distance, 20_000_000, 20_100_000);
    }

    [Theory]
    [InlineData(-90, true)]
    [InlineData(90, true)]
    [InlineData(90.0001, false)]
    [InlineData(-90.0001, false)]
    [InlineData(double.NaN, false)]
    [InlineData(double.PositiveInfinity, false)]
    public void IsValidLatitude_AcceptsOnlyFiniteValuesInRange(double latitude, bool expected)
    {
        Assert.Equal(expected, Geo.IsValidLatitude(latitude));
    }

    [Theory]
    [InlineData(-180, true)]
    [InlineData(180, true)]
    [InlineData(180.0001, false)]
    [InlineData(double.NaN, false)]
    public void IsValidLongitude_AcceptsOnlyFiniteValuesInRange(double longitude, bool expected)
    {
        Assert.Equal(expected, Geo.IsValidLongitude(longitude));
    }
}
