namespace MomentPath.Domain.Tracking;

/// <summary>
/// Geographic arithmetic shared by the domain.
/// </summary>
/// <remarks>
/// Deliberately plain trigonometry rather than a spatial library. Distance between consecutive
/// GPS fixes is a few metres to a few hundred metres, where the haversine formula on a spherical
/// Earth is accurate to well under a metre — far below the accuracy of the fixes themselves.
/// SQL Server's <c>geography</c> type will be used for spatial <em>queries</em> in a later phase
/// (A-04); it is not needed to add up the length of a walk.
/// </remarks>
public static class Geo
{
    /// <summary>Mean Earth radius in metres, as used by the haversine formula.</summary>
    public const double EarthRadiusMeters = 6_371_008.8;

    public const double MinLatitude = -90;
    public const double MaxLatitude = 90;
    public const double MinLongitude = -180;
    public const double MaxLongitude = 180;

    public static bool IsValidLatitude(double latitude) =>
        double.IsFinite(latitude) && latitude is >= MinLatitude and <= MaxLatitude;

    public static bool IsValidLongitude(double longitude) =>
        double.IsFinite(longitude) && longitude is >= MinLongitude and <= MaxLongitude;

    /// <summary>
    /// Great-circle distance between two points, in metres.
    /// </summary>
    public static double DistanceMeters(
        double fromLatitude,
        double fromLongitude,
        double toLatitude,
        double toLongitude)
    {
        var fromLatitudeRadians = DegreesToRadians(fromLatitude);
        var toLatitudeRadians = DegreesToRadians(toLatitude);
        var deltaLatitude = toLatitudeRadians - fromLatitudeRadians;
        var deltaLongitude = DegreesToRadians(toLongitude - fromLongitude);

        var haversine =
            (Math.Sin(deltaLatitude / 2) * Math.Sin(deltaLatitude / 2)) +
            (Math.Cos(fromLatitudeRadians) * Math.Cos(toLatitudeRadians) *
             Math.Sin(deltaLongitude / 2) * Math.Sin(deltaLongitude / 2));

        // Clamped because accumulated floating-point error can push the value a hair above 1,
        // where Asin returns NaN and silently poisons every distance that follows.
        var centralAngle = 2 * Math.Asin(Math.Sqrt(Math.Clamp(haversine, 0, 1)));

        return EarthRadiusMeters * centralAngle;
    }

    private static double DegreesToRadians(double degrees) => degrees * Math.PI / 180;
}
