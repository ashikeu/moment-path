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
/// A count of public Moments in one cell of <see cref="GlobeGrid"/>, and where to draw it.
/// </summary>
/// <remarks>
/// <para>
/// <strong>The coordinate is the mean of the published points in the cell, weighted by how many
/// Moments sit on each.</strong> It is not the cell's centre: a lattice of markers at cell centres
/// tells a user where the grid is rather than where the Moments are, and at the coarsest zoom the
/// centre of a cell can be a thousand kilometres from everything in it.
/// </para>
/// <para>
/// Averaging published points is the operation D-72 warned about, and <see cref="GlobeGrid"/>
/// carries the argument for why it is safe here - in one line, because every point averaged belongs
/// to a different place and is frozen, so the mean is of distinct values rather than of repeated
/// samples of one, and is a mean an observer could already compute from the point query's own
/// responses.
/// </para>
/// <para>
/// <strong>The centroid is no more precise than the points it averages, and must not be read as a
/// location.</strong> A cluster of two places renders where neither of them is. That is what a
/// cluster marker means everywhere, and the cell bounds are carried beside it so a client can show
/// the area the count actually covers.
/// </para>
/// </remarks>
/// <param name="Column">
/// The cell's column in the world lattice. Carried so a client has a key that is stable between
/// requests, for animating a cluster that persists across a pan rather than redrawing every marker.
/// </param>
/// <param name="Cell">
/// The rectangle the count covers, which is also the box to ask about next when the user taps it.
/// </param>
/// <param name="Count">
/// How many public Moments are in the cell. Not how many places: the number of places is not a
/// thing this surface reports, since a place is one user's notion of one of their own haunts and
/// counting them would start to describe who is here rather than what is.
/// </param>
public sealed record MomentCluster(
    int Column,
    int Row,
    GlobeBounds Cell,
    double Latitude,
    double Longitude,
    int Count);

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
    /// <param name="filter">
    /// What else the request wants: a capture window, a kind of media, or neither. Must be the same
    /// filter the cluster query was given for the same view, which the store guarantees by building
    /// both from one predicate.
    /// </param>
    /// <param name="limit">
    /// The most to return. The caller asks for one more than it wants, so that a full page is
    /// distinguishable from a page that happens to be exactly full.
    /// </param>
    /// <remarks>
    /// The spatial filter is on the published point and on nothing else about the location. In
    /// particular it never touches <c>MomentLocation.Latitude</c>, which is the real one, and no
    /// filter added to <see cref="GlobeFilter"/> may ever be read from there either.
    /// </remarks>
    Task<IReadOnlyList<PublicMoment>> ListInBoundsAsync(
        GlobeBounds bounds,
        GlobeFilter filter,
        int limit,
        CancellationToken cancellationToken);

    /// <summary>
    /// Counts public Moments per grid cell within the bounds, with the centroid of each cell's
    /// published points.
    /// </summary>
    /// <remarks>
    /// <para>
    /// No limit parameter, and the absence is the design. The grid and the bounds together say how
    /// many rows this can return before it runs - at most one per cell touched - so the caller
    /// bounds the question instead of capping the answer. There is correspondingly nothing here
    /// that could truncate, and so nothing to report as truncated.
    /// </para>
    /// <para>
    /// Empty cells are absent rather than present with a count of zero. A map draws nothing for
    /// them, and an ocean at the coarsest zoom would otherwise be a thousand rows saying so.
    /// </para>
    /// <para>
    /// The same rule as above governs every coordinate on this path: cells are assigned from the
    /// published point, and the centroid averages published points. <c>MomentLocation.Latitude</c>
    /// is not read.
    /// </para>
    /// </remarks>
    Task<IReadOnlyList<MomentCluster>> ListClustersAsync(
        GlobeGrid grid,
        GlobeBounds bounds,
        GlobeFilter filter,
        CancellationToken cancellationToken);
}
