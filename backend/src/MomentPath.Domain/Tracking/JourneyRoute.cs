namespace MomentPath.Domain.Tracking;

/// <summary>
/// One position on a rendered route.
/// </summary>
/// <remarks>
/// A projection of <see cref="RawLocationPoint"/> and deliberately not the entity itself. The raw
/// row carries ownership, receipt time, mock flags and the quality pipeline's verdict, none of
/// which a line on a map needs. Accuracy is kept because it is the one honest way to draw
/// uncertainty.
/// </remarks>
public sealed record RoutePoint(
    DateTimeOffset RecordedAt,
    double Latitude,
    double Longitude,
    double AccuracyMeters);

/// <summary>
/// A continuous run of recording: the part of a journey that may legitimately be drawn as one
/// unbroken line.
/// </summary>
/// <remarks>
/// <para>
/// Segments exist because of P-08. A journey with a gap in it is not one line, and the only way
/// to render it without lying is to render it as several. A segment therefore ends wherever a
/// recorded gap begins, and the renderer is handed separate point lists rather than one list and
/// a hope that it will break them in the right places.
/// </para>
/// <para>
/// <see cref="DistanceMeters"/> is the sum of the great-circle distances between this segment's
/// own consecutive points. It is never computed from simplified geometry, because simplification
/// removes points and would therefore quietly shorten the journey.
/// </para>
/// </remarks>
public sealed record RouteSegment(
    int Index,
    IReadOnlyList<RoutePoint> Points,
    DateTimeOffset StartedAt,
    DateTimeOffset EndedAt,
    double DistanceMeters)
{
    /// <summary>
    /// A segment holding a single fix: somewhere the user certainly was, with no line to draw.
    /// </summary>
    /// <remarks>
    /// Worth distinguishing because a one-point segment is not a degenerate case to be discarded.
    /// It is a recorded position surrounded by gaps, which is a true statement about a journey,
    /// and it is drawn as a point rather than silently dropped.
    /// </remarks>
    public bool IsSinglePoint => Points.Count == 1;

    public TimeSpan Duration => EndedAt - StartedAt;
}

/// <summary>The smallest latitude/longitude box containing every point of a route.</summary>
/// <remarks>
/// Supplied so the client can frame a journey without first scanning the whole point list, and so
/// that framing is identical on every client. Deliberately absent rather than zero-sized when a
/// journey has no accepted points: an empty box at (0, 0) would place a journey in the Atlantic.
/// </remarks>
public sealed record RouteBounds(
    double MinLatitude,
    double MinLongitude,
    double MaxLatitude,
    double MaxLongitude);

/// <summary>
/// What can be stated about a journey from its stored points and gaps, and nothing beyond it.
/// </summary>
/// <remarks>
/// <para>
/// This is the authoritative statistics figure that P-10 reserves for this phase.
/// <see cref="Journey.DistanceMeters"/> is a running total accumulated as batches arrive; it is
/// approximate by construction, and it also adds the straight line across a gap, because at the
/// moment a fix arrives the recorder cannot know that the silence before it was a gap. This type
/// recomputes from the whole stored set with the gaps known, so its distance is both stable and
/// gap-aware, and it is normally <em>lower</em> than the running figure rather than higher.
/// </para>
/// <para>
/// Every duration here is derived from device timestamps, which is the only clock that saw the
/// journey. None of them is derived from the server's clock, so reading the same journey twice
/// gives the same answer.
/// </para>
/// </remarks>
public sealed record JourneyRouteStatistics(
    double DistanceMeters,
    TimeSpan RecordedDuration,
    TimeSpan ObservedDuration,
    TimeSpan ClosedGapDuration,
    int SegmentCount,
    int AcceptedPointCount,
    int ExcludedPointCount,
    int OpenGapCount,
    double? AverageSpeedMetersPerSecond,
    double? MaxReportedSpeedMetersPerSecond,
    RouteBounds? Bounds);

