using MomentPath.Domain.Moments;

namespace MomentPath.Application.Moments;

/// <summary>
/// One file found on the media storage, as a pass reconciling bytes against rows sees it.
/// </summary>
/// <param name="StorageKey">
/// The file's position under the root, in the same form a stored row would hold - which is what
/// makes a comparison against the rows possible at all. A file whose position cannot be expressed
/// as a key is still reported, because a file nothing can even name is exactly the kind of thing a
/// sweep exists to find.
/// </param>
/// <param name="ByteSize">What it measures, for the log that says how much a sweep freed.</param>
/// <param name="LastWrittenAt">
/// When it was last written, which is the only thing that makes an orphan sweep safe. A file is
/// written before the row that points at it is committed (D-63), so a file with no row may be an
/// orphan or may be an upload that is seconds from having one. Age is how those are told apart.
/// </param>
public sealed record StoredMediaFile(
    string StorageKey,
    long ByteSize,
    DateTimeOffset LastWrittenAt);

/// <summary>What stripping an already-stored file produced.</summary>
/// <param name="ByteSize">
/// What the file measures afterwards. Smaller than it was for a photograph that carried metadata,
/// and exactly what it was for a video, whose boxes are overwritten in place (D-70).
/// </param>
/// <param name="OrientationFound">
/// What the metadata stated before it was destroyed. <see cref="MediaOrientation.Normal"/> means it
/// stated nothing - which for a file that had already been stripped is the expected answer, and is
/// why <see cref="MomentAsset.RecordMetadataStripped"/> refuses to write it.
/// </param>
public sealed record RestrippedMedia(long ByteSize, MediaOrientation OrientationFound);

/// <summary>
/// The storage operations only a maintenance pass needs (I-37).
/// </summary>
/// <remarks>
/// <para>
/// <strong>A second interface rather than three more methods on <see cref="IMediaStore"/>, and the
/// split is along a real line.</strong> <see cref="IMediaStore"/> is what serving the product
/// requires: write an upload, read it back, delete it. Everything here is what *reconciling* the
/// storage requires - walking it, and rewriting a file that is already stored - and an
/// implementation can serve every request in the product without being able to do either. Putting
/// enumeration on the request-path seam would oblige every future store, including the object store
/// still open for release (I-11), to implement a listing nothing in a request ever calls.
/// </para>
/// <para>
/// Implemented by the same class as <see cref="IMediaStore"/> today, because the same class owns the
/// root and the same path rules have to apply to both. The interfaces are separate so that they do
/// not have to stay that way.
/// </para>
/// </remarks>
public interface IMediaMaintenance
{
    /// <summary>Every file under the media storage.</summary>
    /// <remarks>
    /// Streamed rather than returned as a list, because the answer is as large as the product's
    /// entire media library and a sweep that must hold all of it in memory before it can delete
    /// anything is a sweep that stops working at exactly the point it starts being needed.
    /// </remarks>
    IAsyncEnumerable<StoredMediaFile> EnumerateAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Strips the metadata from a file that is already stored, and reports what it found.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The ingest path strips on the way in (D-70); this is the same operation applied to a file
    /// that went in before that existed. It is the same code underneath, deliberately: two
    /// implementations of "remove the metadata" is two sets of rules about what counts as metadata.
    /// </para>
    /// <para>
    /// Safe to call on a file that has already been stripped, which matters because a pass may be
    /// interrupted and re-run: a file with nothing left to remove comes back unchanged and reports
    /// no orientation.
    /// </para>
    /// </remarks>
    /// <returns>
    /// What stripping produced, or null if there is no such file. Null rather than an exception for
    /// the same reason <see cref="IMediaStore.OpenReadAsync"/> gives: a row pointing at bytes that
    /// are not there is a real state, and it is the exact inverse of the orphan the other pass
    /// looks for. The caller has to report it, not crash on it.
    /// </returns>
    /// <exception cref="MediaUnreadableException">
    /// The file is there but could not be parsed, so it could not be cleaned. The bytes are left
    /// exactly as they were - a file this cannot take apart is not one it will half-rewrite.
    /// </exception>
    Task<RestrippedMedia?> RestripAsync(
        MomentMediaKind kind,
        string storageKey,
        CancellationToken cancellationToken);

