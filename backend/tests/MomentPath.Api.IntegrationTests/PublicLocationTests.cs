using System.Globalization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using MomentPath.Application.Authentication;
using MomentPath.Application.Privacy;
using MomentPath.Contracts.Authentication;
using MomentPath.Contracts.Moments;
using MomentPath.Domain.Privacy;
using MomentPath.Domain.Tracking;
using MomentPath.Infrastructure;
using MomentPath.Infrastructure.Persistence;

namespace MomentPath.Api.IntegrationTests;

/// <summary>
/// The public coordinate over the real host and real SQL Server (A-02, D-72, I-38).
/// </summary>
/// <remarks>
/// <para>
/// <strong>These read the database rather than a response, because nothing serves the point
/// yet.</strong> Globe is the surface that will, and it is later in this phase. What can be checked
/// now is the thing that must be true before any surface exists: that a place acquires exactly one
/// approximated point, that it keeps it, and that the column holds what the domain computed rather
/// than something `decimal(6,3)` quietly reshaped on the way in.
/// </para>
/// <para>
/// The key is a fixed throwaway set by the factory, so a published point is identical from run to
/// run and the geometry below is reproducible.
/// </para>
/// </remarks>
[Collection(ApiIntegrationCollection.Name)]
public sealed class PublicLocationTests(MomentPathApiFactory factory)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    private static readonly DateTimeOffset CapturedAt =
        new(2026, 12, 13, 9, 0, 0, TimeSpan.Zero);

    /// <summary>
    /// A coordinate of its own per test, so each gets a place nothing else has published at.
    /// </summary>
    /// <remarks>
    /// The test database persists between runs, and a place is found by radius within a user - but
    /// users here are fresh per test, so a fresh coordinate is belt and braces against a future
    /// test that reuses an account.
    /// </remarks>
    private static (double Latitude, double Longitude) SomewhereNew()
    {
        var offset = Random.Shared.Next(-20_000, 20_000) / 100_000d;

        return (23.8103 + offset, 90.4125 + offset);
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
            { new StringContent("A quiet afternoon."), "Text" },
        };

        var response = await client.PostAsync("/api/v1/moments", form);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);

        return (await response.Content.ReadFromJsonAsync<MomentResponse>(JsonOptions))!;
    }

    /// <summary>The place row behind a stored Moment, read straight from SQL Server.</summary>
    /// <remarks>
    /// Found by the client identifier, which is a fresh GUID per capture, because the response
    /// contract does not carry the server's own identifier - and does not need to, since the device
    /// addresses its Moments by the identifier it made.
    /// </remarks>
    private async Task<(double? Latitude, double? Longitude, DateTimeOffset? PublishedAt)>
        ReadPlaceAsync(string clientMomentId)
    {
        using var scope = factory.Services.CreateScope();

        var db = scope.ServiceProvider.GetRequiredService<MomentPathDbContext>();

        var locationId = await db.Moments
            .AsNoTracking()
            .Where(moment => moment.ClientMomentId == clientMomentId)
            .Select(moment => moment.LocationId)
            .SingleAsync();

        // **Projected without a cast, which earlier versions of this helper got wrong and it cost
        // most of a day.** Writing `(decimal?)location.PublicLatitude` here looks like a way to see
        // the column's own type; LINQ to Entities translates it to `CAST(... AS decimal(18,2))`,
        // the default facets, so every read silently lost the third decimal place. The stored data
        // was correct throughout and two tests spent that time accusing the write path.
        //
        // The lesson is narrower than "do not cast": a cast in a projection is a cast *in SQL*, and
        // SQL's default decimal is not the column's decimal.
        return await db.MomentLocations
            .AsNoTracking()
            .Where(location => location.Id == locationId)
            .Select(location => new ValueTuple<double?, double?, DateTimeOffset?>(
                location.PublicLatitude,
                location.PublicLongitude,
                location.PublicLocationPublishedAt))
            .SingleAsync();
    }

    /// <summary>
    /// The place itself: its identity and its real coordinate, which is what the published point is
    /// derived from.
    /// </summary>
    private async Task<(Guid Id, Guid UserId, double Latitude, double Longitude)> ReadAnchorAsync(
        string clientMomentId)
    {
        using var scope = factory.Services.CreateScope();

        var db = scope.ServiceProvider.GetRequiredService<MomentPathDbContext>();

        return await db.Moments
            .AsNoTracking()
            .Where(moment => moment.ClientMomentId == clientMomentId)
            .Select(moment => new ValueTuple<Guid, Guid, double, double>(
                moment.Location!.Id,
                moment.Location.UserId,
                moment.Location.Latitude,
                moment.Location.Longitude))
            .SingleAsync();
    }

    [Fact]
    public async Task Capture_OfAPublicMomentStoresAnApproximatedPointForThePlace()
    {
        var client = await ArrangeSignedInClientAsync();
        var (latitude, longitude) = SomewhereNew();

        var moment = await CaptureAsync(client, latitude, longitude, "public");

        var place = await ReadPlaceAsync(moment.ClientMomentId);

        Assert.NotNull(place.Latitude);
        Assert.NotNull(place.Longitude);
        Assert.NotNull(place.PublishedAt);

        var error = Geo.DistanceMeters(latitude, longitude, place.Latitude!.Value, place.Longitude!.Value);

        // Far enough away to be an approximation, close enough to be the same neighbourhood. The
        // lower bound matters as much as the upper one: a point sitting on the true coordinate
        // would mean the offset never ran.
        Assert.True(error > 1, $"Published only {error:F1} m away - that is the real coordinate.");

        // The anchor's own coordinate is named in the failure, because the measurement is only
        // meaningful if the place really is where the capture was - and when this assertion first
        // failed, that was the question nobody could answer from the message.
        var anchor = await ReadAnchorAsync(moment.ClientMomentId);

        Assert.True(
            error <= PublicLocationProjector.MaxPublishedErrorMeters,
            $"Published ({place.Latitude}, {place.Longitude}) is {error:F0} m from the capture at " +
            $"({latitude}, {longitude}); the anchor itself is at " +
            $"({anchor.Latitude}, {anchor.Longitude}).");
    }

    [Fact]
    public async Task Capture_OfAPrivateMomentLeavesThePlaceWithNoPoint()
    {
        var client = await ArrangeSignedInClientAsync();
        var (latitude, longitude) = SomewhereNew();

        var moment = await CaptureAsync(client, latitude, longitude, "onlyMe");

        var place = await ReadPlaceAsync(moment.ClientMomentId);

        // Null, not zero. A default would have given every private place on record a public point
        // off the coast of Africa.
        Assert.Null(place.Latitude);
        Assert.Null(place.Longitude);
        Assert.Null(place.PublishedAt);
    }

    [Fact]
    public async Task TwoPublicMomentsAtOnePlaceShareOnePointInTheDatabase()
    {
        // **D-72 end to end.** Two Moments, one place, one stored point. Keyed on the Moment, as
        // A-02 specified, these would be two independent samples of the same truth and the mean of
        // enough of them is the truth itself.
        var client = await ArrangeSignedInClientAsync();
        var (latitude, longitude) = SomewhereNew();

        var first = await CaptureAsync(client, latitude, longitude, "public");

        var second = await CaptureAsync(
            client,
            latitude,
            longitude,
            "public",
            CapturedAt.AddMinutes(5));

        var one = await ReadPlaceAsync(first.ClientMomentId);
        var two = await ReadPlaceAsync(second.ClientMomentId);

        Assert.Equal(one, two);
        Assert.NotNull(one.Latitude);
    }

    [Fact]
    public async Task Visibility_OpeningUpAPrivateMomentPublishesThePlaceAndClosingItAgainKeepsThePoint()
    {
        var client = await ArrangeSignedInClientAsync();
        var (latitude, longitude) = SomewhereNew();

        var moment = await CaptureAsync(client, latitude, longitude, "onlyMe");

        Assert.Null((await ReadPlaceAsync(moment.ClientMomentId)).Latitude);

        var opened = await client.PutAsJsonAsync(
            $"/api/v1/moments/{moment.ClientMomentId}/visibility",
            new ChangeMomentVisibilityRequest { Visibility = MomentVisibilityDto.Public },
            JsonOptions);

        Assert.Equal(HttpStatusCode.OK, opened.StatusCode);

        var published = await ReadPlaceAsync(moment.ClientMomentId);

        Assert.NotNull(published.Latitude);

        var closed = await client.PutAsJsonAsync(
            $"/api/v1/moments/{moment.ClientMomentId}/visibility",
            new ChangeMomentVisibilityRequest { Visibility = MomentVisibilityDto.OnlyMe },
            JsonOptions);

        Assert.Equal(HttpStatusCode.OK, closed.StatusCode);

        // **Going private must not forget the point.** Clearing it would mean a later publish
        // computed a second offset around the same place, and two samples of a disc narrow the
        // truth to where the two discs overlap. The column means "has published at least once,
        // ever", and Globe's query is driven by public Moments rather than by this column.
        Assert.Equal(published, await ReadPlaceAsync(moment.ClientMomentId));
    }

    [Fact]
    public async Task ThePublishedPointSurvivesTheColumnItIsStoredIn()
    {
        // **This test used to assert nothing.** It checked that the stored value equalled itself
        // rounded to three places - which a two-place value satisfies perfectly - while the column
        // was quietly receiving a parameter with SQL Server's default scale of 2 and dropping the
        // third place on every write. It passed throughout.
        //
        // It now recomputes the point from the anchor and the configured key and demands the stored
        // pair equal it exactly. There is no value a reshaped column can take that still satisfies
        // that, which is the difference between asserting a property and asserting a tautology.
        var client = await ArrangeSignedInClientAsync();
        var (latitude, longitude) = SomewhereNew();

        var moment = await CaptureAsync(client, latitude, longitude, "public");

        var place = await ReadPlaceAsync(moment.ClientMomentId);
        var anchor = await ReadAnchorAsync(moment.ClientMomentId);

        using var scope = factory.Services.CreateScope();

        var secret = scope.ServiceProvider
            .GetRequiredService<IOptions<PublicLocationOptions>>()
            .Value
            .SecretBytes();

        // The owner and the place's coordinate. Since D-84 the anchor's own identity is not part
        // of the key at all - the cell the coordinate falls in is - so passing `anchor.Id` here
        // would now be computing a different user's point and comparing it to this one.
        var expected = PublicLocationProjector.Project(
            secret,
            anchor.UserId,
            anchor.Latitude,
            anchor.Longitude);

        Assert.Equal(expected.Latitude, place.Latitude);
        Assert.Equal(expected.Longitude, place.Longitude);

        // And it is the same on a second read, which is the stability S-02 asks for.
        Assert.Equal(place, await ReadPlaceAsync(moment.ClientMomentId));
    }
}

