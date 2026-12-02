using Microsoft.Extensions.Logging;
using MomentPath.Domain.Common;
using MomentPath.Domain.Tracking;

namespace MomentPath.Application.Tracking;

/// <summary>
/// The journey lifecycle and the ingestion of recorded location data.
/// </summary>
/// <remarks>
/// <para>
/// Every operation here is idempotent, and that is the central design constraint rather than a
/// refinement. The device records offline and queues the result; the queue retries; a retry
/// cannot tell a lost request from a lost response. So starting a journey twice yields one
/// journey, stopping it twice keeps the first stop time, and re-sending a batch of points
/// stores each point once.
/// </para>
/// <para>
/// Nothing here invents data. There is no interpolation between points, no bridging across a
/// gap, and no journey that the user did not explicitly start. The approved product rules forbid
/// reconstructing history, and the easiest way to keep that promise is to have no code that
/// could.
/// </para>
/// </remarks>
public sealed class JourneyService(
    ITrackingStore store,
    TimeProvider timeProvider,
    ILogger<JourneyService> logger)
{
    /// <summary>Most journeys returned by one list call.</summary>
    public const int MaxJourneyListLimit = 100;

    public const int DefaultJourneyListLimit = 30;

    /// <summary>
    /// Starts a journey, or returns the one this device already started.
    /// </summary>
    public async Task<TrackingResult<StartedJourney>> StartAsync(
        Guid userId,
        string clientJourneyId,
        string profileName,
        DateTimeOffset startedAt,
        CancellationToken cancellationToken)
    {
        Journey journey;

        try
        {
            journey = Journey.Start(
                userId,
                clientJourneyId,
                profileName,
                startedAt,
                timeProvider.GetUtcNow());
        }
        catch (DomainException exception)
        {
            return TrackingResult<StartedJourney>.Failure(
                TrackingFailureReason.InvalidRequest,
                exception.Message);
        }

        var started = await store.StartOrGetExistingAsync(journey, cancellationToken);

        if (started.WasCreated)
        {
            // No coordinates, no timestamps of fixes: a journey starting is an event worth
            // logging, and the route itself is not.
            logger.LogInformation(
                "Journey {ClientJourneyId} started for user {UserId} on profile {Profile}.",
                started.Journey.ClientJourneyId,
                userId,
                started.Journey.ProfileName);
        }

        return TrackingResult<StartedJourney>.Success(started);
    }

    /// <summary>
    /// Stores a batch of raw points and tracking gaps against an existing journey.
    /// </summary>
    public async Task<TrackingResult<AppendOutcome>> AppendAsync(
        Guid userId,
        string clientJourneyId,
        IReadOnlyList<LocationPointInput> points,
        IReadOnlyList<TrackingGapInput> gaps,
        CancellationToken cancellationToken)
    {
        var journey = await store.FindJourneyAsync(userId, clientJourneyId, cancellationToken);

        if (journey is null)
        {
            // Not an error the device can fix by retrying this call, but it can fix it by
            // sending the start it still has queued, so it is reported as not-found rather than
            // as a validation failure.
            return TrackingResult<AppendOutcome>.Failure(TrackingFailureReason.JourneyNotFound);
        }

        var now = timeProvider.GetUtcNow();

        var pointResult = await StorePointsAsync(journey, userId, points, now, cancellationToken);
        var gapResult = await StoreGapsAsync(journey, userId, gaps, now, cancellationToken);

        try
        {
            await store.SaveChangesAsync(cancellationToken);
        }
        catch (DuplicateTrackingDataException exception)
        {
            logger.LogWarning(
                exception,
                "Concurrent write detected while appending to journey {ClientJourneyId}.",
                clientJourneyId);

            return TrackingResult<AppendOutcome>.Failure(TrackingFailureReason.ConcurrentWrite);
        }

        return TrackingResult<AppendOutcome>.Success(new AppendOutcome(
            pointResult.Stored,
            pointResult.Duplicates,
            pointResult.Rejected,
            gapResult.Stored,
            gapResult.Updated,
            journey));
    }

    public Task<TrackingResult<Journey>> PauseAsync(
        Guid userId,
        string clientJourneyId,
        CancellationToken cancellationToken) =>
        MutateAsync(userId, clientJourneyId, (journey, now) => journey.Pause(now), cancellationToken);

    public Task<TrackingResult<Journey>> ResumeAsync(
        Guid userId,
        string clientJourneyId,
        CancellationToken cancellationToken) =>
        MutateAsync(userId, clientJourneyId, (journey, now) => journey.Resume(now), cancellationToken);

    /// <summary>
    /// Stops a journey. The end time is the device's, because it is the only one that knows when
    /// the user pressed stop; the server clock only records when it heard about it.
    /// </summary>
    public Task<TrackingResult<Journey>> CompleteAsync(
        Guid userId,
        string clientJourneyId,
        DateTimeOffset endedAt,
        CancellationToken cancellationToken) =>
        MutateAsync(
            userId,
            clientJourneyId,
            (journey, now) => journey.Complete(endedAt, now),
            cancellationToken);

    /// <summary>
    /// The owner's journeys, newest first, optionally narrowed to a window.
    /// </summary>
    /// <remarks>
    /// A window whose bounds are the wrong way round returns nothing rather than being quietly
    /// swapped. Reversing it for the caller would answer a question they did not ask, and an
    /// empty history is at least an answer they can see is wrong.
    /// </remarks>
    public async Task<IReadOnlyList<Journey>> ListAsync(
        Guid userId,
        JourneyListFilter? filter,
        int? limit,
        CancellationToken cancellationToken)
    {
        var effectiveLimit = Math.Clamp(limit ?? DefaultJourneyListLimit, 1, MaxJourneyListLimit);
        var effectiveFilter = filter ?? JourneyListFilter.Unfiltered;

        if (effectiveFilter is { From: { } from, To: { } to } && from > to)
        {
            return [];
        }

        return await store.ListJourneysAsync(
            userId,
            effectiveFilter,
            effectiveLimit,
            cancellationToken);
    }

    public async Task<TrackingResult<JourneyWithGaps>> GetAsync(
        Guid userId,
        string clientJourneyId,
        CancellationToken cancellationToken)
    {
        var journey = await store.FindJourneyAsync(userId, clientJourneyId, cancellationToken);

        if (journey is null)
        {
            return TrackingResult<JourneyWithGaps>.Failure(TrackingFailureReason.JourneyNotFound);
        }

        var gaps = await store.ListGapsAsync(userId, journey.Id, cancellationToken);

        return TrackingResult<JourneyWithGaps>.Success(new JourneyWithGaps(journey, gaps));
    }

    /// <summary>
    /// One journey as drawable geometry: its segments, its gaps and its authoritative statistics.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The derived tier is built here on every read rather than stored (D-42). Statistics come
    /// from the full accepted set; simplification, if asked for, is applied afterwards and only to
    /// the geometry. That order is the whole point - measuring a thinned line would report a
    /// shorter journey at a coarser tolerance, so a user who zoomed out would watch their walk
    /// shrink.
    /// </para>
    /// <para>
    /// <paramref name="simplifyToleranceMeters"/> is a request about drawing and nothing else. No
    /// value of it can change a distance, a duration, a speed or a gap.
    /// </para>
    /// </remarks>
    public async Task<TrackingResult<JourneyWithRoute>> GetRouteAsync(
        Guid userId,
        string clientJourneyId,
        double? simplifyToleranceMeters,
        CancellationToken cancellationToken)
    {
        var journey = await store.FindJourneyAsync(userId, clientJourneyId, cancellationToken);

        if (journey is null)
        {
            return TrackingResult<JourneyWithRoute>.Failure(TrackingFailureReason.JourneyNotFound);
        }

        var points = await store.ListPointsAsync(userId, journey.Id, cancellationToken);
        var gaps = await store.ListGapsAsync(userId, journey.Id, cancellationToken);

        var route = JourneyRoute.Build(journey, points, gaps);

        if (simplifyToleranceMeters is not { } tolerance ||
            tolerance < RouteSimplifier.MinimumToleranceMeters)
        {
            return TrackingResult<JourneyWithRoute>.Success(new JourneyWithRoute(journey, route));
        }

        // Rebuilt with thinned geometry while every figure in Statistics is carried across
        // untouched, because it was computed from the full set a moment ago.
        var simplified = route.Segments
            .Select(segment => segment with
            {
                Points = RouteSimplifier.Simplify(segment.Points, tolerance),
            })
            .ToArray();

        logger.LogDebug(
            "Simplified journey {ClientJourneyId} from {FullCount} to {SimplifiedCount} points at {Tolerance}m.",
            clientJourneyId,
            route.Segments.Sum(segment => segment.Points.Count),
            simplified.Sum(segment => segment.Points.Count),
            tolerance);

        return TrackingResult<JourneyWithRoute>.Success(
            new JourneyWithRoute(journey, route with { Segments = simplified }));
    }

    private async Task<TrackingResult<Journey>> MutateAsync(
        Guid userId,
        string clientJourneyId,
        Action<Journey, DateTimeOffset> mutate,
        CancellationToken cancellationToken)
    {
        var journey = await store.FindJourneyAsync(userId, clientJourneyId, cancellationToken);

        if (journey is null)
        {
            return TrackingResult<Journey>.Failure(TrackingFailureReason.JourneyNotFound);
        }

        try
        {
            mutate(journey, timeProvider.GetUtcNow());
        }
        catch (DomainException exception)
        {
            var reason = journey.State == JourneyState.Completed
                ? TrackingFailureReason.JourneyCompleted
                : TrackingFailureReason.InvalidRequest;

            return TrackingResult<Journey>.Failure(reason, exception.Message);
        }

        await store.SaveChangesAsync(cancellationToken);

        return TrackingResult<Journey>.Success(journey);
    }

    private async Task<PointBatchResult> StorePointsAsync(
        Journey journey,
        Guid userId,
        IReadOnlyList<LocationPointInput> points,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var rejected = new List<RejectedLocationPoint>();

        if (points.Count == 0)
        {
            return new PointBatchResult(0, 0, rejected);
        }

        var requestedIds = points
            .Select(point => point.ClientPointId)
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        var alreadyStored = await store.FindStoredPointIdsAsync(
            userId,
            requestedIds,
            cancellationToken);

        // A batch can repeat an identifier within itself, which the database index would only
        // catch at save time, after the journey counters had already been incremented.
        var seenInThisBatch = new HashSet<string>(StringComparer.Ordinal);

        var stored = 0;
        var duplicates = 0;

        foreach (var input in points)
        {
            if (alreadyStored.Contains(input.ClientPointId) ||
                !seenInThisBatch.Add(input.ClientPointId))
            {
                duplicates++;
                continue;
            }

            if (!journey.AcceptsPointRecordedAt(input.RecordedAt))
            {
                rejected.Add(new RejectedLocationPoint(
                    input.ClientPointId,
                    PointRejectionReason.OutsideJourneyWindow));

                continue;
            }

            RawLocationPoint point;

            try
            {
                point = RawLocationPoint.Create(
                    journey.Id,
                    userId,
                    input.ClientPointId,
                    input.RecordedAt,
                    input.Latitude,
                    input.Longitude,
                    input.AccuracyMeters,
                    input.AltitudeMeters,
                    input.SpeedMetersPerSecond,
                    input.HeadingDegrees,
                    input.IsMocked,
                    input.ExclusionReason,
                    now);
            }
            catch (DomainException)
            {
                // One bad point does not fail the batch: the rest of the journey is real data
                // and refusing all of it would strand the whole queue entry.
                rejected.Add(new RejectedLocationPoint(
                    input.ClientPointId,
                    PointRejectionReason.Invalid));

                continue;
            }

            store.AddPoint(point);

            journey.RegisterStoredPoint(
                point.RecordedAt,
                point.Latitude,
                point.Longitude,
                point.IsAccepted,
                now);

            stored++;
        }

        return new PointBatchResult(stored, duplicates, rejected);
    }

    private async Task<GapBatchResult> StoreGapsAsync(
        Journey journey,
        Guid userId,
        IReadOnlyList<TrackingGapInput> gaps,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        if (gaps.Count == 0)
        {
            return new GapBatchResult(0, 0);
        }

        var requestedIds = gaps
            .Select(gap => gap.ClientGapId)
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        var existing = await store.FindStoredGapsAsync(userId, requestedIds, cancellationToken);

        var stored = 0;
        var updated = 0;

        foreach (var input in gaps)
        {
            if (existing.TryGetValue(input.ClientGapId, out var gap))
            {
                // A gap is sent open and sent again once it closes, so re-sending one is the
                // normal path, not a duplicate to discard.
                var wasOpen = gap.IsOpen;

                if (input.EndedAt is { } endedAt)
                {
                    gap.Close(endedAt);
                }

                gap.ClarifyReason(input.Reason);

                if (wasOpen && !gap.IsOpen)
                {
                    updated++;
                }

                continue;
            }

            TrackingGap created;

            try
            {
                created = TrackingGap.Create(
                    journey.Id,
                    userId,
                    input.ClientGapId,
                    input.StartedAt,
                    input.EndedAt,
                    input.Reason,
                    now);
            }
            catch (DomainException exception)
            {
                logger.LogWarning(
                    "Rejected a tracking gap on journey {ClientJourneyId}: {Reason}",
                    journey.ClientJourneyId,
                    exception.Message);

                continue;
            }

            store.AddGap(created);
            journey.RegisterStoredGap(now);
            existing[input.ClientGapId] = created;

            stored++;
        }

        return new GapBatchResult(stored, updated);
    }

    private sealed record PointBatchResult(
        int Stored,
        int Duplicates,
        IReadOnlyList<RejectedLocationPoint> Rejected);

    private sealed record GapBatchResult(int Stored, int Updated);
}
