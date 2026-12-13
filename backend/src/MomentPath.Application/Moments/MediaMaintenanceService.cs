using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MomentPath.Domain.Moments;

namespace MomentPath.Application.Moments;

/// <summary>What one stripping pass got through.</summary>
/// <param name="Examined">Rows it looked at.</param>
/// <param name="Stripped">Rows whose file was cleaned and whose stamp now says so.</param>
/// <param name="Missing">Rows pointing at bytes that are not on the storage at all.</param>
/// <param name="Unreadable">
/// Files that are there and could not be cleaned - either because nothing could parse them, or
/// because the storage refused. Left untouched and left unstamped: these are the ones that still
/// carry whatever the camera wrote.
/// </param>
/// <param name="BytesRemoved">How much metadata came off, across the whole pass.</param>
public sealed record StrippingPassResult(
    int Examined,
    int Stripped,
    int Missing,
    int Unreadable,
    long BytesRemoved)
{
    /// <summary>Whether anything at all is still outstanding after this pass.</summary>
    public bool Clean => Missing == 0 && Unreadable == 0;
}

/// <summary>What one orphan sweep found.</summary>
/// <param name="FilesSeen">Files on the storage.</param>
/// <param name="Deleted">Files no row pointed at, old enough to be certain, now gone.</param>
/// <param name="TooYoungToJudge">
/// Files no row pointed at that are inside the grace period. Almost always uploads in flight, and
/// never deleted on this pass - see <see cref="MediaMaintenanceOptions.OrphanGracePeriod"/>.
/// </param>
/// <param name="BytesFreed">How much the deletions recovered.</param>
public sealed record OrphanSweepResult(
    int FilesSeen,
    int Deleted,
    int TooYoungToJudge,
    long BytesFreed);

