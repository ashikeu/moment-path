using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using MomentPath.Application.Authentication;
using MomentPath.Application.Globe;
using MomentPath.Contracts.Authentication;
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

        using var form = new MultipartFormDataContent
        {
            { new StringContent(NewClientId()), "ClientMomentId" },
            { new StringContent(CapturedAt.ToString("o")), "CapturedAt" },
            { new StringContent(latitude.ToString(CultureInfo.InvariantCulture)), "Latitude" },
            { new StringContent(longitude.ToString(CultureInfo.InvariantCulture)), "Longitude" },
            { new StringContent("8"), "AccuracyMeters" },
            { new StringContent("public"), "Visibility" },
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
        var moment = Assert.Single(view.Moments, found => found.HasMedia);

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
                $"/api/v1/globe/moments?south=0&north={GlobeBounds.MaxSpanDegrees + 1}&west=0&east=1"));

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
}
