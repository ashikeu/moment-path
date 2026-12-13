using MomentPath.Domain.Globe;
using MomentPath.Domain.Moments;

namespace MomentPath.Application.Globe;

/// <summary>
/// A public Moment as the Globe surface is allowed to know it (A-01).
/// </summary>
/// <remarks>
/// <para>
/// <strong>A separate type from the owner's view, not the owner's view with fields blanked
/// out.</strong> Privacy by type is the whole approach: with one type and a conditional, a
/// forgotten flag publishes a home address, and the mistake is invisible at the call site. With two
/// types, publishing an exact coordinate requires somebody to write a new mapping into a type that
/// has nowhere to put one.
/// </para>
/// <para>
/// What is deliberately absent is as load-bearing as what is present:
/// </para>
/// <list type="bullet">
/// <item><description>
/// <strong>The exact coordinate</strong>, obviously - there is no field for it, and the latitude
/// and longitude here are the place's published approximation (A-02, D-72).
/// </description></item>
/// <item><description>
/// <strong>The accuracy and the mocked flag.</strong> Both describe the fix rather than the place,
/// and an accuracy of 4 m attached to an approximated point tells an observer the underlying
/// reading was precise - which is information about the truth, smuggled in beside a value that was
/// supposed to hide it.
/// </description></item>
/// <item><description>
/// <strong>The author.</strong> There is no public profile yet, and until there is, the safest
/// author field is no author field. It also keeps this surface from linking a person's places
/// together, which is a different leak from publishing any one of them.
/// </description></item>
/// <item><description>
/// <strong>Any way to fetch the media.</strong> The file is safe to serve - its metadata was
/// destroyed on ingest (D-70) - but serving it publicly is a surface that needs the moderation
/// policy behind it (I-14, G-02), so this reports only that media exists and what kind. A Globe
/// with no photographs is a weaker product; a Globe that serves photographs nobody can report is a
/// worse one.
/// </description></item>
/// <item><description>
/// <strong>The device's own identifier for the Moment.</strong> That belongs to its owner and is
/// addressable by them; this carries the server's identifier, which is what a favourite, a comment
/// or a report will later be filed against.
/// </description></item>
/// </list>
/// </remarks>
/// <param name="Latitude">The place's published latitude. Never the Moment's own.</param>
/// <param name="Longitude">The place's published longitude. Never the Moment's own.</param>
public sealed record PublicMoment(
    Guid Id,
    DateTimeOffset CapturedAt,
    double Latitude,
    double Longitude,
    string? Text,
    bool HasMedia,
    MomentMediaKind? MediaKind);

/// <summary>
/// Reads public Moments by area. The only store that crosses from one account into another.
/// </summary>
/// <remarks>
/// <para>
/// <strong>Separate from <c>IMomentStore</c> because every method there takes a user, which is how
/// ownership scoping is enforced.</strong> Globe is the first query in the product that is not
/// scoped to the caller, so it says so by needing a different interface rather than by passing a
/// user it then ignores. A reader comparing the two should find the difference stated in the type,
/// not buried in a parameter that is accepted and dropped.
/// </para>
/// <para>
/// There is correspondingly no user parameter here at all. Not one that is ignored - none. A method
/// that took a caller could grow a branch that returned more to some callers than others, and the
/// first such branch would be the one that returns the owner their own exact coordinates from a
/// public endpoint.
/// </para>
/// </remarks>
public interface IGlobeStore
{
    /// <summary>
    /// Public Moments whose place's published point lies within the bounds, newest capture first.
    /// </summary>
    /// <param name="limit">
    /// The most to return. The caller asks for one more than it wants, so that a full page is
    /// distinguishable from a page that happens to be exactly full.
    /// </param>
    /// <remarks>
    /// The filter is on the published point and on nothing else about the location. In particular
    /// it never touches <c>MomentLocation.Latitude</c>, which is the real one.
    /// </remarks>
    Task<IReadOnlyList<PublicMoment>> ListInBoundsAsync(
        GlobeBounds bounds,
        int limit,
        CancellationToken cancellationToken);
}
