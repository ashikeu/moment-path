using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using MomentPath.Application.Tracking;
using MomentPath.Domain.Tracking;

namespace MomentPath.Infrastructure.Persistence;

public sealed class TrackingStore(MomentPathDbContext db) : ITrackingStore
{
    /// <summary>SQL Server error numbers for a unique index or unique constraint violation.</summary>
    private static readonly int[] UniqueViolationErrorNumbers = [2601, 2627];

    public Task<Journey?> FindJourneyAsync(
        Guid userId,
        string clientJourneyId,
        CancellationToken cancellationToken)
    {
        return db.Journeys.FirstOrDefaultAsync(
            j => j.UserId == userId && j.ClientJourneyId == clientJourneyId,
            cancellationToken);
    }

    /// <summary>
    /// Inserts the journey, or returns the one that already exists for this device identifier.
    /// </summary>
    /// <remarks>
    /// The duplicate is caught by the unique index rather than by a prior read. The device may
    /// retry a start it never received a response to, and two sync runs can be in flight at
    /// once; check-then-insert would create two journeys for one walk.
    /// </remarks>
    public async Task<StartedJourney> StartOrGetExistingAsync(
        Journey journey,
        CancellationToken cancellationToken)
    {
        var existing = await FindJourneyAsync(
            journey.UserId,
            journey.ClientJourneyId,
            cancellationToken);

        if (existing is not null)
        {
            return new StartedJourney(existing, WasCreated: false);
        }

        db.Journeys.Add(journey);

        try
        {
            await db.SaveChangesAsync(cancellationToken);

            return new StartedJourney(journey, WasCreated: true);
        }
        catch (DbUpdateException exception) when (IsUniqueViolation(exception))
        {
            db.Entry(journey).State = EntityState.Detached;

            var winner = await FindJourneyAsync(
                journey.UserId,
                journey.ClientJourneyId,
                cancellationToken);

            if (winner is not null)
            {
                return new StartedJourney(winner, WasCreated: false);
            }

            // The constraint fired but nothing matching is visible, so something other than the
            // device identifier collided. Inventing a result would hide a real problem.
            throw;
        }
    }

    public async Task<HashSet<string>> FindStoredPointIdsAsync(
        Guid userId,
        IReadOnlyCollection<string> clientPointIds,
        CancellationToken cancellationToken)
    {
        if (clientPointIds.Count == 0)
        {
            return new HashSet<string>(StringComparer.Ordinal);
        }

        var ids = clientPointIds as IList<string> ?? clientPointIds.ToList();

        var found = await db.RawLocationPoints
            .Where(p => p.UserId == userId && ids.Contains(p.ClientPointId))
            .Select(p => p.ClientPointId)
            .ToListAsync(cancellationToken);

        return new HashSet<string>(found, StringComparer.Ordinal);
    }

    public void AddPoint(RawLocationPoint point) => db.RawLocationPoints.Add(point);

    public async Task<Dictionary<string, TrackingGap>> FindStoredGapsAsync(
        Guid userId,
        IReadOnlyCollection<string> clientGapIds,
        CancellationToken cancellationToken)
    {
        if (clientGapIds.Count == 0)
        {
            return new Dictionary<string, TrackingGap>(StringComparer.Ordinal);
        }

        var ids = clientGapIds as IList<string> ?? clientGapIds.ToList();

        var found = await db.TrackingGaps
            .Where(g => g.UserId == userId && ids.Contains(g.ClientGapId))
            .ToListAsync(cancellationToken);

        return found.ToDictionary(gap => gap.ClientGapId, StringComparer.Ordinal);
    }

    public void AddGap(TrackingGap gap) => db.TrackingGaps.Add(gap);

    /// <summary>
    /// The owner's journeys, newest first, optionally narrowed to a window.
    /// </summary>
    /// <remarks>
    /// The window matches on overlap rather than on the start alone, so a journey that crossed
    /// midnight is found by a request for either day. The end test is written as an explicit null
    /// check rather than as a coalesce to a sentinel date: a still-recording journey has no end
    /// yet, and substituting a maximum date would send a value at the edge of the column's range
    /// into the query for no benefit.
    /// </remarks>
    public async Task<IReadOnlyList<Journey>> ListJourneysAsync(
        Guid userId,
        JourneyListFilter filter,
        int limit,
        CancellationToken cancellationToken)
    {
        var query = db.Journeys.Where(j => j.UserId == userId);

        if (filter.From is { } from)
        {
            query = query.Where(j => j.EndedAt == null || j.EndedAt >= from);
        }

        if (filter.To is { } to)
        {
            query = query.Where(j => j.StartedAt <= to);
        }

        return await query
            .OrderByDescending(j => j.StartedAt)
            .ThenByDescending(j => j.ClientJourneyId)
            .Take(limit)
            .ToListAsync(cancellationToken);
    }

    /// <summary>
    /// Every stored fix for one journey, ordered as recorded.
    /// </summary>
    /// <remarks>
    /// Ordered in the database rather than in memory so that the index on
    /// <c>(JourneyId, RecordedAt)</c> does the work. The route builder sorts again anyway, because
    /// it must not depend on a caller having done so, but a sorted read keeps that second pass
    /// cheap and makes the query plan the obvious one.
    /// </remarks>
    public async Task<IReadOnlyList<RawLocationPoint>> ListPointsAsync(
        Guid userId,
        Guid journeyId,
        CancellationToken cancellationToken)
    {
        return await db.RawLocationPoints
            .Where(p => p.UserId == userId && p.JourneyId == journeyId)
            .OrderBy(p => p.RecordedAt)
            .ThenBy(p => p.ClientPointId)
            .ToListAsync(cancellationToken);
    }

    /// <summary>
    /// Gaps for one journey.
    /// </summary>
    /// <remarks>
    /// Takes the owner as well as the journey, so the query itself enforces ownership. A method
    /// that accepted only a journey id would read another user's gaps whenever a caller forgot
    /// the check.
    /// </remarks>
    public async Task<IReadOnlyList<TrackingGap>> ListGapsAsync(
        Guid userId,
        Guid journeyId,
        CancellationToken cancellationToken)
    {
        return await db.TrackingGaps
            .Where(g => g.UserId == userId && g.JourneyId == journeyId)
            .OrderBy(g => g.StartedAt)
            .ToListAsync(cancellationToken);
    }

    /// <summary>
    /// Commits the unit of work, turning an idempotency-index violation into a retryable
    /// outcome rather than an unhandled database error.
    /// </summary>
    public async Task SaveChangesAsync(CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (IsUniqueViolation(exception))
        {
            throw new DuplicateTrackingDataException(
                "A device-generated identifier in this batch was written concurrently.",
                exception);
        }
    }

    private static bool IsUniqueViolation(DbUpdateException exception) =>
        exception.InnerException is SqlException sqlException &&
        UniqueViolationErrorNumbers.Contains(sqlException.Number);
}
