using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using MomentPath.Application.Moments;
using MomentPath.Domain.Moments;

namespace MomentPath.Infrastructure.Persistence;

/// <summary>
/// The EF Core implementation of <see cref="IMomentStore"/>.
/// </summary>
/// <remarks>
/// Every read is filtered by owner, so ownership is a property of the query rather than of a check
/// somebody remembered to write. Nothing here decides anything about the allowance: the cell
/// lookup returns candidates and the service applies the radius, which is what keeps the rule that
/// hands out free tiers out of a query plan (D-63).
/// </remarks>
public sealed class MomentStore(MomentPathDbContext db) : IMomentStore
{
    /// <summary>SQL Server error numbers for a unique index or unique constraint violation.</summary>
    private static readonly int[] UniqueViolationErrorNumbers = [2601, 2627];

    /// <summary>
    /// One Moment by its device identifier, with its asset loaded.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The asset is included because every caller needs it: to serve it, to replace it, to delete
    /// its bytes, or to know there is none. Fetching it lazily would be one query per Moment, and
    /// leaving it out would make <c>moment.Media is null</c> mean two different things.
    /// </para>
    /// <para>
    /// The place is included for the same reason, since 2026-12-14: the owner's response reports
    /// what Globe published about it (I-39), and a null <c>Location</c> would make "this place has
    /// never published" indistinguishable from "nobody asked the database".
    /// </para>
    /// </remarks>
    public Task<Moment?> FindMomentAsync(
        Guid userId,
        string clientMomentId,
        CancellationToken cancellationToken) =>
        db.Moments
            .Include(moment => moment.Media)
            .Include(moment => moment.Location)
            .FirstOrDefaultAsync(
                moment => moment.UserId == userId && moment.ClientMomentId == clientMomentId,
                cancellationToken);

    /// <summary>
    /// The user's anchors in any of the given cells. Candidates, not an answer.
    /// </summary>
    /// <remarks>
    /// An <c>IN</c> over nine string keys against the index on
    /// <c>(UserId, GridCellKey)</c> - which is the entire reason the grid exists (D-49). No
    /// spatial type and no spatial index: this query is an equality match, and a
    /// <c>geography</c> column would be a tuning decision taken before a query needed it.
    /// </remarks>
    public async Task<IReadOnlyList<MomentLocation>> ListLocationsInCellsAsync(
        Guid userId,
        IReadOnlyCollection<string> gridCellKeys,
        CancellationToken cancellationToken)
    {
        if (gridCellKeys.Count == 0)
        {
            return [];
        }

        return await db.MomentLocations
            .Where(location => location.UserId == userId &&
                               gridCellKeys.Contains(location.GridCellKey))
            .ToListAsync(cancellationToken);
    }

    public Task<MomentLocation?> FindLocationAsync(
        Guid userId,
        Guid locationId,
        CancellationToken cancellationToken) =>
        db.MomentLocations.FirstOrDefaultAsync(
            location => location.UserId == userId && location.Id == locationId,
            cancellationToken);

    public Task<bool> HasMomentAtAsync(
        Guid userId,
        Guid locationId,
        DateTimeOffset capturedAt,
        CancellationToken cancellationToken) =>
        db.Moments.AnyAsync(
            moment => moment.UserId == userId &&
                      moment.LocationId == locationId &&
                      moment.CapturedAt == capturedAt,
            cancellationToken);

    public void AddLocation(MomentLocation location) => db.MomentLocations.Add(location);

    public void AddMoment(Moment moment) => db.Moments.Add(moment);

    /// <summary>
    /// Removes a Moment. Its asset row goes with it, by cascade; its bytes do not.
    /// </summary>
    /// <remarks>
    /// Deleting the file is the service's own step, after the commit (D-63). A cascade cannot
    /// delete a file, and arranging the code so that it looks as though it might is how orphaned
    /// media accumulates.
    /// </remarks>
    public void RemoveMoment(Moment moment) => db.Moments.Remove(moment);

    /// <summary>
    /// The owner's Moments, newest capture first, with their assets.
    /// </summary>
    /// <remarks>
    /// Ordered in the database so the index on <c>(UserId, CapturedAt DESC)</c> does the work,
    /// with the identifier as a tiebreaker so that two Moments sharing a capture instant - which
    /// different anchors permit - do not swap places between reads and make a paged list skip one.
    /// </remarks>
    public async Task<IReadOnlyList<Moment>> ListMomentsAsync(
        Guid userId,
        MomentListFilter filter,
        int limit,
        CancellationToken cancellationToken)
    {
        var query = db.Moments
            .Include(moment => moment.Media)
            .Include(moment => moment.Location)
            .Where(moment => moment.UserId == userId);

        if (filter.From is { } from)
        {
            query = query.Where(moment => moment.CapturedAt >= from);
        }

        if (filter.To is { } to)
        {
            query = query.Where(moment => moment.CapturedAt <= to);
        }

        return await query
            .OrderByDescending(moment => moment.CapturedAt)
            .ThenBy(moment => moment.ClientMomentId)
            .Take(limit)
            .ToListAsync(cancellationToken);
    }

    /// <summary>
    /// Every Moment at one place, for the never-public rule (D-84, option B).
    /// </summary>
    /// <remarks>
    /// Owner-filtered like every other read here, so a location identifier taken from somebody
    /// else's place returns nothing rather than their Moments. No <c>Take</c>: the interface says
    /// why, and a cap on this query would be a privacy bug rather than a page size.
    /// </remarks>
    public async Task<IReadOnlyList<Moment>> ListMomentsAtLocationAsync(
        Guid userId,
        Guid locationId,
        CancellationToken cancellationToken) =>
        await db.Moments
            .Where(moment => moment.UserId == userId && moment.LocationId == locationId)
            .ToListAsync(cancellationToken);

    /// <summary>
    /// Commits the unit of work, turning a unique-index violation into a retryable outcome rather
    /// than an unhandled database error.
    /// </summary>
    /// <remarks>
    /// Two indexes can fire here, and both mean a request lost a race rather than that anything is
    /// wrong: the device identifier, when a retry overtakes its own first attempt, and
    /// <c>(LocationId, CapturedAt)</c>, when two requests pass the duplicate check at the same
    /// instant. Either way the caller re-reads and gets a clear answer.
    /// </remarks>
    public async Task SaveChangesAsync(CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (IsUniqueViolation(exception))
        {
            throw new DuplicateMomentException(
                "This Moment was written concurrently by another request.",
                exception);
        }
    }

    private static bool IsUniqueViolation(DbUpdateException exception) =>
        exception.InnerException is SqlException sqlException &&
        UniqueViolationErrorNumbers.Contains(sqlException.Number);
}
