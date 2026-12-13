using MomentPath.Domain.Common;

namespace MomentPath.Domain.Moments;

/// <summary>
/// The one photograph or video a Moment carries, and where its bytes are.
/// </summary>
/// <remarks>
/// <para>
/// <strong>One asset per Moment, at most.</strong> A capture is one photo or one video (D-50), and
/// a second capture at the same place is a second Moment drawing on the same location's allowance
/// (D-49). So this is a one-to-one relationship rather than a collection, and the database says so
/// with a unique index. A collection here would be a way to put five photos on one Moment and
/// therefore a way to think the per-location ceiling had been satisfied when it had not.
/// </para>
/// <para>
/// <strong>Nothing on this type comes from the client as a string.</strong> The content type is
/// derived from the kind, the extension from the format whitelist
/// (<see cref="MomentMediaFormat"/>), and the storage key is assembled by the server from GUIDs
/// and its own clock (D-53). A client-supplied filename or extension is how a path becomes
/// something other than a path, and the defence is to have no client string in it rather than to
/// escape one.
/// </para>
/// <para>
/// <strong>A replacement mutates this row and writes a new file.</strong> D-52 lets a user swap the
/// photo while they are still at the place; <see cref="Replace"/> returns the storage key it
/// displaced so the caller can delete the bytes once the row has been committed. The row keeps its
/// identity, which keeps the one-to-one index true at every instant, and the new file gets a new
/// name, so a failed write never lands on top of the file it was replacing.
/// </para>
/// </remarks>
public sealed class MomentAsset
{
    /// <summary>
    /// The longest a storage key may be.
    /// </summary>
    /// <remarks>
    /// The key is server-generated and its shape is fixed - <c>yyyy/MM/{momentId}/{file}.{ext}</c>
    /// is about 50 characters - so this is a sanity bound on a column rather than a limit anyone
    /// will meet.
    /// </remarks>
    public const int StorageKeyMaxLength = 256;

    private MomentAsset()
    {
    }

    private MomentAsset(
        Guid id,
        Guid momentId,
        MomentMediaKind kind,
        string storageKey,
        long byteSize,
        TimeSpan? duration,
        MediaUploadVerdict uploadTier,
        MediaOrientation orientation,
        DateTimeOffset now)
    {
        Id = id;
        MomentId = momentId;
        Kind = kind;
        StorageKey = storageKey;
        ByteSize = byteSize;
        DurationMilliseconds = duration is { } value ? (int)value.TotalMilliseconds : null;
        UploadTier = uploadTier;
        Orientation = orientation;
        StoredAt = now;
        UpdatedAt = now;
    }

    public Guid Id { get; private set; }

    public Guid MomentId { get; private set; }

    public MomentMediaKind Kind { get; private set; }

    /// <summary>
    /// Where the bytes are, relative to the configured media root (D-53).
    /// </summary>
    /// <remarks>
    /// Relative rather than absolute, so moving the root - or replacing the filesystem with an
    /// object store, which is what <c>IMediaStore</c> exists for - does not require rewriting every
    /// row. Forward slashes, so the stored value does not record which operating system wrote it.
    /// </remarks>
    public string StorageKey { get; private set; } = string.Empty;

    public long ByteSize { get; private set; }

    /// <summary>
    /// How long a video runs, in whole milliseconds. Null for a photo.
    /// </summary>
    /// <remarks>
    /// <strong>This is read from the file, never from the request.</strong> M-03 is a server-side
    /// limit, and a duration taken from a client's claim is not a server-side limit - it is a
    /// client-side limit with a server-shaped hole in it. Milliseconds because the container stores
    /// a timescale and a count, so the value is naturally sub-second, and an integer column cannot
    /// drift the way a floating-point second count can.
    /// </remarks>
    public int? DurationMilliseconds { get; private set; }

    /// <summary>
    /// Which tier of the location's allowance this upload was taken from (D-49).
    /// </summary>
    /// <remarks>
    /// Kept because a paid entitlement that leaves no trace cannot be audited (R-09). It records
    /// the tier of the file currently stored here; a durable ledger of rewarded-ad grants belongs
    /// with the ad provider itself, which is still undecided (I-12).
    /// </remarks>
    public MediaUploadVerdict UploadTier { get; private set; }

