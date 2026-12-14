using MomentPath.Domain.Common;
using MomentPath.Domain.Privacy;

namespace MomentPath.Domain.Globe;

/// <summary>
/// The lattice Globe counts public Moments on, so a wide view can be answered without lying about
/// it (G-01).
/// </summary>
/// <remarks>
/// <para>
/// <strong>Clustering is the operation D-72 was written about, and it is safe here for a reason
/// worth stating before any of the geometry.</strong> A cluster renders at the mean of the points
/// inside it, and the mean of repeated samples of one truth is that truth - which is exactly the
/// leak that keying the public point on the Moment would have opened. It does not apply to this
/// grid, because the points being averaged are not samples of anything. Each one belongs to a
/// distinct place and was computed once and frozen (A-02), so a cell holding a thousand Moments at
/// one place averages one value a thousand times and lands on it. More precisely: <strong>every
/// average this grid computes is one an observer could already compute from the point query's own
/// responses</strong>, because the points it averages are the points that query returns. Clustering
/// adds no sample, and adding no sample is the whole of the argument.
/// </para>
/// <para>
/// What it does rest on is the keying. If the public point ever became per-Moment again, this file
/// would become the leak - it is the code that would do the averaging, on the observer's behalf, at
/// every zoom. That is the join R-04 and A-02 failed to make, so it is written here as well as in
/// D-72.
/// </para>
/// <para>
/// <strong>A grid rather than a distance-based clustering, and fixed to the world rather than to
/// the request.</strong> Both choices are about stability. Supercluster-style agglomeration depends
/// on the order points arrive and on which points are in the set, so panning a map by a pixel
/// reshuffles the clusters and two people looking at the same city see different ones. A lattice
/// anchored at the south-west corner of the world gives one answer per cell per zoom, forever,
/// independent of who asks and of what else is in the box. A lattice anchored to the box would not:
/// it would be a different lattice on every pan, which is the same defect wearing a grid's clothes.
/// </para>
/// <para>
/// <strong>Cells are square in degrees, which is not square on a Mercator screen.</strong> A client
/// drawing Web Mercator stretches a degree of latitude by 1/cos(latitude), so a cell appears about
/// 1.7 times taller than wide in London and worse further north. The exact Mercator lattice was
/// declined because it needs a logarithm and a tangent per row inside a <c>GROUP BY</c>, and
/// because a client cannot reproduce the cell edges from the response without repeating that
/// arithmetic in the same precision. A degree lattice has edges a client can compute with two
/// multiplications, and the response carries each cell's bounds anyway, so a client that wants
/// square markers can draw them square at the centroid and ignore the cell's shape.
/// </para>
/// </remarks>
public readonly record struct GlobeGrid
{
    /// <summary>The coarsest grid: two cells, each a hemisphere of longitude.</summary>
    public const int MinZoom = 0;

    /// <summary>
    /// The finest grid worth asking for, derived from the published coordinate's own precision
    /// rather than chosen.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A published point is rounded to <see cref="PublicCoordinate.DecimalPlaces"/> places (A-02),
    /// so every point in the world sits on a lattice of its own about 111 m across. A cell finer
    /// than that step cannot group anything: each one holds at most a single distinct published
    /// value, so the count is the number of Moments at one place and the centroid is that place's
    /// point - which is what the point query already returns, with the Moments themselves attached.
    /// Clustering below this zoom is strictly less useful than not clustering.
    /// </para>
    /// <para>
    /// It is computed from that constant instead of written down, so that publishing to four places
    /// one day moves this with it and no one has to remember that the two were related.
    /// </para>
    /// </remarks>
    public static readonly int MaxZoom = DeepestZoomAboveTheCoordinateStep();

    private GlobeGrid(int zoom)
    {
        Zoom = zoom;
    }

    public int Zoom { get; }

    /// <summary>The width and the height of a cell, in degrees.</summary>
    /// <remarks>
    /// Halves with each zoom, as a client's own zoom does. At <see cref="MinZoom"/> it is 180
    /// degrees, which makes the whole world four cells - two of longitude and, because latitude
    /// only spans half as far, one of latitude.
    /// </remarks>
    public double CellSizeDegrees => CellSizeAt(Zoom);

    /// <summary>How many cells span the world from west to east.</summary>
    public int ColumnCount => (int)Math.Round(360 / CellSizeDegrees);

    /// <summary>How many cells span the world from south to north.</summary>
    public int RowCount => (int)Math.Round(180 / CellSizeDegrees);

    /// <summary>
    /// The grid at a zoom level, refusing one outside the range the data can support.
    /// </summary>
    /// <remarks>
    /// <strong>The zoom is the client's, not derived from the box.</strong> Deriving it would take
    /// the choice of granularity away from the only party that knows how big its screen is, and
    /// would make the lattice move whenever the box did - a pan would change the cell size, and
    /// with it every count on the map. It is an integer for the same reason: a continuous cell size
    /// would let two clients looking at the same area compute two different grids, and the point of
    /// a grid is that everybody gets the same one.
    /// </remarks>
    public static GlobeGrid AtZoom(int zoom)
    {
        if (zoom < MinZoom || zoom > MaxZoom)
        {
            throw new DomainException(
                $"Globe clusters are available between zoom {MinZoom} and zoom {MaxZoom}. " +
                "A finer grid than that cannot group anything, because a published point is only " +
                "accurate to about a hundred metres - ask for the Moments themselves instead.");
        }

        return new GlobeGrid(zoom);
    }

    /// <summary>The width and the height of a cell at a zoom level, in degrees.</summary>
    public static double CellSizeAt(int zoom) => 180d / (1L << zoom);

    /// <summary>Which column of the lattice a longitude falls in.</summary>
    /// <remarks>
    /// <para>
    /// Measured from -180, so the lattice is the world's and not the request's.
    /// </para>
    /// <para>
    /// The last column is closed at both ends, which is why this clamps. Half-open cells cannot
    /// cover a closed interval, and a longitude of exactly 180 is a value a published point can
    /// take - rarely, but a rounding lands there about once in three hundred thousand places. The
    /// database's <c>FLOOR</c> has no such clamp, so the store closes the gap after reading rather
    /// than inside the <c>GROUP BY</c>; see <c>GlobeStore</c>.
    /// </para>
    /// </remarks>
    public int ColumnOf(double longitude) =>
        Clamp((int)Math.Floor((longitude + 180) / CellSizeDegrees), ColumnCount);

    /// <summary>Which row of the lattice a latitude falls in.</summary>
    public int RowOf(double latitude) =>
        Clamp((int)Math.Floor((latitude + 90) / CellSizeDegrees), RowCount);

    /// <summary>Pulls an index computed elsewhere into range, merging the closed edge.</summary>
    public int ClampColumn(int column) => Clamp(column, ColumnCount);

    /// <summary>Pulls an index computed elsewhere into range, merging the closed edge.</summary>
    public int ClampRow(int row) => Clamp(row, RowCount);

    /// <summary>The rectangle a cell covers.</summary>
    /// <remarks>
    /// Returned as <see cref="GlobeBounds"/> because a cell is a rectangle and the client's next
    /// request after tapping a cluster is for that rectangle - either its Moments or its finer
    /// clusters. The north and east edges are clipped to the world so the outermost cells do not
    /// claim ground that is not there.
    /// </remarks>
    public GlobeBounds CellBounds(int column, int row)
    {
        if (column < 0 || column >= ColumnCount || row < 0 || row >= RowCount)
        {
            throw new DomainException("That cell is not on the grid.");
        }

        var south = -90 + (row * CellSizeDegrees);
        var west = -180 + (column * CellSizeDegrees);

        return GlobeBounds.Create(
            south,
            Math.Min(90, south + CellSizeDegrees),
            west,
            Math.Min(180, west + CellSizeDegrees));
    }

    /// <summary>
    /// How many cells of this grid a box touches, which is the most clusters it could return.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <strong>This is what lets the cluster query bound its answer from the question alone.</strong>
    /// The point query cannot: "how many public Moments are in this box?" is only answerable by
    /// looking, so that query returns a capped page and admits it was cut (<c>GlobeView</c>). A
    /// cluster query's answer is at most one row per cell touched, and the cells touched are
    /// arithmetic on the request. So the two queries brake in different places - one on the answer,
    /// one on the question - and only the cluster query can promise a complete one.
    /// </para>
    /// <para>
    /// A <see cref="long"/> because the world at the finest zoom is about 3.4 x 10^10 cells, which
    /// an <see cref="int"/> would wrap into a small and welcoming number.
    /// </para>
    /// </remarks>
    public long CellsWithin(GlobeBounds bounds)
    {
        var rows = (long)RowOf(bounds.North) - RowOf(bounds.South) + 1;

        // A box crossing the antimeridian runs from its west column to the end of the world and
        // from the start of the world to its east column, so the columns it touches are the ones a
        // non-crossing box would miss.
        var columns = bounds.CrossesAntimeridian
            ? ColumnCount - ColumnOf(bounds.West) + ColumnOf(bounds.East) + 1
            : (long)ColumnOf(bounds.East) - ColumnOf(bounds.West) + 1;

        return rows * Math.Min(columns, ColumnCount);
    }

    private static int Clamp(int index, int count) => Math.Min(Math.Max(index, 0), count - 1);

    private static int DeepestZoomAboveTheCoordinateStep()
    {
        // The smallest difference two published coordinates can have: 0.001 degrees at three
        // decimal places.
        var step = Math.Pow(10, -PublicCoordinate.DecimalPlaces);

        var zoom = MinZoom;

        while (CellSizeAt(zoom + 1) >= step)
        {
            zoom++;
        }

        return zoom;
    }
}
