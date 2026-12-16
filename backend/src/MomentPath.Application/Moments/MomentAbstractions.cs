using MomentPath.Domain.Moments;

namespace MomentPath.Application.Moments;

/// <summary>Where the device says it is right now.</summary>
/// <remarks>
/// A separate type rather than three parameters, because it is always all three or none at all:
/// a coordinate without its accuracy cannot be judged, and D-52 is a rule about proof of presence.
/// Null means the app could not establish where the user is, which is refused rather than waved
/// through - an edit permitted on a missing fix is an edit permitted anywhere.
/// </remarks>
public sealed record DeviceFix(double Latitude, double Longitude, double AccuracyMeters);

/// <summary>Bytes arriving from the app's camera, with what the client says they are.</summary>
/// <remarks>
/// The content type is a claim, checked against the whitelist (<see cref="MomentMediaFormat"/>),
/// and the stream is read exactly once. Its length is not trusted either: the byte count that
/// matters is the one counted while writing.
/// </remarks>
public sealed record MediaUpload(string? ContentType, Stream Content);

/// <summary>A capture as it arrived from a device, before anything has been validated.</summary>
/// <param name="PlaceNeverPublic">
/// Whether the user marked this place never-public while capturing (D-84, option B).
/// </param>
/// <remarks>
/// <para>
/// <strong><see cref="PlaceNeverPublic"/> is on the capture form because of what option B is
/// for.</strong> The argument that made it worth building is that marking is available at the one
/// moment the user is standing at the place - and at a place nothing has been captured at yet
/// there is no row to mark, so without this the control could only appear for places the device
/// already knew. A first capture at home is exactly the case the flag exists for.
/// </para>
/// <para>
/// Setting it alongside <see cref="MomentVisibility.Public"/> is a contradiction and is refused
/// rather than resolved. Picking one of the two for the user would mean either publishing a place
/// they just said to keep off Globe, or silently discarding the visibility they chose.
/// </para>
/// </remarks>
public sealed record CaptureMomentRequest(
    string? ClientMomentId,
    DateTimeOffset CapturedAt,
    double Latitude,
    double Longitude,
    double AccuracyMeters,
    bool IsMocked,
    MomentVisibility Visibility,
    string? Text,
    MediaUpload? Media,
    bool PlaceNeverPublic = false);

/// <summary>A Moment, and whether this call is the one that created it.</summary>
/// <remarks>
/// A retried upload resolves to the Moment the first attempt created, with
/// <see cref="WasCreated"/> false, so the device can stop retrying without being told it failed.
/// The retried bytes are discarded rather than stored a second time.
/// </remarks>
public sealed record CapturedMoment(Moment Moment, bool WasCreated);

/// <summary>
/// What the next media upload at a place would cost, asked before the user captures anything.
/// </summary>
/// <remarks>
/// The worst moment to discover that an upload needs an ad is once the photo has been taken, so
/// this exists to be asked first. <see cref="LocationId"/> is null when there is no anchor near
/// the user yet, which is the common case and means the whole allowance is intact.
/// </remarks>
public sealed record MomentAllowance(
    Guid? LocationId,
    MediaUploadVerdict NextUpload,
    MediaUploadVerdict NextReplacement,
    int FreeUploadsRemaining,
    int StoredMediaCount,
    int CapacityRemaining)
{
    /// <summary>The allowance at a place nothing has been captured at yet.</summary>
    public static readonly MomentAllowance Untouched = new(
        null,
        MediaUploadVerdict.Free,
        MediaUploadVerdict.Free,
        MomentLimits.FreeMediaUploadsPerLocation,
        0,
        MomentLimits.MaxStoredMediaPerLocation);
}

/// <summary>Media ready to be served, with the content type to serve it as.</summary>
public sealed record OpenedMedia(Stream Content, string ContentType, long ByteSize);

/// <summary>Which Moments a list request wants, newest capture first.</summary>
/// <remarks>
/// Both bounds optional, and an absent bound means unbounded rather than a default window - the
/// same rule the journey history follows, and for the same reason: a screen that silently showed
/// only the last month would make older Moments look deleted.
/// </remarks>
public sealed record MomentListFilter(DateTimeOffset? From, DateTimeOffset? To)
{
    public static readonly MomentListFilter Unfiltered = new(null, null);
}

