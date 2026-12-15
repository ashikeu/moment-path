using MomentPath.Domain.Common;
using MomentPath.Domain.Globe;

namespace MomentPath.Application.Globe;

/// <summary>What a Globe view asked for, and whether it got all of it.</summary>
/// <param name="Truncated">
/// True when more public Moments lie in the bounds than were returned.
/// </param>
/// <remarks>
/// <strong>The flag exists so a client is never silently shown a partial map.</strong> A view that
/// has been cut off looks exactly like a quiet area, and a quiet area is a claim about the world. A
/// client that knows it was truncated can say so, or zoom in; a client that does not know will draw
/// the lie confidently.
/// </remarks>
public sealed record GlobeView(IReadOnlyList<PublicMoment> Moments, bool Truncated);

/// <summary>Public Moments counted by area, at one zoom level.</summary>
/// <remarks>
/// <para>
/// <strong>There is no truncation flag here, and that is a claim rather than an omission.</strong>
/// A cluster view is always complete: the request's own geometry says how many cells can answer it,
/// the request is refused outright when that number is too large, and every cell with anything in
/// it is returned. So a client never has to wonder whether the counts it is drawing are all of
/// them, which is precisely the doubt <see cref="GlobeView.Truncated"/> exists to resolve for the
/// other query.
/// </para>
/// <para>
/// The zoom is echoed because a client that asked at one zoom and is drawing at another has a bug,
/// and because the cell indices on each cluster mean nothing without it.
/// </para>
/// </remarks>
public sealed record GlobeClusterView(int Zoom, IReadOnlyList<MomentCluster> Clusters);

/// <summary>
/// Globe: the public Moments in an area (G-01).
/// </summary>
/// <remarks>
/// <para>
/// <strong>This is the first code in the product that shows one person's data to another</strong>,
/// so it is worth being explicit about the three things that make it safe, none of which lives
/// here:
/// </para>
/// <list type="number">
/// <item><description>
/// The coordinate it returns was approximated when the place first published, and the same
/// approximation is what the bounds are tested against - so the filter cannot be used to search for
/// the truth (<see cref="GlobeBounds"/>).
/// </description></item>
/// <item><description>
/// The contract has no field for an exact coordinate, so a future mapping cannot put one there by
/// accident (<see cref="PublicMoment"/>).
/// </description></item>
/// <item><description>
/// The query reads only Moments whose visibility is Public, and visibility is stored on the row
/// rather than computed from anything a client sends.
/// </description></item>
/// </list>
/// <para>
/// <strong>A filter never relaxes either brake, and that is a rule about this class rather than an
/// accident of where the checks sit.</strong> Both limits are applied before the filter is looked
/// at, so "the box is too wide, but I only want the last hour of it" is refused exactly as the
/// unfiltered request is. Two reasons. A refusal here is about the shape of the question and never
/// about what the answer would have been (<see cref="GlobeBounds"/>), and a limit that gave way to a
/// narrow enough filter would make the refusal a function of the data - which turns probing for the
/// filter that is accepted into a way of measuring how busy a box is, from an endpoint whose answers
/// are supposed to be the only thing it tells anybody. The other is simpler: a continent filtered to
/// one day can still hold a hundred thousand Moments, so the relaxation would not even be sound.
/// </para>
/// <para>
/// <strong>What is not yet enforced, and must be before this ships:</strong> nothing here applies a
/// home radius (I-16), protects sensitive locations beyond a radius (I-09, S-06), or lets anybody
/// report, block or hide anything (G-02, I-14). Those are policy decisions rather than missing code,
/// and a public surface without them is a prototype rather than a product.
/// </para>
/// </remarks>
public sealed class GlobeService(IGlobeStore store)
{
    /// <summary>The most Moments one view may return.</summary>
    /// <remarks>
    /// Matched to the owner's own list cap for consistency rather than from any measurement. With
    /// the span limit in <see cref="GlobeBounds"/> above it, this is the second of two brakes: the
    /// span stops an absurd area being asked for, and this stops a dense one answering forever.
    /// </remarks>
    public const int MaxMomentsPerView = 100;

