using MomentPath.Domain.Tracking;

namespace MomentPath.Application.Tracking;

/// <summary>
/// One location fix as it arrived from a device, before the domain has validated it.
/// </summary>
/// <remarks>
/// The device supplies <see cref="ExclusionReason"/> itself. That is not the server trusting the
/// client with anything that matters: the fix is stored either way, exactly as sampled, and the
/// flag only records which fixes the on-device quality pipeline judged unusable for geometry.
/// Nothing about privacy, entitlements or limits depends on it. The device is the only party
/// that can make that judgement, because it is the only one that saw the fixes in real time and
/// in order.
/// </remarks>
public sealed record LocationPointInput(
    string ClientPointId,
    DateTimeOffset RecordedAt,
    double Latitude,
    double Longitude,
    double AccuracyMeters,
    double? AltitudeMeters,
    double? SpeedMetersPerSecond,
    double? HeadingDegrees,
    bool IsMocked,
    LocationExclusionReason? ExclusionReason);

/// <summary>A tracking gap as reported by a device. An absent end means the gap is still open.</summary>
public sealed record TrackingGapInput(
    string ClientGapId,
    DateTimeOffset StartedAt,
    DateTimeOffset? EndedAt,
    TrackingGapReason Reason);

/// <summary>Why a single point in an otherwise valid batch was not stored.</summary>
public enum PointRejectionReason
{
    /// <summary>
    /// Recorded before the journey started, or more than the grace period after it was stopped.
    /// </summary>
    OutsideJourneyWindow = 1,

    /// <summary>The coordinates, accuracy or timestamp failed a domain invariant.</summary>
    Invalid = 2,
}

public sealed record RejectedLocationPoint(string ClientPointId, PointRejectionReason Reason);

/// <summary>
/// What an append did.
/// </summary>
/// <remarks>
/// Duplicates are counted rather than treated as errors: they are the normal, expected result of
/// a retry whose first attempt actually landed. Rejections are returned per point, with the
/// device identifier, so the device can report them instead of retrying forever or discarding
/// them silently.
/// </remarks>
public sealed record AppendOutcome(
    int PointsStored,
    int PointsDuplicate,
    IReadOnlyList<RejectedLocationPoint> PointsRejected,
    int GapsStored,
    int GapsUpdated,
    Journey Journey);

public enum TrackingFailureReason
{
    /// <summary>No journey with that client identifier belongs to this user.</summary>
    JourneyNotFound,

    /// <summary>
    /// The operation requires an open journey and this one is stopped. Appending points is
    /// deliberately not in this category; see <see cref="Journey.LatePointGrace"/>.
    /// </summary>
    JourneyCompleted,

    /// <summary>The device identifier or payload failed a domain invariant.</summary>
    InvalidRequest,

    /// <summary>
    /// The same device-generated identifier was written concurrently. Retrying works, because
    /// the second attempt sees the row and counts it as a duplicate.
    /// </summary>
    ConcurrentWrite,
}

/// <summary>
/// Raised by the store when a device-generated identifier collides with a row that was not
/// visible when the batch was read.
/// </summary>
/// <remarks>
/// Rare but real: a retry can start while the attempt it is replacing is still committing. The
/// idempotency index is what prevents a duplicate point, and this exception is how that index
/// reaches the caller as a retryable outcome instead of a 500.
/// </remarks>
public sealed class DuplicateTrackingDataException(string message, Exception? innerException = null)
    : Exception(message, innerException);

/// <summary>A tracking operation that either produced a value or failed for a stated reason.</summary>
public sealed class TrackingResult<TValue>
    where TValue : class
{
    private TrackingResult(TValue? value, TrackingFailureReason? failureReason, string? message)
    {
        Value = value;
        FailureReason = failureReason;
        Message = message;
    }

    public TValue? Value { get; }

    public TrackingFailureReason? FailureReason { get; }

    /// <summary>Diagnostic detail for an invalid request. Never used for the other reasons.</summary>
    public string? Message { get; }

    public bool Succeeded => Value is not null;

    public static TrackingResult<TValue> Success(TValue value) => new(value, null, null);

    public static TrackingResult<TValue> Failure(TrackingFailureReason reason, string? message = null) =>
        new(null, reason, message);
}