/// <summary>Why a Moment operation did not happen.</summary>
public enum MomentFailureReason
{
    /// <summary>No Moment with that client identifier belongs to this user.</summary>
    MomentNotFound,

    /// <summary>The payload failed a domain invariant. The message says which.</summary>
    InvalidRequest,

    /// <summary>
    /// A different Moment already exists at this location with this exact capture time (D-49).
    /// </summary>
    /// <remarks>
    /// Distinct from a retry, which is resolved by the client identifier before this is reached
    /// and succeeds. This is a second submission that claims to be a different capture taken at
    /// the same instant in the same place, which is not something that happens.
    /// </remarks>
    DuplicateCapture,

    /// <summary>
    /// The location already holds the maximum stored media, and no ad lifts it (D-49).
    /// </summary>
    AtCapacity,

    /// <summary>
    /// The free tier here is spent, so this upload needs a rewarded ad the server has verified.
    /// </summary>
    /// <remarks>
    /// Returned both when no ad has been verified and when there is no ad provider to verify one
    /// with, which is the situation until I-12 is settled. The two are the same answer to the
    /// client and are told apart in the log, not in the contract.
    /// </remarks>
    RewardedAdRequired,

    /// <summary>The user has left the Moment's radius, so it is frozen to deletion (D-52).</summary>
    OutsideMomentRadius,

    /// <summary>
    /// The place is marked never public, so nothing at it may be made public (D-84, option B).
    /// </summary>
    /// <remarks>
    /// A refusal rather than a silent downgrade to private. Storing the Moment as private and
    /// reporting success would be the one failure mode this product must not have: the client
    /// would show a user the visibility they asked for while the server held another. It is
    /// returned to a client the server has no reason to expect - the app does not offer Public at
    /// a marked place - so in practice it answers a stale device, which is exactly the device that
    /// must not be allowed to guess.
    /// </remarks>
    PlaceIsNeverPublic,

    /// <summary>
    /// Where the user is now could not be established well enough to apply D-52.
    /// </summary>
    /// <remarks>
    /// No fix at all, a fix that is not usable numbers, or a fix too vague to place anybody inside
    /// a 100 m circle. All three mean the same thing: the rule cannot be applied, so the edit is
    /// refused rather than permitted by default.
    /// </remarks>
    CurrentLocationUnknown,

    /// <summary>The upload was not a format this product accepts (D-60).</summary>
    UnsupportedMediaType,

    /// <summary>The upload exceeded the size ceiling for its kind (I-35).</summary>
    MediaTooLarge,

    /// <summary>
    /// The bytes were not the format they claimed to be, or a video's duration could not be read.
    /// </summary>
    MediaUnreadable,

    /// <summary>A video longer than M-03 allows, measured from the file itself.</summary>
    VideoTooLong,

    /// <summary>
    /// The same device-generated identifier was written concurrently. Retrying works, because the
    /// second attempt sees the row and resolves to it.
    /// </summary>
    ConcurrentWrite,
}

/// <summary>A Moment operation that either produced a value or failed for a stated reason.</summary>
public sealed class MomentResult<TValue>
    where TValue : class
{
    private MomentResult(TValue? value, MomentFailureReason? failureReason, string? message)
    {
        Value = value;
        FailureReason = failureReason;
        Message = message;
    }

    public TValue? Value { get; }

    public MomentFailureReason? FailureReason { get; }

    /// <summary>Detail for a failure the user can act on. Never carries a path or a coordinate.</summary>
    public string? Message { get; }

    public bool Succeeded => Value is not null;

    public static MomentResult<TValue> Success(TValue value) => new(value, null, null);

    public static MomentResult<TValue> Failure(MomentFailureReason reason, string? message = null) =>
        new(null, reason, message);
}

/// <summary>
/// Raised by the store when a device-generated identifier collides with a row that was not visible
/// when the request was read.
/// </summary>
public sealed class DuplicateMomentException(string message, Exception? innerException = null)
    : Exception(message, innerException);

/// <summary>Raised by the media store when an upload exceeds the ceiling for its kind.</summary>
/// <remarks>
/// An exception rather than a result, because it is discovered part-way through writing a stream
/// the caller has already begun handing over. The store is required to delete whatever it had
/// written before throwing, so a refused upload leaves nothing behind.
/// </remarks>
public sealed class MediaTooLargeException(string message) : Exception(message);

