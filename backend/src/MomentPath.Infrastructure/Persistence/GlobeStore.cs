using Microsoft.EntityFrameworkCore;
using MomentPath.Application.Globe;
using MomentPath.Domain.Globe;
using MomentPath.Domain.Moments;

namespace MomentPath.Infrastructure.Persistence;

/// <summary>
/// Globe's two spatial reads: the Moments in a box, and the counts per cell over one (A-04).
/// </summary>
/// <remarks>
/// <para>
/// <strong>Every comparison below is against the published coordinate.</strong>
/// <c>MomentLocation.Latitude</c> and <c>.Longitude</c> - the real ones - are not read anywhere
/// below, and that is not an accident of phrasing. Filtering on the real coordinate while returning
/// the approximated one would leave every response looking perfectly correct and let a client
/// binary-search a home address in about forty requests by halving the box each time. The point
/// this filters on and the point it returns are the same point. The same rule governs the cluster
/// query twice over, because there the coordinate decides both which cell a Moment counts towards
/// and where that cell is drawn.
/// </para>
/// <para>
/// That property is the one thing here a reader cannot check by reading, because the wrong version
/// looks right - so it is pinned by integration tests that draw a box, and a cell, tight enough to
/// hold one coordinate and not the other. Swapping the comparisons below to the real columns fails
/// exactly those and nothing else, which was verified by doing it for both queries.
/// </para>
/// <para>
/// <strong>EF Core rather than hand-written SQL, including for the aggregate.</strong> A-04
/// anticipated tuned SQL for spatial queries, and clustering was named as the likely place it would
/// start. It did not: the generated <c>GROUP BY FLOOR(...)</c> over the filtered index is the plan
/// hand-written SQL would have asked for, and writing it by hand would have moved the lattice's
/// arithmetic out of C# - where <c>GlobeGrid</c> defines it once and the domain tests check it -
/// into a string where the two definitions could drift apart silently. The place SQL will actually
/// be needed is a stored aggregate that avoids scanning the box at all, which is a different change
/// from this one.
/// </para>
/// </remarks>
public sealed class GlobeStore(MomentPathDbContext context) : IGlobeStore
{
    public async Task<IReadOnlyList<PublicMoment>> ListInBoundsAsync(
        GlobeBounds bounds,
        int limit,
        CancellationToken cancellationToken)
    {
        return await PublicMomentsIn(bounds)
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

    public async Task<IReadOnlyList<MomentCluster>> ListClustersAsync(
        GlobeGrid grid,
        GlobeBounds bounds,
        CancellationToken cancellationToken)
    {
        var size = grid.CellSizeDegrees;

        // **The whole query is the aggregate**, which is why it is the one place a limit would be
        // meaningless: there is no row here to cap, only cells, and how many of those there can be
        // was settled before this method was called.
        //
        // The cell indices are computed from the published coordinate, in SQL, by the same
        // arithmetic GlobeGrid.ColumnOf and .RowOf perform in C#. Two definitions of one lattice is
        // a real risk and it is mitigated rather than avoided: an integration test asserts that a
        // cluster lands in the cell the domain grid puts its coordinate in.
        //
        // **EF.Constant, and this is the one line here that must not be simplified back.** Passed
        // as an ordinary captured variable, the cell size reaches SQL Server as a parameter typed
        // from the column it is divided into - `DECLARE @size decimal(6,3)` - and the 0.00137 of
        // the finest grid is stored in it as 0.001. The query then runs, the plan looks right, and
        // every cluster is assigned to a cell several hundred kilometres from its Moments.
        // Inlining the size as a literal gives SQL Server a numeric of its own scale, so the whole
        // computation stays exact decimal arithmetic. One literal per zoom level is also one plan
        // per zoom level, which is 18 of them and each one better specified than a parameterised
        // plan would be.
        var cells = await PublicMomentsIn(bounds)
            .GroupBy(moment => new
            {
                Column = (int)Math.Floor(
                    (moment.Location!.PublicLongitude!.Value + 180) / EF.Constant(size)),
                Row = (int)Math.Floor(
                    (moment.Location.PublicLatitude!.Value + 90) / EF.Constant(size)),
            })
            .Select(cell => new
            {
                cell.Key.Column,
                cell.Key.Row,
                Count = cell.Count(),

                // Averaged in the database for the same reason the other query projects there: the
                // real coordinates never enter memory. SQL Server averages these as decimal, so the
                // centroid comes back at the same three decimal places as the points it is an
                // average of - which is the honest precision for it to have.
                Latitude = cell.Average(moment => moment.Location!.PublicLatitude!.Value),
                Longitude = cell.Average(moment => moment.Location!.PublicLongitude!.Value),
            })
            .ToListAsync(cancellationToken);

        // **One regrouping, for one edge.** SQL's FLOOR has no notion of the lattice's last column
        // being closed at both ends, so a published point at exactly 180 degrees of longitude - or
        // exactly 90 of latitude - lands one cell past the end. The grid clamps it back, and
        // clamping can merge it with the cell before it, so the counts are summed and the centroids
        // combined by weight rather than one of them being picked. In every other case each group
        // here holds a single row and this is the identity.
        return
        [
            .. cells
                .GroupBy(cell => (
                    Column: grid.ClampColumn(cell.Column),
                    Row: grid.ClampRow(cell.Row)))
                .Select(cell => new MomentCluster(
                    cell.Key.Column,
                    cell.Key.Row,
                    grid.CellBounds(cell.Key.Column, cell.Key.Row),
                    WeightedMean(cell.Select(row => ((double)row.Latitude, row.Count))),
                    WeightedMean(cell.Select(row => ((double)row.Longitude, row.Count))),
                    cell.Sum(row => row.Count)))
                .OrderBy(cluster => cluster.Row)
                .ThenBy(cluster => cluster.Column),
        ];
    }

    /// <summary>
    /// The public Moments whose place's published point is inside the bounds, and nothing else.
    /// </summary>
    /// <remarks>
    /// Shared by both queries deliberately: the privacy-critical predicate exists once, so a review
    /// of it is a review of the whole surface, and a future third query inherits it rather than
    /// reimplementing it slightly differently.
    /// </remarks>
    private IQueryable<Moment> PublicMomentsIn(GlobeBounds bounds)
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
            // decimal against decimal and the index is seekable. Casting here would convert the
            // column instead of the parameter, and a converted column cannot be seeked.
            .Where(moment =>
                moment.Location!.PublicLatitude >= bounds.South &&
                moment.Location.PublicLatitude <= bounds.North);

        // The one place the two axes differ. A box crossing the antimeridian runs from its west
        // edge *up* to 180 and from -180 *up* to its east edge, so the longitudes it wants are the
        // ones outside the interval rather than inside it. Written as two comparisons joined by Or,
        // which SQL Server can still satisfy from the index.
        return bounds.CrossesAntimeridian
            ? query.Where(moment =>
                moment.Location!.PublicLongitude >= bounds.West ||
                moment.Location.PublicLongitude <= bounds.East)
            : query.Where(moment =>
                moment.Location!.PublicLongitude >= bounds.West &&
                moment.Location.PublicLongitude <= bounds.East);
    }

    private static double WeightedMean(IEnumerable<(double Value, int Weight)> samples)
    {
        var materialised = samples as IReadOnlyCollection<(double Value, int Weight)>
            ?? [.. samples];

        var weight = materialised.Sum(sample => sample.Weight);

        return materialised.Sum(sample => sample.Value * sample.Weight) / weight;
    }
}
