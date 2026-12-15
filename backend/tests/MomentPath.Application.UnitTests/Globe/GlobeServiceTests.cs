using MomentPath.Application.Globe;
using MomentPath.Domain.Common;
using MomentPath.Domain.Globe;
using MomentPath.Domain.Moments;

namespace MomentPath.Application.UnitTests.Globe;

/// <summary>
/// A store that records what it was asked and returns what it was told to.
/// </summary>
/// <remarks>
/// <para>
/// The interesting assertion is <see cref="LastLimit"/>: the service asks for one more row than it
/// will return, which is how a full page and an over-full page become different answers without a
/// second query.
/// </para>
/// <para>
/// <strong>Both methods honour the filter through <c>GlobeFilter.Matches</c>, rather than only
/// recording it.</strong> Recording alone would prove the filter arrives and nothing about what it
/// does with it; applying the domain's own mirror of the SQL means the service's own promise - that
/// a count and a list given one filter are a count and a list of the same Moments - is testable here
/// as well as over the database.
/// </para>
/// </remarks>
internal sealed class FakeGlobeStore(params PublicMoment[] moments) : IGlobeStore
{
    public GlobeBounds? LastBounds { get; private set; }

    public int LastLimit { get; private set; }

    public GlobeGrid? LastGrid { get; private set; }

    /// <summary>The filter the Moment query was given, to assert it arrives unaltered.</summary>
    public GlobeFilter? LastListFilter { get; private set; }

    /// <summary>The filter the cluster query was given. Must equal the one above for one view.</summary>
    public GlobeFilter? LastClusterFilter { get; private set; }

    /// <summary>Whether the cluster query was reached at all, which a refusal must not do.</summary>
    public bool Clustered { get; private set; }

    public Task<IReadOnlyList<PublicMoment>> ListInBoundsAsync(
        GlobeBounds bounds,
        GlobeFilter filter,
        int limit,
        CancellationToken cancellationToken)
    {
        LastBounds = bounds;
        LastLimit = limit;
        LastListFilter = filter;

        return Task.FromResult<IReadOnlyList<PublicMoment>>(
        [
            .. moments
                .Where(moment => filter.Matches(moment.CapturedAt, moment.MediaKind))
                .Take(limit),
        ]);
    }

    public Task<IReadOnlyList<MomentCluster>> ListClustersAsync(
        GlobeGrid grid,
        GlobeBounds bounds,
        GlobeFilter filter,
        CancellationToken cancellationToken)
    {
        LastBounds = bounds;
        LastGrid = grid;
        LastClusterFilter = filter;
        Clustered = true;

        // One cluster per distinct published point, which is what the real store's GROUP BY
        // produces for points far enough apart to be in different cells. Filtered before the
        // grouping, as the SQL is, so a cell whose Moments all fail the filter disappears rather
        // than arriving with a count of zero.
        return Task.FromResult<IReadOnlyList<MomentCluster>>(
        [
            .. moments
                .Where(moment => filter.Matches(moment.CapturedAt, moment.MediaKind))
                .GroupBy(moment => (moment.Latitude, moment.Longitude))
                .Select(cell => new MomentCluster(
                    grid.ColumnOf(cell.Key.Longitude),
                    grid.RowOf(cell.Key.Latitude),
                    grid.CellBounds(
                        grid.ColumnOf(cell.Key.Longitude),
                        grid.RowOf(cell.Key.Latitude)),
                    cell.Key.Latitude,
                    cell.Key.Longitude,
                    cell.Count())),
        ]);
    }
}

/// <summary>Tests for the Globe view's two brakes (G-01).</summary>
public sealed class GlobeServiceTests
{
    private static readonly DateTimeOffset CapturedAt =
        new(2026, 12, 13, 9, 0, 0, TimeSpan.Zero);

    private static GlobeBounds Bounds() => GlobeBounds.Create(23.7, 23.9, 90.3, 90.5);

