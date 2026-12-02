using Asp.Versioning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MomentPath.Application.Tracking;
using MomentPath.Contracts.Common;
using MomentPath.Contracts.Tracking;
using MomentPath.Domain.Tracking;
using MomentPath.Infrastructure.Authentication;

namespace MomentPath.Api.Controllers;

/// <summary>
/// Journey recording: the lifecycle of a journey and the ingestion of the location data it
/// produced.
/// </summary>
/// <remarks>
/// <para>
/// Every route is addressed by the <em>device-generated</em> journey identifier, not a server
/// one. That is what lets recording start with no network at all: the device owns the identifier
/// from the first fix, and the server adopts it when the queue drains.
/// </para>
/// <para>
/// The owner is always taken from the validated access token. No endpoint here accepts a user
/// identifier, so there is no parameter through which one account could read or write another
/// account's journeys. Journeys are exact-location data and are owner-only in this phase; there
/// is deliberately no shared or public projection of them yet.
/// </para>
/// </remarks>
[ApiController]
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/journeys")]
[Authorize]
public sealed class JourneysController(JourneyService journeys) : ControllerBase
{
    /// <summary>
    /// Starts a journey, or adopts the one this device already started.
    /// </summary>
    /// <remarks>
    /// Returns 201 the first time and 200 for a repeat, so a device whose response was lost can
    /// retry safely and still learn which of the two happened.
    /// </remarks>
    [HttpPost]
    [ProducesResponseType<JourneySummaryResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType<JourneySummaryResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> Start(
        [FromBody] StartJourneyRequest request,
        CancellationToken cancellationToken)
    {
        if (CurrentUserId() is not { } userId)
        {
            return UnauthenticatedToken();
        }

        var result = await journeys.StartAsync(
            userId,
            request.ClientJourneyId,
            request.ProfileName,
            request.StartedAt,
            cancellationToken);

        if (!result.Succeeded)
        {
            return Failure(result.FailureReason!.Value, result.Message);
        }

        var started = result.Value!;
        var body = ToSummary(started.Journey);

        return started.WasCreated
            ? Created($"/api/v1/journeys/{started.Journey.ClientJourneyId}", body)
            : Ok(body);
    }

    /// <summary>
    /// Stores a batch of recorded fixes and tracking gaps.
    /// </summary>
    /// <remarks>
    /// Idempotent per point and per gap, keyed on the device identifiers. Re-sending a batch
    /// reports its points as duplicates rather than storing them twice or failing, which is what
    /// makes a retry after an ambiguous failure safe.
    /// </remarks>
    [HttpPost("{clientJourneyId}/points")]
    [ProducesResponseType<AppendTrackingDataResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Append(
        string clientJourneyId,
        [FromBody] AppendTrackingDataRequest request,
        CancellationToken cancellationToken)
    {
        if (CurrentUserId() is not { } userId)
        {
            return UnauthenticatedToken();
        }

        var result = await journeys.AppendAsync(
            userId,
            clientJourneyId,
            [.. request.Points.Select(ToInput)],
            [.. request.Gaps.Select(ToInput)],
            cancellationToken);

        if (!result.Succeeded)
        {
            return Failure(result.FailureReason!.Value, result.Message);
        }

        var outcome = result.Value!;

        return Ok(new AppendTrackingDataResponse(
            outcome.PointsStored,
            outcome.PointsDuplicate,
            [.. outcome.PointsRejected.Select(rejected => new RejectedPointResponse(
                rejected.ClientPointId,
                ToDto(rejected.Reason)))],
            outcome.GapsStored,
            outcome.GapsUpdated,
            ToSummary(outcome.Journey)));
    }

    /// <summary>Pauses recording. A no-op if already paused, so a retry is safe.</summary>
    [HttpPost("{clientJourneyId}/pause")]
    [ProducesResponseType<JourneySummaryResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status409Conflict)]
    public Task<IActionResult> Pause(string clientJourneyId, CancellationToken cancellationToken) =>
        MutateAsync(
            (userId, ct) => journeys.PauseAsync(userId, clientJourneyId, ct),
            cancellationToken);

    /// <summary>Resumes recording. A no-op if already recording.</summary>
    [HttpPost("{clientJourneyId}/resume")]
    [ProducesResponseType<JourneySummaryResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status409Conflict)]
    public Task<IActionResult> Resume(string clientJourneyId, CancellationToken cancellationToken) =>
        MutateAsync(
            (userId, ct) => journeys.ResumeAsync(userId, clientJourneyId, ct),
            cancellationToken);