/// <summary>A journey, and whether this call is the one that created it.</summary>
public sealed record StartedJourney(Journey Journey, bool WasCreated);

/// <summary>
/// Which journeys a history request wants.
/// </summary>
/// <remarks>
/// <para>
/// Both bounds are optional, and an absent bound means unbounded rather than a default window.
/// A history screen that silently showed only the last month would make older journeys look
/// deleted.
/// </para>
/// <para>
/// <strong>A journey matches when it overlaps the window, not when it started inside it.</strong>
/// A walk that began at 23:40 and ended at 00:20 belongs to both of those days, and asking for
/// either of them should find it. Matching on the start alone would hide it from the later day
/// entirely, which is the sort of absence a user reads as lost data. A journey that is still
/// recording has no end yet and therefore overlaps any window that has not finished before it
/// began.
/// </para>
/// </remarks>
public sealed record JourneyListFilter(DateTimeOffset? From, DateTimeOffset? To)
{
    public static readonly JourneyListFilter Unfiltered = new(null, null);
}

/// <summary>A journey together with its gaps, for the detail view.</summary>
public sealed record JourneyWithGaps(Journey Journey, IReadOnlyList<TrackingGap> Gaps);

/// <summary>
/// A journey together with its drawable geometry.
/// </summary>
/// <remarks>
/// The journey travels with the route because the caller needs both and the route was built from
/// it: returning the geometry alone would make the endpoint read the same journey row a second
/// time to label it.
/// </remarks>
public sealed record JourneyWithRoute(Journey Journey, JourneyRoute Route);

/// <summary>
/// The persistence operations journey tracking needs, and nothing more.
/// </summary>
/// <remarks>
/// <para>
/// Every method that reads is scoped by user id rather than taking a journey id on its own.
/// Ownership is therefore enforced by the query, not by a check someone has to remember to
/// write: there is no way to call this interface and accidentally read another user's journey.
/// </para>
/// <para>
/// <see cref="StartOrGetExistingAsync"/> exists for the same reason its authentication
/// counterpart does. Two sync runs can send the same start at once, and the duplicate must be
/// resolved by the unique index rather than by a check-then-insert that races.
/// </para>
/// </remarks>
public interface ITrackingStore
{
    Task<Journey?> FindJourneyAsync(
        Guid userId,
        string clientJourneyId,
        CancellationToken cancellationToken);

    Task<StartedJourney> StartOrGetExistingAsync(Journey journey, CancellationToken cancellationToken);

    /// <summary>
    /// The subset of <paramref name="clientPointIds"/> this user has already stored. Drives
    /// duplicate detection for a retried batch.
    /// </summary>
    Task<HashSet<string>> FindStoredPointIdsAsync(
        Guid userId,
        IReadOnlyCollection<string> clientPointIds,
        CancellationToken cancellationToken);

    void AddPoint(RawLocationPoint point);

    /// <summary>Gaps this user has already stored, keyed by device identifier.</summary>
    Task<Dictionary<string, TrackingGap>> FindStoredGapsAsync(
        Guid userId,
        IReadOnlyCollection<string> clientGapIds,
        CancellationToken cancellationToken);

    void AddGap(TrackingGap gap);

    Task<IReadOnlyList<Journey>> ListJourneysAsync(
        Guid userId,
        JourneyListFilter filter,
        int limit,
        CancellationToken cancellationToken);

    /// <summary>
    /// Every stored fix for one journey, accepted or not.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Rejected fixes are returned too, because the route builder counts them: a route that looks
    /// sparse is explained by the fixes that were thrown out, and that explanation is impossible
    /// if the query discards them before anyone can count them.
    /// </para>
    /// <para>
    /// Scoped by owner as well as by journey, like every other read here, so ownership is enforced
    /// by the query rather than by a check a caller has to remember to write.
    /// </para>
    /// </remarks>
    Task<IReadOnlyList<RawLocationPoint>> ListPointsAsync(
        Guid userId,
        Guid journeyId,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<TrackingGap>> ListGapsAsync(
        Guid userId,
        Guid journeyId,
        CancellationToken cancellationToken);

    Task SaveChangesAsync(CancellationToken cancellationToken);
}