/// <summary>
/// That the application refuses to start without a usable public-location key (I-38).
/// </summary>
/// <remarks>
/// <para>
/// Its own class, because it builds hosts that are *meant* to fail and must not share the suite's
/// configured one.
/// </para>
/// <para>
/// This exists because the alternative is a host that starts happily and discovers the problem when
/// a user makes something public - at which point the honest outcomes are "done" and "refused", and
/// the one on offer would be a stored row that looks published with nowhere to be drawn. The
/// scheduled-maintenance factory demonstrated this by accident: written before the key existed, it
/// stopped starting the moment the key did.
/// </para>
/// <para>
/// <strong>In the shared collection despite needing none of its fixture</strong>, because the
/// collection is what stops test classes building hosts in parallel - which is exactly what this
/// class does four more times. Left outside it, these raced the other hosts over Serilog's static
/// bootstrap logger and killed whichever unrelated test happened to build the next one with "The
/// logger is already frozen". The collection's own documentation says this; the fault was not
/// reading it.
/// </para>
/// </remarks>
[Collection(ApiIntegrationCollection.Name)]
public sealed class PublicLocationStartUpTests
{
    private static OptionsValidationException? StartWith(string? secret)
    {
        using var factory = new MisconfiguredApiFactory(secret);

        return Record.Exception(() => factory.CreateClient()) as OptionsValidationException
            ?? Record.Exception(() => factory.Services.GetService<PublicLocationPublisher>())
                as OptionsValidationException;
    }

