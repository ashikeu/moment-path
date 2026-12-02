using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace MomentPath.Contracts.Tracking;

/// <summary>
/// Where a journey stands, on the wire.
/// </summary>
/// <remarks>
/// Declared here rather than reusing the domain enum. These names are part of the published
/// contract and clients branch on them, so renaming a domain concept must not silently change
/// what devices receive.
/// </remarks>
[JsonConverter(typeof(JsonStringEnumConverter<JourneyStateDto>))]
public enum JourneyStateDto
{
    [JsonStringEnumMemberName("recording")]
    Recording = 1,
    [JsonStringEnumMemberName("paused")]
    Paused = 2,
    [JsonStringEnumMemberName("completed")]
    Completed = 3,
}

/// <summary>Why a stretch of a journey has no location data. Part of the published contract.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<TrackingGapReasonDto>))]
public enum TrackingGapReasonDto
{
    [JsonStringEnumMemberName("unknown")]
    Unknown = 0,
    [JsonStringEnumMemberName("userPaused")]
    UserPaused = 1,
    [JsonStringEnumMemberName("permissionRevoked")]
    PermissionRevoked = 2,
    [JsonStringEnumMemberName("locationServicesDisabled")]
    LocationServicesDisabled = 3,
    [JsonStringEnumMemberName("serviceStopped")]
    ServiceStopped = 4,
    [JsonStringEnumMemberName("appRestarted")]
    AppRestarted = 5,
    [JsonStringEnumMemberName("noFixAvailable")]
    NoFixAvailable = 6,
}

/// <summary>
/// Why the device judged a fix unusable for route geometry. Part of the published contract.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<LocationExclusionReasonDto>))]
public enum LocationExclusionReasonDto
{
    [JsonStringEnumMemberName("lowAccuracy")]
    LowAccuracy = 1,
    [JsonStringEnumMemberName("implausibleSpeed")]
    ImplausibleSpeed = 2,
    [JsonStringEnumMemberName("outOfOrderTimestamp")]
    OutOfOrderTimestamp = 3,
    [JsonStringEnumMemberName("mockLocation")]
    MockLocation = 4,
    [JsonStringEnumMemberName("invalidCoordinate")]
    InvalidCoordinate = 5,
}

[JsonConverter(typeof(JsonStringEnumConverter<PointRejectionReasonDto>))]
public enum PointRejectionReasonDto
{
    [JsonStringEnumMemberName("outsideJourneyWindow")]
    OutsideJourneyWindow = 1,
    [JsonStringEnumMemberName("invalid")]
    Invalid = 2,
}

/// <summary>
/// Device-generated identifier constraints, in one place so request and route validation agree.
/// </summary>
public static class TrackingLimits
{
    public const int ClientIdMaxLength = 64;

    /// <summary>
    /// Letters, digits, hyphen and underscore. Enough for a GUID in any format, and nothing that
    /// needs escaping in a URL.
    /// </summary>
    public const string ClientIdPattern = "^[A-Za-z0-9_-]{1,64}$";

    /// <summary>
    /// Most points in one request.
    /// </summary>
    /// <remarks>
    /// A ceiling matters because the device can accumulate hours of offline recording. 200 points
    /// is a few minutes of accuracy-first sampling or hours of battery-first sampling, keeps the
    /// request small enough to survive a slow tunnel, and keeps a failed batch cheap to retry.
    /// </remarks>
    public const int MaxPointsPerRequest = 200;

    public const int MaxGapsPerRequest = 50;

    public const int ProfileNameMaxLength = 32;
}

/// <summary>
/// Starts a journey. The identifier is generated on the device, before any network call, so that
/// recording can begin offline.
/// </summary>
public sealed class StartJourneyRequest
{
    [Required(AllowEmptyStrings = false)]
    [RegularExpression(TrackingLimits.ClientIdPattern)]
    public string ClientJourneyId { get; init; } = string.Empty;

    /// <summary>
    /// The tracking profile in force. Recorded so that a sparse route can be explained by the
    /// settings that produced it rather than looking like lost data.
    /// </summary>
    [Required(AllowEmptyStrings = false)]
    [StringLength(TrackingLimits.ProfileNameMaxLength, MinimumLength = 1)]
    public string ProfileName { get; init; } = string.Empty;

