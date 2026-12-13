using System.Buffers;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MomentPath.Application.Moments;
using MomentPath.Domain.Moments;

namespace MomentPath.Infrastructure.Media;

/// <summary>
/// Media on the local filesystem, under one configured root (D-53).
/// </summary>
/// <remarks>
/// <para>
/// The layout is <c>{yyyy}/{MM}/{dd}/{fileId}.{ext}</c>, where the date is the server's receipt
/// date and the file identifier is a fresh GUID per stored file (D-61). <strong>No component of
/// any path comes from a client</strong>, so there is nothing to escape: the extension is chosen
/// from the resolved kind, and the caller does not even pass one.
/// </para>
/// <para>
/// A development decision, and the abstraction is the point: an object store and a CDN are still
/// open for release (I-11), and this is one implementation of
/// <see cref="IMediaStore"/> rather than something to unpick.
/// </para>
/// <para>
/// <strong>What it refuses, and why it refuses it here.</strong> This class is the only code that
/// ever holds the bytes, so it is the only code that can measure them. It counts the size while
/// writing rather than trusting a header, checks that the bytes begin the way the declared format
/// must begin, and reads a video's duration out of the container. Anything it refuses is deleted
/// before the exception leaves, so a rejected upload never leaves a file behind.
/// </para>
/// </remarks>
public sealed class FileSystemMediaStore : IMediaStore, IMediaMaintenance
{
    private const int CopyBufferSize = 81_920;

    /// <summary>Enough of the start of a file to recognise what it is.</summary>
    private const int SignatureBytes = 12;

    private readonly string _root;
    private readonly ILogger<FileSystemMediaStore> _logger;

