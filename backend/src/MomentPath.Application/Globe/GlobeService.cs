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

    public async Task<GlobeView> ListAsync(
        GlobeBounds bounds,
        CancellationToken cancellationToken)
    {
        // One more than the cap, so that "exactly a full page" and "more than a page" are different
        // answers. Counting separately would mean a second pass over the same rows to learn
        // something one extra row already says.
        var found = await store.ListInBoundsAsync(
            bounds,
            MaxMomentsPerView + 1,
            cancellationToken);

        return found.Count > MaxMomentsPerView
            ? new GlobeView([.. found.Take(MaxMomentsPerView)], Truncated: true)
            : new GlobeView(found, Truncated: false);
    }
}