/// <summary>
/// Raised by the media store when the bytes are not the format they were declared to be.
/// </summary>
/// <remarks>
/// Includes a video whose container does not state a duration, because a video nobody could
/// measure cannot be held to M-03 and is therefore refused rather than stored.
/// </remarks>
public sealed class MediaUnreadableException(string message) : Exception(message);

/// <summary>What the media store wrote, as it actually found it.</summary>
/// <remarks>
/// <para>
/// <see cref="ByteSize"/> is counted while writing rather than taken from a header, and
/// <see cref="Duration"/> is read from the file's own container rather than from the request.
/// Both are the server's own measurements, which is what makes M-03 a server-side limit (D-60).
/// </para>
/// <para>
/// <see cref="ByteSize"/> is the size of the file **after its metadata was stripped** (M-06), not
/// the number of bytes the client sent. For a photograph those differ by however much EXIF the
/// camera wrote, which is routinely tens of kilobytes and can be far more when a thumbnail is
/// embedded. The stored size is the one that matters: it is what a client will download and what
/// the disk actually holds.
/// </para>
/// <para>
/// <see cref="Orientation"/> is the one piece of metadata that survives stripping, and it survives
/// as a value here rather than as bytes in the file. See <see cref="MediaOrientation"/> for why
/// dropping it instead would leave every portrait photograph lying on its side.
/// </para>
/// </remarks>
public sealed record StoredMedia(
    string StorageKey,
    long ByteSize,
    TimeSpan? Duration,
    MediaOrientation Orientation);

/// <summary>
/// Where media bytes live. The one seam between this product and its storage (D-53).
/// </summary>
/// <remarks>
/// <para>
/// The filesystem implementation is a development decision; an object store and a CDN are still
/// open for release (I-11), and this interface is what makes that a new implementation rather than
/// a rewrite.
/// </para>
/// <para>
/// <strong>No method takes a path, a filename or an extension from a caller.</strong>
/// <see cref="SaveAsync"/> is told the kind and invents the key, which is why there is no client
/// string anywhere in a stored path. <see cref="OpenReadAsync"/> and <see cref="DeleteAsync"/> take
/// a key the store itself produced.
/// </para>
/// </remarks>
public interface IMediaStore
{
    /// <summary>
    /// Writes an upload and reports what was written.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Required to enforce <see cref="MomentAsset.MaxBytesFor"/> while copying, to read a video's
    /// duration from its container, and to leave nothing behind if it refuses. The key it returns
    /// is new on every call, so a replacement never lands on the file it replaces.
    /// </para>
    /// <para>
    /// <strong>Also required to strip the file's metadata before it returns (M-06), and to report
    /// the orientation it found while doing so.</strong> This obligation is on the store rather
    /// than on its callers because the store is the only code that holds the bytes - which means
    /// it is the only place the guarantee can be made once instead of remembered everywhere. An
    /// implementation that cannot strip a format must refuse that format: storing a file whose
    /// metadata nobody has read is how a coordinate reaches a stranger.
    /// </para>
    /// </remarks>
    Task<StoredMedia> SaveAsync(
        MomentMediaKind kind,
        Stream content,
        DateTimeOffset receivedAt,
        CancellationToken cancellationToken);

    /// <summary>Opens stored bytes, or null if they are not there.</summary>
    /// <remarks>
    /// Null rather than an exception, because a row pointing at a missing file is a real state
    /// that a caller has to report honestly rather than crash on.
    /// </remarks>
    Task<Stream?> OpenReadAsync(string storageKey, CancellationToken cancellationToken);

    /// <summary>
    /// Deletes stored bytes. Deleting what is not there is not an error.
    /// </summary>
    /// <remarks>
    /// Idempotent because every caller of it is a cleanup path: a failed capture, a replacement,
    /// a deleted Moment. A cleanup that throws when the thing is already gone turns a tidy-up into
    /// an outage.
    /// </remarks>
    Task DeleteAsync(string storageKey, CancellationToken cancellationToken);
}

