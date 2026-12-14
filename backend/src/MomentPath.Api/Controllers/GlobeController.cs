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
/// Globe: the public Moments in an area of the world, named or counted (G-01).
/// </summary>
/// <remarks>
/// <para>
/// <strong>The first endpoints in this product that return one person's data to another</strong>,
/// and the only ones whose queries are not scoped to the caller. What makes that safe is not
/// checked here - it is structural, and lives in three places: the coordinate was approximated when
/// the place first published and cannot be recomputed (A-02, D-72), the bounds are tested against
/// that same approximation so the filter cannot be used to search for the truth
/// (<see cref="GlobeBounds"/>), and the response contracts have no field an exact coordinate could
/// be written into (A-01). For clusters there is a fourth: the cell a Moment is counted in, and the
/// centroid the cell is drawn at, are computed from that same approximation and from nothing else
/// (<see cref="GlobeGrid"/>, D-75).
/// </para>
/// <para>
/// <strong>Two queries, because the two questions cannot be bounded the same way.</strong>
/// <see cref="Moments"/> names every Moment it found, so it has to refuse a box too wide to answer
/// honestly and admit when a dense one was cut. <see cref="Clusters"/> counts instead, so its answer
/// is bounded by the request's own geometry - which lets it accept any box on Earth and promise a
/// complete answer. The two ranges overlap, so no view falls between them.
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
/// report, block or hide what they find (G-02, I-14). Both endpoints are complete and tested as
/// queries; they are not a public surface until those exist. Clustering makes this more pressing
/// rather than less: it does not publish anything more precise, but it makes the whole world cheap
/// to sweep for the corners that have anything in them.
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
    /// A box wider than <see cref="GlobeBounds.MaxPointQuerySpanDegrees"/> degrees on either axis is
    /// refused, because a capped list standing in for a wide view would draw forty Moments where
    /// there are forty thousand, which is a map that lies. A wide view is what
    /// <see cref="Clusters"/> is for.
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
        GlobeView view;

        try
        {
            // The span limit belongs to this query rather than to the rectangle, so it is the
            // service that refuses - which puts the call inside the try. The only domain code on
            // this path is the bounds and that limit, and both refuse the *question*; nothing
            // further in can throw a DomainException, so nothing further in can be reported as a
            // bad request by mistake.
            view = await globe.ListAsync(
                GlobeBounds.Create(south, north, west, east),
                cancellationToken);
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
    /// How many public Moments are in each cell of an area, so a wide view can be drawn.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The counterpart to <see cref="Moments"/>, and the reason that one can afford to refuse a
    /// wide box. The rectangle is given the same way; <c>zoom</c> chooses the size of a cell, from
    /// <see cref="GlobeGrid.MinZoom"/> - where the world is four cells - to
    /// <see cref="GlobeGrid.MaxZoom"/>, which is as fine as a lattice can usefully be given that a
    /// published point is only accurate to about a hundred metres.
    /// </para>
    /// <para>
    /// <strong>Any box on Earth is allowed here, and the brake is on the lattice instead</strong>: a
    /// request covering more than <see cref="GlobeService.MaxCellsPerView"/> cells is refused, and
    /// the client lowers its zoom or narrows its box. Because that is a property of the request
    /// rather than of the data, the answer is always complete - there is no truncation flag on this
    /// response and nothing is silently dropped from it.
    /// </para>
    /// <para>
    /// The two limits overlap by construction rather than by luck: every box the point query
    /// accepts is one this endpoint can also answer, at some zoom, and every box it refuses is one
    /// this endpoint can answer. There is no view a client can want that neither serves.
    /// </para>
    /// </remarks>
    [HttpGet("clusters")]
    [ProducesResponseType<GlobeClustersResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> Clusters(
        [FromQuery] double south,
        [FromQuery] double north,
        [FromQuery] double west,
        [FromQuery] double east,
        [FromQuery] int zoom,
        CancellationToken cancellationToken)
    {
        GlobeClusterView view;

        try
        {
            view = await globe.ClusterAsync(
                GlobeGrid.AtZoom(zoom),
                GlobeBounds.Create(south, north, west, east),
                cancellationToken);
        }
        catch (DomainException exception)
        {
            return BadRequest(ApiErrorResponse.Create(
                ErrorCodes.ValidationFailed,
                exception.Message,
                HttpContext.TraceIdentifier));
        }

        return Ok(new GlobeClustersResponse(
            view.Zoom,
            [.. view.Clusters.Select(cluster => new MomentClusterResponse(
                cluster.Latitude,
                cluster.Longitude,
                cluster.Count,
                new GlobeCellResponse(
                    cluster.Column,
                    cluster.Row,
                    cluster.Cell.South,
                    cluster.Cell.North,
                    cluster.Cell.West,
                    cluster.Cell.East)))]));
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
