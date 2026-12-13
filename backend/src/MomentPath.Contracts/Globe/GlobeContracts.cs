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