/// <summary>
/// Whether the server itself has verified a rewarded ad for an upload (R-09).
/// </summary>
/// <remarks>
/// <para>
/// <strong>This exists so that no request body can ever claim an ad was watched.</strong> The
/// approved rules require server-side verification and forbid trusting a client callback, and the
/// cheapest way to keep that promise is for the service to have no parameter a client could fill
/// in. The allowance code asks this instead.
/// </para>
/// <para>
/// No ad provider has been chosen (I-12), so the implementation in use until Phase 11 answers no
/// to everything and every ad-gated upload is refused. That is the honest behaviour: the
/// alternative - accepting a flag until a provider exists - is a monetisation hole shipped by
/// accident and discovered by whoever notices the free photos.
/// </para>
/// </remarks>
public interface IRewardedAdEntitlement
{
    /// <summary>
    /// Takes one verified rewarded-ad entitlement for this user at this location, if there is one.
    /// </summary>
    /// <remarks>
    /// Consuming rather than checking, so one verified ad cannot pay for two uploads. A retried
    /// upload does not reach this: it is resolved by its client identifier first.
    /// </remarks>
    Task<bool> TryConsumeAsync(Guid userId, Guid locationId, CancellationToken cancellationToken);
}

/// <summary>
/// The persistence operations Moment capture needs, and nothing more.
/// </summary>
/// <remarks>
/// <para>
/// Every read is scoped by user id, so ownership is enforced by the query rather than by a check
/// somebody has to remember to write - the same rule <c>ITrackingStore</c> follows. There is no way
/// to call this interface and accidentally read another user's Moment.
/// </para>
/// <para>
/// <see cref="ListLocationsInCellsAsync"/> returns candidates and decides nothing. The nine-cell
/// lookup and the radius test stay in the service, where they can be tested without a database,
/// and the radius test itself stays on the entity (<see cref="MomentLocation.IsWithinRadiusOf"/>).
/// A store method called "find the location near here" would have put the rule that hands out free
/// tiers into whichever query implementation happened to be in use.
/// </para>
/// </remarks>
public interface IMomentStore
{
    Task<Moment?> FindMomentAsync(
        Guid userId,
        string clientMomentId,
        CancellationToken cancellationToken);

    /// <summary>
    /// The user's location anchors in any of the given grid cells.
    /// </summary>
    /// <remarks>
    /// Candidates, not an answer: the caller applies the radius test. See <see cref="GeoGrid"/>
    /// for why the cell is a search hint and never a membership rule.
    /// </remarks>
    Task<IReadOnlyList<MomentLocation>> ListLocationsInCellsAsync(
        Guid userId,
        IReadOnlyCollection<string> gridCellKeys,
        CancellationToken cancellationToken);

    /// <summary>One of the user's location anchors by identifier, or null if it is not theirs.</summary>
    Task<MomentLocation?> FindLocationAsync(
        Guid userId,
        Guid locationId,
        CancellationToken cancellationToken);

    /// <summary>
    /// Whether this user already has a Moment at this location captured at this exact instant.
    /// </summary>
    /// <remarks>
    /// The duplicate rule from D-49. Exact equality on the capture time, because that is what the
    /// rule says: two captures the device timed to the same instant in the same place are one
    /// capture sent twice.
    /// </remarks>
    Task<bool> HasMomentAtAsync(
        Guid userId,
        Guid locationId,
        DateTimeOffset capturedAt,
        CancellationToken cancellationToken);

    void AddLocation(MomentLocation location);

    void AddMoment(Moment moment);

    void RemoveMoment(Moment moment);

    Task<IReadOnlyList<Moment>> ListMomentsAsync(
        Guid userId,
        MomentListFilter filter,
        int limit,
        CancellationToken cancellationToken);

    /// <summary>
    /// Every Moment the user has at one place, with no limit (D-84, option B).
    /// </summary>
    /// <remarks>
    /// <para>
    /// <strong>Unlimited where every other list here is capped, and that is the point.</strong>
    /// Marking a place never-public makes every Moment at it private, and a cap would leave the
    /// hundred-and-first public - a privacy operation that silently did most of its job. The
    /// ceiling that makes this safe is the product's own: a place holds at most five media
    /// (D-49), and the text Moments beside them are bounded by how often one person stands in one
    /// 100 m circle.
    /// </para>
    /// <para>
    /// Assets are deliberately not included. The caller changes visibility and nothing else, and
    /// loading five files' worth of rows to set a column would be work for no reader.
    /// </para>
    /// </remarks>
    Task<IReadOnlyList<Moment>> ListMomentsAtLocationAsync(
        Guid userId,
        Guid locationId,
        CancellationToken cancellationToken);

    Task SaveChangesAsync(CancellationToken cancellationToken);
}
