using MomentPath.Application.Tracking;
using MomentPath.Domain.Tracking;

namespace MomentPath.Application.UnitTests.Tracking;

/// <summary>
/// An in-memory <see cref="ITrackingStore"/>.
/// </summary>
/// <remarks>
/// Models the behaviour the service actually depends on: lookups are scoped by user, and the
/// unique indexes on the device-generated identifiers are enforced rather than assumed. A fake
/// that let duplicates through would make every idempotency test here pass for the wrong reason.
/// </remarks>
public sealed class FakeTrackingStore : ITrackingStore
{
    private readonly List<Journey> _journeys = [];
    private readonly List<RawLocationPoint> _points = [];
    private readonly List<TrackingGap> _gaps = [];

    private readonly List<RawLocationPoint> _pendingPoints = [];
    private readonly List<TrackingGap> _pendingGaps = [];

    public int SaveChangesCallCount { get; private set; }

    public IReadOnlyList<RawLocationPoint> Points => _points;

    public IReadOnlyList<TrackingGap> Gaps => _gaps;

    /// <summary>
    /// Set to simulate the idempotency index firing on a row that was not visible when the
    /// batch was read, which is what a retry racing its own first attempt looks like.
    /// </summary>
    public bool FailNextSaveWithDuplicate { get; set; }

    /// <summary>Simulates another sync run having created the journey first.</summary>
    public Journey? ConcurrentStartWinner { get; set; }

    public void Seed(Journey journey) => _journeys.Add(journey);

    public void Seed(RawLocationPoint point) => _points.Add(point);

    public void Seed(TrackingGap gap) => _gaps.Add(gap);

    public Task<Journey?> FindJourneyAsync(
        Guid userId,
        string clientJourneyId,
        CancellationToken cancellationToken)
    {
        return Task.FromResult(_journeys.FirstOrDefault(
            j => j.UserId == userId &&
                 string.Equals(j.ClientJourneyId, clientJourneyId, StringComparison.Ordinal)));
    }

    public Task<StartedJourney> StartOrGetExistingAsync(
        Journey journey,
        CancellationToken cancellationToken)
    {
        if (ConcurrentStartWinner is { } winner)
        {
            return Task.FromResult(new StartedJourney(winner, WasCreated: false));
        }

        var existing = _journeys.FirstOrDefault(
            j => j.UserId == journey.UserId &&
                 string.Equals(j.ClientJourneyId, journey.ClientJourneyId, StringComparison.Ordinal));

        if (existing is not null)
        {
            return Task.FromResult(new StartedJourney(existing, WasCreated: false));
        }

        _journeys.Add(journey);
        SaveChangesCallCount++;

        return Task.FromResult(new StartedJourney(journey, WasCreated: true));
    }

    public Task<HashSet<string>> FindStoredPointIdsAsync(
        Guid userId,
        IReadOnlyCollection<string> clientPointIds,
        CancellationToken cancellationToken)
    {
        var found = _points
            .Where(p => p.UserId == userId && clientPointIds.Contains(p.ClientPointId))
            .Select(p => p.ClientPointId);

        return Task.FromResult(new HashSet<string>(found, StringComparer.Ordinal));
    }

    public void AddPoint(RawLocationPoint point) => _pendingPoints.Add(point);

    public Task<Dictionary<string, TrackingGap>> FindStoredGapsAsync(
        Guid userId,
        IReadOnlyCollection<string> clientGapIds,
        CancellationToken cancellationToken)
    {
        var found = _gaps
            .Where(g => g.UserId == userId && clientGapIds.Contains(g.ClientGapId))
            .ToDictionary(g => g.ClientGapId, StringComparer.Ordinal);

        return Task.FromResult(found);
    }

    public void AddGap(TrackingGap gap) => _pendingGaps.Add(gap);

    /// <summary>
    /// Mirrors the real store's overlap semantics, including that a still-recording journey has
    /// no end and so overlaps any window it could have reached.
    /// </summary>
    public Task<IReadOnlyList<Journey>> ListJourneysAsync(
        Guid userId,
        JourneyListFilter filter,
        int limit,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<Journey> result = _journeys
            .Where(j => j.UserId == userId)
            .Where(j => filter.From is not { } from || j.EndedAt is null || j.EndedAt >= from)
            .Where(j => filter.To is not { } to || j.StartedAt <= to)
            .OrderByDescending(j => j.StartedAt)
            .ThenByDescending(j => j.ClientJourneyId, StringComparer.Ordinal)
            .Take(limit)
            .ToList();

        return Task.FromResult(result);
    }

    public Task<IReadOnlyList<RawLocationPoint>> ListPointsAsync(
        Guid userId,
        Guid journeyId,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<RawLocationPoint> result = _points
            .Where(p => p.UserId == userId && p.JourneyId == journeyId)
            .OrderBy(p => p.RecordedAt)
            .ThenBy(p => p.ClientPointId, StringComparer.Ordinal)
            .ToList();

        return Task.FromResult(result);
    }

    public Task<IReadOnlyList<TrackingGap>> ListGapsAsync(
        Guid userId,
        Guid journeyId,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<TrackingGap> result = _gaps
            .Where(g => g.UserId == userId && g.JourneyId == journeyId)
            .OrderBy(g => g.StartedAt)
            .ToList();

        return Task.FromResult(result);
    }

    public Task SaveChangesAsync(CancellationToken cancellationToken)
    {
        SaveChangesCallCount++;

        if (FailNextSaveWithDuplicate)
        {
            FailNextSaveWithDuplicate = false;
            _pendingPoints.Clear();
            _pendingGaps.Clear();

            throw new DuplicateTrackingDataException("Simulated unique index violation.");
        }

        // Enforce the unique indexes at commit, as the database does.
        foreach (var point in _pendingPoints)
        {
            var duplicate = _points.Any(
                existing => existing.UserId == point.UserId &&
                            string.Equals(
                                existing.ClientPointId,
                                point.ClientPointId,
                                StringComparison.Ordinal));

            if (duplicate)
            {
                _pendingPoints.Clear();
                _pendingGaps.Clear();

                throw new DuplicateTrackingDataException(
                    $"Point {point.ClientPointId} already exists for this user.");
            }
        }

        _points.AddRange(_pendingPoints);
        _gaps.AddRange(_pendingGaps);
        _pendingPoints.Clear();
        _pendingGaps.Clear();

        return Task.CompletedTask;
    }
}
