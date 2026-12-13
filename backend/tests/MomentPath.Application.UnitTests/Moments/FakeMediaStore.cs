using MomentPath.Application.Moments;
using MomentPath.Domain.Moments;

namespace MomentPath.Application.UnitTests.Moments;

/// <summary>
/// An in-memory <see cref="IMediaStore"/> that records what it was asked to do.
/// </summary>
/// <remarks>
/// It reads the stream it is given, so a test can prove the service handed the bytes over, and it
/// keeps every key it was asked to delete, so a test can prove a refused upload left nothing
/// behind. The duration it reports is set by the test rather than read from the bytes, because the
/// container parser belongs to the real implementation and what the service does with the answer
/// is what is under test here.
/// </remarks>
public sealed class FakeMediaStore : IMediaStore
{
    private readonly Dictionary<string, byte[]> _stored = new(StringComparer.Ordinal);

    private int _saveCount;

    public IReadOnlyDictionary<string, byte[]> Stored => _stored;

    public List<string> DeletedKeys { get; } = [];

    public int SaveCallCount => _saveCount;

    /// <summary>The duration reported for the next video saved. Null means "could not read it".</summary>
    public TimeSpan? NextVideoDuration { get; set; } = TimeSpan.FromSeconds(10);

    /// <summary>Set to refuse the next save the way the real store refuses an oversized file.</summary>
    public bool FailNextSaveAsTooLarge { get; set; }

    /// <summary>Set to refuse the next save the way the real store refuses bytes it cannot read.</summary>
    public bool FailNextSaveAsUnreadable { get; set; }

    /// <summary>Set to make a delete fail, which a caller must survive rather than propagate.</summary>
    public bool FailDeletes { get; set; }

    /// <summary>Set to report stored bytes as missing, which is a real and reportable state.</summary>
    public bool ReportEverythingMissing { get; set; }

    public async Task<StoredMedia> SaveAsync(
        MomentMediaKind kind,
        Stream content,
        DateTimeOffset receivedAt,
        CancellationToken cancellationToken)
    {
        if (FailNextSaveAsTooLarge)
        {
            FailNextSaveAsTooLarge = false;

            throw new MediaTooLargeException("That file is larger than the server accepts.");
        }

        if (FailNextSaveAsUnreadable)
        {
            FailNextSaveAsUnreadable = false;

            throw new MediaUnreadableException("That file was not the format it claimed to be.");
        }

        using var buffer = new MemoryStream();

        await content.CopyToAsync(buffer, cancellationToken);

        var bytes = buffer.ToArray();

        // A new key on every call, which is the contract the real store keeps so that a
        // replacement never lands on the file it replaces.
        var key = string.Create(
            System.Globalization.CultureInfo.InvariantCulture,
            $"{receivedAt:yyyy/MM/dd}/fake-{++_saveCount}.{MomentMediaFormat.ExtensionFor(kind)}");

        _stored[key] = bytes;

        return new StoredMedia(
            key,
            bytes.Length,
            kind == MomentMediaKind.Video ? NextVideoDuration : null,
            kind == MomentMediaKind.Video ? MediaOrientation.Normal : NextOrientation);
    }

    /// <summary>
    /// The orientation the next stored photograph reports, as the real store would have read it
    /// out of the EXIF it was about to destroy (M-06).
    /// </summary>
    /// <remarks>
    /// <strong>This fake does not actually strip anything, and that is a real limitation worth
    /// knowing about.</strong> The stripping is a property of the bytes, so it is tested against
    /// the real implementation in <c>JpegMetadataTests</c> and <c>Mp4MetadataTests</c>; what the
    /// application tier can be tested for is that it carries the orientation the store reports
    /// through to the row, which is what this knob is for. A fake that silently returned
    /// <see cref="MediaOrientation.Normal"/> for everything would have let a broken hand-off
    /// through unnoticed.
    /// </remarks>
    public MediaOrientation NextOrientation { get; set; } = MediaOrientation.Normal;

    public Task<Stream?> OpenReadAsync(string storageKey, CancellationToken cancellationToken)
    {
        if (ReportEverythingMissing || !_stored.TryGetValue(storageKey, out var bytes))
        {
            return Task.FromResult<Stream?>(null);
        }

        return Task.FromResult<Stream?>(new MemoryStream(bytes));
    }

    public Task DeleteAsync(string storageKey, CancellationToken cancellationToken)
    {
        DeletedKeys.Add(storageKey);

        if (FailDeletes)
        {
            throw new IOException("The file is in use.");
        }

        _stored.Remove(storageKey);

        return Task.CompletedTask;
    }
}
