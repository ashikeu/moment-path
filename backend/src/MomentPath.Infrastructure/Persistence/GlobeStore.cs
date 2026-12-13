using Microsoft.EntityFrameworkCore;
using MomentPath.Application.Globe;
using MomentPath.Domain.Globe;
using MomentPath.Domain.Moments;

namespace MomentPath.Infrastructure.Persistence;

/// <summary>
/// Globe's bounding-box query, the first spatial read in the product (A-04).
/// </summary>
/// <remarks>
/// <para>
/// <strong>Every comparison below is against the published coordinate.</strong>
/// <c>MomentLocation.Latitude</c> and <c>.Longitude</c> - the real ones - are not read anywhere
/// below, and that is not an accident of phrasing. Filtering on the real coordinate while returning
/// the approximated one would leave every response looking perfectly correct and let a client
/// binary-search a home address in about forty requests by halving the box each time. The point
/// this filters on and the point it returns are the same point.
/// </para>
/// <para>
/// That property is the one thing here a reader cannot check by reading, because the wrong version
/// looks right - so it is pinned by two integration tests that draw a box tight enough to hold one
/// coordinate and not the other. Swapping the comparisons below to the real columns fails exactly
/// those two and nothing else, which was verified by doing it.
/// </para>
/// <para>
/// <strong>EF Core rather than hand-written SQL, for now.</strong> A-04 anticipated tuned SQL for
/// spatial queries, and the generated plan here is a straightforward seek on a filtered index
/// followed by a join, which is what hand-written SQL would also ask for. The point at which this
/// should become SQL is clustering, where the aggregate is the whole query rather than a filter on
/// it - not before, because tuning a query nobody has measured is the same mistake as indexing one
/// nobody has written.
/// </para>
/// </remarks>
public sealed class GlobeStore(MomentPathDbContext context) : IGlobeStore
{
    public async Task<IReadOnlyList<PublicMoment>> ListInBoundsAsync(
        GlobeBounds bounds,
        int limit,
        CancellationToken cancellationToken)
    {
        var query = context.Moments
            .AsNoTracking()

            // Public and nothing else. Stored on the row, never derived from a request.
            .Where(moment => moment.Visibility == MomentVisibility.Public)

            // A place that has never published has null coordinates, and the join below would
            // compare against them. Stated explicitly so the filtered index is usable and so the
            // intent survives somebody rewriting the comparisons.
            .Where(moment =>
                moment.Location!.PublicLatitude != null &&
                moment.Location.PublicLongitude != null)

            // Compared as doubles, which is the property's own type - EF applies the column's
            // value converter to the parameter instead, so the comparison reaches SQL Server as
            // decimal against decimal and the index below is seekable. Casting here would convert
            // the column instead of the parameter, and a converted column cannot be seeked.
            .Where(moment =>
                moment.Location!.PublicLatitude >= bounds.South &&
                moment.Location.PublicLatitude <= bounds.North);

        // The one place the two axes differ. A box crossing the antimeridian runs from its west
        // edge *up* to 180 and from -180 *up* to its east edge, so the longitudes it wants are the
        // ones outside the interval rather than inside it. Written as two comparisons joined by Or,
        // which SQL Server can still satisfy from the index.
        query = bounds.CrossesAntimeridian
            ? query.Where(moment =>
                moment.Location!.PublicLongitude >= bounds.West ||
                moment.Location.PublicLongitude <= bounds.East)
            : query.Where(moment =>
                moment.Location!.PublicLongitude >= bounds.West &&
                moment.Location.PublicLongitude <= bounds.East);

        return await query
            // Newest capture first, then the identifier, so a dense area returns the same rows in
            // the same order on every read. Without the tiebreak a truncated view would reshuffle
            // between requests and a map would flicker.
            .OrderByDescending(moment => moment.CapturedAt)
            .ThenBy(moment => moment.Id)
            .Take(limit)

            // Projected in the database, so the exact coordinates are never loaded into memory at
            // all. A Moment entity carries them; this projection does not select them, so no
            // instance of one exists on this path to be logged, serialised or mapped by mistake.
            .Select(moment => new PublicMoment(
                moment.Id,
                moment.CapturedAt,
                (double)moment.Location!.PublicLatitude!.Value,
                (double)moment.Location.PublicLongitude!.Value,
                moment.Text,
                moment.Media != null,
                moment.Media != null ? moment.Media.Kind : null))
            .ToListAsync(cancellationToken);
    }
}