    /// <summary>
    /// Which way up the stored pixels are (M-06).
    /// </summary>
    /// <remarks>
    /// <strong>This column is the price of stripping metadata, and it is worth paying.</strong> The
    /// bytes on disk carry no EXIF at all, so they no longer carry the orientation tag either - and
    /// a phone camera does not rotate its pixels, it records which way up it was held. Read out of
    /// the EXIF before the EXIF was destroyed. Null is not a state: a file that said nothing is
    /// <see cref="MediaOrientation.Normal"/>, which is what any decoder would assume.
    /// </remarks>
    public MediaOrientation Orientation { get; private set; }

    /// <summary>When the server stored the first bytes for this asset.</summary>
    public DateTimeOffset StoredAt { get; private set; }

    /// <summary>When it was last replaced, which equals <see cref="StoredAt"/> until it is.</summary>
    public DateTimeOffset UpdatedAt { get; private set; }

    public Moment? Moment { get; private set; }

    /// <summary>The canonical content type to serve these bytes as.</summary>
    /// <remarks>
    /// Derived rather than stored, so a row can never claim a content type its kind contradicts.
    /// </remarks>
    public string ContentType => MomentMediaFormat.ContentTypeFor(Kind);

    public TimeSpan? Duration =>
        DurationMilliseconds is { } milliseconds ? TimeSpan.FromMilliseconds(milliseconds) : null;

    public static MomentAsset Create(
        Guid momentId,
        MomentMediaKind kind,
        string storageKey,
        long byteSize,
        TimeSpan? duration,
        MediaUploadVerdict uploadTier,
        MediaOrientation orientation,
        DateTimeOffset now)
    {
        if (momentId == Guid.Empty)
        {
            throw new DomainException("An asset must belong to a Moment.");
        }

        var key = ValidateStorageKey(storageKey);

        ValidateKind(kind);
        ValidateByteSize(kind, byteSize);
        ValidateDuration(kind, duration);
        ValidateTier(uploadTier);

        return new MomentAsset(
            Guid.CreateVersion7(),
            momentId,
            kind,
            key,
            byteSize,
            duration,
            uploadTier,
            ValidateOrientation(kind, orientation),
            now);
    }

    /// <summary>
    /// Points this asset at newly stored bytes, returning the storage key it displaced.
    /// </summary>
    /// <remarks>
    /// The displaced key is returned rather than deleted here, because the domain has no business
    /// touching a filesystem and because the order matters: the row is committed first, and only
    /// then are the old bytes removed. Deleting first would mean a failed commit left a Moment
    /// pointing at a file that no longer exists, which is worse than leaving a file nobody points
    /// at - one is a broken Moment, the other is a byte of rubbish a sweep can find.
    /// </remarks>
    public string Replace(
        MomentMediaKind kind,
        string storageKey,
        long byteSize,
        TimeSpan? duration,
        MediaUploadVerdict uploadTier,
        MediaOrientation orientation,
        DateTimeOffset now)
    {
        var key = ValidateStorageKey(storageKey);

        ValidateKind(kind);
        ValidateByteSize(kind, byteSize);
        ValidateDuration(kind, duration);
        ValidateTier(uploadTier);

        if (string.Equals(key, StorageKey, StringComparison.Ordinal))
        {
            throw new DomainException("A replacement must be stored under a new key.");
        }

        var displaced = StorageKey;

        Kind = kind;
        StorageKey = key;
        ByteSize = byteSize;
        DurationMilliseconds = duration is { } value ? (int)value.TotalMilliseconds : null;
        UploadTier = uploadTier;
        Orientation = ValidateOrientation(kind, orientation);
        UpdatedAt = now;

        return displaced;
    }

    /// <summary>The largest a stored file of this kind may be.</summary>
    public static long MaxBytesFor(MomentMediaKind kind) => kind switch
    {
        MomentMediaKind.Photo => MomentLimits.MaxPhotoBytes,
        MomentMediaKind.Video => MomentLimits.MaxVideoBytes,
        _ => throw new DomainException("Unknown media kind."),
    };