    /// <summary>
    /// Stops a journey, permanently.
    /// </summary>
    /// <remarks>
    /// Idempotent, and deliberately does not move the end time on a repeat: the first stop is
    /// when the user actually stopped, and a retried request must not rewrite that.
    /// </remarks>
    [HttpPost("{clientJourneyId}/complete")]
    [ProducesResponseType<JourneySummaryResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status404NotFound)]
    public Task<IActionResult> Complete(
        string clientJourneyId,
        [FromBody] CompleteJourneyRequest request,
        CancellationToken cancellationToken) =>
        MutateAsync(
            (userId, ct) => journeys.CompleteAsync(userId, clientJourneyId, request.EndedAt, ct),
            cancellationToken);

    /// <summary>The signed-in user's journeys, newest first.</summary>
    /// <remarks>
    /// <para>
    /// <c>from</c> and <c>to</c> narrow the list to journeys that <em>overlap</em> that window,
    /// not to those that started inside it, so a journey that crossed midnight is found by a
    /// request for either day. Either bound may be omitted, and omitting both returns the most
    /// recent journeys.
    /// </para>
    /// <para>
    /// A window given the wrong way round returns an empty list rather than being silently
    /// swapped: answering a different question than the one asked is worse than answering nothing.
    /// </para>
    /// </remarks>
    [HttpGet]
    [ProducesResponseType<JourneyListResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> List(
        [FromQuery] DateTimeOffset? from,
        [FromQuery] DateTimeOffset? to,
        [FromQuery] int? limit,
        CancellationToken cancellationToken)
    {
        if (CurrentUserId() is not { } userId)
        {
            return UnauthenticatedToken();
        }

        var found = await journeys.ListAsync(
            userId,
            new JourneyListFilter(from, to),
            limit,
            cancellationToken);

        return Ok(new JourneyListResponse([.. found.Select(ToSummary)]));
    }

    /// <summary>One journey with its tracking gaps.</summary>
    [HttpGet("{clientJourneyId}")]
    [ProducesResponseType<JourneyDetailResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Get(
        string clientJourneyId,
        CancellationToken cancellationToken)
    {
        if (CurrentUserId() is not { } userId)
        {
            return UnauthenticatedToken();
        }

        var result = await journeys.GetAsync(userId, clientJourneyId, cancellationToken);

        if (!result.Succeeded)
        {
            return Failure(result.FailureReason!.Value, result.Message);
        }

        var detail = result.Value!;

        return Ok(new JourneyDetailResponse(
            ToSummary(detail.Journey),
            [.. detail.Gaps.Select(gap => new TrackingGapResponse(
                gap.ClientGapId,
                gap.StartedAt,
                gap.EndedAt,
                ToDto(gap.Reason)))]));
    }

    /// <summary>
    /// One journey as drawable geometry, with its gaps and its authoritative statistics.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The response is a list of <em>segments</em>, each of which may be drawn as one unbroken
    /// line. A client must never join two segments: the space between them is a recorded gap, and
    /// bridging it would assert a route nobody observed (P-08).
    /// </para>
    /// <para>
    /// <c>simplifyToleranceMeters</c> thins the geometry for drawing, using Douglas-Peucker. It
    /// cannot change a single figure in <c>statistics</c>, all of which are computed from the full
    /// recorded set before any thinning happens, and the first and last fix of every segment are
    /// always kept. A tolerance below one metre is treated as no request, because it is below GPS
    /// accuracy and could remove nothing meaningful; the applied value is echoed back so a client
    /// never has to guess which happened.
    /// </para>
    /// </remarks>
    [HttpGet("{clientJourneyId}/route")]
    [ProducesResponseType<JourneyRouteResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Route(
        string clientJourneyId,
        [FromQuery] double? simplifyToleranceMeters,
        CancellationToken cancellationToken)
    {
        if (CurrentUserId() is not { } userId)
        {
            return UnauthenticatedToken();
        }

        if (simplifyToleranceMeters is { } requested &&
            (!double.IsFinite(requested) || requested < 0))
        {
            return BadRequest(ApiErrorResponse.Create(
                ErrorCodes.ValidationFailed,
                "simplifyToleranceMeters must be a finite, non-negative number of metres.",
                HttpContext.TraceIdentifier));
        }

        var result = await journeys.GetRouteAsync(
            userId,
            clientJourneyId,
            simplifyToleranceMeters,
            cancellationToken);

        if (!result.Succeeded)
        {
            return Failure(result.FailureReason!.Value, result.Message);
        }

        var found = result.Value!;

        return Ok(ToRouteResponse(found.Journey, found.Route, simplifyToleranceMeters));
    }

    private static JourneyRouteResponse ToRouteResponse(
        Journey journey,
        JourneyRoute route,
        double? requestedTolerance)
    {
        // Echoes the tolerance that was actually applied, which is nothing at all when the
        // request was below the threshold the simplifier acts on.
        var appliedTolerance =
            requestedTolerance is { } tolerance &&
            tolerance >= RouteSimplifier.MinimumToleranceMeters
                ? tolerance
                : (double?)null;

        var statistics = route.Statistics;

        return new JourneyRouteResponse(
            journey.ClientJourneyId,
            ToDto(journey.State),
            journey.ProfileName,
            journey.StartedAt,
            journey.EndedAt,
            appliedTolerance,
            [.. route.Segments.Select(segment => new RouteSegmentResponse(
                segment.Index,
                segment.StartedAt,
                segment.EndedAt,
                segment.DistanceMeters,
                segment.Points.Count,
                [.. segment.Points.Select(point => new RoutePointResponse(
                    point.RecordedAt,
                    point.Latitude,
                    point.Longitude,
                    point.AccuracyMeters))]))],
            [.. route.Gaps.Select(gap => new TrackingGapResponse(
                gap.ClientGapId,
                gap.StartedAt,
                gap.EndedAt,
                ToDto(gap.Reason)))],
            new JourneyStatisticsResponse(
                statistics.DistanceMeters,
                statistics.RecordedDuration.TotalSeconds,
                statistics.ObservedDuration.TotalSeconds,
                statistics.ClosedGapDuration.TotalSeconds,
                statistics.SegmentCount,
                statistics.AcceptedPointCount,
                statistics.ExcludedPointCount,
                statistics.OpenGapCount,
                statistics.AverageSpeedMetersPerSecond,
                statistics.MaxReportedSpeedMetersPerSecond,
                statistics.Bounds is { } bounds
                    ? new RouteBoundsResponse(
                        bounds.MinLatitude,
                        bounds.MinLongitude,
                        bounds.MaxLatitude,
                        bounds.MaxLongitude)
                    : null));
    }

    private async Task<IActionResult> MutateAsync(
        Func<Guid, CancellationToken, Task<TrackingResult<Journey>>> operation,
        CancellationToken cancellationToken)
    {
        if (CurrentUserId() is not { } userId)
        {
            return UnauthenticatedToken();
        }

        var result = await operation(userId, cancellationToken);

        return result.Succeeded
            ? Ok(ToSummary(result.Value!))
            : Failure(result.FailureReason!.Value, result.Message);
    }

    private Guid? CurrentUserId() => JwtTokenService.ReadIdentity(User)?.UserId;

    private IActionResult UnauthenticatedToken() => Unauthorized(ApiErrorResponse.Create(
        ErrorCodes.Unauthenticated,
        "The access token is missing required claims.",
        HttpContext.TraceIdentifier));

    private IActionResult Failure(TrackingFailureReason reason, string? message)
    {
        var traceId = HttpContext.TraceIdentifier;

        return reason switch
        {
            // Not found rather than forbidden, deliberately. A journey belonging to another
            // account must be indistinguishable from one that does not exist, or the endpoint
            // becomes a way to discover that a given identifier is in use.
            TrackingFailureReason.JourneyNotFound => NotFound(ApiErrorResponse.Create(
                ErrorCodes.NotFound,
                "No journey with that identifier exists for this account.",
                traceId)),

            TrackingFailureReason.JourneyCompleted => Conflict(ApiErrorResponse.Create(
                ErrorCodes.Conflict,
                "This journey has been stopped and cannot be changed.",
                traceId)),

            TrackingFailureReason.ConcurrentWrite => Conflict(ApiErrorResponse.Create(
                ErrorCodes.Conflict,
                "Part of this batch was written concurrently. Retry the batch.",
                traceId)),

            _ => BadRequest(ApiErrorResponse.Create(
                ErrorCodes.ValidationFailed,
                message ?? "The request was not accepted.",
                traceId)),
        };
    }

    private static LocationPointInput ToInput(LocationPointPayload payload) => new(
        payload.ClientPointId,
        payload.RecordedAt,
        payload.Latitude,
        payload.Longitude,
        payload.AccuracyMeters,
        payload.AltitudeMeters,
        payload.SpeedMetersPerSecond,
        payload.HeadingDegrees,
        payload.IsMocked,
        ToDomain(payload.ExclusionReason));

    private static TrackingGapInput ToInput(TrackingGapPayload payload) => new(
        payload.ClientGapId,
        payload.StartedAt,
        payload.EndedAt,
        ToDomain(payload.Reason));

    private static JourneySummaryResponse ToSummary(Journey journey) => new(
        journey.ClientJourneyId,
        ToDto(journey.State),
        journey.ProfileName,
        journey.StartedAt,
        journey.EndedAt,
        journey.PointCount,
        journey.AcceptedPointCount,
        journey.GapCount,
        journey.DistanceMeters,
        journey.LastAcceptedAt,
        journey.UpdatedAt);

    // The wire enums and the domain enums are mapped explicitly rather than cast. They happen to
    // share names and values today; an exhaustive switch is what makes a future divergence a
    // compile error instead of a silently wrong value on a device.
    private static JourneyStateDto ToDto(JourneyState state) => state switch
    {
        JourneyState.Recording => JourneyStateDto.Recording,
        JourneyState.Paused => JourneyStateDto.Paused,
        JourneyState.Completed => JourneyStateDto.Completed,
        _ => throw new ArgumentOutOfRangeException(nameof(state), state, "Unmapped journey state."),
    };

    private static TrackingGapReasonDto ToDto(TrackingGapReason reason) => reason switch
    {
        TrackingGapReason.Unknown => TrackingGapReasonDto.Unknown,
        TrackingGapReason.UserPaused => TrackingGapReasonDto.UserPaused,
        TrackingGapReason.PermissionRevoked => TrackingGapReasonDto.PermissionRevoked,
        TrackingGapReason.LocationServicesDisabled => TrackingGapReasonDto.LocationServicesDisabled,
        TrackingGapReason.ServiceStopped => TrackingGapReasonDto.ServiceStopped,
        TrackingGapReason.AppRestarted => TrackingGapReasonDto.AppRestarted,
        TrackingGapReason.NoFixAvailable => TrackingGapReasonDto.NoFixAvailable,
        _ => TrackingGapReasonDto.Unknown,
    };

    private static PointRejectionReasonDto ToDto(PointRejectionReason reason) => reason switch
    {
        PointRejectionReason.OutsideJourneyWindow => PointRejectionReasonDto.OutsideJourneyWindow,
        PointRejectionReason.Invalid => PointRejectionReasonDto.Invalid,
        _ => PointRejectionReasonDto.Invalid,
    };

    private static TrackingGapReason ToDomain(TrackingGapReasonDto reason) => reason switch
    {
        TrackingGapReasonDto.UserPaused => TrackingGapReason.UserPaused,
        TrackingGapReasonDto.PermissionRevoked => TrackingGapReason.PermissionRevoked,
        TrackingGapReasonDto.LocationServicesDisabled => TrackingGapReason.LocationServicesDisabled,
        TrackingGapReasonDto.ServiceStopped => TrackingGapReason.ServiceStopped,
        TrackingGapReasonDto.AppRestarted => TrackingGapReason.AppRestarted,
        TrackingGapReasonDto.NoFixAvailable => TrackingGapReason.NoFixAvailable,
        _ => TrackingGapReason.Unknown,
    };

    private static LocationExclusionReason? ToDomain(LocationExclusionReasonDto? reason) => reason switch
    {
        null => null,
        LocationExclusionReasonDto.LowAccuracy => LocationExclusionReason.LowAccuracy,
        LocationExclusionReasonDto.ImplausibleSpeed => LocationExclusionReason.ImplausibleSpeed,
        LocationExclusionReasonDto.OutOfOrderTimestamp => LocationExclusionReason.OutOfOrderTimestamp,
        LocationExclusionReasonDto.MockLocation => LocationExclusionReason.MockLocation,
        LocationExclusionReasonDto.InvalidCoordinate => LocationExclusionReason.InvalidCoordinate,
        _ => LocationExclusionReason.LowAccuracy,
    };
}
