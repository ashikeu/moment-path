using Microsoft.EntityFrameworkCore;
using MomentPath.Application.Moments;
using MomentPath.Domain.Moments;

namespace MomentPath.Infrastructure.Persistence;

/// <summary>
/// The EF Core implementation of <see cref="IMediaMaintenanceStore"/>.
/// </summary>
/// <remarks>
/// <para>
/// <strong>The only store in this product whose queries are not filtered by owner</strong>, which
/// is why it is a separate class with a separate interface rather than three more methods on
/// <see cref="MomentStore"/>. Over there, every read takes a user and ownership is a property of
/// the query; a maintenance pass legitimately spans every account, and the way to make that
/// legible is for it to need a different type rather than to pass a user it does not have.
/// </para>
/// <para>
/// Nothing here reads a Moment, a caption, a coordinate or a user. The pass works on assets: a
/// kind, a storage key and a size. That is not a coincidence of what it happened to need - it is
/// the smallest query that answers the question, and a pass that joined to Moments would be a pass
/// holding somebody's location data to decide whether a file had been cleaned.
/// </para>
/// </remarks>
public sealed class MediaMaintenanceStore(MomentPathDbContext db) : IMediaMaintenanceStore
{
    /// <inheritdoc />
    /// <remarks>
    /// <para>
    /// Ordered by <see cref="MomentAsset.StoredAt"/> rather than by identifier, because "oldest
    /// first" has to mean oldest exposure. The identifiers are version-7 GUIDs and so happen to
    /// sort by time as well, but relying on that would tie the order of a privacy backfill to a
    /// detail of how identifiers are generated.
    /// </para>
    /// <para>
    /// Keyset pagination rather than <c>Skip</c>, because the set being paged shrinks as the pass
    /// works: a row that gets stamped leaves the filter, so every stripped row would shift an
    /// offset-based page and silently skip the rows that moved into the gap.
    /// </para>
    /// </remarks>
    public async Task<IReadOnlyList<MomentAsset>> ListUnstrippedAssetsAsync(
        int batchSize,
        (DateTimeOffset StoredAt, Guid Id)? after,
        CancellationToken cancellationToken)
    {
        var query = db.MomentAssets.Where(asset => asset.MetadataStrippedAt == null);

        if (after is { } cursor)
        {
            query = query.Where(asset =>
                asset.StoredAt > cursor.StoredAt ||
                (asset.StoredAt == cursor.StoredAt && asset.Id > cursor.Id));
        }

        return await query
            .OrderBy(asset => asset.StoredAt)
            .ThenBy(asset => asset.Id)
            .Take(batchSize)
            .ToListAsync(cancellationToken);
    }

    /// <inheritdoc />
    /// <remarks>
    /// <para>
    /// Case-insensitive, to match the filesystem the keys are compared against. Every key is
    /// server-generated from a GUID and a date so no two differ only by case, but the comparison
    /// here decides whether a file is deleted - and on Windows a case difference that the disk
    /// considers the same file would otherwise read as an orphan.
    /// </para>
    /// <para>
    /// <c>AsNoTracking</c>, because these keys are never written back. Tracking a row per file in
    /// the product to answer a question about strings would put the whole media library in the
    /// change tracker.
    /// </para>
    /// </remarks>
    public async Task<IReadOnlySet<string>> ListAllStorageKeysAsync(
        CancellationToken cancellationToken)
    {
        var keys = await db.MomentAssets
            .AsNoTracking()
            .Select(asset => asset.StorageKey)
            .ToListAsync(cancellationToken);

        return keys.ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    /// <inheritdoc />
    public Task SaveChangesAsync(CancellationToken cancellationToken) =>
        db.SaveChangesAsync(cancellationToken);
}
