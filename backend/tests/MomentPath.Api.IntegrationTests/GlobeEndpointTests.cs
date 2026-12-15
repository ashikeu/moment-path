using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using MomentPath.Application.Authentication;
using MomentPath.Application.Globe;
using MomentPath.Contracts.Authentication;
using MomentPath.Contracts.Common;
using MomentPath.Contracts.Globe;
using MomentPath.Contracts.Moments;
using MomentPath.Domain.Globe;
using MomentPath.Domain.Privacy;
using MomentPath.Domain.Tracking;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MomentPath.Infrastructure.Persistence;

namespace MomentPath.Api.IntegrationTests;

/// <summary>
/// Globe over the real host and real SQL Server (G-01, A-01).
/// </summary>
/// <remarks>
/// <para>
/// <strong>The test to read first is <c>TheExactCoordinateNeverAppearsInAPublicResponse</c></strong>,
/// which is the one A-02's rationale asked for by name: serialize every public response and assert
/// the real latitude and longitude appear nowhere in the payload.
/// </para>
/// <para>
/// <strong>Every test here captures at a coordinate of its own</strong>, because the test database
/// persists between runs and holds public Moments from every previous one. A box drawn around a
/// shared fixture coordinate would accumulate neighbours and the counts would drift upwards until
/// somebody deleted the database. A test that needs "only mine are here" draws its box around a
/// coordinate nothing else has used.
/// </para>
/// <para>
/// The box is drawn around the *published* point rather than the captured one, which is itself the
/// surface working as designed: a client knows where a Moment appears on the map and has no way to
/// ask about where it was really taken.
/// </para>
/// </remarks>
[Collection(ApiIntegrationCollection.Name)]
public sealed class GlobeEndpointTests(MomentPathApiFactory factory)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    private static readonly DateTimeOffset CapturedAt =
        new(2026, 12, 13, 9, 0, 0, TimeSpan.Zero);

    /// <summary>A coordinate nothing else in the suite or a previous run has used.</summary>
    /// <remarks>
    /// Spread over a degree or so of empty ocean south-west of the usual Dhaka fixture, far enough
    /// from it that a 0.2-degree box around one never reaches another.
    /// </remarks>
    private static (double Latitude, double Longitude) SomewhereOfItsOwn()
    {
        var latitude = -40 - (Random.Shared.Next(0, 400_000) / 100_000d);
        var longitude = -120 - (Random.Shared.Next(0, 400_000) / 100_000d);

        return (latitude, longitude);
    }

    private static string NewClientId() => $"id-{Guid.CreateVersion7():N}";

    private async Task<HttpClient> ArrangeSignedInClientAsync()
    {
        var idToken = $"stub-id-token-{Guid.CreateVersion7():N}";

        factory.GoogleVerifier.Accept(
            idToken,
            new VerifiedGoogleIdentity(
                $"test-subject-{Guid.CreateVersion7():N}",
                $"user-{Guid.CreateVersion7():N}@example.com",
                "Moment User",
                null));

        var client = factory.CreateClient();

        var response = await client.PostAsJsonAsync(
            "/api/v1/auth/google",
            new GoogleSignInRequest { IdToken = idToken, DeviceLabel = "Integration Test" });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var session = await response.Content.ReadFromJsonAsync<AuthSessionResponse>(JsonOptions);

        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", session!.AccessToken);

        return client;
    }

    private static async Task<MomentResponse> CaptureAsync(
        HttpClient client,
        double latitude,
        double longitude,
        string visibility,
        string text,
        DateTimeOffset? capturedAt = null)
    {
        using var form = new MultipartFormDataContent
        {
            { new StringContent(NewClientId()), "ClientMomentId" },
            { new StringContent((capturedAt ?? CapturedAt).ToString("o")), "CapturedAt" },
            { new StringContent(latitude.ToString(CultureInfo.InvariantCulture)), "Latitude" },
            { new StringContent(longitude.ToString(CultureInfo.InvariantCulture)), "Longitude" },
            { new StringContent("8"), "AccuracyMeters" },
            { new StringContent(visibility), "Visibility" },
        };

        if (text is not null)
        {
            form.Add(new StringContent(text), "Text");
        }

        var response = await client.PostAsync("/api/v1/moments", form);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);

        return (await response.Content.ReadFromJsonAsync<MomentResponse>(JsonOptions))!;
    }

    /// <summary>A caption no other capture in this run or any previous one carries.</summary>
    /// <remarks>
    /// <strong>The test database persists between runs, so counting rows in a box is counting this
    /// run's Moments plus every earlier run's.</strong> The fix the media suite already arrived at
    /// was to assert "at least one"; here each capture is instead tagged, and assertions pick their
    /// own Moment out of whatever else is in the view. That is strictly stronger: it survives
    /// neighbours, and it survives two tests in this class choosing nearby coordinates - which is
    /// exactly what broke it, two captures 0.08 degrees apart sharing one 0.2-degree box.
    /// </remarks>
    private static string NewMarker() => $"marker-{Guid.CreateVersion7():N}";

    private static string BoxAround(double latitude, double longitude, double halfSpan = 0.1) =>
        string.Create(
            CultureInfo.InvariantCulture,
            $"south={latitude - halfSpan}&north={latitude + halfSpan}&west={longitude - halfSpan}&east={longitude + halfSpan}");

    private static async Task<GlobeMomentsResponse> GlobeAsync(HttpClient client, string query)
    {
        var response = await client.GetAsync($"/api/v1/globe/moments?{query}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        return (await response.Content.ReadFromJsonAsync<GlobeMomentsResponse>(JsonOptions))!;
    }

    /// <summary>The published point stored for the place behind a Moment.</summary>
    private async Task<(double Latitude, double Longitude)> ReadPublishedPointAsync(
        string clientMomentId)
    {
        using var scope = factory.Services.CreateScope();

        var db = scope.ServiceProvider.GetRequiredService<MomentPathDbContext>();

        var point = await db.Moments
            .AsNoTracking()
            .Where(moment => moment.ClientMomentId == clientMomentId)
            .Select(moment => new ValueTuple<double?, double?>(
                moment.Location!.PublicLatitude,
                moment.Location.PublicLongitude))
            .SingleAsync();

        return (point.Item1!.Value, point.Item2!.Value);
    }

    [Fact]
    public async Task APublicMomentAppearsOnGlobeAtItsApproximatedPoint()
    {
        var client = await ArrangeSignedInClientAsync();
        var (latitude, longitude) = SomewhereOfItsOwn();
        var marker = NewMarker();

        await CaptureAsync(client, latitude, longitude, "public", marker);

        // The box is drawn generously around the capture, because the published point is up to a
        // kilometre away from it in an unknown direction - which is the surface working.
        var view = await GlobeAsync(client, BoxAround(latitude, longitude));

        var moment = Assert.Single(view.Moments, found => found.Text == marker);

        Assert.False(view.Truncated);

        var error = Geo.DistanceMeters(latitude, longitude, moment.Latitude, moment.Longitude);

        Assert.True(error > 1, $"Globe served the real coordinate - only {error:F1} m out.");
        Assert.True(
            error <= PublicLocationProjector.MaxPublishedErrorMeters,
            $"Globe served a point {error:F0} m from the capture.");
    }

    [Fact]
    public async Task TheExactCoordinateNeverAppearsInAPublicResponse()
    {
        // **The test A-02's rationale asked for by name.** The whole payload is searched as text,
        // not field by field, so a coordinate smuggled into some future field - a caption, a
        // debugging echo, an error detail - fails this too.
        var client = await ArrangeSignedInClientAsync();
        var (latitude, longitude) = SomewhereOfItsOwn();

        // A caption, because a Moment carrying neither text nor a file is refused - and because a
        // caption is one more field a coordinate could be smuggled into.
        await CaptureAsync(client, latitude, longitude, "public", NewMarker());

        var payload = await client.GetStringAsync(
            $"/api/v1/globe/moments?{BoxAround(latitude, longitude)}");

        foreach (var format in new[] { "F6", "F5", "F4", "R" })
        {
            Assert.DoesNotContain(
                latitude.ToString(format, CultureInfo.InvariantCulture),
                payload,
                StringComparison.Ordinal);

            Assert.DoesNotContain(
                longitude.ToString(format, CultureInfo.InvariantCulture),
                payload,
                StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task APrivateMomentIsInvisibleOnGlobe()
    {
        var client = await ArrangeSignedInClientAsync();
        var (latitude, longitude) = SomewhereOfItsOwn();

        var marker = NewMarker();

        await CaptureAsync(client, latitude, longitude, "onlyMe", marker);

        // Invisible to its own author, which is the point: Globe is a view of what is public, not a
        // view tailored to who is asking. An endpoint that showed the caller their own private
        // Moments would be one `if` away from showing them somebody else's.
        var view = await GlobeAsync(client, BoxAround(latitude, longitude));

        Assert.DoesNotContain(view.Moments, found => found.Text == marker);
    }

    [Fact]
    public async Task AnEarthMateMomentIsInvisibleOnGlobe()
    {
        var client = await ArrangeSignedInClientAsync();
        var (latitude, longitude) = SomewhereOfItsOwn();

        var marker = NewMarker();

        await CaptureAsync(client, latitude, longitude, "earthMate", marker);

        // Three privacy levels, one public surface (S-01). Earth Mate content reaches authorized
        // relationships through a different mechanism that does not exist yet (E-02).
        var view = await GlobeAsync(client, BoxAround(latitude, longitude));

        Assert.DoesNotContain(view.Moments, found => found.Text == marker);
    }

    [Fact]
    public async Task AnotherAccountsPublicMomentIsVisible()
    {
        // **The first time in this product that one person's data reaches another.** Worth its own
        // test rather than being implied by the others, which all look at the author's own Moment
        // and would pass just as well if Globe were secretly scoped to the caller.
        var author = await ArrangeSignedInClientAsync();
        var (latitude, longitude) = SomewhereOfItsOwn();

        var marker = NewMarker();

        await CaptureAsync(author, latitude, longitude, "public", marker);

        var stranger = await ArrangeSignedInClientAsync();

        var view = await GlobeAsync(stranger, BoxAround(latitude, longitude));

        Assert.Single(view.Moments, found => found.Text == marker);
    }

    [Fact]
    public async Task MomentsOutsideTheBoxAreNotReturned()
    {
        var client = await ArrangeSignedInClientAsync();
        var (latitude, longitude) = SomewhereOfItsOwn();

        var marker = NewMarker();

        await CaptureAsync(client, latitude, longitude, "public", marker);

        // A box of the same size, five degrees away. Far enough that no approximation reaches it.
        var elsewhere = await GlobeAsync(client, BoxAround(latitude + 5, longitude + 5));

        Assert.DoesNotContain(elsewhere.Moments, found => found.Text == marker);
    }

    [Fact]
    public async Task EveryPublicMomentAtOnePlaceSharesOneCoordinate()
    {
        // D-72 as Globe renders it: a cluster of a user's Moments at one place is a stack of
        // identical points, so a centroid of any number of them is that point. Keyed on the Moment,
        // the centroid would have drifted towards the truth.
        var client = await ArrangeSignedInClientAsync();
        var (latitude, longitude) = SomewhereOfItsOwn();

        var marker = NewMarker();

        await CaptureAsync(client, latitude, longitude, "public", marker);
        await CaptureAsync(client, latitude, longitude, "public", marker, CapturedAt.AddMinutes(5));
        await CaptureAsync(client, latitude, longitude, "public", marker, CapturedAt.AddMinutes(9));

        var view = await GlobeAsync(client, BoxAround(latitude, longitude));

        var mine = view.Moments.Where(moment => moment.Text == marker).ToList();

        Assert.Equal(3, mine.Count);
        Assert.Single(mine.Select(moment => (moment.Latitude, moment.Longitude)).Distinct());
    }

    [Fact]
    public async Task MomentsComeBackNewestFirst()
    {
        var client = await ArrangeSignedInClientAsync();
        var (latitude, longitude) = SomewhereOfItsOwn();

        var marker = NewMarker();

        await CaptureAsync(client, latitude, longitude, "public", $"{marker}-first", CapturedAt);
        await CaptureAsync(client, latitude, longitude, "public", $"{marker}-second", CapturedAt.AddHours(1));

        var view = await GlobeAsync(client, BoxAround(latitude, longitude));

        var mine = view.Moments
            .Where(moment => moment.Text?.StartsWith(marker, StringComparison.Ordinal) == true)
            .Select(moment => moment.Text)
            .ToList();

        Assert.Equal([$"{marker}-second", $"{marker}-first"], mine);
    }

    [Fact]
    public async Task ABoxAcrossTheAntimeridianFindsBothSidesOfIt()
    {
        // The case a naive longitude comparison returns nothing at all for.
        var client = await ArrangeSignedInClientAsync();

        // Deliberately close to the line, on both sides, far enough south to be alone.
        var marker = NewMarker();

        await CaptureAsync(client, -52.1, 179.6, "public", $"{marker}-west");
        await CaptureAsync(client, -52.1, -179.6, "public", $"{marker}-east");

        var view = await GlobeAsync(client, "south=-53&north=-51&west=179&east=-179");

        // The published points are up to a kilometre from the captures in an unknown direction, so
        // an individual point can fall outside this box - but not both, and the naive longitude
        // comparison this test exists for returns nothing at all.
        Assert.Contains(
            view.Moments,
            found => found.Text?.StartsWith(marker, StringComparison.Ordinal) == true);
    }

    [Fact]
    public async Task AMediaMomentSaysSoWithoutOfferingAWayToFetchIt()
    {
        var client = await ArrangeSignedInClientAsync();
        var (latitude, longitude) = SomewhereOfItsOwn();

        // A caption nothing else can produce. **Not decoration: this test asserted that its box
        // held exactly one Moment with media, and the test database persists between runs** - so
        // once two runs happened to pick points within a tenth of a degree of each other, the
        // assertion failed having found nothing wrong. Observed on 2026-12-14, after holding for
        // several days. The same defect, and the same cure, as part 4's
        // `APrivateMomentIsCountedNowhere`: claim something about *this* Moment rather than about
        // everything in a shared patch of ocean.
        var caption = $"A photograph of somewhere {Guid.CreateVersion7():N}";

        using var form = new MultipartFormDataContent
        {
            { new StringContent(NewClientId()), "ClientMomentId" },
            { new StringContent(CapturedAt.ToString("o")), "CapturedAt" },
            { new StringContent(latitude.ToString(CultureInfo.InvariantCulture)), "Latitude" },
            { new StringContent(longitude.ToString(CultureInfo.InvariantCulture)), "Longitude" },
            { new StringContent("8"), "AccuracyMeters" },
            { new StringContent("public"), "Visibility" },
            { new StringContent(caption), "Text" },
        };

        var file = new ByteArrayContent(TestMedia.Jpeg());

        file.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
        form.Add(file, "Media", "capture.jpg");

        Assert.Equal(
            HttpStatusCode.Created,
            (await client.PostAsync("/api/v1/moments", form)).StatusCode);

        var payload = await client.GetStringAsync(
            $"/api/v1/globe/moments?{BoxAround(latitude, longitude)}");

        var view = await GlobeAsync(client, BoxAround(latitude, longitude));
        var moment = Assert.Single(view.Moments, found => found.Text == caption);

        Assert.True(moment.HasMedia);
        Assert.Equal(MomentMediaKindDto.Photo, moment.MediaKind);

        // No route to the bytes, by design, until there is a way to report what they show (I-14).
        Assert.DoesNotContain("storageKey", payload, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("mediaUrl", payload, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("south=23.9&north=23.7&west=90.3&east=90.5")]
    [InlineData("south=-91&north=0&west=0&east=1")]
    [InlineData("south=0&north=1&west=0&east=181")]
    public async Task ABoxThatIsNotARectangleIsRefused(string query)
    {
        var client = await ArrangeSignedInClientAsync();

        var response = await client.GetAsync($"/api/v1/globe/moments?{query}");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task ABoxWiderThanTheLimitIsRefusedWithAdvice()
    {
        var client = await ArrangeSignedInClientAsync();

        var response = await client.GetAsync(
            FormattableString.Invariant(
                $"/api/v1/globe/moments?south=0&north={GlobeBounds.MaxPointQuerySpanDegrees + 1}&west=0&east=1"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

        // A refusal a client cannot act on is just a failure. This one says what to do instead.
        Assert.Contains("Zoom in", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task GlobeRequiresAnAccessToken()
    {
        // Public Moments, authenticated endpoint: nothing here is tailored to the caller, but an
        // anonymous public map is a scraper's endpoint and the rate limits are counted per caller.
        var response = await factory.CreateClient().GetAsync(
            "/api/v1/globe/moments?south=0&north=1&west=0&east=1");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task GlobeIsPublishedInTheOpenApiDocument()
    {
        var document = await factory.CreateClient().GetStringAsync("/openapi/v1.json");

        Assert.Contains("/api/v1/globe/moments", document, StringComparison.Ordinal);
        Assert.Contains("GlobeMomentsResponse", document, StringComparison.Ordinal);

        // And the contract that carries no exact coordinate is the one published.
        Assert.Contains("PublicMomentResponse", document, StringComparison.Ordinal);
    }

    /// <summary>
    /// A Moment whose published point is far enough from its capture for a box to hold one and not
    /// the other, with the two coordinates it was built from.
    /// </summary>
    /// <remarks>
    /// The offset is uniform over a disc of a kilometre, so an individual Moment's can be a few
    /// metres. Fresh places are tried until one lands far enough out - each has a 75% chance of
    /// clearing 500 m, so ten attempts fail with a probability of about one in a million, and the
    /// loop throws rather than silently weakening the assertion if it ever does.
    /// </remarks>
    private async Task<(string ClientMomentId, double CaptureLatitude, double CaptureLongitude)>
        ArrangeWellSeparatedMomentAsync(HttpClient client)
    {
        foreach (var attempt in Enumerable.Range(0, 10))
        {
            var (latitude, longitude) = SomewhereOfItsOwn();

            var moment = await CaptureAsync(client, latitude, longitude, "public", NewMarker());
            var published = await ReadPublishedPointAsync(moment.ClientMomentId);

            var separation = Geo.DistanceMeters(
                latitude,
                longitude,
                published.Latitude,
                published.Longitude);

            if (separation > 500)
            {
                return (moment.ClientMomentId, latitude, longitude);
            }
        }

        throw new InvalidOperationException(
            "Ten places in a row published within 500 m of their capture, which should happen " +
            "about once in a million runs. Suspect the offset rather than the test.");
    }

    [Fact]
    public async Task ATightBoxAroundTheRealCoordinateFindsNothing()
    {
        // **The test that proves the filter is on the published point and not the real one, and the
        // only one here that does.** Every other test draws a box wide enough to contain both
        // coordinates, so all of them would pass just as happily against a query that filtered on
        // the true location - which would let a client binary-search a home address in about forty
        // requests while every response stayed perfectly approximated.
        //
        // This box is about 220 m across, centred on the capture, and chosen so the published point
        // lies outside it. A query filtering on the real coordinate returns the Moment. A query
        // filtering on the published one returns nothing.
        var client = await ArrangeSignedInClientAsync();

        var (clientMomentId, latitude, longitude) = await ArrangeWellSeparatedMomentAsync(client);

        const double HalfSpan = 0.001;

        var published = await ReadPublishedPointAsync(clientMomentId);

        // The premise, asserted rather than assumed: this box really does exclude the published
        // point, so an empty result means the filter ignored the real coordinate.
        Assert.False(
            GlobeBounds
                .Create(latitude - HalfSpan, latitude + HalfSpan, longitude - HalfSpan, longitude + HalfSpan)
                .Contains(published.Latitude, published.Longitude),
            "The box was meant to exclude the published point.");

        var view = await GlobeAsync(client, BoxAround(latitude, longitude, HalfSpan));

        Assert.Empty(view.Moments);

    }

    [Fact]
    public async Task ATightBoxAroundThePublishedPointFindsIt()
    {
        // The other half, and the control for the test above: without it, an empty answer there
        // could mean the box was simply wrong, or that nothing had been stored, or that Globe was
        // broken. The same Moment, a box of the same size around the other coordinate, and it comes
        // back - so the filter is working and it is working on the published point.
        var client = await ArrangeSignedInClientAsync();

        var (clientMomentId, _, _) = await ArrangeWellSeparatedMomentAsync(client);

        var published = await ReadPublishedPointAsync(clientMomentId);

        var view = await GlobeAsync(
            client,
            BoxAround(published.Latitude, published.Longitude, 0.001));

        Assert.NotEmpty(view.Moments);
    }

    [Fact]
    public void TheViewCapIsTheOneTheServiceEnforces()
    {
        // Guards the two constants against drifting apart, since the endpoint documents the cap and
        // the service applies it.
        Assert.Equal(100, GlobeService.MaxMomentsPerView);
    }

    // ---------------------------------------------------------------------------------------
    // Clusters (G-01, D-75). The counts a wide view is drawn from.
    // ---------------------------------------------------------------------------------------

    private static string BoxQuery(GlobeBounds bounds) =>
        string.Create(
            CultureInfo.InvariantCulture,
            $"south={bounds.South}&north={bounds.North}&west={bounds.West}&east={bounds.East}");

    private static string ClusterQuery(GlobeBounds bounds, int zoom) =>
        FormattableString.Invariant($"{BoxQuery(bounds)}&zoom={zoom}");

    private static async Task<GlobeClustersResponse> ClustersAsync(HttpClient client, string query)
    {
        var response = await client.GetAsync($"/api/v1/globe/clusters?{query}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        return (await response.Content.ReadFromJsonAsync<GlobeClustersResponse>(JsonOptions))!;
    }

    /// <summary>The single cell of the finest grid that a coordinate falls in.</summary>
    /// <remarks>
    /// About 152 m across, which is finer than the kilometre a published point is offset by - so a
    /// cell drawn around a capture does not contain that place's published point, and a cell drawn
    /// around the published point does not contain the capture. That separation is what the two
    /// tests below are built on.
    /// </remarks>
    private static (GlobeGrid Grid, GlobeBounds Cell) CellAround(double latitude, double longitude)
    {
        var grid = GlobeGrid.AtZoom(GlobeGrid.MaxZoom);

        return (grid, grid.CellBounds(grid.ColumnOf(longitude), grid.RowOf(latitude)));
    }

    [Fact]
    public async Task APublicMomentIsCountedInTheCellOfItsPublishedPoint()
    {
        var client = await ArrangeSignedInClientAsync();
        var (latitude, longitude) = SomewhereOfItsOwn();

        var moment = await CaptureAsync(client, latitude, longitude, "public", NewMarker());
        var published = await ReadPublishedPointAsync(moment.ClientMomentId);

        var (grid, cell) = CellAround(published.Latitude, published.Longitude);

        var view = await ClustersAsync(client, ClusterQuery(cell, grid.Zoom));

        Assert.Equal(grid.Zoom, view.Zoom);

        var cluster = Assert.Single(
            view.Clusters,
            found => found.Cell.X == grid.ColumnOf(published.Longitude) &&
                     found.Cell.Y == grid.RowOf(published.Latitude));

        Assert.Equal(1, cluster.Count);

        // **The lattice has two definitions - one in C# and one in the GROUP BY - and this is what
        // holds them together.** The cell the database assigned this Moment to is the cell the
        // domain grid puts its published coordinate in, indices and bounds alike.
        Assert.Equal(cell.South, cluster.Cell.South, 9);
        Assert.Equal(cell.North, cluster.Cell.North, 9);
        Assert.Equal(cell.West, cluster.Cell.West, 9);
        Assert.Equal(cell.East, cluster.Cell.East, 9);

        // One place in the cell, so the centroid is that place's point exactly.
        Assert.Equal(published.Latitude, cluster.Latitude, PublicCoordinate.DecimalPlaces);
        Assert.Equal(published.Longitude, cluster.Longitude, PublicCoordinate.DecimalPlaces);
    }

    [Fact]
    public async Task ACellAroundTheRealCoordinateCountsNothing()
    {
        // **The clustering half of the test that proves the filter is on the published point**, and
        // the only cluster test that would fail if it were not. Every other one here draws a box
        // wide enough to hold both coordinates, so all of them would pass just as happily against a
        // query that grouped the rows a real-coordinate filter let through - which would let a
        // client binary-search a home address while every centroid stayed perfectly approximated.
        //
        // Verified by introducing the leak on purpose: with the bounds compared against
        // MomentLocation.Latitude, this test and its control below are the ones that fail.
        var client = await ArrangeSignedInClientAsync();

        var (clientMomentId, latitude, longitude) = await ArrangeWellSeparatedMomentAsync(client);

        var published = await ReadPublishedPointAsync(clientMomentId);
        var (grid, cell) = CellAround(latitude, longitude);

        // The premise, asserted rather than assumed: this cell really does exclude the published
        // point, so an empty answer means the filter ignored the real coordinate.
        Assert.False(
            cell.Contains(published.Latitude, published.Longitude),
            "The cell was meant to exclude the published point.");

        var view = await ClustersAsync(client, ClusterQuery(cell, grid.Zoom));

        Assert.Empty(view.Clusters);
    }

    [Fact]
    public async Task ACellAroundThePublishedPointCountsIt()
    {
        // The control for the test above. Without it, an empty answer there could mean the cell was
        // wrong, or that nothing had been stored, or that clustering was broken outright.
        var client = await ArrangeSignedInClientAsync();

        var (clientMomentId, _, _) = await ArrangeWellSeparatedMomentAsync(client);

        var published = await ReadPublishedPointAsync(clientMomentId);
        var (grid, cell) = CellAround(published.Latitude, published.Longitude);

        var view = await ClustersAsync(client, ClusterQuery(cell, grid.Zoom));

        Assert.NotEmpty(view.Clusters);
        Assert.Contains(view.Clusters, cluster => cluster.Count >= 1);
    }

    [Fact]
    public async Task ManyMomentsAtOnePlaceAreOneClusterStandingOnOnePoint()
    {
        // **D-72 as clustering sees it.** A cell holding one place averages one value however many
        // Moments are on it, so the centroid is that point and no amount of publishing moves it
        // towards the truth. Keyed on the Moment, each of these three would have carried its own
        // offset and this centroid would have been a better estimate of the capture than any of
        // them - which is the leak the keying exists to prevent and this is the shape of it.
        var client = await ArrangeSignedInClientAsync();
        var (latitude, longitude) = SomewhereOfItsOwn();

        var first = await CaptureAsync(client, latitude, longitude, "public", NewMarker());

        await CaptureAsync(client, latitude, longitude, "public", NewMarker(), CapturedAt.AddMinutes(5));
        await CaptureAsync(client, latitude, longitude, "public", NewMarker(), CapturedAt.AddMinutes(9));

        var published = await ReadPublishedPointAsync(first.ClientMomentId);
        var (grid, cell) = CellAround(published.Latitude, published.Longitude);

        var view = await ClustersAsync(client, ClusterQuery(cell, grid.Zoom));

        var cluster = Assert.Single(
            view.Clusters,
            found => found.Cell.X == grid.ColumnOf(published.Longitude) &&
                     found.Cell.Y == grid.RowOf(published.Latitude));

        Assert.Equal(3, cluster.Count);

        Assert.Equal(published.Latitude, cluster.Latitude, PublicCoordinate.DecimalPlaces);
        Assert.Equal(published.Longitude, cluster.Longitude, PublicCoordinate.DecimalPlaces);
    }

    [Fact]
    public async Task OnlyThePublicMomentsAtAPlaceAreCounted()
    {
        // **Visibility is filtered per Moment, not per place**, which is the distinction a count can
        // get wrong in a way a list cannot: all three of these hang off one anchor, and that anchor
        // has published - so the cell exists and the question is only what it adds up to. A count of
        // three here would mean the private and Earth Mate Moments had been counted on the strength
        // of their place being public, which is the sort of thing an aggregate does when the join
        // and the filter are written in the wrong order.
        //
        // This replaced a test that captured one private Moment and asserted the whole response was
        // empty. That one passed and then failed on a rerun: the suite's coordinates are random
        // within one stretch of ocean and the database persists, so a box a tenth of a degree wide
        // eventually contains a stranger. A tight cell with a known count does not care who else is
        // on the map, which is the same lesson the markers elsewhere in this class encode.
        var client = await ArrangeSignedInClientAsync();
        var (latitude, longitude) = SomewhereOfItsOwn();

        var publicMoment = await CaptureAsync(client, latitude, longitude, "public", NewMarker());

        await CaptureAsync(client, latitude, longitude, "onlyMe", NewMarker(), CapturedAt.AddMinutes(3));
        await CaptureAsync(client, latitude, longitude, "earthMate", NewMarker(), CapturedAt.AddMinutes(6));

        var published = await ReadPublishedPointAsync(publicMoment.ClientMomentId);
        var (grid, cell) = CellAround(published.Latitude, published.Longitude);

        var view = await ClustersAsync(client, ClusterQuery(cell, grid.Zoom));

        var cluster = Assert.Single(
            view.Clusters,
            found => found.Cell.X == grid.ColumnOf(published.Longitude) &&
                     found.Cell.Y == grid.RowOf(published.Latitude));

        Assert.Equal(1, cluster.Count);
    }

    [Fact]
    public async Task TheCountsInABoxAgreeWithTheMomentsInTheSameBox()
    {
        // **The two queries cross-checked against each other**, which is the only test here that
        // could catch a cell assignment that quietly dropped or double-counted a row: the clusters
        // are counting exactly the Moments the other query names, so their total has to match.
        var client = await ArrangeSignedInClientAsync();
        var (latitude, longitude) = SomewhereOfItsOwn();

        var marker = NewMarker();

        await CaptureAsync(client, latitude, longitude, "public", marker);
        await CaptureAsync(client, latitude, longitude, "public", marker, CapturedAt.AddMinutes(4));

        var box = GlobeBounds.Create(
            latitude - 0.05,
            latitude + 0.05,
            longitude - 0.05,
            longitude + 0.05);

        var moments = await GlobeAsync(client, BoxQuery(box));
        var clusters = await ClustersAsync(client, ClusterQuery(box, 12));

        Assert.False(moments.Truncated, "A truncated page cannot be compared against a count.");
        Assert.Equal(moments.Moments.Count, clusters.Clusters.Sum(cluster => cluster.Count));
    }

    [Fact]
    public async Task TheWholeWorldIsAnOrdinaryClusterRequest()
    {
        // **The box the point query refuses outright, and the reason clusters exist.** Zoom 4 is a
        // lattice of 32 by 16 over the world - inside the cell cap - and the suite has left public
        // Moments in it, so this is a real answer rather than an empty one.
        var client = await ArrangeSignedInClientAsync();

        await CaptureAsync(client, 23.78, 90.41, "public", NewMarker());

        var view = await ClustersAsync(client, "south=-90&north=90&west=-180&east=180&zoom=4");

        Assert.Equal(4, view.Zoom);
        Assert.NotEmpty(view.Clusters);

        // Every cluster sits inside the cell it reports, and every cell is on the world.
        foreach (var cluster in view.Clusters)
        {
            Assert.True(cluster.Count > 0, "A cluster with nothing in it should not be reported.");

            Assert.InRange(cluster.Latitude, cluster.Cell.South, cluster.Cell.North);
            Assert.InRange(cluster.Longitude, cluster.Cell.West, cluster.Cell.East);
        }

        // The same request to the other endpoint is still refused, which is the division of labour
        // this part of the phase exists to create.
        var refused = await client.GetAsync(
            "/api/v1/globe/moments?south=-90&north=90&west=-180&east=180");

        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
    }

    [Fact]
    public async Task ARequestCoveringTooManyCellsIsRefusedWithTheCountAndAdvice()
    {
        var client = await ArrangeSignedInClientAsync();

        var response = await client.GetAsync(FormattableString.Invariant(
            $"/api/v1/globe/clusters?south=0&north=10&west=0&east=10&zoom={GlobeGrid.MaxZoom}"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

        var body = await response.Content.ReadAsStringAsync();

        // Refused on the question, so the message is about the question: how many cells were asked
        // for, and which way to move. Nothing about how much is there.
        Assert.Contains("Zoom out", body, StringComparison.Ordinal);
        Assert.Contains("cells", body, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(99)]
    public async Task AZoomOffTheScaleIsRefused(int zoom)
    {
        var client = await ArrangeSignedInClientAsync();

        var response = await client.GetAsync(FormattableString.Invariant(
            $"/api/v1/globe/clusters?south=0&north=1&west=0&east=1&zoom={zoom}"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task AClusterBoxThatIsNotARectangleIsRefused()
    {
        // North below south is not a rectangle in any projection, here as much as there. The width
        // limit is the one rule the two endpoints do not share.
        var client = await ArrangeSignedInClientAsync();

        var response = await client.GetAsync(
            "/api/v1/globe/clusters?south=23.9&north=23.7&west=90.3&east=90.5&zoom=8");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task TheExactCoordinateNeverAppearsInAClusterResponse()
    {
        // The same whole-payload search the point query is held to, because a centroid is computed
        // from stored values and a mistake in the aggregate is exactly the kind that would put a
        // real coordinate in a response that looks approximate.
        var client = await ArrangeSignedInClientAsync();
        var (latitude, longitude) = SomewhereOfItsOwn();

        await CaptureAsync(client, latitude, longitude, "public", NewMarker());

        var payload = await client.GetStringAsync(FormattableString.Invariant(
            $"/api/v1/globe/clusters?south={latitude - 0.05}&north={latitude + 0.05}&west={longitude - 0.05}&east={longitude + 0.05}&zoom=12"));

        foreach (var format in new[] { "F6", "F5", "F4", "R" })
        {
            Assert.DoesNotContain(
                latitude.ToString(format, CultureInfo.InvariantCulture),
                payload,
                StringComparison.Ordinal);

            Assert.DoesNotContain(
                longitude.ToString(format, CultureInfo.InvariantCulture),
                payload,
                StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task ClustersRequireAnAccessToken()
    {
        var response = await factory.CreateClient().GetAsync(
            "/api/v1/globe/clusters?south=0&north=1&west=0&east=1&zoom=8");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task ClustersArePublishedInTheOpenApiDocument()
    {
        var document = await factory.CreateClient().GetStringAsync("/openapi/v1.json");

        Assert.Contains("/api/v1/globe/clusters", document, StringComparison.Ordinal);
        Assert.Contains("GlobeClustersResponse", document, StringComparison.Ordinal);
        Assert.Contains("MomentClusterResponse", document, StringComparison.Ordinal);
    }

    [Fact]
    public void TheCellCapIsTheOneTheServiceEnforces()
    {
        // The endpoint documents the cap and the service applies it, so the two are pinned together
        // the way the Moment cap already is.
        Assert.Equal(1024, GlobeService.MaxCellsPerView);
    }

    // ---------------------------------------------------------------------------------------
    // Filters (G-01). The other half of what G-01 names, owed since part 3.
    // ---------------------------------------------------------------------------------------

    /// <summary>A capture instant no other test in this suite or a previous run has used.</summary>
    /// <remarks>
    /// <para>
    /// <strong>The window is the isolation here, and it is stronger than a coordinate of its
    /// own.</strong> Every other test in this file captures at <see cref="CapturedAt"/> - 13
    /// December 2026 - so a filter test that captures somewhere in 2019 is alone in its window
    /// whatever else the shared database holds and whatever coordinate another run happened to pick.
    /// That is what lets these tests draw a box twelve degrees wide and still assert exact counts.
    /// </para>
    /// <para>
    /// The past rather than the future, because a capture more than 24 hours ahead of server time is
    /// refused outright (<c>MomentLimits.MaxCaptureClockSkewAhead</c>) - and nothing bounds how long
    /// ago a Moment may have been captured, which is correct: a device's clock may be wrong by years
    /// and the Moment still happened.
    /// </para>
    /// </remarks>
    private static DateTimeOffset SomeTimeOfItsOwn() =>
        new DateTimeOffset(2019, 1, 1, 0, 0, 0, TimeSpan.Zero)
            .AddTicks(Random.Shared.NextInt64(0, TimeSpan.TicksPerDay * 365));

    /// <summary>A capture instant as the query string has to carry it.</summary>
    /// <remarks>
    /// <strong>Escaped, and the escaping is not incidental.</strong> The round-trip format of a
    /// <c>DateTimeOffset</c> ends in <c>+00:00</c> for UTC, and a bare <c>+</c> in a query string
    /// decodes to a space - so the unescaped value arrives as <c>...T12:00:00.0000000 00:00</c>,
    /// fails to parse, and the request is a 400 that looks like the server rejecting a perfectly
    /// good timestamp. The device sends <c>Z</c> instead, which has the same problem solved a
    /// different way; this escapes, so the test exercises the offset form as well.
    /// </remarks>
    private static string When(DateTimeOffset at) =>
        Uri.EscapeDataString(at.ToString("o", CultureInfo.InvariantCulture));

    private static async Task<MomentResponse> CapturePhotoAsync(
        HttpClient client,
        double latitude,
        double longitude,
        string caption,
        DateTimeOffset capturedAt)
    {
        using var form = new MultipartFormDataContent
        {
            { new StringContent(NewClientId()), "ClientMomentId" },
            { new StringContent(capturedAt.ToString("o", CultureInfo.InvariantCulture)), "CapturedAt" },
            { new StringContent(latitude.ToString(CultureInfo.InvariantCulture)), "Latitude" },
            { new StringContent(longitude.ToString(CultureInfo.InvariantCulture)), "Longitude" },
            { new StringContent("8"), "AccuracyMeters" },
            { new StringContent("public"), "Visibility" },
            { new StringContent(caption), "Text" },
        };

        var file = new ByteArrayContent(TestMedia.Jpeg());

        file.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
        form.Add(file, "Media", "capture.jpg");

        var response = await client.PostAsync("/api/v1/moments", form);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);

        return (await response.Content.ReadFromJsonAsync<MomentResponse>(JsonOptions))!;
    }

    [Fact]
    public async Task AWindowNarrowsTheListToTheMomentsInsideIt()
    {
        var client = await ArrangeSignedInClientAsync();
        var (latitude, longitude) = SomewhereOfItsOwn();
        var start = SomeTimeOfItsOwn();

        // Three captures at one place, an hour apart. One place rather than three, because that is
        // the case a window has to get right: every one of these carries the same published point,
        // so the filter cannot be doing its work by coordinate even by accident.
        var oldest = NewMarker();
        var middle = NewMarker();
        var newest = NewMarker();

        bool Mine(string? text) => text == oldest || text == middle || text == newest;

        await CaptureAsync(client, latitude, longitude, "public", oldest, start);
        await CaptureAsync(client, latitude, longitude, "public", middle, start.AddHours(1));
        await CaptureAsync(client, latitude, longitude, "public", newest, start.AddHours(2));

        var box = BoxAround(latitude, longitude);

        var all = await GlobeAsync(client, box);

        Assert.Equal(3, all.Moments.Count(found => Mine(found.Text)));

        var since = await GlobeAsync(client, $"{box}&capturedAfter={When(start.AddHours(1))}");

        Assert.DoesNotContain(since.Moments, found => found.Text == oldest);
        Assert.Contains(since.Moments, found => found.Text == middle);
        Assert.Contains(since.Moments, found => found.Text == newest);

        var until = await GlobeAsync(client, $"{box}&capturedBefore={When(start.AddHours(1))}");

        Assert.Contains(until.Moments, found => found.Text == oldest);
        Assert.Contains(until.Moments, found => found.Text == middle);
        Assert.DoesNotContain(until.Moments, found => found.Text == newest);

        var window = await GlobeAsync(
            client,
            $"{box}&capturedAfter={When(start.AddMinutes(30))}&capturedBefore={When(start.AddMinutes(90))}");

        var only = Assert.Single(window.Moments, found => Mine(found.Text));

        Assert.Equal(middle, only.Text);
    }

    [Fact]
    public async Task BothEdgesOfTheWindowAreInclusiveOverTheWire()
    {
        // The domain states the rule; this is the one that proves the instant survives a query
        // string, a model binder, a decimal-scaled column and a SQL comparison without drifting by
        // a tick. A Moment on the boundary that fell out would be a Moment missing from a map.
        var client = await ArrangeSignedInClientAsync();
        var (latitude, longitude) = SomewhereOfItsOwn();
        var at = SomeTimeOfItsOwn();
        var marker = NewMarker();

        await CaptureAsync(client, latitude, longitude, "public", marker, at);

        var box = BoxAround(latitude, longitude);

        var instant = await GlobeAsync(
            client,
            $"{box}&capturedAfter={When(at)}&capturedBefore={When(at)}");

        Assert.Single(instant.Moments, found => found.Text == marker);

        // And a window ending one tick before it does not hold it, which is what makes the
        // assertion above about inclusivity rather than about a window that is merely generous.
        var justBefore = await GlobeAsync(
            client,
            $"{box}&capturedBefore={When(at.AddTicks(-1))}");

        Assert.DoesNotContain(justBefore.Moments, found => found.Text == marker);
    }

    [Fact]
    public async Task AMediaFilterSeparatesPhotographsFromCaptions()
    {
        var client = await ArrangeSignedInClientAsync();
        var (latitude, longitude) = SomewhereOfItsOwn();
        var at = SomeTimeOfItsOwn();

        var caption = NewMarker();
        var photograph = NewMarker();

        await CaptureAsync(client, latitude, longitude, "public", caption, at);
        await CapturePhotoAsync(client, latitude, longitude, photograph, at.AddHours(1));

        var box = BoxAround(latitude, longitude);

        var photos = await GlobeAsync(client, $"{box}&media=photos");

        Assert.Contains(photos.Moments, found => found.Text == photograph);
        Assert.DoesNotContain(photos.Moments, found => found.Text == caption);

        var withMedia = await GlobeAsync(client, $"{box}&media=withMedia");

        Assert.Contains(withMedia.Moments, found => found.Text == photograph);
        Assert.DoesNotContain(withMedia.Moments, found => found.Text == caption);

        var textOnly = await GlobeAsync(client, $"{box}&media=textOnly");

        Assert.Contains(textOnly.Moments, found => found.Text == caption);
        Assert.DoesNotContain(textOnly.Moments, found => found.Text == photograph);

        // Nothing here is a video, so the filter that asks for one finds neither of these - which
        // is the case a predicate written as "has a file" rather than "has a file of this kind"
        // would get wrong while passing every assertion above.
        var videos = await GlobeAsync(client, $"{box}&media=videos");

        Assert.DoesNotContain(videos.Moments, found => found.Text == photograph);
        Assert.DoesNotContain(videos.Moments, found => found.Text == caption);
    }

    [Fact]
    public async Task ACountAndAListAgreeUnderOneFilter()
    {
        // **The hinge of the client's protocol, over the real database.** Globe asks for counts and
        // then, if the count is small enough, for the Moments themselves. A filter honoured by one
        // query and not the other would make it decide from one set and draw another - so the two
        // are built from one predicate, and this is what says so.
        var client = await ArrangeSignedInClientAsync();
        var (latitude, longitude) = SomewhereOfItsOwn();
        var at = SomeTimeOfItsOwn();

        await CaptureAsync(client, latitude, longitude, "public", NewMarker(), at);
        await CapturePhotoAsync(client, latitude, longitude, NewMarker(), at.AddHours(1));
        await CaptureAsync(client, latitude, longitude, "public", NewMarker(), at.AddHours(2));

        var box = GlobeBounds.Create(
            latitude - 0.1,
            latitude + 0.1,
            longitude - 0.1,
            longitude + 0.1);

        // The window is this test's own, so both answers are about these three Moments and nothing
        // else that has ever been captured.
        var window = $"capturedAfter={When(at)}&capturedBefore={When(at.AddHours(2))}";

        foreach (var media in new[] { "any", "withMedia", "textOnly", "photos", "videos" })
        {
            var counts = await ClustersAsync(
                client,
                $"{ClusterQuery(box, 12)}&{window}&media={media}");

            var view = await GlobeAsync(client, $"{BoxQuery(box)}&{window}&media={media}");

            Assert.Equal(
                counts.Clusters.Sum(cluster => cluster.Count),
                view.Moments.Count);

            Assert.False(view.Truncated);
        }
    }

    [Fact]
    public async Task AFilteredCentroidIsThePlacesPublishedPointAndNotItsCapture()
    {
        // **The privacy argument of this part, asserted rather than reasoned.** Narrow a window
        // until one Moment survives and a cell's centroid is exactly one place's published point -
        // at a zoom where the point query refuses the box outright. That is a disclosure and not a
        // leak: the point is what the point query returns for that place anyway, and the protection
        // is the kilometre of offset, which no question asked here changes.
        //
        // It is only safe because the offset is keyed on the place (D-72). Under A-02 as first
        // written, a window that isolates one Moment at a time would have yielded a fresh
        // independent sample of the same truth per request, and this very query would have averaged
        // them towards the capture on the observer's behalf.
        var client = await ArrangeSignedInClientAsync();
        var (latitude, longitude) = SomewhereOfItsOwn();
        var at = SomeTimeOfItsOwn();

        // Two places, about 2 km apart, so each gets its own anchor and its own published point
        // (D-49's hundred-metre radius).
        //
        // **One tick apart in time, not an hour.** This is the one test here that asserts an exact
        // count over a box twelve degrees wide, so its window has to hold these two captures and
        // nothing else that has ever been captured. A window an hour wide is one another run could
        // land in - five filter captures a run, scattered over a year, in a database that persists -
        // and the odds grow with every run. A window two ticks wide cannot be collided with.
        var near = await CaptureAsync(client, latitude, longitude, "public", NewMarker(), at);

        var far = await CaptureAsync(
            client,
            latitude + 0.02,
            longitude,
            "public",
            NewMarker(),
            at.AddTicks(1));

        var nearPoint = await ReadPublishedPointAsync(near.ClientMomentId);
        var farPoint = await ReadPublishedPointAsync(far.ClientMomentId);

        // Twelve degrees: wider than the point query will accept on either axis, which is the whole
        // point of the test. The window keeps every other Moment ever captured out of it.
        var wide = GlobeBounds.Create(
            latitude - 6,
            latitude + 6,
            longitude - 6,
            longitude + 6);

        var refusal = await client.GetAsync(
            $"/api/v1/globe/moments?{BoxQuery(wide)}&capturedAfter={When(at)}");

        Assert.Equal(HttpStatusCode.BadRequest, refusal.StatusCode);

        var both = await ClustersAsync(
            client,
            $"{ClusterQuery(wide, 4)}&capturedAfter={When(at)}&capturedBefore={When(at.AddTicks(1))}");

        Assert.Equal(2, both.Clusters.Sum(cluster => cluster.Count));

        // Narrowed to the first capture alone. One row, so one cell, whatever the lattice does with
        // two points twelve degrees of box apart.
        var alone = await ClustersAsync(
            client,
            $"{ClusterQuery(wide, 4)}&capturedAfter={When(at)}&capturedBefore={When(at)}");

        var cluster = Assert.Single(alone.Clusters);

        Assert.Equal(1, cluster.Count);

        // The centroid of one published point is that published point, to the precision it is
        // published at.
        Assert.Equal(nearPoint.Latitude, cluster.Latitude, 3);
        Assert.Equal(nearPoint.Longitude, cluster.Longitude, 3);

        // And it is the approximation rather than the capture. Both halves matter: a store that
        // filtered or averaged the real column would land on the capture, and would pass every
        // other assertion in this test.
        var error = Geo.DistanceMeters(latitude, longitude, cluster.Latitude, cluster.Longitude);

        Assert.True(error > 1, $"A filtered centroid gave away the capture - only {error:F1} m out.");
        Assert.True(
            error <= PublicLocationProjector.MaxPublishedErrorMeters,
            $"A filtered centroid was {error:F0} m from the capture.");

        // The other place is not in the window, so nothing about it is in this answer.
        Assert.NotEqual(farPoint.Latitude, cluster.Latitude, 3);
    }

    [Theory]
    [InlineData("moments", "")]
    [InlineData("clusters", "&zoom=8")]
    public async Task AWindowGivenTheWrongWayRoundIsRefusedOnBothEndpoints(
        string endpoint,
        string extra)
    {
        // **Refused rather than answered with an empty list**, which is where this differs from the
        // journey list deliberately. An empty Globe is a claim about everybody else: it says nothing
        // has been shared publicly in this part of the world. Answering a question nobody asked with
        // a confident nothing is the failure this whole surface carries a truncation flag to avoid.
        var client = await ArrangeSignedInClientAsync();
        var at = SomeTimeOfItsOwn();

        var response = await client.GetAsync(
            $"/api/v1/globe/{endpoint}?south=0&north=1&west=0&east=1{extra}" +
            $"&capturedAfter={When(at)}&capturedBefore={When(at.AddTicks(-1))}");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

        var payload = await response.Content.ReadAsStringAsync();

        Assert.Contains("before its start", payload, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("moments", "")]
    [InlineData("clusters", "&zoom=8")]
    public async Task AMediaFilterNobodyDefinedIsRefusedWithTheUsualEnvelope(
        string endpoint,
        string extra)
    {
        // Refused by the model binder rather than by any code in the controller, which is why it is
        // worth a test: the envelope has to be the product's own even on the paths application code
        // never reaches.
        var client = await ArrangeSignedInClientAsync();

        var response = await client.GetAsync(
            $"/api/v1/globe/{endpoint}?south=0&north=1&west=0&east=1{extra}&media=everything");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

        var error = await response.Content.ReadFromJsonAsync<ApiErrorResponse>(JsonOptions);

        Assert.Equal(ErrorCodes.ValidationFailed, error!.Error.Code);
    }

    [Fact]
    public async Task AFilterDoesNotWidenTheBoxTheMomentQueryAccepts()
    {
        // The same rule the service test states, over HTTP, because this is the one a client could
        // try: "the box is too wide, but I only want one second of it". A limit that gave way to a
        // narrow enough filter would make the refusal a function of the data, and probing for the
        // filter that is accepted would be a way of measuring how busy a box is.
        var client = await ArrangeSignedInClientAsync();
        var at = SomeTimeOfItsOwn();

        var response = await client.GetAsync(
            "/api/v1/globe/moments?south=0&north=11&west=0&east=1" +
            $"&capturedAfter={When(at)}&capturedBefore={When(at)}&media=videos");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

        var payload = await response.Content.ReadAsStringAsync();

        Assert.Contains("Zoom in", payload, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheFiltersArePublishedInTheOpenApiDocument()
    {
        var document = await factory.CreateClient().GetStringAsync("/openapi/v1.json");

        Assert.Contains("capturedAfter", document, StringComparison.Ordinal);
        Assert.Contains("capturedBefore", document, StringComparison.Ordinal);
        Assert.Contains("GlobeMediaFilterDto", document, StringComparison.Ordinal);
    }

    [Fact]
    public void TheFiveMediaFiltersAreOneSetOnTheWireAndInTheDomain()
    {
        // Two enums with the same members, declared apart so renaming a domain member is not a
        // breaking change to a URL. Pinned by name and by value, because the pairing in the
        // controller is a switch somebody could extend on one side only.
        Assert.Equal(
            Enum.GetNames<PublicMediaFilter>(),
            Enum.GetNames<GlobeMediaFilterDto>());

        Assert.Equal(
            Enum.GetValues<PublicMediaFilter>().Select(value => (int)value),
            Enum.GetValues<GlobeMediaFilterDto>().Select(value => (int)value));
    }
}
