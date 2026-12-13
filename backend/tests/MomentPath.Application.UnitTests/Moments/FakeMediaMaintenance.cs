using MomentPath.Application.Moments;
using MomentPath.Domain.Moments;

namespace MomentPath.Application.UnitTests.Moments;

/// <summary>
/// An in-memory storage for the maintenance passes, holding files rather than bytes.
/// </summary>
/// <remarks>
/// The passes never look inside a file - they ask the storage to strip one and are told what came
/// of it - so a fake file here is a size, a write time and a scripted outcome. The parsers
/// themselves are tested against real bytes in the infrastructure suite, which is where they live.
/// </remarks>
public sealed class FakeMediaMaintenance : IMediaMaintenance
{
    private readonly Dictionary<string, FakeFile> _files = new(StringComparer.OrdinalIgnoreCase);

    public sealed record FakeFile(
        long ByteSize,
        DateTimeOffset LastWrittenAt,
        long StrippedByteSize,
        MediaOrientation OrientationFound,
        bool Unparseable = false,
        bool Missing = false);

    public List<string> Deleted { get; } = [];

    public List<string> Restripped { get; } = [];

    /// <summary>Set to make the walk itself fail, which a caller must survive.</summary>
    public bool FailEnumeration { get; set; }

    public void Put(string storageKey, FakeFile file) => _files[storageKey] = file;

    /// <summary>A file that strips cleanly from <paramref name="from"/> bytes to <paramref name="to"/>.</summary>
    public void PutStrippable(
        string storageKey,
        long from,
        long to,
        MediaOrientation found = MediaOrientation.Normal,
        DateTimeOffset? writtenAt = null) =>
        Put(storageKey, new FakeFile(
            from,
            writtenAt ?? DateTimeOffset.UnixEpoch,
            to,
            found));

    public bool Contains(string storageKey) => _files.ContainsKey(storageKey);

    public async IAsyncEnumerable<StoredMediaFile> EnumerateAsync(
        [System.Runtime.CompilerServices.EnumeratorCancellation]
        CancellationToken cancellationToken)
    {
        if (FailEnumeration)
        {
            throw new IOException("The media storage could not be walked.");
        }

        foreach (var (key, file) in _files.ToList())
        {
            cancellationToken.ThrowIfCancellationRequested();

            yield return new StoredMediaFile(key, file.ByteSize, file.LastWrittenAt);
        }

        await Task.CompletedTask;
    }

    public Task<RestrippedMedia?> RestripAsync(
        MomentMediaKind kind,
        string storageKey,
        CancellationToken cancellationToken)
    {
        Restripped.Add(storageKey);

        if (!_files.TryGetValue(storageKey, out var file) || file.Missing)
        {
            return Task.FromResult<RestrippedMedia?>(null);
        }

        if (file.Unparseable)
        {
            throw new MediaUnreadableException("That file could not be taken apart.");
        }

        _files[storageKey] = file with { ByteSize = file.StrippedByteSize };

        return Task.FromResult<RestrippedMedia?>(
            new RestrippedMedia(file.StrippedByteSize, file.OrientationFound));
    }

    public Task DeleteOrphanAsync(string storageKey, CancellationToken cancellationToken)
    {
        Deleted.Add(storageKey);
        _files.Remove(storageKey);

        return Task.CompletedTask;
    }
}

/// <summary>An in-memory <see cref="IMediaMaintenanceStore"/> over a list of assets.</summary>
/// <remarks>
/// It applies the same ordering, cursor and batching the real store does - oldest first, capped,
/// continuing after a given row - because the pass's termination depends on all three. A fake that
/// returned everything at once, or that ignored the cursor, would make a pass that cannot finish
/// look as though it finishes.
/// </remarks>
public sealed class FakeMediaMaintenanceStore : IMediaMaintenanceStore
{
    public List<MomentAsset> Assets { get; } = [];

    public int SaveCount { get; private set; }

    public int ListCalls { get; private set; }

    public Task<IReadOnlyList<MomentAsset>> ListUnstrippedAssetsAsync(
        int batchSize,
        (DateTimeOffset StoredAt, Guid Id)? after,
        CancellationToken cancellationToken)
    {
        ListCalls++;

        var outstanding = Assets.Where(asset => asset.MetadataStrippedAt is null);

        if (after is { } cursor)
        {
            outstanding = outstanding.Where(asset =>
                asset.StoredAt > cursor.StoredAt ||
                (asset.StoredAt == cursor.StoredAt && asset.Id > cursor.Id));
        }

        IReadOnlyList<MomentAsset> batch = outstanding
            .OrderBy(asset => asset.StoredAt)
            .ThenBy(asset => asset.Id)
            .Take(batchSize)
            .ToList();

        return Task.FromResult(batch);
    }

    public Task<IReadOnlySet<string>> ListAllStorageKeysAsync(CancellationToken cancellationToken)
    {
        IReadOnlySet<string> keys = Assets
            .Select(asset => asset.StorageKey)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        return Task.FromResult(keys);
    }

    public Task SaveChangesAsync(CancellationToken cancellationToken)
    {
        SaveCount++;

        return Task.CompletedTask;
    }
}