    private static void ValidateKind(MomentMediaKind kind)
    {
        if (kind is not (MomentMediaKind.Photo or MomentMediaKind.Video))
        {
            throw new DomainException("An asset must be a photo or a video.");
        }
    }

    private static void ValidateByteSize(MomentMediaKind kind, long byteSize)
    {
        if (byteSize <= 0)
        {
            throw new DomainException("A stored asset cannot be empty.");
        }

        var maximum = MaxBytesFor(kind);

        if (byteSize > maximum)
        {
            throw new DomainException(
                kind == MomentMediaKind.Photo
                    ? "That photo is larger than the server accepts."
                    : "That video is larger than the server accepts.");
        }
    }

    /// <summary>
    /// Checks an orientation is one the format can carry, and refuses one on a video.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A video's rotation is not the same kind of fact as a photograph's. It lives in the track's
    /// transformation matrix inside <c>moov/trak/tkhd</c>, which is part of how the video is
    /// decoded rather than a metadata tag - so stripping metadata never removes it, and nothing
    /// needs to carry it here. Storing one anyway would create two places a video's rotation could
    /// be stated, which is one more than can be kept in agreement.
    /// </para>
    /// <para>
    /// Refused rather than quietly ignored, because a caller passing one has misunderstood
    /// something, and the misunderstanding is cheaper to find here than in a sideways video.
    /// </para>
    /// </remarks>
    private static MediaOrientation ValidateOrientation(
        MomentMediaKind kind,
        MediaOrientation orientation)
    {
        if (!Enum.IsDefined(orientation))
        {
            throw new DomainException("That is not an orientation.");
        }

        if (kind == MomentMediaKind.Video && orientation != MediaOrientation.Normal)
        {
            throw new DomainException(
                "A video's rotation is part of its track, not a stored orientation.");
        }

        return orientation;
    }

    /// <remarks>
    /// A photo with a duration and a video without one are both symptoms of the same mistake - a
    /// value carried over from the wrong branch - so both are refused rather than tidied up.
    /// </remarks>
    private static void ValidateDuration(MomentMediaKind kind, TimeSpan? duration)
    {
        if (kind == MomentMediaKind.Photo)
        {
            if (duration is not null)
            {
                throw new DomainException("A photo has no duration.");
            }

            return;
        }

        if (duration is not { } value)
        {
            throw new DomainException("A video must record how long it runs.");
        }

        if (value <= TimeSpan.Zero)
        {
            throw new DomainException("A video must be longer than nothing.");
        }

        if (value > MomentLimits.MaxVideoDuration)
        {
            throw new DomainException(
                $"A video may be at most {MomentLimits.MaxVideoDuration.TotalSeconds:0} seconds long.");
        }
    }

    private static void ValidateTier(MediaUploadVerdict uploadTier)
    {
        if (uploadTier is not (MediaUploadVerdict.Free or MediaUploadVerdict.RequiresAd))
        {
            throw new DomainException("An asset must record which tier its upload came from.");
        }
    }

    /// <remarks>
    /// The key is server-generated, so none of this should ever fail. It is checked anyway, as the
    /// tripwire for the day somebody adds an overload that takes a filename from a request: a
    /// traversal segment or an absolute path would then be caught here instead of on a disk.
    /// </remarks>
    private static string ValidateStorageKey(string? storageKey)
    {
        var value = (storageKey ?? string.Empty).Trim();

        if (value.Length == 0)
        {
            throw new DomainException("An asset must record where its bytes are.");
        }

        if (value.Length > StorageKeyMaxLength)
        {
            throw new DomainException("That storage key is too long.");
        }

        if (value.Contains('\\', StringComparison.Ordinal))
        {
            throw new DomainException("A storage key uses forward slashes.");
        }

        if (value.StartsWith('/') || value.Contains("..", StringComparison.Ordinal))
        {
            throw new DomainException("A storage key must be a relative path with no traversal.");
        }

        if (value.Contains(':', StringComparison.Ordinal))
        {
            throw new DomainException("A storage key must not name a drive or a stream.");
        }

        return value;
    }
}