    /// <summary>Deletes a file found on the storage that no row points at.</summary>
    /// <remarks>
    /// Separate from <see cref="IMediaStore.DeleteAsync"/> only so that the destructive half of a
    /// sweep is not reachable from anything on the request path. It is the same deletion.
    /// </remarks>
    Task DeleteOrphanAsync(string storageKey, CancellationToken cancellationToken);
}

/// <summary>
/// The reads a maintenance pass makes across every account, which no request-path store offers.
/// </summary>
/// <remarks>
/// <strong>Deliberately not part of <see cref="IMomentStore"/>, because every method on that one
/// takes a user.</strong> That is not an accident of its design, it is how ownership scoping is
/// enforced: a query that cannot be written without a user identifier cannot accidentally be
/// written without one. A maintenance pass is the one caller that legitimately works across all of
/// them, and it says so by needing a different interface rather than by passing a user it does not
/// have.
/// </remarks>
public interface IMediaMaintenanceStore
{
    /// <summary>
    /// Assets whose stored bytes have never been through the stripper, oldest first.
    /// </summary>
    /// <param name="batchSize">How many to return.</param>
    /// <param name="after">
    /// Where the previous batch finished, or null to start at the beginning. The pass walks
    /// forward from here rather than re-asking for the head of the queue.
    /// </param>
    /// <remarks>
    /// <para>
    /// Oldest first so that a pass interrupted part way through has made progress on the
    /// longest-standing exposure rather than on whatever happened to sort first. Batched, because
    /// the backlog is every photograph taken before D-70 and the pass has to be able to stop.
    /// </para>
    /// <para>
    /// <strong><paramref name="after"/> is a cursor rather than an offset, and it exists because
    /// without it the pass can stall completely.</strong> A row whose file cannot be stripped - or
    /// is not there at all - stays unstamped, so it stays in this result, so it stays at the head of
    /// it. Asking repeatedly for "the oldest outstanding rows" would then return the same
    /// unfixable batch for ever and never reach the rows behind it. **This is not hypothetical: it
    /// is what the integration suite did**, where a test database holds asset rows from previous
    /// runs whose files are long gone, and a batch of fifty of them hid everything that came after.
    /// Paging forward means a row that cannot be dealt with costs one attempt per pass instead of
    /// the whole pass.
    /// </para>
    /// <para>
    /// The cursor is the storage time <em>and</em> the identifier, because two files stored in the
    /// same tick would otherwise let a cursor on time alone skip one or loop on both.
    /// </para>
    /// </remarks>
    Task<IReadOnlyList<MomentAsset>> ListUnstrippedAssetsAsync(
        int batchSize,
        (DateTimeOffset StoredAt, Guid Id)? after,
        CancellationToken cancellationToken);

    /// <summary>Every storage key any asset row points at.</summary>
    /// <remarks>
    /// <para>
    /// The other half of the orphan comparison. Returned as a set rather than queried per file,
    /// because the alternative is one database round trip for every file on the disk.
    /// </para>
    /// <para>
    /// <strong>This is the pass's one unbounded allocation, and it is stated rather than hidden.</strong>
    /// A key is about fifty characters, so a million assets is tens of megabytes - comfortable now
    /// and a real limit later. The fix when it matters is a merge of two sorted streams rather than
    /// a set, which is more code than this stage of the product justifies writing blind.
    /// </para>
    /// </remarks>
    Task<IReadOnlySet<string>> ListAllStorageKeysAsync(CancellationToken cancellationToken);

    /// <summary>Commits whatever the pass changed.</summary>
    Task SaveChangesAsync(CancellationToken cancellationToken);
}