    /// <summary>
    /// When the user pressed start, by the device clock. The server does not substitute its own
    /// time: the journey may be reported hours after it began.
    /// </summary>
    [Required]
    public DateTimeOffset StartedAt { get; init; }
}

public sealed class LocationPointPayload
{
    [Required(AllowEmptyStrings = false)]
    [RegularExpression(TrackingLimits.ClientIdPattern)]
    public string ClientPointId { get; init; } = string.Empty;

    [Required]
    public DateTimeOffset RecordedAt { get; init; }

    [Range(-90, 90)]
    public double Latitude { get; init; }

    [Range(-180, 180)]
    public double Longitude { get; init; }

    /// <summary>Horizontal accuracy radius in metres, as the platform reported it.</summary>
    [Range(0, 100_000)]
    public double AccuracyMeters { get; init; }

    public double? AltitudeMeters { get; init; }

    public double? SpeedMetersPerSecond { get; init; }

    public double? HeadingDegrees { get; init; }

    /// <summary>True when the platform reported the fix as coming from a mock provider.</summary>
    public bool IsMocked { get; init; }

    /// <summary>
    /// Null when the device's quality pipeline accepted this fix for route geometry. The point is
    /// stored either way; this records the judgement, it does not request a deletion.
    /// </summary>
    public LocationExclusionReasonDto? ExclusionReason { get; init; }
}

public sealed class TrackingGapPayload
{
    [Required(AllowEmptyStrings = false)]
    [RegularExpression(TrackingLimits.ClientIdPattern)]
    public string ClientGapId { get; init; } = string.Empty;

    [Required]
    public DateTimeOffset StartedAt { get; init; }

    /// <summary>Omitted while the gap is still open. Sent again, with an end, once it closes.</summary>
    public DateTimeOffset? EndedAt { get; init; }

    public TrackingGapReasonDto Reason { get; init; } = TrackingGapReasonDto.Unknown;
}

/// <summary>
/// One synchronisation batch: the raw fixes recorded since the last successful batch, and any
/// gaps opened or closed in that time.
/// </summary>
/// <remarks>
/// Points and gaps travel together because they describe the same stretch of time and must not
/// be able to disagree. Sending them separately would allow a journey to have points for a
/// period the device had already reported as a gap.
/// </remarks>
public sealed class AppendTrackingDataRequest
{
    [MaxLength(TrackingLimits.MaxPointsPerRequest)]
    public IReadOnlyList<LocationPointPayload> Points { get; init; } = [];

    [MaxLength(TrackingLimits.MaxGapsPerRequest)]
    public IReadOnlyList<TrackingGapPayload> Gaps { get; init; } = [];
}

/// <summary>Stops a journey. Terminal: a completed journey never reopens.</summary>
public sealed class CompleteJourneyRequest
{
    /// <summary>When the user pressed stop, by the device clock.</summary>
    [Required]
    public DateTimeOffset EndedAt { get; init; }
}

/// <summary>
/// A journey as the owner sees it.
/// </summary>
/// <remarks>
/// <para>
/// Owner-only by construction. There is no public or Earth Mate projection of a journey in this
/// phase, and when sharing arrives it will be a separate type rather than this one with a flag,
/// as the approved privacy-by-type decision requires (A-01).
/// </para>
/// <para>
/// <paramref name="DistanceMeters"/> is explicitly approximate. It accumulates from fixes that
/// arrived in order, so a journey still synchronising will report less than its final length.
/// It is labelled rather than hidden, because showing a settling number as final would be the
/// dishonest option.
/// </para>
/// </remarks>
public sealed record JourneySummaryResponse(
    string ClientJourneyId,
    JourneyStateDto State,
    string ProfileName,
    DateTimeOffset StartedAt,
    DateTimeOffset? EndedAt,
    int PointCount,
    int AcceptedPointCount,
    int GapCount,
    double DistanceMeters,
    DateTimeOffset? LastAcceptedAt,
    DateTimeOffset UpdatedAt);

public sealed record TrackingGapResponse(
    string ClientGapId,
    DateTimeOffset StartedAt,
    DateTimeOffset? EndedAt,
    TrackingGapReasonDto Reason);

public sealed record JourneyDetailResponse(
    JourneySummaryResponse Journey,
    IReadOnlyList<TrackingGapResponse> Gaps);