/// <summary>
/// The two passes that reconcile stored media against the rows that describe it.
/// </summary>
/// <remarks>
/// <para>
/// <strong>Both of these were owed rather than new.</strong> The stripping pass is the second half
/// of M-06 (I-37): stripping runs on ingest from D-70, so everything stored since is clean, and
/// everything stored before it still has its metadata inside the file. The orphan sweep has been
/// owed since the media store was built: a process that dies between writing a file and committing
/// the row that points at it leaves bytes nobody can reach, and since D-70 it can also leave a
/// stray <c>.clean</c> file beside a photograph it was part way through rewriting.
/// </para>
/// <para>
/// <strong>They are one class because they are the same question asked in both directions.</strong>
/// A row with no clean file and a file with no row are the two ways the disk and the database can
/// disagree, and a pass that knew about only one of them would keep finding evidence of the other
/// and have nowhere to put it.
/// </para>
/// <para>
/// <strong>Neither pass is transactional, and neither tries to be.</strong> Files are not in the
/// database, so nothing can make a file change and a row change atomic. Each is therefore ordered
/// so that an interruption leaves a state the next run can finish from: the file is stripped before
/// the stamp is written, so a crash in between means the work is done and gets done again
/// harmlessly; the row is read before the file is deleted, so a crash in between leaves a file the
/// next sweep will consider afresh.
/// </para>
/// </remarks>
public sealed class MediaMaintenanceService(
    IMediaMaintenanceStore store,
    IMediaMaintenance media,
    TimeProvider timeProvider,
    IOptions<MediaMaintenanceOptions> options,
    ILogger<MediaMaintenanceService> logger)
{
    private readonly MediaMaintenanceOptions _options = options.Value;

    /// <summary>
    /// Strips the files that were stored before stripping existed, oldest first (I-37).
    /// </summary>
    /// <remarks>
    /// <para>
    /// Works in batches, **paging forward through the backlog rather than repeatedly asking for its
    /// head**. That distinction is the whole reason the pass terminates: a row whose file cannot be
    /// stripped stays unstamped, so it stays outstanding, so it stays oldest - and a loop that kept
    /// asking for "the oldest outstanding rows" would read the same unfixable batch until the
    /// process died, never reaching anything behind it. With a cursor, an unfixable row costs one
    /// attempt per pass and blocks nothing.
    /// </para>
    /// <para>
    /// A failure on one file never stops the others. Every outcome a single file can have - cleaned,
    /// not there, not parseable - is counted and reported rather than thrown, because the pass's
    /// own job is to report on a backlog it did not create.
    /// </para>
    /// </remarks>
    public async Task<StrippingPassResult> StripStoredMediaAsync(CancellationToken cancellationToken)
    {
        var examined = 0;
        var stripped = 0;
        var missing = 0;
        var unreadable = 0;
        var bytesRemoved = 0L;

        (DateTimeOffset StoredAt, Guid Id)? cursor = null;

        while (!cancellationToken.IsCancellationRequested)
        {
            var batch = await store.ListUnstrippedAssetsAsync(
                _options.StrippingBatchSize,
                cursor,
                cancellationToken);

            if (batch.Count == 0)
            {
                break;
            }

            foreach (var asset in batch)
            {
                cancellationToken.ThrowIfCancellationRequested();

                examined++;

                // Advanced before anything can fail, so that every outcome - cleaned, missing,
                // unparseable - moves the pass past this row.
                cursor = (asset.StoredAt, asset.Id);

                var before = asset.ByteSize;

                RestrippedMedia? result;

                try
                {
                    result = await media.RestripAsync(
                        asset.Kind,
                        asset.StorageKey,
                        cancellationToken);
                }
                catch (Exception exception)
                    when (exception is MediaUnreadableException or IOException or
                              UnauthorizedAccessException)
                {
                    unreadable++;

                    // Logged as an error and named, because this is a stored file that cannot be
                    // cleaned and therefore the one case where M-06 is still outstanding after a
                    // pass has run. Deliberately not stamped: marking it clean to stop the log
                    // repeating would be recording something untrue about somebody's photograph.
                    //
                    // The storage's own failures are caught here as well as the parser's, and that
                    // is not tidiness. One locked or unreadable file throwing out of the loop would
                    // abandon the whole backlog behind it, which is the opposite of what a pass
                    // over files nobody can clean is for.
                    logger.LogError(
                        exception,
                        "Asset {AssetId} could not be stripped and still carries its metadata.",
                        asset.Id);

                    continue;
                }

                if (result is null)
                {
                    missing++;

                    // The inverse of an orphan: a row promising bytes that are not there. Nothing
                    // to strip, and nothing this pass can put right, so it is counted and named.
                    logger.LogWarning(
                        "Asset {AssetId} points at media that is not on the storage.",
                        asset.Id);

                    continue;
                }

                asset.RecordMetadataStripped(
                    result.ByteSize,
                    result.OrientationFound,
                    timeProvider.GetUtcNow());

                stripped++;
                bytesRemoved += before - result.ByteSize;
            }

            // Committed per batch rather than per pass. A pass over a long backlog that saved only
            // at the end would, if interrupted, have stripped every file and recorded none of it -
            // which is survivable, because the work is idempotent, but it would also mean the
            // backlog never visibly shrank until the one run that managed to finish.
            await store.SaveChangesAsync(cancellationToken);
        }

        if (examined > 0)
        {
            logger.LogInformation(
                "Stripping pass: {Examined} examined, {Stripped} stripped, {Removed} bytes of " +
                "metadata removed, {Missing} missing, {Unreadable} unreadable.",
                examined,
                stripped,
                bytesRemoved,
                missing,
                unreadable);
        }

        return new StrippingPassResult(examined, stripped, missing, unreadable, bytesRemoved);
    }

    /// <summary>
    /// Deletes files on the storage that no asset row points at, once they are old enough.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <strong>Two things make this safe, and it is worth being explicit about both, because this
    /// is the only code in the product that deletes a file nobody asked it to.</strong>
    /// </para>
    /// <para>
    /// The first is age. A file is written before its row is committed (D-63), so an upload in
    /// flight looks exactly like an orphan. Anything inside
    /// <see cref="MediaMaintenanceOptions.OrphanGracePeriod"/> is therefore left alone and counted,
    /// not judged.
    /// </para>
    /// <para>
    /// The second is that **an empty set of known keys aborts the sweep**. "No row points at any
    /// file" is indistinguishable, from here, between a product with no media in it and a database
    /// that answered wrongly - and one of those two readings ends with every photograph in the
    /// product deleted. So when the storage has files and the database claims no keys at all, this
    /// refuses to do anything and says why.
    /// </para>
    /// </remarks>
    public async Task<OrphanSweepResult> SweepOrphansAsync(CancellationToken cancellationToken)
    {
        var known = await store.ListAllStorageKeysAsync(cancellationToken);

        var seen = 0;
        var deleted = 0;
        var tooYoung = 0;
        var freed = 0L;

        var cutoff = timeProvider.GetUtcNow() - _options.OrphanGracePeriod;

        await foreach (var file in media.EnumerateAsync(cancellationToken))
        {
            cancellationToken.ThrowIfCancellationRequested();

            seen++;

            if (known.Count == 0)
            {
                // See the remarks. Counted but never acted on: the walk continues only so that the
                // log can say how many files were spared, which is the number somebody diagnosing
                // this will want. Nothing in this branch deletes.
                continue;
            }

            if (known.Contains(file.StorageKey))
            {
                continue;
            }

            if (file.LastWrittenAt > cutoff)
            {
                // Almost certainly an upload that has not committed its row yet.
                tooYoung++;

                continue;
            }

            await media.DeleteOrphanAsync(file.StorageKey, cancellationToken);

            deleted++;
            freed += file.ByteSize;

            // Every deletion is logged individually and by key. A sweep that deletes somebody's
            // bytes and reports only a count leaves nothing to investigate afterwards if it was
            // ever wrong.
            logger.LogWarning(
                "Deleted an orphaned media file {StorageKey} of {ByteSize} bytes, last written " +
                "{LastWrittenAt:o}.",
                file.StorageKey,
                file.ByteSize,
                file.LastWrittenAt);
        }

        if (known.Count == 0 && seen > 0)
        {
            // The storage has files and the database says no row references any of them. One
            // reading of that is an empty product; the other is a database that answered wrongly,
            // and acting on the wrong one deletes every photograph in the product. See the remarks.
            logger.LogError(
                "The orphan sweep found {Seen} files on the storage while no asset row references " +
                "any file. Nothing was deleted.",
                seen);

            return new OrphanSweepResult(seen, 0, 0, 0);
        }

        if (deleted > 0 || tooYoung > 0)
        {
            logger.LogInformation(
                "Orphan sweep: {Seen} files seen, {Deleted} deleted freeing {Freed} bytes, " +
                "{TooYoung} too recent to judge.",
                seen,
                deleted,
                tooYoung,
                freed);
        }

        return new OrphanSweepResult(seen, deleted, tooYoung, freed);
    }
}
