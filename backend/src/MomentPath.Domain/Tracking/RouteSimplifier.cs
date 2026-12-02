namespace MomentPath.Domain.Tracking;

/// <summary>
/// Thins a route for drawing, using Ramer-Douglas-Peucker.
/// </summary>
/// <remarks>
/// <para>
/// <strong>Why this exists.</strong> An hour on the accuracy-first profile is several hundred
/// fixes, and a day of them is thousands. Handing every one to a mobile map costs memory and
/// frame time to draw lines shorter than a pixel. Douglas-Peucker keeps the points that carry the
/// shape and drops the ones that only repeat it.
/// </para>
/// <para>
/// <strong>What it must never be used for.</strong> Distance, duration and speed are computed
/// from the full accepted set before anything here runs - see
/// <see cref="JourneyRoute.Build"/>. Measuring a simplified line would under-report every journey,
/// and the error would grow with the tolerance, so a user who zoomed out would watch their walk
/// get shorter. P-07 and P-10 together make this a correctness rule rather than a preference:
/// simplification is a drawing concern, and the raw tier it draws from is untouched.
/// </para>
/// <para>
/// <strong>Endpoints always survive.</strong> The first and last fix of a segment are where a
/// journey, a pause or a gap begins and ends, so they are never candidates for removal. A
/// simplified segment therefore still starts and ends at the times the segment reports.
/// </para>
/// </remarks>
public static class RouteSimplifier
{
    /// <summary>
    /// Simplification is off below this tolerance.
    /// </summary>
    /// <remarks>
    /// A tolerance under a metre cannot remove anything meaningful - it is far below GPS accuracy -
    /// while still costing a full pass over every point. Treated as "no thinning asked for".
    /// </remarks>
    public const double MinimumToleranceMeters = 1.0;

    /// <summary>
    /// The most points Douglas-Peucker is ever run over, after which the input is strided down to
    /// this many first.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <strong>This is a cost bound, not a quality preference, and it was added because of a
    /// measurement.</strong> Douglas-Peucker is around O(n log n) on the smooth routes real
    /// walking produces, but its worst case is O(n^2), reached when the route alternates either
    /// side of its own chord so that almost every point has to be kept. A test built from 20,000
    /// such fixes - about a day of accuracy-first sampling in noisy conditions - took roughly
    /// twenty seconds. Twenty seconds of processor time is not something a read endpoint may
    /// spend, however unusual the shape that causes it.
    /// </para>
    /// <para>
    /// Striding first makes the cost predictable: at most this many points reach the recursion,
    /// so the worst case is bounded regardless of how long the journey is or how badly it
    /// zigzags. Six thousand is far more than a phone screen can resolve - a route drawn across
    /// 1,000 pixels cannot show more than about 1,000 vertices - so the bound costs nothing
    /// visible on the journeys that reach it.
    /// </para>
    /// <para>
    /// <strong>What striding gives up.</strong> Taking every n-th fix can drop a sharp corner,
    /// which Douglas-Peucker would have kept. That is a real loss of shape on journeys above the
    /// bound, and it is the stated trade for a bounded response time. It costs nothing in
    /// accuracy terms: the raw tier is untouched, and distance, duration and speed are all
    /// computed from the full accepted set before any of this runs.
    /// </para>
    /// </remarks>
    public const int MaxPointsForSimplification = 6_000;

