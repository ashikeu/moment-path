using MomentPath.Domain.Common;

namespace MomentPath.Domain.Tracking;

/// <summary>
/// One location fix exactly as the device sampled it.
/// <para>
/// This is the bottom tier of the approved three-tier location model (A-03): append-only,
/// exact, owner-only, and never rewritten. Nothing in this entity is mutable after creation,
/// and there is deliberately no method to correct or smooth a point. Derived geometry is built
/// from these rows in a later phase; the rows themselves survive it.
/// </para>
/// <para>
/// <see cref="ExclusionReason"/> records the judgement the device's quality pipeline reached
/// about the fix without acting on it. A fix with a reason is still stored, with its original
/// coordinates and timestamp, so that a route which looks wrong can be explained rather than
/// guessed at.
/// </para>
/// </summary>
public sealed class RawLocationPoint
{
    /// <summary>
    /// How far ahead of the server clock a device timestamp may be.
    /// </summary>
    /// <remarks>
    /// Device clocks are not trustworthy, and <see cref="RecordedAt"/> is the device's own
    /// timestamp because it is the only source for when the fix actually happened. A generous
    /// window is allowed for clock drift and time-zone confusion, while a wildly future
    /// timestamp is refused outright, because it would place the fix beyond every future query.
    /// </remarks>
    public static readonly TimeSpan MaxClockSkewAhead = TimeSpan.FromHours(24);

    private RawLocationPoint()
    {
    }

    private RawLocationPoint(
        Guid id,
        Guid journeyId,
        Guid userId,
        string clientPointId,
        DateTimeOffset recordedAt,
        double latitude,
        double longitude,
        double accuracyMeters,
        double? altitudeMeters,
        double? speedMetersPerSecond,
        double? headingDegrees,
        bool isMocked,
        LocationExclusionReason? exclusionReason,
        DateTimeOffset receivedAt)
    {
        Id = id;
        JourneyId = journeyId;
        UserId = userId;
        ClientPointId = clientPointId;
        RecordedAt = recordedAt;
        Latitude = latitude;
        Longitude = longitude;
        AccuracyMeters = accuracyMeters;
        AltitudeMeters = altitudeMeters;
        SpeedMetersPerSecond = speedMetersPerSecond;
        HeadingDegrees = headingDegrees;
        IsMocked = isMocked;
        ExclusionReason = exclusionReason;
        ReceivedAt = receivedAt;
    }

    public Guid Id { get; private set; }

    public Guid JourneyId { get; private set; }

    /// <summary>
    /// Denormalised from the journey on purpose: the idempotency index is per user, and every
    /// read of this table is owner-scoped, so the owner must be on the row itself rather than
    /// reachable only through a join.
    /// </summary>
    public Guid UserId { get; private set; }

    /// <summary>
    /// The device-generated identifier that makes synchronisation idempotent. Unique per user,
    /// so a retried batch cannot create duplicate points (A-03).
    /// </summary>
    public string ClientPointId { get; private set; } = string.Empty;

    /// <summary>When the fix happened, by the device clock. Never overwritten with server time.</summary>
    public DateTimeOffset RecordedAt { get; private set; }

    public double Latitude { get; private set; }

    public double Longitude { get; private set; }

    /// <summary>Horizontal accuracy radius in metres, as reported by the platform.</summary>
    public double AccuracyMeters { get; private set; }

    public double? AltitudeMeters { get; private set; }

    public double? SpeedMetersPerSecond { get; private set; }

    public double? HeadingDegrees { get; private set; }

    /// <summary>
    /// True when the platform reported the fix as coming from a mock provider. Kept rather than
    /// discarded, because a journey built from mock fixes must be identifiable as such.
    /// </summary>
    public bool IsMocked { get; private set; }

    /// <summary>Null when the fix is usable for route geometry.</summary>
    public LocationExclusionReason? ExclusionReason { get; private set; }

    /// <summary>When the server stored the fix. Server clock, for diagnosing sync delay.</summary>
    public DateTimeOffset ReceivedAt { get; private set; }

    public Journey? Journey { get; private set; }

    public bool IsAccepted => ExclusionReason is null;

    public static RawLocationPoint Create(
        Guid journeyId,
        Guid userId,
        string clientPointId,
        DateTimeOffset recordedAt,
        double latitude,
        double longitude,
        double accuracyMeters,
        double? altitudeMeters,
        double? speedMetersPerSecond,
        double? headingDegrees,
        bool isMocked,
        LocationExclusionReason? exclusionReason,
        DateTimeOffset receivedAt)
    {
        if (journeyId == Guid.Empty)
        {
            throw new DomainException("A location point must belong to a journey.");
        }

        if (userId == Guid.Empty)
        {
            throw new DomainException("A location point must belong to a user.");
        }

        var clientId = Journey.NormaliseClientId(clientPointId, "point");

        if (!Geo.IsValidLatitude(latitude) || !Geo.IsValidLongitude(longitude))
        {
            throw new DomainException(
                "A location point must have a latitude within ±90 and a longitude within ±180.");
        }

        if (!double.IsFinite(accuracyMeters) || accuracyMeters < 0)
        {
            throw new DomainException("Accuracy must be a finite, non-negative number of metres.");
        }

        if (recordedAt > receivedAt.Add(MaxClockSkewAhead))
        {
            throw new DomainException(
                "A location point cannot be recorded more than 24 hours ahead of server time.");
        }

        return new RawLocationPoint(
            Guid.CreateVersion7(),
            journeyId,
            userId,
            clientId,
            recordedAt,
            latitude,
            longitude,
            accuracyMeters,
            Finite(altitudeMeters),
            NonNegativeOrNull(speedMetersPerSecond),
            NormaliseHeading(headingDegrees),
            isMocked,
            exclusionReason,
            receivedAt);
    }

    private static double? Finite(double? value) =>
        value is { } number && double.IsFinite(number) ? number : null;

    /// <summary>
    /// Drops a negative speed rather than failing the point. Android reports -1 when it has no
    /// speed estimate, and one absent optional field is no reason to refuse a real fix.
    /// </summary>
    private static double? NonNegativeOrNull(double? value) =>
        value is { } number && double.IsFinite(number) && number >= 0 ? number : null;

    /// <summary>
    /// Keeps a bearing within 0–360, dropping it when the platform reported none.
    /// </summary>
    private static double? NormaliseHeading(double? value)
    {
        if (value is not { } heading || !double.IsFinite(heading))
        {
            return null;
        }

        var wrapped = heading % 360;

        return wrapped < 0 ? wrapped + 360 : wrapped;
    }
}
