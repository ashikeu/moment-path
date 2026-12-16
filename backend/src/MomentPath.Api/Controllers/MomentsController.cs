using Asp.Versioning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MomentPath.Application.Moments;
using MomentPath.Contracts.Common;
using MomentPath.Contracts.Moments;
using MomentPath.Domain.Moments;
using MomentPath.Domain.Privacy;
using MomentPath.Infrastructure.Authentication;

namespace MomentPath.Api.Controllers;

/// <summary>
/// Your Moment: capturing an occasion at a place, and everything that can be done to one after.
/// </summary>
/// <remarks>
/// <para>
/// Every route is addressed by the <em>device-generated</em> Moment identifier, for the reason the
/// journey endpoints give: the device owns the identifier from the moment the shutter is pressed,
/// so a capture can be queued with no network and adopted when the queue drains. Capture is
/// idempotent on it, and a retry resolves to the Moment the first attempt created.
/// </para>
/// <para>
/// The owner is always taken from the validated access token. No endpoint here accepts a user
/// identifier, so there is no parameter through which one account could read or write another's
/// Moments - and a Moment belonging to somebody else is reported as not found rather than
/// forbidden, so these routes cannot be used to discover that an identifier is in use.
/// </para>
/// <para>
/// <strong>Everything these endpoints enforce is enforced on the server.</strong> The allowance,
/// the ceiling, whether a rewarded ad was watched, how long a video runs: none of it is taken from
/// the request. A client can ask what an upload would cost (<c>GET allowance</c>) and it should,
/// because the worst moment to learn that an upload needs an ad is once the photo has been taken -
/// but the answer is advice for a screen, not a permission the server then honours.
/// </para>
/// </remarks>
[ApiController]
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/moments")]
[Authorize]
public sealed class MomentsController(MomentService moments) : ControllerBase
{
    /// <summary>What the next upload at a place would cost, before the camera opens.</summary>
    /// <remarks>
    /// Asked with where the user is now, and answered about the anchor nearest to that within
    /// 100 m. No anchor near means the allowance is whole, which is the ordinary case.
    /// </remarks>
    [HttpGet("allowance")]
    [ProducesResponseType<MomentAllowanceResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> Allowance(
        [FromQuery] double latitude,
        [FromQuery] double longitude,
        CancellationToken cancellationToken)
    {
        if (CurrentUserId() is not { } userId)
        {
            return UnauthenticatedToken();
        }

        var result = await moments.GetAllowanceAsync(
            userId,
            latitude,
            longitude,
            cancellationToken);

        if (!result.Succeeded)
        {
            return Failure(result.FailureReason!.Value, result.Message);
        }

        var allowance = result.Value!;

        return Ok(new MomentAllowanceResponse(
            allowance.LocationId,
            ToDto(allowance.NextUpload),
            ToDto(allowance.NextReplacement),
            allowance.FreeUploadsRemaining,
            allowance.StoredMediaCount,
            allowance.CapacityRemaining,
            MomentLimits.SameLocationRadiusMeters));
    }

    /// <summary>Stores a capture: text, one photo or video, or both.</summary>
    /// <remarks>
    /// <para>
    /// A multipart form, not JSON. The scalar fields are described by
    /// <see cref="CaptureMomentFields"/>; the file, if there is one, is the part named
    /// <c>media</c>. Base64 in a JSON body would inflate every upload by a third and force the
    /// whole of it into memory before a single field could be checked.
    /// </para>
    /// <para>
    /// Returns 201 the first time and 200 for a repeat, so a device whose response was lost can
    /// retry safely and still learn which of the two happened. A retry's bytes are discarded
    /// rather than stored a second time.
    /// </para>
    /// </remarks>
    [HttpPost]
    [RequestSizeLimit(MaxRequestBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = MaxRequestBytes)]
    [ProducesResponseType<MomentResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType<MomentResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status413PayloadTooLarge)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status415UnsupportedMediaType)]
    public async Task<IActionResult> Capture(
        [FromForm] CaptureMomentFields fields,
        IFormFile? media,
        CancellationToken cancellationToken)
    {
        if (CurrentUserId() is not { } userId)
        {
            return UnauthenticatedToken();
        }

        // The stream is opened here and closed here, whatever happens below. The service reads it
        // once, straight to disk, and never holds the bytes.
        await using var content = media?.OpenReadStream();

        var result = await moments.CaptureAsync(
            userId,
            new CaptureMomentRequest(
                fields.ClientMomentId,
                fields.CapturedAt,
                fields.Latitude,
                fields.Longitude,
                fields.AccuracyMeters,
                fields.IsMocked,
                ToDomain(fields.Visibility),
                fields.Text,
                content is null ? null : new MediaUpload(media!.ContentType, content),
                fields.PlaceNeverPublic),
            cancellationToken);

        if (!result.Succeeded)
        {
            return Failure(result.FailureReason!.Value, result.Message);
        }

        var captured = result.Value!;
        var body = ToResponse(captured.Moment);

        return captured.WasCreated
            ? Created($"/api/v1/moments/{captured.Moment.ClientMomentId}", body)
            : Ok(body);
    }

    /// <summary>The signed-in user's Moments, newest capture first.</summary>
    /// <remarks>
    /// <c>from</c> and <c>to</c> narrow the list by capture time, and either may be omitted;
    /// omitting both returns the most recent. A window given the wrong way round returns an empty
    /// list rather than being silently swapped, which is the rule the journey history follows -
    /// answering a different question than the one asked is worse than answering nothing.
    /// </remarks>
    [HttpGet]
    [ProducesResponseType<MomentListResponse>(StatusCodes.Status200OK)]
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

        var found = await moments.ListAsync(
            userId,
            new MomentListFilter(from, to),
            limit,
            cancellationToken);

        return Ok(new MomentListResponse([.. found.Select(ToResponse)]));
    }

    /// <summary>One Moment.</summary>
    [HttpGet("{clientMomentId}")]
    [ProducesResponseType<MomentResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status404NotFound)]
    public Task<IActionResult> Get(string clientMomentId, CancellationToken cancellationToken) =>
        MutateAsync((userId, ct) => moments.GetAsync(userId, clientMomentId, ct), cancellationToken);

    /// <summary>A Moment's photo or video, as bytes.</summary>
    /// <remarks>
    /// <para>
    /// Media is never served from a static path (D-53). It is read through here, after the query
    /// has already scoped the Moment to its owner, so a file cannot be reached by anybody who was
    /// not entitled to the row that points at it - and there is no URL for a client to keep,
    /// forward, or walk by guessing.
    /// </para>
    /// <para>
    /// The content type is derived from the stored kind, never echoed from what the client
    /// uploaded, and the response is explicitly marked no-store: these are private photographs,
    /// and an intermediary holding a copy of one is the whole problem.
    /// </para>
    /// </remarks>
    [HttpGet("{clientMomentId}/media")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Media(
        string clientMomentId,
        CancellationToken cancellationToken)
    {
        if (CurrentUserId() is not { } userId)
        {
            return UnauthenticatedToken();
        }

        var result = await moments.OpenMediaAsync(userId, clientMomentId, cancellationToken);

        if (!result.Succeeded)
        {
            return Failure(result.FailureReason!.Value, result.Message);
        }

        var opened = result.Value!;

        Response.Headers.CacheControl = "no-store, private";

        // enableRangeProcessing, because a video is scrubbed. The stream is the file on disk and
        // MVC disposes it after the response, so nothing here buffers a 64 MiB upload in memory.
        return File(opened.Content, opened.ContentType, enableRangeProcessing: true);
    }

    /// <summary>Rewrites a Moment's text. Needs the user to still be at the place (D-52).</summary>
    [HttpPut("{clientMomentId}/text")]
    [ProducesResponseType<MomentResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status404NotFound)]
    public Task<IActionResult> EditText(
        string clientMomentId,
        [FromBody] EditMomentTextRequest request,
        CancellationToken cancellationToken) =>
        MutateAsync(
            (userId, ct) => moments.EditTextAsync(
                userId,
                clientMomentId,
                request.Text,
                ToDomain(request.CurrentFix),
                ct),
            cancellationToken);

    /// <summary>Removes a Moment's text.</summary>
    /// <remarks>
    /// Allowed from anywhere, with no fix, which is not an oversight. D-52 freezes <em>editing</em>
    /// away from the place; taking something down is closer to deletion, and deletion is always
    /// allowed. Refused only if the Moment has no file, because a Moment with neither text nor a
    /// file is not a Moment - delete it instead.
    /// </remarks>
    [HttpDelete("{clientMomentId}/text")]
    [ProducesResponseType<MomentResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status404NotFound)]
    public Task<IActionResult> RemoveText(
        string clientMomentId,
        CancellationToken cancellationToken) =>
        MutateAsync(
            (userId, ct) => moments.RemoveTextAsync(userId, clientMomentId, ct),
            cancellationToken);

    /// <summary>Adds or swaps a Moment's photo or video.</summary>
    /// <remarks>
    /// <para>
    /// A multipart form: the file as <c>media</c>, and the device's current fix as
    /// <c>latitude</c>, <c>longitude</c> and <c>accuracyMeters</c>, because this is an edit and
    /// D-52 applies.
    /// </para>
    /// <para>
    /// Charged against the place's allowance like any other upload (D-49, I-33) - free while the
    /// free tier lasts, behind a verified ad afterwards. The bytes a swap displaces are deleted
    /// only after the row has been committed, so a crash leaves a file nobody points at rather
    /// than a Moment pointing at nothing.
    /// </para>
    /// </remarks>
    [HttpPut("{clientMomentId}/media")]
    [RequestSizeLimit(MaxRequestBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = MaxRequestBytes)]
    [ProducesResponseType<MomentResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status413PayloadTooLarge)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status415UnsupportedMediaType)]
    public async Task<IActionResult> SetMedia(
        string clientMomentId,
        [FromForm] DeviceFixPayload currentFix,
        IFormFile? media,
        CancellationToken cancellationToken)
    {
        if (CurrentUserId() is not { } userId)
        {
            return UnauthenticatedToken();
        }

        if (media is null)
        {
            return BadRequest(ApiErrorResponse.Create(
                ErrorCodes.ValidationFailed,
                "A file part named 'media' is required.",
                HttpContext.TraceIdentifier));
        }

        await using var content = media.OpenReadStream();

        var result = await moments.SetMediaAsync(
            userId,
            clientMomentId,
            new MediaUpload(media.ContentType, content),
            ToDomain(currentFix),
            cancellationToken);

        return result.Succeeded
            ? Ok(ToResponse(result.Value!))
            : Failure(result.FailureReason!.Value, result.Message);
    }

    /// <summary>Removes a Moment's photo or video.</summary>
    /// <remarks>
    /// Allowed from anywhere, like removing text. The freed slot does <em>not</em> refund a free
    /// upload (D-49): the next upload at this place still costs an ad once the free tier is spent.
    /// </remarks>
    [HttpDelete("{clientMomentId}/media")]
    [ProducesResponseType<MomentResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status404NotFound)]
    public Task<IActionResult> RemoveMedia(
        string clientMomentId,
        CancellationToken cancellationToken) =>
        MutateAsync(
            (userId, ct) => moments.RemoveMediaAsync(userId, clientMomentId, ct),
            cancellationToken);

    /// <summary>Changes who may see a Moment.</summary>
    /// <remarks>
    /// Not subject to D-52, and no fix is sent. Making a Moment private is a privacy decision, and
    /// a product that allowed it only within 100 m of where the photo was taken would be telling
    /// people to travel in order to retract something (D-59, I-34).
    /// </remarks>
    [HttpPut("{clientMomentId}/visibility")]
    [ProducesResponseType<MomentResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status404NotFound)]
    public Task<IActionResult> ChangeVisibility(
        string clientMomentId,
        [FromBody] ChangeMomentVisibilityRequest request,
        CancellationToken cancellationToken) =>
        MutateAsync(
            (userId, ct) => moments.ChangeVisibilityAsync(
                userId,
                clientMomentId,
                ToDomain(request.Visibility),
                ct),
            cancellationToken);

    /// <summary>Marks this Moment's place never-public, or withdraws that (D-84, option B).</summary>
    /// <remarks>
    /// <para>
    /// <strong>The route is addressed by a Moment and the effect is on its place</strong>, which is
    /// stated in the path rather than left for a reader to infer: <c>place/never-public</c>, not
    /// another property of the Moment. A place has no identifier a client may quote.
    /// </para>
    /// <para>
    /// Marking makes every Moment at the place private, so the Moment returned may come back with a
    /// visibility the caller did not send - that is the operation working, not a conflict. What it
    /// cannot do is withdraw a point the place has already published (D-73); Globe stops drawing
    /// the place because nothing public stands at it, and the published point stays where it is.
    /// </para>
    /// </remarks>
    [HttpPut("{clientMomentId}/place/never-public")]
    [ProducesResponseType<MomentResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status404NotFound)]
    public Task<IActionResult> SetPlaceNeverPublic(
        string clientMomentId,
        [FromBody] SetPlaceNeverPublicRequest request,
        CancellationToken cancellationToken) =>
        MutateAsync(
            (userId, ct) => moments.SetPlaceNeverPublicAsync(
                userId,
                clientMomentId,
                request.NeverPublic!.Value,
                ct),
            cancellationToken);

    /// <summary>Deletes a Moment, its file and its slot at the place.</summary>
    /// <remarks>
    /// <para>
    /// Always allowed, from anywhere, whatever the fix says (D-52). A product that could refuse a
    /// deletion because of where somebody is standing has no defensible privacy position.
    /// </para>
    /// <para>
    /// 204 with no body, and deleting a Moment that is already gone is a 404 rather than a failure
    /// the device should keep retrying. The freed slot does not refund a free upload.
    /// </para>
    /// </remarks>
    [HttpDelete("{clientMomentId}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Delete(
        string clientMomentId,
        CancellationToken cancellationToken)
    {
        if (CurrentUserId() is not { } userId)
        {
            return UnauthenticatedToken();
        }

        var result = await moments.DeleteAsync(userId, clientMomentId, cancellationToken);

        return result.Succeeded
            ? NoContent()
            : Failure(result.FailureReason!.Value, result.Message);
    }

    /// <summary>
    /// The largest request any upload endpoint accepts.
    /// </summary>
    /// <remarks>
    /// <para>
    /// This is here because the default would have been wrong in a way nothing would have
    /// explained. Kestrel's own request-body ceiling is 30 MB, well under this product's 64 MiB
    /// video ceiling, so without these two attributes a long video would be cut off by the server
    /// before any handler saw it - a bare 413 with no code, no message and nothing in the log to
    /// say which limit had been reached.
    /// </para>
    /// <para>
    /// The headroom over the video ceiling is for multipart framing: the boundaries, part headers
    /// and the scalar fields travel in the same body as the file. Keeping this limit above the
    /// domain's means a file that is too large is refused by the rule that knows why, with a code
    /// the client can act on, rather than by a transport limit that cannot tell a 65 MiB video
    /// from a 65 MiB photo.
    /// </para>
    /// </remarks>
    private const long MaxRequestBytes = MomentApiLimits.MaxUploadBytes + (4L * 1024 * 1024);

    private async Task<IActionResult> MutateAsync(
        Func<Guid, CancellationToken, Task<MomentResult<Moment>>> operation,
        CancellationToken cancellationToken)
    {
        if (CurrentUserId() is not { } userId)
        {
            return UnauthenticatedToken();
        }

        var result = await operation(userId, cancellationToken);

        return result.Succeeded
            ? Ok(ToResponse(result.Value!))
            : Failure(result.FailureReason!.Value, result.Message);
    }

    private Guid? CurrentUserId() => JwtTokenService.ReadIdentity(User)?.UserId;

    private IActionResult UnauthenticatedToken() => Unauthorized(ApiErrorResponse.Create(
        ErrorCodes.Unauthenticated,
        "The access token is missing required claims.",
        HttpContext.TraceIdentifier));

    /// <summary>
    /// Turns a refusal into a status code and a stable error code.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Each of these gets its own code because the client has to do something different for each,
    /// and a single <c>conflict</c> would make that impossible: needing an ad opens an ad, being at
    /// capacity offers a swap, having walked away from the place explains why the edit button did
    /// nothing. A product that returned one code for all three would have to guess, in front of
    /// the user.
    /// </para>
    /// <para>
    /// <strong>Why 403 and not 402 for an ad.</strong> 402 Payment Required is tempting and was
    /// rejected: watching an ad is not a payment, 402 carries payment semantics some
    /// intermediaries and client libraries act on, and the thing the client must branch on is the
    /// code rather than the status. 403 says accurately that the request is not permitted as it
    /// stands, and <c>rewarded_ad_required</c> says what would change that.
    /// </para>
    /// </remarks>
    private IActionResult Failure(MomentFailureReason reason, string? message)
    {
        var traceId = HttpContext.TraceIdentifier;

        return reason switch
        {
            // Not found rather than forbidden, for the reason the journey endpoints give: a
            // Moment belonging to another account must be indistinguishable from one that does
            // not exist, or the route becomes a way to discover that an identifier is in use.
            MomentFailureReason.MomentNotFound => NotFound(ApiErrorResponse.Create(
                ErrorCodes.NotFound,
                "No Moment with that identifier exists for this account.",
                traceId)),

            MomentFailureReason.DuplicateCapture => Conflict(ApiErrorResponse.Create(
                ErrorCodes.Conflict,
                "A different Moment was already captured at this place at that exact time.",
                traceId)),

            MomentFailureReason.ConcurrentWrite => Conflict(ApiErrorResponse.Create(
                ErrorCodes.Conflict,
                "This Moment was written concurrently. Retry the request.",
                traceId)),

            MomentFailureReason.AtCapacity => Conflict(ApiErrorResponse.Create(
                ErrorCodes.MediaLimitReached,
                $"This place already holds the maximum of {MomentLimits.MaxStoredMediaPerLocation} "
                    + "files. Remove one to add another.",
                traceId)),

            MomentFailureReason.RewardedAdRequired => StatusCode(
                StatusCodes.Status403Forbidden,
                ApiErrorResponse.Create(
                    ErrorCodes.RewardedAdRequired,
                    "The free uploads at this place are used. This upload needs a rewarded ad.",
                    traceId)),

            MomentFailureReason.OutsideMomentRadius => StatusCode(
                StatusCodes.Status403Forbidden,
                ApiErrorResponse.Create(
                    ErrorCodes.OutsideMomentRadius,
                    "A Moment can only be changed while you are still at the place it records.",
                    traceId)),

            // 403 for the reason an ad gets one: the request is not permitted as it stands, and
            // the code says what would change that. Not a 409 - nothing about the place conflicts
            // with the request, it refuses it, and the refusal is permanent until the user lifts
            // the mark themselves.
            MomentFailureReason.PlaceIsNeverPublic => StatusCode(
                StatusCodes.Status403Forbidden,
                ApiErrorResponse.Create(
                    ErrorCodes.PlaceNeverPublic,
                    message
                        ?? "This place is marked never public, so nothing here can go on Globe.",
                    traceId)),

            MomentFailureReason.CurrentLocationUnknown => BadRequest(ApiErrorResponse.Create(
                ErrorCodes.CurrentLocationUnknown,
                "Where you are now could not be established accurately enough to change this "
                    + "Moment.",
                traceId)),

            MomentFailureReason.UnsupportedMediaType => StatusCode(
                StatusCodes.Status415UnsupportedMediaType,
                ApiErrorResponse.Create(
                    ErrorCodes.UnsupportedMediaType,
                    message ?? "Only JPEG photos and MP4 video are accepted.",
                    traceId)),

            MomentFailureReason.MediaTooLarge => StatusCode(
                StatusCodes.Status413PayloadTooLarge,
                ApiErrorResponse.Create(
                    ErrorCodes.MediaTooLarge,
                    message ?? "That file is larger than this product stores.",
                    traceId)),

            MomentFailureReason.MediaUnreadable => BadRequest(ApiErrorResponse.Create(
                ErrorCodes.MediaUnreadable,
                message ?? "That file could not be read as the format it was sent as.",
                traceId)),

            MomentFailureReason.VideoTooLong => BadRequest(ApiErrorResponse.Create(
                ErrorCodes.VideoTooLong,
                message
                    ?? $"A video may run up to {MomentLimits.MaxVideoDuration.TotalSeconds:0} "
                        + "seconds.",
                traceId)),

            _ => BadRequest(ApiErrorResponse.Create(
                ErrorCodes.ValidationFailed,
                message ?? "The request was not accepted.",
                traceId)),
        };
    }

    private static MomentResponse ToResponse(Moment moment) => new(
        moment.ClientMomentId,
        moment.CapturedAt,
        moment.ReceivedAt,
        moment.Latitude,
        moment.Longitude,
        moment.AccuracyMeters,
        moment.IsMocked,
        ToDto(moment.Visibility),
        moment.Text,
        moment.TextGraphemeLength,
        moment.Media is { } asset
            ? new MomentMediaResponse(
                ToDto(asset.Kind),
                asset.ContentType,
                asset.ByteSize,
                asset.Duration?.TotalSeconds,
                ToTierDto(asset.UploadTier),
                ToOrientationDto(asset.Orientation),
                asset.StoredAt,
                asset.UpdatedAt)
            : null,
        moment.CreatedAt,
        moment.UpdatedAt,
        ToPublicPoint(moment.Location),

        // False when the place was not loaded, which is the same answer a place that is not marked
        // gives. That is safe in one direction only and it is this one: the client uses this to
        // *withhold* the Public control, so a false negative offers a control the server will then
        // refuse with a stated reason, while a false positive would hide a control the user is
        // entitled to and explain nothing.
        moment.Location?.IsNeverPublic ?? false);

    /// <summary>What Globe published about this Moment's place, if anything (I-39).</summary>
    /// <remarks>
    /// <para>
    /// Null means the place has never published, which is the ordinary case: a place acquires its
    /// point the first time something at it becomes public (A-02, D-72). It is deliberately *not*
    /// gated on this Moment's own visibility - a place never un-publishes (D-73), so a Moment made
    /// private again still has a published point standing behind it, and that is precisely the case
    /// an owner would want to be told about.
    /// </para>
    /// <para>
    /// The radius is the server's own figure rather than a number the client remembers, because the
    /// client draws a circle from it and the two copies would otherwise drift silently.
    /// </para>
    /// </remarks>
    private static PublicPointResponse? ToPublicPoint(MomentLocation? location) =>
        location is { PublicLatitude: { } latitude, PublicLongitude: { } longitude,
                      PublicLocationPublishedAt: { } publishedAt }
            ? new PublicPointResponse(
                latitude,
                longitude,
                PublicLocationProjector.MaxPublishedErrorMeters,
                publishedAt)
            : null;

    private static DeviceFix? ToDomain(DeviceFixPayload? fix) => fix is null
        ? null
        : new DeviceFix(fix.Latitude, fix.Longitude, fix.AccuracyMeters);

    // The wire enums and the domain enums are mapped explicitly rather than cast, for the reason
    // the journey endpoints give: they share names and values today, and an exhaustive switch is
    // what makes a future divergence a compile error instead of a silently wrong value on a
    // device. Here it would be a privacy bug - a visibility one step out would publish a Moment
    // somebody marked for themselves.
    private static MomentVisibility ToDomain(MomentVisibilityDto visibility) => visibility switch
    {
        MomentVisibilityDto.OnlyMe => MomentVisibility.OnlyMe,
        MomentVisibilityDto.EarthMate => MomentVisibility.EarthMate,
        MomentVisibilityDto.Public => MomentVisibility.Public,
        _ => throw new ArgumentOutOfRangeException(
            nameof(visibility),
            visibility,
            "Unmapped visibility."),
    };

    private static MomentVisibilityDto ToDto(MomentVisibility visibility) => visibility switch
    {
        MomentVisibility.OnlyMe => MomentVisibilityDto.OnlyMe,
        MomentVisibility.EarthMate => MomentVisibilityDto.EarthMate,
        MomentVisibility.Public => MomentVisibilityDto.Public,
        _ => throw new ArgumentOutOfRangeException(
            nameof(visibility),
            visibility,
            "Unmapped visibility."),
    };

    private static MomentMediaKindDto ToDto(MomentMediaKind kind) => kind switch
    {
        MomentMediaKind.Photo => MomentMediaKindDto.Photo,
        MomentMediaKind.Video => MomentMediaKindDto.Video,
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unmapped media kind."),
    };

    private static MediaUploadVerdictDto ToDto(MediaUploadVerdict verdict) => verdict switch
    {
        MediaUploadVerdict.Free => MediaUploadVerdictDto.Free,
        MediaUploadVerdict.RequiresAd => MediaUploadVerdictDto.RequiresAd,
        MediaUploadVerdict.AtCapacity => MediaUploadVerdictDto.AtCapacity,
        _ => throw new ArgumentOutOfRangeException(nameof(verdict), verdict, "Unmapped verdict."),
    };

    private static MediaOrientationDto ToOrientationDto(MediaOrientation orientation) =>
        orientation switch
        {
            MediaOrientation.Normal => MediaOrientationDto.Normal,
            MediaOrientation.FlipHorizontal => MediaOrientationDto.FlipHorizontal,
            MediaOrientation.Rotate180 => MediaOrientationDto.Rotate180,
            MediaOrientation.FlipVertical => MediaOrientationDto.FlipVertical,
            MediaOrientation.Transpose => MediaOrientationDto.Transpose,
            MediaOrientation.Rotate90 => MediaOrientationDto.Rotate90,
            MediaOrientation.Transverse => MediaOrientationDto.Transverse,
            MediaOrientation.Rotate270 => MediaOrientationDto.Rotate270,

            // Mapped exhaustively rather than cast, even though the numbers agree, for the reason
            // every other enum here gives: a divergence should be a compile error and not a
            // photograph served with the wrong rotation.
            _ => throw new ArgumentOutOfRangeException(
                nameof(orientation),
                orientation,
                "Unmapped orientation."),
        };

    private static MediaUploadTierDto ToTierDto(MediaUploadVerdict tier) => tier switch
    {
        MediaUploadVerdict.Free => MediaUploadTierDto.Free,
        MediaUploadVerdict.RequiresAd => MediaUploadTierDto.RewardedAd,

        // AtCapacity is not a tier anything was stored under; the domain refuses it as one. If it
        // ever reaches here, the row is wrong and saying so is better than serving a plausible
        // value.
        _ => throw new ArgumentOutOfRangeException(nameof(tier), tier, "Unmapped upload tier."),
    };
}