    [Fact]
    public void AHostWithNoKeyRefusesToStart()
    {
        var failure = StartWith(null);

        Assert.NotNull(failure);
        Assert.Contains(nameof(PublicLocationOptions), failure.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AHostWhoseKeyIsNotBase64RefusesToStart()
    {
        var failure = StartWith("not base64, but certainly long enough to look like a key");

        Assert.NotNull(failure);
        Assert.Contains("base64", failure.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void AHostWhoseKeyIsTooShortRefusesToStart()
    {
        // Twenty-four bytes: a plausible-looking key, and not one this will publish with.
        var failure = StartWith(Convert.ToBase64String(new byte[24]));

        Assert.NotNull(failure);
        Assert.Contains("24 bytes", failure.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AHostGivenAUsableKeyStarts()
    {
        // The control. Without it, the three tests above would pass just as well against a host
        // that could not start for any reason at all.
        Assert.Null(StartWith(Convert.ToBase64String(new byte[32])));
    }

    private sealed class MisconfiguredApiFactory(string? secret) : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            // The baseline first, then the key overwritten - so these tests vary exactly one
            // setting and cannot pass because some unrelated requirement was missing.
            MomentPathApiFactory.ApplyRequiredSettings(builder);

            builder.UseSetting("MediaMaintenance:Enabled", "false");

            builder.UseSetting("MediaStorage:RootPath", Path.Combine(
                Path.GetTempPath(),
                "moment-path-misconfigured",
                Guid.CreateVersion7().ToString("N")));

            // The whole point of the class. Null leaves the setting absent, which is the state a
            // deployment that forgot it would be in.
            builder.UseSetting("PublicLocation:Secret", secret!);
        }
    }
}
