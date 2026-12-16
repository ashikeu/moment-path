using MomentPath.Application.Moments;
using MomentPath.Domain.Moments;

namespace MomentPath.Application.UnitTests.Moments;

/// <summary>
/// An in-memory <see cref="IMomentStore"/>.
/// </summary>
/// <remarks>
/// Models the behaviour the service actually depends on: every read is scoped by user, the unique
/// index on the device identifier is enforced rather than assumed, and
/// <see cref="ListLocationsInCellsAsync"/> returns candidates by grid cell and nothing more - it
/// never applies the radius. A fake that answered "the location near here" would make every test
/// of the hybrid lookup pass without the lookup existing.
/// </remarks>
public sealed class FakeMomentStore : IMomentStore
{
    private readonly List<Moment> _moments = [];
    private readonly List<MomentLocation> _locations = [];

    private readonly List<Moment> _pendingMoments = [];
    private readonly List<MomentLocation> _pendingLocations = [];
    private readonly List<Moment> _pendingRemovals = [];

    public int SaveChangesCallCount { get; private set; }

    public IReadOnlyList<Moment> Moments => _moments;

    public IReadOnlyList<MomentLocation> Locations => _locations;

    /// <summary>
    /// Set to simulate the unique index firing on a row that was not visible when the request was
    /// read, which is what a retry racing its own first attempt looks like.
    /// </summary>
    public bool FailNextSaveWithDuplicate { get; set; }

    /// <summary>How many cells the service asked for on the last lookup.</summary>
    public int LastCellQueryCount { get; private set; }

    public void Seed(Moment moment) => _moments.Add(moment);

    public void Seed(MomentLocation location) => _locations.Add(location);

    public Task<Moment?> FindMomentAsync(
        Guid userId,
        string clientMomentId,
        CancellationToken cancellationToken) =>
        Task.FromResult(_moments.FirstOrDefault(
            moment => moment.UserId == userId &&
                      string.Equals(
                          moment.ClientMomentId,
                          clientMomentId,
                          StringComparison.Ordinal)));

    public Task<IReadOnlyList<MomentLocation>> ListLocationsInCellsAsync(
        Guid userId,
        IReadOnlyCollection<string> gridCellKeys,
        CancellationToken cancellationToken)
    {
        LastCellQueryCount = gridCellKeys.Count;

        IReadOnlyList<MomentLocation> matches = _locations
            .Where(location => location.UserId == userId &&
                               gridCellKeys.Contains(location.GridCellKey, StringComparer.Ordinal))
            .ToArray();

        return Task.FromResult(matches);
    }

    public Task<MomentLocation?> FindLocationAsync(
        Guid userId,
        Guid locationId,
        CancellationToken cancellationToken) =>
        Task.FromResult(_locations.FirstOrDefault(
            location => location.UserId == userId && location.Id == locationId));

    public Task<bool> HasMomentAtAsync(
        Guid userId,
        Guid locationId,
        DateTimeOffset capturedAt,
        CancellationToken cancellationToken) =>
        Task.FromResult(_moments.Any(
            moment => moment.UserId == userId &&
                      moment.LocationId == locationId &&
                      moment.CapturedAt == capturedAt));

    public void AddLocation(MomentLocation location) => _pendingLocations.Add(location);

    public void AddMoment(Moment moment) => _pendingMoments.Add(moment);

    public void RemoveMoment(Moment moment) => _pendingRemovals.Add(moment);

    public Task<IReadOnlyList<Moment>> ListMomentsAsync(
        Guid userId,
        MomentListFilter filter,
        int limit,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<Moment> matches = _moments
            .Where(moment => moment.UserId == userId)
            .Where(moment => filter.From is null || moment.CapturedAt >= filter.From)
            .Where(moment => filter.To is null || moment.CapturedAt <= filter.To)
            .OrderByDescending(moment => moment.CapturedAt)
            .Take(limit)
            .ToArray();

        return Task.FromResult(matches);
    }

    /// <summary>
    /// Every Moment at one place, unordered and uncapped, like the real store (D-84, option B).
    /// </summary>
    /// <remarks>
    /// Reads the committed list only, which matches the query it stands in for: a Moment still
    /// pending in this unit of work is the one being captured, and the capture path marks the
    /// place before that Moment is added rather than after.
    /// </remarks>
    public Task<IReadOnlyList<Moment>> ListMomentsAtLocationAsync(
        Guid userId,
        Guid locationId,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<Moment> matches = _moments
            .Where(moment => moment.UserId == userId && moment.LocationId == locationId)
            .ToArray();

        return Task.FromResult(matches);
    }

    public Task SaveChangesAsync(CancellationToken cancellationToken)
    {
        SaveChangesCallCount++;

        if (FailNextSaveWithDuplicate)
        {
            FailNextSaveWithDuplicate = false;
            Discard();

            throw new DuplicateMomentException("A Moment with that identifier already exists.");
        }

        // The index the database would have, enforced here so that an idempotency test cannot pass
        // because the fake was more forgiving than SQL Server.
        foreach (var moment in _pendingMoments)
        {
            if (_moments.Any(stored =>
                    stored.UserId == moment.UserId &&
                    string.Equals(
                        stored.ClientMomentId,
                        moment.ClientMomentId,
                        StringComparison.Ordinal)))
            {
                Discard();

                throw new DuplicateMomentException(
                    "A Moment with that identifier already exists.");
            }
        }

        _locations.AddRange(_pendingLocations);
        _moments.AddRange(_pendingMoments);

        foreach (var removal in _pendingRemovals)
        {
            _moments.Remove(removal);
        }

        Discard();

        return Task.CompletedTask;
    }

    private void Discard()
    {
        _pendingMoments.Clear();
        _pendingLocations.Clear();
        _pendingRemovals.Clear();
    }
}