    public FileSystemMediaStore(
        IOptions<MediaStorageOptions> options,
        ILogger<FileSystemMediaStore> logger)
    {
        ArgumentNullException.ThrowIfNull(options);

        _logger = logger;

        // Resolved once, to a full path with a trailing separator, so that every later check of
        // "is this inside the root?" is a string comparison against something unambiguous rather
        // than a guess about relative paths.
        _root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(options.Value.RootPath)) +
                Path.DirectorySeparatorChar;
    }

    public async Task<StoredMedia> SaveAsync(
        MomentMediaKind kind,
        Stream content,
        DateTimeOffset receivedAt,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(content);

        var key = BuildKey(kind, receivedAt);
        var path = ResolveWithinRoot(key);

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);

        var maximum = MomentAsset.MaxBytesFor(kind);

        try
        {
            var byteSize = await WriteBoundedAsync(content, path, maximum, cancellationToken);

            if (byteSize == 0)
            {
                throw new MediaUnreadableException("That upload was empty.");
            }

            var duration = await InspectAsync(kind, path, cancellationToken);

            // M-06, and the order matters: the format and the duration are read from the file
            // exactly as it arrived, and only a file that has already been accepted is worth
            // cleaning. Nothing can reach these bytes yet - no row points at them until the
            // caller commits one - so this is the last moment at which the file is private and
            // the only moment at which stripping is free of a race.
            var cleaned = await StripMetadataAsync(kind, path, byteSize, cancellationToken);

            _logger.LogInformation(
                "Stored {Kind} of {ByteSize} bytes, {Removed} bytes of metadata removed.",
                kind,
                cleaned.ByteSize,
                byteSize - cleaned.ByteSize);

            return new StoredMedia(key, cleaned.ByteSize, duration, cleaned.Orientation);
        }
        catch (Exception exception)
            when (exception is MediaTooLargeException or MediaUnreadableException or
                      OperationCanceledException or IOException)
        {
            // Nothing points at this file, and nothing ever will. Leaving it would be an orphan
            // created by a refusal, which is the easiest kind to avoid.
            TryDelete(path);

            throw;
        }
    }

    public Task<Stream?> OpenReadAsync(string storageKey, CancellationToken cancellationToken)
    {
        string path;

        try
        {
            path = ResolveWithinRoot(storageKey);
        }
        catch (ArgumentException exception)
        {
            // A key this store did not produce. Reported as missing rather than as an error,
            // because the honest answer to "are these bytes there?" is no.
            _logger.LogError(exception, "A media key was rejected before it reached the disk.");

            return Task.FromResult<Stream?>(null);
        }

        if (!File.Exists(path))
        {
            return Task.FromResult<Stream?>(null);
        }

        Stream stream = new FileStream(
            path,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            CopyBufferSize,
            useAsync: true);

        return Task.FromResult<Stream?>(stream);
    }

    /// <summary>
    /// Deletes stored bytes. Deleting what is not there is not an error.
    /// </summary>
    /// <remarks>
    /// The day's directory is deliberately left behind when it empties. Pruning it would mean
    /// racing every other request writing into the same day for the sake of an empty folder.
    /// </remarks>
    public Task DeleteAsync(string storageKey, CancellationToken cancellationToken)
    {
        var path = ResolveWithinRoot(storageKey);

        // Checked rather than left to File.Delete, which tolerates a missing file but not a
        // missing directory. Every caller of this is a cleanup path, and a cleanup that throws
        // because the tidying was already done is worse than no cleanup at all.
        if (File.Exists(path))
        {
            File.Delete(path);
        }

        return Task.CompletedTask;
    }

    /// <summary>
    /// The key for a new file: date-sharded, GUID-named, and new on every call (D-61).
    /// </summary>
    /// <remarks>
    /// Sharded by day so that no single directory grows past what can be listed. New on every
    /// call, which is what lets a replacement be written without the risk of landing on top of
    /// the file it replaces. Invariant culture, so the key for a file never depends on the
    /// server's locale.
    /// </remarks>
    private static string BuildKey(MomentMediaKind kind, DateTimeOffset receivedAt)
    {
        var date = receivedAt.UtcDateTime;

        return string.Create(
            System.Globalization.CultureInfo.InvariantCulture,
            $"{date:yyyy}/{date:MM}/{date:dd}/{Guid.CreateVersion7():N}.{MomentMediaFormat.ExtensionFor(kind)}");
    }

    /// <summary>
    /// Turns a storage key into an absolute path, refusing anything that leaves the root.
    /// </summary>
    /// <remarks>
    /// Every key this store handles was generated by <see cref="BuildKey"/>, so none of this
    /// should ever fire. It is here because the cost of being wrong about that is arbitrary file
    /// access, and because a later caller - a repair tool, a sweep, an import - may not be as
    /// careful. The check is on the <em>resolved</em> path rather than on the text of the key,
    /// which is the only form that cannot be talked around.
    /// </remarks>
    private string ResolveWithinRoot(string storageKey)
    {
        if (string.IsNullOrWhiteSpace(storageKey))
        {
            throw new ArgumentException("A storage key is required.", nameof(storageKey));
        }

        var relative = storageKey.Replace('/', Path.DirectorySeparatorChar);

        if (Path.IsPathRooted(relative))
        {
            throw new ArgumentException("A storage key must be relative.", nameof(storageKey));
        }

        var resolved = Path.GetFullPath(Path.Combine(_root, relative));

        if (!resolved.StartsWith(_root, StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException(
                "A storage key must stay inside the media root.",
                nameof(storageKey));
        }

        return resolved;
    }

    /// <summary>
    /// Copies the upload to disk, counting as it goes and stopping at the ceiling.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The count is the server's own and the ceiling is applied to it, because
    /// <c>Content-Length</c> is a claim: a client can understate it, and a chunked upload has
    /// none at all. Stopping mid-stream is the point - buffering the whole thing first to measure
    /// it would make an oversized upload a memory problem instead of a refusal.
    /// </para>
    /// <para>
    /// <c>FileMode.CreateNew</c>, so a key collision fails rather than overwrites. The key is a
    /// GUID, so this cannot happen; if it ever did, overwriting would destroy somebody's photo.
    /// </para>
    /// </remarks>
    private static async Task<long> WriteBoundedAsync(
        Stream content,
        string path,
        long maximum,
        CancellationToken cancellationToken)
    {
        var buffer = ArrayPool<byte>.Shared.Rent(CopyBufferSize);

        try
        {
            await using var destination = new FileStream(
                path,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None,
                CopyBufferSize,
                useAsync: true);

            long total = 0;

            while (true)
            {
                var read = await content.ReadAsync(buffer, cancellationToken);

                if (read == 0)
                {
                    break;
                }

                total += read;

                if (total > maximum)
                {
                    throw new MediaTooLargeException(
                        "That file is larger than the server accepts.");
                }

                await destination.WriteAsync(
                    buffer.AsMemory(0, read),
                    cancellationToken);
            }

            await destination.FlushAsync(cancellationToken);

            return total;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    /// <summary>
    /// Destroys the file's metadata in place, and reports what it cost and what it found.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <strong>This is where M-06 stops being a policy and becomes a property of the disk.</strong>
    /// Every byte of media in this product passes through here on its way in, so after this runs
    /// there is no stored file with EXIF in it and therefore no endpoint, cache, CDN, thumbnailer
    /// or future feature that can serve one by forgetting to ask. Stripping on the way out would
    /// have left the original on disk and put the obligation on every reader instead.
    /// </para>
    /// <para>
    /// The two formats are handled completely differently, because their constraints are opposite.
    /// A JPEG is rewritten into a new file and moved over the original: the metadata segments are
    /// simply not copied, so the file gets smaller and the compressed image is untouched. An MP4
    /// cannot be rewritten that cheaply - its sample tables locate every frame by absolute file
    /// offset - so its metadata boxes are overwritten in place at exactly the length they were.
    /// See <see cref="JpegMetadata"/> and <see cref="Mp4Metadata"/>.
    /// </para>
    /// <para>
    /// A photograph is read whole into memory, which is bounded by the photo ceiling already
    /// enforced above it (12 MiB, I-35) and is what makes the parser index arithmetic over a span
    /// rather than pushback over a stream. A video never is: it is patched through the file handle,
    /// however large it is.
    /// </para>
    /// <para>
    /// A file this cannot take apart is refused, and the refusal deletes it like any other - see
    /// the caller. That is deliberate and it is the strict reading of M-06: a file whose metadata
    /// nobody could read is a file nobody can promise to have cleaned, and storing it on the
    /// grounds that it is probably fine is how the guarantee becomes a hope.
    /// </para>
    /// </remarks>
    private async Task<(long ByteSize, MediaOrientation Orientation)> StripMetadataAsync(
        MomentMediaKind kind,
        string path,
        long byteSize,
        CancellationToken cancellationToken)
    {
        if (kind == MomentMediaKind.Video)
        {
            await using var file = new FileStream(
                path,
                FileMode.Open,
                FileAccess.ReadWrite,
                FileShare.None,
                CopyBufferSize,
                useAsync: false);

            var cleared = Mp4Metadata.Neutralise(file);

            if (cleared > 0)
            {
                _logger.LogInformation(
                    "Neutralised {Count} metadata boxes in a video.",
                    cleared);
            }

            // Unchanged by design: not one byte moved, so the size counted while writing is still
            // the size on disk. A video's rotation lives in its track matrix rather than in
            // metadata, so there is nothing to rescue.
            return (byteSize, MediaOrientation.Normal);
        }

        var source = await File.ReadAllBytesAsync(path, cancellationToken);
        var temporary = path + WorkInProgressSuffix;

        // A leftover from a process that died mid-strip. It is never referenced by anything - it is
        // not a storage key, so no row can hold it - and leaving it here would make `CreateNew`
        // below fail for ever on this one file. The orphan sweep would eventually remove it, but
        // "eventually" is not good enough when the retry is the thing that is blocked.
        if (File.Exists(temporary))
        {
            _logger.LogWarning(
                "Removing a leftover in-progress rewrite before stripping again.");

            TryDelete(temporary);
        }

        try
        {
            MediaOrientation orientation;
            long written;

            await using (var destination = new FileStream(
                temporary,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None,
                CopyBufferSize,
                useAsync: false))
            {
                orientation = JpegMetadata.Strip(source, destination, out written);
            }

            // Written beside the original and moved over it, rather than rewritten in place. A
            // process that dies mid-strip then leaves the original intact and a stray `.clean`
            // file for a sweep to find, instead of a half-written photograph that is neither the
            // file that arrived nor the file that was wanted.
            File.Move(temporary, path, overwrite: true);

            return (written, orientation);
        }
        catch
        {
            TryDelete(temporary);

            throw;
        }
    }

    /// <summary>
    /// Checks that the stored bytes are what they were declared to be, and measures a video.
    /// </summary>
    /// <remarks>
    /// The whitelist in <see cref="MomentMediaFormat"/> checks a declaration; this checks the
    /// content. They are different things, and a product that only checks the declaration stores
    /// whatever anybody sends under whichever of the two names they prefer.
    /// </remarks>
    private async Task<TimeSpan?> InspectAsync(
        MomentMediaKind kind,
        string path,
        CancellationToken cancellationToken)
    {
        await using var stream = new FileStream(
            path,
            FileMode.Open,
            FileAccess.Read,
            FileShare.None,
            CopyBufferSize,
            useAsync: true);

        var signature = new byte[SignatureBytes];
        var read = await stream.ReadAtLeastAsync(
            signature,
            SignatureBytes,
            throwOnEndOfStream: false,
            cancellationToken);

        if (kind == MomentMediaKind.Photo)
        {
            // JPEG begins with the start-of-image marker, then a further marker byte.
            if (read < 3 || signature[0] != 0xFF || signature[1] != 0xD8 || signature[2] != 0xFF)
            {
                throw new MediaUnreadableException("That file is not a JPEG photo.");
            }

            return null;
        }

        // Every MP4 carries its "ftyp" box at offset 4.
        if (read < 12 ||
            signature[4] != (byte)'f' ||
            signature[5] != (byte)'t' ||
            signature[6] != (byte)'y' ||
            signature[7] != (byte)'p')
        {
            throw new MediaUnreadableException("That file is not an MP4 video.");
        }

        if (!Mp4Duration.TryRead(stream, out var duration))
        {
            // Refused rather than stored with an unknown length: a video nobody could measure
            // cannot be held to the 15-second limit (M-03), which makes it a hole rather than a
            // video.
            throw new MediaUnreadableException("That video does not state how long it is.");
        }

        return duration;
    }

    private void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            _logger.LogError(
                exception,
                "Failed to remove a rejected upload, which is now an orphaned file.");
        }
    }
    /// <summary>
    /// The temporary suffix a photograph is rewritten under before it is moved over the original.
    /// </summary>
    /// <remarks>
    /// Public knowledge inside this class only, and the sweep needs it for one reason: a file with
    /// this suffix is never a storage key, so a stray one left by a process that died mid-strip is
    /// found by the ordinary orphan rule rather than needing a rule of its own.
    /// </remarks>
    private const string WorkInProgressSuffix = ".clean";

    /// <inheritdoc />
    /// <remarks>
    /// Walks the root with the framework's own enumerator, which is lazy, so the sweep sees files
    /// as they are found rather than after the whole tree has been listed. A directory that
    /// disappears mid-walk - which is what a concurrent deletion looks like from here - ends the
    /// enumeration rather than throwing, because a sweep interrupted by somebody else tidying up is
    /// not a failure.
    /// </remarks>
    public async IAsyncEnumerable<StoredMediaFile> EnumerateAsync(
        [System.Runtime.CompilerServices.EnumeratorCancellation]
        CancellationToken cancellationToken)
    {
        if (!Directory.Exists(_root))
        {
            // Nothing has been stored yet. Not an error, and not something to create here: the
            // write path makes the directories it needs.
            yield break;
        }

        var enumeration = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            IgnoreInaccessible = true,
            AttributesToSkip = FileAttributes.ReparsePoint,
        };

        foreach (var path in Directory.EnumerateFiles(_root, "*", enumeration))
        {
            cancellationToken.ThrowIfCancellationRequested();

            StoredMediaFile? file;

            try
            {
                var info = new FileInfo(path);

                // Re-checked rather than assumed: between the enumerator yielding a path and this
                // reading it, the file may have been deleted by a request deleting a Moment.
                if (!info.Exists)
                {
                    continue;
                }

                file = new StoredMediaFile(
                    ToStorageKey(path),
                    info.Length,
                    new DateTimeOffset(info.LastWriteTimeUtc, TimeSpan.Zero));
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                _logger.LogWarning(
                    exception,
                    "A file under the media root could not be inspected and was skipped.");

                continue;
            }

            yield return file;
        }

        await Task.CompletedTask;
    }

    /// <inheritdoc />
    public async Task<RestrippedMedia?> RestripAsync(
        MomentMediaKind kind,
        string storageKey,
        CancellationToken cancellationToken)
    {
        var path = ResolveWithinRoot(storageKey);

        if (!File.Exists(path))
        {
            return null;
        }

        var before = new FileInfo(path).Length;

        var cleaned = await StripMetadataAsync(kind, path, before, cancellationToken);

        return new RestrippedMedia(cleaned.ByteSize, cleaned.Orientation);
    }

    /// <inheritdoc />
    public Task DeleteOrphanAsync(string storageKey, CancellationToken cancellationToken)
    {
        // Resolved through the same containment check as everything else, which matters more here
        // than anywhere: this is the one deletion whose key came from walking a disk rather than
        // from a row, and a key that does not resolve inside the root is refused rather than
        // guessed at.
        var path = ResolveWithinRoot(storageKey);

        if (File.Exists(path))
        {
            File.Delete(path);
        }

        return Task.CompletedTask;
    }

    /// <summary>
    /// Turns an absolute path under the root back into the key form a row would hold.
    /// </summary>
    /// <remarks>
    /// The inverse of <see cref="ResolveWithinRoot"/>, and forward slashes because that is the form
    /// <see cref="BuildKey"/> produces and therefore the form stored in every row. A file whose
    /// name is not a key at all - a stray <c>.clean</c> rewrite, something a human copied in - comes
    /// back as a key no row holds, which is exactly how the sweep comes to consider it.
    /// </remarks>
    private string ToStorageKey(string absolutePath) =>
        Path.GetRelativePath(_root, absolutePath).Replace(Path.DirectorySeparatorChar, '/');
}
