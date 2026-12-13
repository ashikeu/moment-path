using Asp.Versioning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MomentPath.Application.Globe;
using MomentPath.Contracts.Common;
using MomentPath.Contracts.Globe;
using MomentPath.Contracts.Moments;
using MomentPath.Domain.Moments;
using MomentPath.Domain.Common;
using MomentPath.Domain.Globe;

namespace MomentPath.Api.Controllers;

/// <summary>
/// Globe: the public Moments in an area of the world (G-01).
/// </summary>
/// <remarks>
/// <para>
/// <strong>The first endpoint in this product that returns one person's data to another</strong>,
/// and the only one whose query is not scoped to the caller. What makes that safe is not checked
/// here - it is structural, and lives in three places: the coordinate was approximated when the
/// place first published and cannot be recomputed (A-02, D-72), the bounds are tested against that
/// same approximation so the filter cannot be used to search for the truth
/// (<see cref="GlobeBounds"/>), and the response contract has no field an exact coordinate could be
/// written into (A-01).
/// </para>
/// <para>
/// <strong>Authenticated, though the Moments are public.</strong> Nothing here is tailored to the
/// caller and nothing would break if it were open - but an anonymous public map is a scraper's
/// endpoint, and the rate limits that make abuse expensive are counted per caller. The access token
/// is required and then not used, which is unusual enough to say out loud.
/// </para>
/// <para>
/// <strong>Not ready to ship, and the gap is policy rather than code.</strong> Nothing applies a
/// home radius (I-16), protects sensitive locations beyond a radius (I-09, S-06), or lets anybody
/// report, block or hide what they find (G-02, I-14). This endpoint is complete and tested as a
/// query; it is not a public surface until those exist.
/// </para>
/// </remarks>
[ApiController]
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/globe")]
[Authorize]
public sealed class GlobeController(GlobeService globe) : ControllerBase
{
    /// <summary>Public Moments whose place falls inside a rectangle, newest capture first.</summary>
    /// <remarks>
    /// <para>
    /// The rectangle is given as its four edges. <c>west</c> may be greater than <c>east</c>, which
    /// is an ordinary box crossing the antimeridian and is honoured as one; <c>north</c> below
    /// <c>south</c> is not a rectangle in any projection and is refused rather than swapped.
    /// </para>
    /// <para>
    /// A box wider than <see cref="GlobeBounds.MaxSpanDegrees"/> degrees on either axis is refused.
    /// A whole-world view needs clustering, which does not exist yet - and a capped list standing in
    /// for one would draw forty Moments where there are forty thousand, which is a map that lies.
    /// </para>
    /// </remarks>
    [HttpGet("moments")]
    [ProducesResponseType<GlobeMomentsResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> Moments(
        [FromQuery] double south,
        [FromQuery] double north,
        [FromQuery] double west,
        [FromQuery] double east,
        CancellationToken cancellationToken)
    {
        GlobeBounds bounds;

        try
        {
            bounds = GlobeBounds.Create(south, north, west, east);
        }
        catch (DomainException exception)
        {
            // The domain's message is returned because every one of them tells the client what to
            // do about it - zoom in, or fix an edge - and none of them says anything about the
            // data. A refusal here is about the question, never about what the answer would have
            // been.
            return BadRequest(ApiErrorResponse.Create(
                ErrorCodes.ValidationFailed,
                exception.Message,
                HttpContext.TraceIdentifier));
        }

        var view = await globe.ListAsync(bounds, cancellationToken);

        return Ok(new GlobeMomentsResponse(
            [.. view.Moments.Select(moment => new PublicMomentResponse(
                moment.Id,
                moment.CapturedAt,
                moment.Latitude,
                moment.Longitude,
                moment.Text,
                moment.HasMedia,
                ToDto(moment.MediaKind)))],
            view.Truncated));
    }

    /// <summary>
    /// The same published names the owner's own surface uses, so one kind is one word everywhere.
    /// </summary>
    /// <remarks>
    /// Mapped rather than serialised straight off the domain enum, for the reason the Moments
    /// contracts give: the wire names are part of the contract, and leaving them to a converter's
    /// default makes renaming a domain member a breaking change to published JSON.
    /// </remarks>
    private static MomentMediaKindDto? ToDto(MomentMediaKind? kind) => kind switch
    {
        MomentMediaKind.Photo => MomentMediaKindDto.Photo,
        MomentMediaKind.Video => MomentMediaKindDto.Video,
        null => null,
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
    };
}