/// <summary>
/// A journey turned into something a map can draw, built from the raw tier at read time.
/// </summary>
/// <remarks>
/// <para>
/// This is the derived geometry tier of the approved three-tier model (A-03), and it is
/// <strong>computed rather than stored</strong> - see D-42. A segment is a pure function of the
/// accepted points and the recorded gaps, both of which keep arriving after a journey is stopped:
/// offline recording syncs late, and a gap is sent twice, once when it opens and again when it
/// closes. A stored segment row would be stale the moment either landed, so the choice is between
/// recomputing it and inventing cache invalidation for a figure that is cheap to derive.
/// </para>
/// <para>
/// Only accepted fixes shape geometry. A fix the device's quality pipeline rejected is still
/// stored and still counted here, in <see cref="JourneyRouteStatistics.ExcludedPointCount"/>, so
/// that a sparse route can be explained by the fixes that were thrown out rather than looking like
/// data that was lost.
/// </para>
/// </remarks>
public sealed record JourneyRoute(
    IReadOnlyList<RouteSegment> Segments,
    IReadOnlyList<TrackingGap> Gaps,
    JourneyRouteStatistics Statistics)
{
    /// <summary>
    /// Builds the route for one journey.
    /// </summary>
    /// <param name="journey">The journey these points and gaps belong to.</param>
    /// <param name="points">
    /// Every stored fix for the journey, accepted or not, in any order. Sorted here rather than
    /// trusted to arrive sorted: fixes are written as batches land, so storage order is arrival
    /// order, not recording order.
    /// </param>
    /// <param name="gaps">Every recorded gap for the journey, open or closed, in any order.</param>
    public static JourneyRoute Build(
        Journey journey,
        IReadOnlyCollection<RawLocationPoint> points,
        IReadOnlyCollection<TrackingGap> gaps)
    {
        ArgumentNullException.ThrowIfNull(journey);
        ArgumentNullException.ThrowIfNull(points);
        ArgumentNullException.ThrowIfNull(gaps);

        var orderedGaps = gaps
            .OrderBy(gap => gap.StartedAt)
            .ThenBy(gap => gap.ClientGapId, StringComparer.Ordinal)
            .ToArray();

        // Ordering by recorded time, then by the device identifier. The tie-break is not
        // decoration: two fixes can carry the same timestamp at the resolution the platform
        // reports, and without it the same journey could render in a different order on two reads
        // of identical data.
        var accepted = points
            .Where(point => point.ExclusionReason is null)
            .OrderBy(point => point.RecordedAt)
            .ThenBy(point => point.ClientPointId, StringComparer.Ordinal)
            .ToArray();

        var excludedCount = points.Count - accepted.Length;
        var segments = BuildSegments(accepted, orderedGaps);

        return new JourneyRoute(
            segments,
            orderedGaps,
            BuildStatistics(journey, accepted, orderedGaps, segments, excludedCount));
    }

    private static List<RouteSegment> BuildSegments(
        RawLocationPoint[] accepted,
        TrackingGap[] gaps)
    {
        var segments = new List<RouteSegment>();

        if (accepted.Length == 0)
        {
            return segments;
        }

        var current = new List<RoutePoint>();
        var distance = 0d;

        for (var i = 0; i < accepted.Length; i++)
        {
            var point = accepted[i];

            if (current.Count > 0)
            {
                var previous = accepted[i - 1];

                distance += Geo.DistanceMeters(
                    previous.Latitude,
                    previous.Longitude,
                    point.Latitude,
                    point.Longitude);
            }

            current.Add(ToRoutePoint(point));

            var isLast = i == accepted.Length - 1;
            var brokenByGap = !isLast && IsSeparatedByGap(point, accepted[i + 1], gaps);

            if (isLast || brokenByGap)
            {
                segments.Add(new RouteSegment(
                    segments.Count,
                    current,
                    current[0].RecordedAt,
                    current[^1].RecordedAt,
                    distance));

                current = [];
                distance = 0d;
            }
        }

        return segments;
    }

    /// <summary>
    /// Whether a recorded gap sits between two consecutive fixes, which is what forbids drawing a
    /// line between them.
    /// </summary>
    /// <remarks>
    /// <para>
    /// An overlap test rather than a containment test, and that matters. A paused journey opens a
    /// gap immediately after one fix and closes it immediately before the next, so a gap's
    /// interval frequently touches the fixes on either side instead of sitting strictly between
    /// them. A still-open gap is treated as extending forever, so anything recorded after it
    /// begins a new segment.
    /// </para>
    /// <para>
    /// Only a recorded gap breaks a line. A long, quiet stretch with no gap row is drawn as one
    /// line, because the stored data says recording continued and simply sampled sparsely - which
    /// is exactly what the battery-first profile does. Splitting on a time threshold instead would
    /// mean inventing gaps the recorder never observed, and an invented gap is as dishonest as a
    /// bridged one.
    /// </para>
    /// </remarks>
    private static bool IsSeparatedByGap(
        RawLocationPoint before,
        RawLocationPoint after,
        TrackingGap[] gaps)
    {
        foreach (var gap in gaps)
        {
            if (gap.StartedAt >= after.RecordedAt)
            {
                // Sorted by start, so nothing later can overlap either.
                break;
            }

            var gapEnd = gap.EndedAt ?? DateTimeOffset.MaxValue;

            if (gapEnd > before.RecordedAt)
            {
                return true;
            }
        }

        return false;
    }

    private static JourneyRouteStatistics BuildStatistics(
        Journey journey,
        RawLocationPoint[] accepted,
        TrackingGap[] gaps,
        List<RouteSegment> segments,
        int excludedCount)
    {
        var distance = segments.Sum(segment => segment.DistanceMeters);

        // Time actually spent recording: the sum of the segments, which excludes every gap by
        // construction rather than by subtracting one total from another.
        var recorded = segments.Aggregate(
            TimeSpan.Zero,
            (total, segment) => total + segment.Duration);

        // The span the journey covers, measured from the device's own marks. For a journey still
        // recording this is the last thing observed, not the current time: the server's clock is
        // not evidence about a device's journey, and using it would make the same read answer
        // differently every time.
        var marks = new List<DateTimeOffset>();

        if (journey.EndedAt.HasValue)
        {
            marks.Add(journey.EndedAt.Value);
        }

        if (accepted.Length > 0)
        {
            marks.Add(accepted[^1].RecordedAt);
        }

        foreach (var gap in gaps)
        {
            marks.Add(gap.EndedAt ?? gap.StartedAt);
        }

        var lastObserved = marks.Count > 0 ? marks.Max() : journey.StartedAt;

        var observed = lastObserved > journey.StartedAt
            ? lastObserved - journey.StartedAt
            : TimeSpan.Zero;

        // Only closed gaps are summed. An open gap has no end, so its length is unknown, and
        // guessing it from the clock would turn "we do not know" into a number.
        var closedGapDuration = gaps
            .Where(gap => gap.EndedAt.HasValue)
            .Aggregate(
                TimeSpan.Zero,
                (total, gap) => total + (gap.EndedAt!.Value - gap.StartedAt));

        // Average over recorded time, not over the whole journey. Dividing by a span that
        // includes a two-hour gap would report a walk as a stroll that never happened.
        double? averageSpeed = recorded > TimeSpan.Zero && distance > 0
            ? distance / recorded.TotalSeconds
            : null;

        // The platform's own speed where it gave one, never a speed derived from two fixes. A
        // derived figure is a function of the sampling interval and would exceed anything real as
        // soon as two fixes arrived close together.
        var reportedSpeeds = accepted
            .Select(point => point.SpeedMetersPerSecond)
            .Where(speed => speed.HasValue && double.IsFinite(speed.Value) && speed.Value >= 0)
            .Select(speed => speed!.Value)
            .ToArray();

        return new JourneyRouteStatistics(
            distance,
            recorded,
            observed,
            closedGapDuration,
            segments.Count,
            accepted.Length,
            excludedCount,
            gaps.Count(gap => gap.EndedAt is null),
            averageSpeed,
            reportedSpeeds.Length > 0 ? reportedSpeeds.Max() : null,
            BuildBounds(accepted));
    }

    private static RouteBounds? BuildBounds(RawLocationPoint[] accepted)
    {
        if (accepted.Length == 0)
        {
            return null;
        }

        var minLatitude = accepted[0].Latitude;
        var maxLatitude = minLatitude;
        var minLongitude = accepted[0].Longitude;
        var maxLongitude = minLongitude;

        foreach (var point in accepted)
        {
            minLatitude = Math.Min(minLatitude, point.Latitude);
            maxLatitude = Math.Max(maxLatitude, point.Latitude);
            minLongitude = Math.Min(minLongitude, point.Longitude);
            maxLongitude = Math.Max(maxLongitude, point.Longitude);
        }

        return new RouteBounds(minLatitude, minLongitude, maxLatitude, maxLongitude);
    }

    private static RoutePoint ToRoutePoint(RawLocationPoint point) => new(
        point.RecordedAt,
        point.Latitude,
        point.Longitude,
        point.AccuracyMeters);
}