    private static PublicMoment[] Many(int count) =>
        [.. Enumerable.Range(0, count).Select(index => new PublicMoment(
            Guid.CreateVersion7(),
            CapturedAt.AddMinutes(-index),
            23.8,
            90.4,
            null,
            HasMedia: false,
            MediaKind: null))];

    [Fact]
    public async Task AQuietAreaIsNotTruncated()
    {
        var store = new FakeGlobeStore(Many(3));

        var view = await new GlobeService(store).ListAsync(Bounds(), GlobeFilter.Unfiltered, CancellationToken.None);

        Assert.Equal(3, view.Moments.Count);
        Assert.False(view.Truncated);
    }

    [Fact]
    public async Task AnExactlyFullViewIsNotTruncated()
    {
        // The boundary that the extra row exists to resolve. Exactly the cap is a complete answer,
        // and reporting it as truncated would make every busy-but-finite area look cut off.
        var store = new FakeGlobeStore(Many(GlobeService.MaxMomentsPerView));

        var view = await new GlobeService(store).ListAsync(Bounds(), GlobeFilter.Unfiltered, CancellationToken.None);

        Assert.Equal(GlobeService.MaxMomentsPerView, view.Moments.Count);
        Assert.False(view.Truncated);
    }

    [Fact]
    public async Task AnOverfullViewIsTruncatedAndCutToTheCap()
    {
        // **A truncated view that did not say so would be a lie about the world**: a cut-off area
        // is indistinguishable from a quiet one, and the client would draw it confidently.
        var store = new FakeGlobeStore(Many(GlobeService.MaxMomentsPerView + 1));

        var view = await new GlobeService(store).ListAsync(Bounds(), GlobeFilter.Unfiltered, CancellationToken.None);

        Assert.Equal(GlobeService.MaxMomentsPerView, view.Moments.Count);
        Assert.True(view.Truncated);
    }

    [Fact]
    public async Task TheStoreIsAskedForOneMoreRowThanTheViewWillReturn()
    {
        // The mechanism behind the two tests above, asserted directly so that a future refactor
        // that drops the extra row fails here rather than silently reporting every full view as
        // complete.
        var store = new FakeGlobeStore(Many(5));

        await new GlobeService(store).ListAsync(Bounds(), GlobeFilter.Unfiltered, CancellationToken.None);

        Assert.Equal(GlobeService.MaxMomentsPerView + 1, store.LastLimit);
    }

    [Fact]
    public async Task TheBoundsReachTheStoreUnchanged()
    {
        // The service adds no interpretation of the rectangle. If it ever narrows or widens one,
        // the coordinate the client filtered on and the coordinate it is shown stop agreeing, which
        // is the property the whole surface rests on.
        var store = new FakeGlobeStore(Many(1));
        var bounds = Bounds();

        await new GlobeService(store).ListAsync(bounds, GlobeFilter.Unfiltered, CancellationToken.None);

        Assert.Equal(bounds, store.LastBounds);
    }

    [Fact]
    public async Task AnEmptyAreaIsAnEmptyViewRatherThanAFailure()
    {
        var view = await new GlobeService(new FakeGlobeStore())
            .ListAsync(Bounds(), GlobeFilter.Unfiltered, CancellationToken.None);

        Assert.Empty(view.Moments);
        Assert.False(view.Truncated);
    }

    [Fact]
    public void ThePublicContractHasNowhereToPutAnExactCoordinate()
    {
        // Privacy by type (A-01), asserted rather than assumed. If somebody adds a field to
        // PublicMoment whose name suggests precision, this fails and they have to justify it in a
        // review rather than in a merge.
        var properties = typeof(PublicMoment)
            .GetProperties()
            .Select(property => property.Name)
            .ToList();

        Assert.Equal(
            ["Id", "CapturedAt", "Latitude", "Longitude", "Text", "HasMedia", "MediaKind"],
            properties);

        // And the two coordinates it does carry are the place's published pair, which the store's
        // projection is what guarantees - see GlobeStore.
        Assert.DoesNotContain("Accuracy", properties);
        Assert.DoesNotContain("IsMocked", properties);
        Assert.DoesNotContain("UserId", properties);
    }