    /// <summary>
    /// Thins one segment's points to the given tolerance in metres.
    /// </summary>
    /// <returns>
    /// The kept points, in their original order, with the first and last always present. The
    /// input is returned unchanged when it holds two points or fewer, or when the tolerance is
    /// below <see cref="MinimumToleranceMeters"/>.
    /// </returns>
    public static IReadOnlyList<RoutePoint> Simplify(
        IReadOnlyList<RoutePoint> points,
        double toleranceMeters)
    {
        ArgumentNullException.ThrowIfNull(points);

        if (points.Count <= 2 ||
            !double.IsFinite(toleranceMeters) ||
            toleranceMeters < MinimumToleranceMeters)
        {
            return points;
        }

        if (points.Count > MaxPointsForSimplification)
        {
            points = Stride(points, MaxPointsForSimplification);
        }

        var keep = new bool[points.Count];
        keep[0] = true;
        keep[^1] = true;

        // An explicit stack rather than recursion. A long journey can recurse as deep as it has
        // points, and a stack overflow is not a failure mode a read endpoint may have.
        var pending = new Stack<(int First, int Last)>();
        pending.Push((0, points.Count - 1));

        // One projection for the whole segment, centred on its first point. Within a segment -
        // tens of kilometres at most - an equirectangular projection distorts by far less than
        // the tolerances that are useful here, and using one centre keeps the metric consistent
        // across the recursion instead of shifting with each subdivision.
        var originLatitude = points[0].Latitude;
        var cosineOfOrigin = Math.Cos(DegreesToRadians(originLatitude));

        while (pending.Count > 0)
        {
            var (first, last) = pending.Pop();

            if (last <= first + 1)
            {
                continue;
            }

            var farthest = -1;
            var farthestDistance = 0d;

            for (var i = first + 1; i < last; i++)
            {
                var distance = PerpendicularDistanceMeters(
                    points[i],
                    points[first],
                    points[last],
                    originLatitude,
                    cosineOfOrigin);

                if (distance > farthestDistance)
                {
                    farthestDistance = distance;
                    farthest = i;
                }
            }

            if (farthest < 0 || farthestDistance <= toleranceMeters)
            {
                continue;
            }

            keep[farthest] = true;
            pending.Push((first, farthest));
            pending.Push((farthest, last));
        }

        var kept = new List<RoutePoint>(points.Count);

        for (var i = 0; i < points.Count; i++)
        {
            if (keep[i])
            {
                kept.Add(points[i]);
            }
        }

        return kept;
    }

    /// <summary>
    /// Takes an evenly spaced sample of <paramref name="points"/>, keeping the first and last.
    /// </summary>
    /// <remarks>
    /// Linear in the input and allocation-light, which is the point: this runs before the
    /// recursion precisely so that the recursion's input size is known in advance.
    /// </remarks>
    private static List<RoutePoint> Stride(IReadOnlyList<RoutePoint> points, int target)
    {
        // The interior is sampled, so the budget for it excludes the two endpoints that are kept
        // unconditionally.
        var step = (double)(points.Count - 1) / (target - 1);
        var strided = new List<RoutePoint>(target) { points[0] };
        var lastIndex = 0;

        for (var i = 1; i < target - 1; i++)
        {
            var index = (int)Math.Round(i * step);

            // Rounding can land on an index already taken; a duplicated vertex draws nothing and
            // would only distort the recursion that follows.
            if (index > lastIndex && index < points.Count - 1)
            {
                strided.Add(points[index]);
                lastIndex = index;
            }
        }

        strided.Add(points[^1]);

        return strided;
    }

    /// <summary>
    /// How far <paramref name="point"/> lies from the straight line through
    /// <paramref name="lineStart"/> and <paramref name="lineEnd"/>, in metres.
    /// </summary>
    /// <remarks>
    /// Falls back to plain distance from the start when the line has no length, which happens
    /// whenever a stationary device reports the same position twice. Without that case the
    /// normalisation divides by zero and every such point is kept or dropped on the strength of a
    /// NaN comparison.
    /// </remarks>
    private static double PerpendicularDistanceMeters(
        RoutePoint point,
        RoutePoint lineStart,
        RoutePoint lineEnd,
        double originLatitude,
        double cosineOfOrigin)
    {
        var (x, y) = Project(point, originLatitude, cosineOfOrigin);
        var (startX, startY) = Project(lineStart, originLatitude, cosineOfOrigin);
        var (endX, endY) = Project(lineEnd, originLatitude, cosineOfOrigin);

        var deltaX = endX - startX;
        var deltaY = endY - startY;
        var lineLength = Math.Sqrt((deltaX * deltaX) + (deltaY * deltaY));

        if (lineLength <= double.Epsilon)
        {
            var offsetX = x - startX;
            var offsetY = y - startY;

            return Math.Sqrt((offsetX * offsetX) + (offsetY * offsetY));
        }

        var cross = Math.Abs(((x - startX) * deltaY) - ((y - startY) * deltaX));

        return cross / lineLength;
    }

    /// <summary>Latitude and longitude to local metres, east and north of the origin.</summary>
    private static (double X, double Y) Project(
        RoutePoint point,
        double originLatitude,
        double cosineOfOrigin)
    {
        var x = DegreesToRadians(point.Longitude) * cosineOfOrigin * Geo.EarthRadiusMeters;
        var y = DegreesToRadians(point.Latitude - originLatitude) * Geo.EarthRadiusMeters;

        return (x, y);
    }

    private static double DegreesToRadians(double degrees) => degrees * Math.PI / 180;
}
