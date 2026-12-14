using MomentPath.Contracts.Moments;

namespace MomentPath.Contracts.Globe;

/// <summary>A public Moment as Globe serves it (A-01, G-01).</summary>
/// <remarks>
/// <para>
/// <strong>There is no field here for an exact coordinate, and that absence is the contract.</strong>
/// Privacy by type means a public response cannot carry a precise location because the type it is
/// serialised from has nowhere to put one - not because a flag was checked somewhere upstream.
/// Adding one would be a visible change to a public contract rather than a forgotten condition.
/// </para>
/// <para>
/// <c>latitude</c> and <c>longitude</c> are the *place's* published approximation, within about a
/// kilometre of where the Moment was really captured, and every Moment at one place carries the
/// same pair (A-02, D-72). Two Moments sharing a coordinate here therefore means "the same place",
/// not "the same spot".
/// </para>
/// </remarks>
/// <param name="Id">
/// The server's identifier, which is what a favourite, comment or report will be filed against
/// (G-02). Not the device's own identifier, which belongs to the owner.
/// </param>
/// <param name="HasMedia">
/// Whether a photograph or video is attached. There is deliberately no way to fetch it yet: the
/// file is safe to serve, but a public media surface needs the moderation policy behind it (I-14).
/// </param>
public sealed record PublicMomentResponse(
    Guid Id,
    DateTimeOffset CapturedAt,
    double Latitude,
    double Longitude,
    string? Text,
    bool HasMedia,
    MomentMediaKindDto? MediaKind);

/// <summary>The public Moments in a requested area.</summary>
/// <param name="Truncated">
/// True when more public Moments lie in the bounds than were returned, so the client knows the view
/// is partial.
/// </param>
/// <remarks>
/// The flag matters more than it looks: a cut-off view is indistinguishable from a quiet area, and
/// a quiet area is a claim about the world. A client that knows it was truncated can say so or zoom
/// in; one that does not will draw the lie confidently.
/// </remarks>
public sealed record GlobeMomentsResponse(
    IReadOnlyList<PublicMomentResponse> Moments,
    bool Truncated);

/// <summary>The rectangle a cluster counts over (G-01).</summary>
/// <remarks>
/// Carried on every cluster so a client can draw the area a count covers and can ask about it next
/// - either for its Moments or for its finer clusters - without reimplementing the lattice's
/// arithmetic. <c>x</c> and <c>y</c> are the cell's place in that lattice, which is a key that
/// stays the same between requests at one zoom, so a marker can persist across a pan instead of
/// being redrawn.
/// </remarks>
public sealed record GlobeCellResponse(
    int X,
    int Y,
    double South,
    double North,
    double West,
    double East);

/// <summary>A count of public Moments in one cell, and where to draw it (G-01).</summary>
/// <remarks>
/// <para>
/// <c>latitude</c> and <c>longitude</c> are the mean of the published points in the cell, weighted
/// by how many Moments sit on each - <strong>not the cell's centre, and not a location</strong>. A
/// cluster of two places renders where neither of them is, which is what a cluster marker means on
/// any map; the cell is carried beside it so the area the count covers is never in doubt.
/// </para>
/// <para>
/// There is no exact coordinate here either, and for the stronger reason: a centroid is an average
/// of published points, each already approximated and each belonging to a different place (A-02,
/// D-72). It cannot be more precise than they are.
/// </para>
/// </remarks>
/// <param name="Count">
/// How many public Moments are in the cell - not how many places, and not how many people.
/// </param>
public sealed record MomentClusterResponse(
    double Latitude,
    double Longitude,
    int Count,
    GlobeCellResponse Cell);

/// <summary>Public Moments counted by area, at one zoom level (G-01).</summary>
/// <remarks>
/// <para>
/// <strong>There is no <c>truncated</c> flag here, unlike <see cref="GlobeMomentsResponse"/>, and
/// its absence is a promise rather than an oversight.</strong> A cluster view is always complete:
/// the number of cells a request can cover follows from the request itself, a request that would
/// cover too many is refused with advice instead of being answered partially, and every cell with
/// anything in it is returned. A client never has to ask whether the counts it is drawing are all
/// of them.
/// </para>
/// <para>
/// Cells with nothing in them are absent rather than present with a count of zero, so an ocean is a
/// short response rather than a thousand denials.
/// </para>
/// </remarks>
public sealed record GlobeClustersResponse(
    int Zoom,
    IReadOnlyList<MomentClusterResponse> Clusters);
