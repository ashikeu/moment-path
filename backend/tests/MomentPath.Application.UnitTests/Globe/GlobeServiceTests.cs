using MomentPath.Application.Globe;
using MomentPath.Domain.Globe;
using MomentPath.Domain.Moments;

namespace MomentPath.Application.UnitTests.Globe;

/// <summary>
/// A store that records what it was asked and returns what it was told to.
/// </summary>
/// <remarks>
/// The interesting assertion is <see cref="LastLimit"/>: the service asks for one more row than it
/// will return, which is how a full page and an over-full page become different answers without a
/// second query.
/// </remarks>
internal sealed class FakeGlobeStore(params PublicMoment[] moments) : IGlobeStore
{
    public GlobeBounds? LastBounds { get; private set; }

    public int LastLimit { get; private set; }

    public Task<IReadOnlyList<PublicMoment>> ListInBoundsAsync(
        GlobeBounds bounds,
        int limit,
        CancellationToken cancellationToken)
    {
        LastBounds = bounds;
        LastLimit = limit;

        return Task.FromResult<IReadOnlyList<PublicMoment>>([.. moments.Take(limit)]);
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

        var view = await new GlobeService(store).ListAsync(Bounds(), CancellationToken.None);

        Assert.Equal(3, view.Moments.Count);
        Assert.False(view.Truncated);
    }

    [Fact]
    public async Task AnExactlyFullViewIsNotTruncated()
    {
        // The boundary that the extra row exists to resolve. Exactly the cap is a complete answer,
        // and reporting it as truncated would make every busy-but-finite area look cut off.
        var store = new FakeGlobeStore(Many(GlobeService.MaxMomentsPerView));

        var view = await new GlobeService(store).ListAsync(Bounds(), CancellationToken.None);

        Assert.Equal(GlobeService.MaxMomentsPerView, view.Moments.Count);
        Assert.False(view.Truncated);
    }

    [Fact]
    public async Task AnOverfullViewIsTruncatedAndCutToTheCap()
    {
        // **A truncated view that did not say so would be a lie about the world**: a cut-off area
        // is indistinguishable from a quiet one, and the client would draw it confidently.
        var store = new FakeGlobeStore(Many(GlobeService.MaxMomentsPerView + 1));

        var view = await new GlobeService(store).ListAsync(Bounds(), CancellationToken.None);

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

        await new GlobeService(store).ListAsync(Bounds(), CancellationToken.None);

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

        await new GlobeService(store).ListAsync(bounds, CancellationToken.None);

        Assert.Equal(bounds, store.LastBounds);
    }

    [Fact]
    public async Task AnEmptyAreaIsAnEmptyViewRatherThanAFailure()
    {
        var view = await new GlobeService(new FakeGlobeStore())
            .ListAsync(Bounds(), CancellationToken.None);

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
}