    /// <summary>The most cells one cluster view may be asked to cover.</summary>
    /// <remarks>
    /// <para>
    /// A phone drawing clusters about 64 pixels apart over a 1080 by 1920 screen wants in the
    /// region of 500 cells, so this is about twice what a correct client asks for at any zoom. A
    /// request for tens of thousands of cells is a client asking for a lattice far finer than its
    /// own screen, which is a bug or an abuse rather than a view.
    /// </para>
    /// <para>
    /// <strong>It bounds the question, not the answer</strong> - which is the difference between
    /// this cap and <see cref="MaxMomentsPerView"/>. Returning the thousand largest clusters and
    /// dropping the rest would understate every sparse corner of the view, and a map that quietly
    /// omits the quiet places is the same lie as one that caps a dense box. So a request that would
    /// need more cells than this is refused, and the client lowers its zoom or narrows its box -
    /// either of which produces a complete answer.
    /// </para>
    /// <para>
    /// The whole world is therefore available up to zoom 4, a lattice of 32 by 16 cells, which is
    /// about the granularity a globe view draws anyway.
    /// </para>
    /// </remarks>
    public const int MaxCellsPerView = 1024;

    /// <summary>
    /// The public Moments in a box that match the filter, newest capture first, or as many of them
    /// as one view may carry.
    /// </summary>
    /// <remarks>
    /// <strong>A filtered view truncates on the same cap as an unfiltered one</strong>, and reports
    /// it the same way. It is worth being explicit because a filter looks like it should make
    /// truncation somebody else's problem: narrowing to one day does reduce the rows, but a day in a
    /// dense box is still more than a hundred, and a view cut from a filtered set is exactly as
    /// misleading as one cut from everything - more so, because a user who has just narrowed a
    /// search is readier to believe the short answer is the whole of it.
    /// </remarks>
    public async Task<GlobeView> ListAsync(
        GlobeBounds bounds,
        GlobeFilter filter,
        CancellationToken cancellationToken)
    {
        // Enforced here rather than in the constructor, because it belongs to this query and not to
        // rectangles (see GlobeBounds.MaxPointQuerySpanDegrees). Checked before the store is
        // touched, so a refusal costs nothing.
        bounds.EnsureSpanAtMost(GlobeBounds.MaxPointQuerySpanDegrees);

        // One more than the cap, so that "exactly a full page" and "more than a page" are different
        // answers. Counting separately would mean a second pass over the same rows to learn
        // something one extra row already says.
        var found = await store.ListInBoundsAsync(
            bounds,
            filter,
            MaxMomentsPerView + 1,
            cancellationToken);

        return found.Count > MaxMomentsPerView
            ? new GlobeView([.. found.Take(MaxMomentsPerView)], Truncated: true)
            : new GlobeView(found, Truncated: false);
    }

    /// <summary>
    /// Counts the public Moments in an area, cell by cell, so a wide view can be drawn without
    /// naming every Moment in it.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <strong>This is the query that makes a whole-world view possible, and it is also the one
    /// that performs the averaging D-72 exists to prevent being dangerous.</strong> Both halves of
    /// that sentence are true at once, and the reason they can be is in <see cref="GlobeGrid"/>:
    /// the points it averages belong to distinct places and are frozen, so there is nothing for a
    /// mean to converge on that an observer could not read directly from
    /// <see cref="ListAsync(GlobeBounds, CancellationToken)"/>.
    /// </para>
    /// <para>
    /// The bounds are not span-limited here. That limit belongs to the query that has to name what
    /// it found; the point of this one is to answer the boxes that one refuses.
    /// </para>
    /// </remarks>
    public async Task<GlobeClusterView> ClusterAsync(
        GlobeGrid grid,
        GlobeBounds bounds,
        GlobeFilter filter,
        CancellationToken cancellationToken)
    {
        var cells = grid.CellsWithin(bounds);

        if (cells > MaxCellsPerView)
        {
            // The count is in the message because it is the one fact the client cannot work out
            // from its own request without reimplementing the lattice, and because knowing it is
            // 60,000 rather than 1,100 is the difference between lowering the zoom by one and
            // having asked the wrong question entirely.
            throw new DomainException(
                $"That box covers {cells:N0} cells at zoom {grid.Zoom}, and a view may cover " +
                $"{MaxCellsPerView:N0}. Zoom out, or ask about a smaller box.");
        }

        var clusters = await store.ListClustersAsync(grid, bounds, filter, cancellationToken);

        return new GlobeClusterView(grid.Zoom, clusters);
    }
}