    [Fact]
    public void AMediaKindIsReportedWithoutAWayToFetchIt()
    {
        // The file is safe to serve - its metadata was destroyed on ingest (D-70) - but a public
        // media surface needs the moderation policy behind it (I-14). So the contract says a
        // photograph exists and offers no route to it.
        var moment = new PublicMoment(
            Guid.CreateVersion7(),
            CapturedAt,
            23.8,
            90.4,
            "A quiet afternoon.",
            HasMedia: true,
            MediaKind: MomentMediaKind.Photo);

        Assert.True(moment.HasMedia);
        Assert.Equal(MomentMediaKind.Photo, moment.MediaKind);

        Assert.DoesNotContain(
            typeof(PublicMoment).GetProperties(),
            property => property.Name.Contains("Url", StringComparison.OrdinalIgnoreCase) ||
                        property.Name.Contains("StorageKey", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task ABoxWiderThanThePointQueryAllowsIsRefusedByTheService()
    {
        // The limit moved out of GlobeBounds when clusters arrived, so this is now the test that it
        // is still applied at all. Without it the rectangle would construct happily and the store
        // would be handed a box spanning the world.
        var store = new FakeGlobeStore(Many(1));

        var refusal = await Assert.ThrowsAsync<DomainException>(() =>
            new GlobeService(store).ListAsync(
                GlobeBounds.Create(0, GlobeBounds.MaxPointQuerySpanDegrees + 1, 0, 1),
                GlobeFilter.Unfiltered,
                CancellationToken.None));

        Assert.Contains("Zoom in", refusal.Message, StringComparison.Ordinal);

        // Refused before the store was touched, so a bad question costs nothing.
        Assert.Null(store.LastBounds);
    }

    [Fact]
    public async Task AClusterViewIsNeverTruncatedBecauseItIsNeverCut()
    {
        // **The difference between the two queries in one assertion.** A point view carries a flag
        // saying whether it was cut off; a cluster view has no such flag, because the request's own
        // geometry bounds the answer before the query runs and nothing is ever dropped from it.
        var store = new FakeGlobeStore(Many(5_000));

        var view = await new GlobeService(store).ClusterAsync(
            GlobeGrid.AtZoom(8),
            Bounds(),
            GlobeFilter.Unfiltered,
            CancellationToken.None);

        var cluster = Assert.Single(view.Clusters);

        Assert.Equal(5_000, cluster.Count);

        Assert.DoesNotContain(
            typeof(GlobeClusterView).GetProperties(),
            property => property.Name.Contains("Truncat", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task ABoxCoveringTooManyCellsIsRefusedWithTheCountAndAdvice()
    {
        // The brake on the question rather than on the answer. Ten degrees at the finest zoom is
        // about 53 million cells, so the refusal has to be arithmetic on the request - it cannot
        // wait to see how many come back.
        var store = new FakeGlobeStore(Many(1));

        var refusal = await Assert.ThrowsAsync<DomainException>(() =>
            new GlobeService(store).ClusterAsync(
                GlobeGrid.AtZoom(GlobeGrid.MaxZoom),
                GlobeBounds.Create(0, 10, 0, 10),
                GlobeFilter.Unfiltered,
                CancellationToken.None));

        Assert.Contains("Zoom out", refusal.Message, StringComparison.Ordinal);

        // Not "we found too much" - the store was never asked.
        Assert.False(store.Clustered);
    }

    [Fact]
    public async Task TheWholeWorldIsAnAnswerableQuestionAtACoarseEnoughZoom()
    {
        // The reason clusters exist: the box the point query refuses outright is the ordinary case
        // here. Zoom 4 is a lattice of 32 by 16 cells over the world, which is 512 - inside the cap.
        var store = new FakeGlobeStore(Many(3));

        var view = await new GlobeService(store).ClusterAsync(
            GlobeGrid.AtZoom(4),
            GlobeBounds.Create(-90, 90, -180, 180),
            GlobeFilter.Unfiltered,
            CancellationToken.None);

        Assert.Equal(4, view.Zoom);
        Assert.NotEmpty(view.Clusters);
    }

    [Fact]
    public async Task TheGridAndTheBoundsReachTheStoreUnchanged()
    {
        // The same property the point query is held to, and it matters more here: the grid decides
        // both which cell a Moment counts towards and where that cell is drawn, so a service that
        // adjusted either would move every marker on the map.
        var store = new FakeGlobeStore(Many(1));
        var grid = GlobeGrid.AtZoom(11);
        var bounds = Bounds();

        await new GlobeService(store).ClusterAsync(grid, bounds, GlobeFilter.Unfiltered, CancellationToken.None);

        Assert.Equal(grid, store.LastGrid);
        Assert.Equal(bounds, store.LastBounds);
    }

    [Fact]
    public async Task AnEmptyAreaIsNoClustersRatherThanEmptyOnes()
    {
        // Absent rather than present with a count of zero, so an ocean is a short response.
        var view = await new GlobeService(new FakeGlobeStore()).ClusterAsync(
            GlobeGrid.AtZoom(6),
            Bounds(),
            GlobeFilter.Unfiltered,
            CancellationToken.None);

        Assert.Empty(view.Clusters);
    }

    [Fact]
    public async Task TheFilterReachesBothQueriesUnchanged()
    {
        // The same property the bounds and the grid are held to, and for a sharper reason: the client
        // asks for counts and then for the Moments behind them, so a service that altered the filter
        // between the two calls would have it decide from a count of one set and draw another.
        var store = new FakeGlobeStore(Many(1));
        var filter = GlobeFilter.Create(
            CapturedAt.AddDays(-7),
            CapturedAt,
            PublicMediaFilter.Videos);

        var service = new GlobeService(store);

        await service.ClusterAsync(GlobeGrid.AtZoom(9), Bounds(), filter, CancellationToken.None);
        await service.ListAsync(Bounds(), filter, CancellationToken.None);

        Assert.Equal(filter, store.LastClusterFilter);
        Assert.Equal(filter, store.LastListFilter);
        Assert.Equal(store.LastClusterFilter, store.LastListFilter);
    }

    [Fact]
    public async Task AFilteredViewTruncatesOnTheSameCapAsAnUnfilteredOne()
    {
        // **A filter is not a way out of the cap.** Narrowing does reduce the rows, but a day in a
        // dense box is still more than a hundred - and a view cut from a filtered set is worse than
        // one cut from everything, because a user who has just narrowed a search is readier to
        // believe the short answer is all of it.
        var store = new FakeGlobeStore(Many(GlobeService.MaxMomentsPerView + 1));

        var view = await new GlobeService(store).ListAsync(
            Bounds(),
            GlobeFilter.Create(CapturedAt.AddDays(-1), null, PublicMediaFilter.Any),
            CancellationToken.None);

        Assert.Equal(GlobeService.MaxMomentsPerView, view.Moments.Count);
        Assert.True(view.Truncated);
    }

    [Fact]
    public async Task AFilterDoesNotWidenTheBoxThePointQueryWillAccept()
    {
        // **The refusal is about the shape of the question, never about what the answer would have
        // been.** A limit that gave way to a narrow enough filter would make the refusal a function
        // of the data, which turns probing for the filter that is accepted into a way of measuring
        // how busy a box is - from an endpoint whose answers are meant to be all it tells anybody.
        var store = new FakeGlobeStore(Many(1));

        await Assert.ThrowsAsync<DomainException>(() =>
            new GlobeService(store).ListAsync(
                GlobeBounds.Create(0, GlobeBounds.MaxPointQuerySpanDegrees + 1, 0, 1),
                GlobeFilter.Create(CapturedAt, CapturedAt, PublicMediaFilter.Videos),
                CancellationToken.None));

        Assert.Null(store.LastBounds);
        Assert.Null(store.LastListFilter);
    }

    [Fact]
    public async Task AFilterDoesNotWidenTheLatticeAClusterViewMayCover()
    {
        // The cluster half of the rule above. The cell count follows from the request's geometry
        // and nothing else, so the narrowest filter imaginable still cannot buy a finer lattice.
        var store = new FakeGlobeStore(Many(1));

        await Assert.ThrowsAsync<DomainException>(() =>
            new GlobeService(store).ClusterAsync(
                GlobeGrid.AtZoom(GlobeGrid.MaxZoom),
                GlobeBounds.Create(0, 10, 0, 10),
                GlobeFilter.Create(CapturedAt, CapturedAt, PublicMediaFilter.Photos),
                CancellationToken.None));

        Assert.False(store.Clustered);
    }

    [Fact]
    public async Task ACountAndAListGivenOneFilterAreOfTheSameMoments()
    {
        // The protocol's hinge, asserted end to end through a store that applies the filter rather
        // than merely recording it: whatever the count says is in the box is what the list names.
        var photos = Enumerable.Range(0, 4).Select(index => new PublicMoment(
            Guid.CreateVersion7(),
            CapturedAt.AddMinutes(-index),
            23.8,
            90.4,
            null,
            HasMedia: true,
            MediaKind: MomentMediaKind.Photo));

        var captions = Enumerable.Range(0, 7).Select(index => new PublicMoment(
            Guid.CreateVersion7(),
            CapturedAt.AddMinutes(-index),
            23.8,
            90.4,
            "A caption.",
            HasMedia: false,
            MediaKind: null));

        var store = new FakeGlobeStore([.. photos, .. captions]);
        var service = new GlobeService(store);
        var filter = GlobeFilter.Create(null, null, PublicMediaFilter.Photos);

        var counts = await service.ClusterAsync(
            GlobeGrid.AtZoom(9),
            Bounds(),
            filter,
            CancellationToken.None);

        var view = await service.ListAsync(Bounds(), filter, CancellationToken.None);

        Assert.Equal(4, counts.Clusters.Sum(cluster => cluster.Count));
        Assert.Equal(4, view.Moments.Count);
        Assert.False(view.Truncated);
        Assert.All(view.Moments, moment => Assert.Equal(MomentMediaKind.Photo, moment.MediaKind));
    }

    [Fact]
    public async Task ACellWhoseMomentsAreAllFilteredOutIsAbsentRatherThanZero()
    {
        // The same treatment an empty ocean gets, and for the same reason: a client draws nothing
        // for an absent cell, and a filtered-out city would otherwise arrive as a marker saying 0.
        var store = new FakeGlobeStore(
            new PublicMoment(
                Guid.CreateVersion7(),
                CapturedAt,
                23.8,
                90.4,
                "A caption.",
                HasMedia: false,
                MediaKind: null));

        var view = await new GlobeService(store).ClusterAsync(
            GlobeGrid.AtZoom(9),
            Bounds(),
            GlobeFilter.Create(null, null, PublicMediaFilter.Videos),
            CancellationToken.None);

        Assert.Empty(view.Clusters);
    }

    [Fact]
    public void AClusterCarriesNoAuthorAndNoPlaceCount()
    {
        // What the cluster contract leaves out, asserted the way the point contract's absences are.
        // A count of places would begin to describe who is in a cell rather than what is, since a
        // place is one person's notion of one of their own haunts.
        var properties = typeof(MomentCluster)
            .GetProperties()
            .Select(property => property.Name)
            .ToList();

        Assert.Equal(["Column", "Row", "Cell", "Latitude", "Longitude", "Count"], properties);
    }
}