public sealed record JourneyListResponse(IReadOnlyList<JourneySummaryResponse> Journeys);

/// <summary>
/// One position on a drawn route.
/// </summary>
/// <remarks>
/// Property names are short because a route is the one response in this API that repeats a
/// structure thousands of times, and the names are a large fraction of the bytes. Nothing else
/// about the contract is abbreviated.
/// </remarks>
public sealed record RoutePointResponse(
    DateTimeOffset At,
    double Lat,
    double Lon,
    double Acc);

/// <summary>
/// A stretch that may be drawn as one unbroken line.
/// </summary>
/// <remarks>
/// <para>
/// The client draws one polyline per segment and never joins two of them. That is the wire-level
/// expression of P-08: a gap is not rendered as a line, so the contract does not hand clients a
/// single point list they would have to know how to break.
/// </para>
/// <para>
/// <paramref name="DistanceMeters"/> is always the distance over this segment's <em>full</em>
/// recorded fixes, even when <paramref name="Points"/> has been thinned for drawing. The two are
/// deliberately allowed to disagree: one is a measurement, the other is a picture.
/// </para>
/// </remarks>
public sealed record RouteSegmentResponse(
    int Index,
    DateTimeOffset StartedAt,
    DateTimeOffset EndedAt,
    double DistanceMeters,
    int PointCount,
    IReadOnlyList<RoutePointResponse> Points);

public sealed record RouteBoundsResponse(
    double MinLatitude,
    double MinLongitude,
    double MaxLatitude,
    double MaxLongitude);

/// <summary>
/// The authoritative figures for a journey.
/// </summary>
/// <remarks>
/// <para>
/// These supersede <see cref="JourneySummaryResponse.DistanceMeters"/>, which is a running total
/// accumulated as batches arrive and which also counts the straight line across a gap. The figure
/// here is recomputed from the whole stored set with the gaps known, so it is both stable and
/// gap-aware, and it is usually the smaller of the two.
/// </para>
/// <para>
/// Every nullable field here is absent because the answer is genuinely unknown, never because it
/// happens to be zero. <paramref name="MaxReportedSpeedMetersPerSecond"/> is absent when the
/// platform never reported a speed, which is not the same as standing still, and
/// <paramref name="Bounds"/> is absent when there is no accepted fix to bound.
/// </para>
/// </remarks>
public sealed record JourneyStatisticsResponse(
    double DistanceMeters,
    double RecordedDurationSeconds,
    double ObservedDurationSeconds,
    double ClosedGapDurationSeconds,
    int SegmentCount,
    int AcceptedPointCount,
    int ExcludedPointCount,
    int OpenGapCount,
    double? AverageSpeedMetersPerSecond,
    double? MaxReportedSpeedMetersPerSecond,
    RouteBoundsResponse? Bounds);

/// <summary>
/// A journey as a map can draw it.
/// </summary>
/// <remarks>
/// <paramref name="SimplifyToleranceMeters"/> echoes what was actually applied rather than what
/// was asked for: a request below the minimum is treated as no request, and a client that assumed
/// otherwise would misreport the geometry it is holding. Null means the full recorded geometry was
/// returned.
/// </remarks>
public sealed record JourneyRouteResponse(
    string ClientJourneyId,
    JourneyStateDto State,
    string ProfileName,
    DateTimeOffset StartedAt,
    DateTimeOffset? EndedAt,
    double? SimplifyToleranceMeters,
    IReadOnlyList<RouteSegmentResponse> Segments,
    IReadOnlyList<TrackingGapResponse> Gaps,
    JourneyStatisticsResponse Statistics);

public sealed record RejectedPointResponse(string ClientPointId, PointRejectionReasonDto Reason);

/// <summary>
/// What the server did with a batch.
/// </summary>
/// <remarks>
/// <paramref name="PointsDuplicate"/> is a success, not a warning: it is what a retry whose first
/// attempt actually landed looks like. <paramref name="PointsRejected"/> lists each point the
/// server would not store, by device identifier, so the device can surface it rather than
/// retrying forever or discarding it quietly.
/// </remarks>
public sealed record AppendTrackingDataResponse(
    int PointsStored,
    int PointsDuplicate,
    IReadOnlyList<RejectedPointResponse> PointsRejected,
    int GapsStored,
    int GapsUpdated,
    JourneySummaryResponse Journey);
