using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using MomentPath.Application.Authentication;
using MomentPath.Contracts.Authentication;
using MomentPath.Contracts.Common;
using MomentPath.Contracts.Tracking;

namespace MomentPath.Api.IntegrationTests;

/// <summary>
/// Reading a journey back as geometry, over the real host and the real SQL Server.
/// </summary>
/// <remarks>
/// The unit tests cover the segmentation rules against a fake store. These exist for what only a
/// real round trip can show: that the ordering holds when the points come back out of the
/// database rather than out of a list, that the owner scoping is enforced by the query, and that
/// the response serialises as the published contract says it does.
/// </remarks>
[Collection(ApiIntegrationCollection.Name)]
public sealed class JourneyRouteEndpointTests(MomentPathApiFactory factory)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    private static readonly DateTimeOffset Start =
        new(2026, 12, 1, 9, 0, 0, TimeSpan.Zero);

    private static string NewClientId() => $"id-{Guid.CreateVersion7():N}";

    private async Task<HttpClient> ArrangeSignedInClientAsync()
    {
        var idToken = $"stub-id-token-{Guid.CreateVersion7():N}";

        factory.GoogleVerifier.Accept(
            idToken,
            new VerifiedGoogleIdentity(
                $"test-subject-{Guid.CreateVersion7():N}",
                $"user-{Guid.CreateVersion7():N}@example.com",
                "Route User",
                null));

        var client = factory.CreateClient();

        var response = await client.PostAsJsonAsync(
            "/api/v1/auth/google",
            new GoogleSignInRequest { IdToken = idToken, DeviceLabel = "Integration Test" });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var session = await response.Content.ReadFromJsonAsync<AuthSessionResponse>(JsonOptions);

        Assert.NotNull(session);

        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", session.AccessToken);

        return client;
    }

    private static async Task<string> StartJourneyAsync(
        HttpClient client,
        DateTimeOffset? startedAt = null)
    {
        var id = NewClientId();

        var response = await client.PostAsJsonAsync(
            "/api/v1/journeys",
            new StartJourneyRequest
            {
                ClientJourneyId = id,
                ProfileName = "balanced",
                StartedAt = startedAt ?? Start,
            },
            JsonOptions);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);

        return id;
    }

    private static LocationPointPayload Point(
        string id,
        DateTimeOffset recordedAt,
        double latitude = 23.8103,
        double longitude = 90.4125,
        double accuracy = 8,
        double? speed = null,
        LocationExclusionReasonDto? exclusionReason = null) =>
        new()
        {
            ClientPointId = id,
            RecordedAt = recordedAt,
            Latitude = latitude,
            Longitude = longitude,
            AccuracyMeters = accuracy,
            SpeedMetersPerSecond = speed,
            ExclusionReason = exclusionReason,
        };

    private static async Task AppendAsync(
        HttpClient client,
        string journeyId,
        IReadOnlyList<LocationPointPayload>? points = null,
        IReadOnlyList<TrackingGapPayload>? gaps = null)
    {
        var response = await client.PostAsJsonAsync(
            $"/api/v1/journeys/{journeyId}/points",
            new AppendTrackingDataRequest { Points = points ?? [], Gaps = gaps ?? [] },
            JsonOptions);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    private static async Task<JourneyRouteResponse> GetRouteAsync(
        HttpClient client,
        string journeyId,
        double? simplifyToleranceMeters = null)
    {
        var url = simplifyToleranceMeters is { } tolerance
            ? $"/api/v1/journeys/{journeyId}/route?simplifyToleranceMeters={tolerance}"
            : $"/api/v1/journeys/{journeyId}/route";

        var response = await client.GetAsync(url);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var body = await response.Content.ReadFromJsonAsync<JourneyRouteResponse>(JsonOptions);

        Assert.NotNull(body);

        return body;
    }

    [Fact]
    public async Task Route_RequiresAuthentication()
    {
        var anonymous = factory.CreateClient();

        var response = await anonymous.GetAsync($"/api/v1/journeys/{NewClientId()}/route");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);

        var error = await response.Content.ReadFromJsonAsync<ApiErrorResponse>(JsonOptions);

        Assert.NotNull(error);
        Assert.Equal(ErrorCodes.Unauthenticated, error.Error.Code);
    }

    [Fact]
    public async Task Route_IsNotFoundForAnotherAccountsJourney()
    {
        // Ownership is enforced by the query, and the answer must be indistinguishable from a
        // journey that does not exist - otherwise the endpoint reveals that an identifier is in
        // use by somebody.
        var owner = await ArrangeSignedInClientAsync();
        var journeyId = await StartJourneyAsync(owner);

        await AppendAsync(owner, journeyId, [Point("p1", Start)]);

        var stranger = await ArrangeSignedInClientAsync();

        var response = await stranger.GetAsync($"/api/v1/journeys/{journeyId}/route");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);

        var error = await response.Content.ReadFromJsonAsync<ApiErrorResponse>(JsonOptions);

        Assert.NotNull(error);
        Assert.Equal(ErrorCodes.NotFound, error.Error.Code);
    }

    [Fact]
    public async Task Route_IsNotFoundForAnUnknownJourney()
    {
        var client = await ArrangeSignedInClientAsync();

        var response = await client.GetAsync($"/api/v1/journeys/{NewClientId()}/route");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Route_ReturnsOneSegmentForUninterruptedRecording()
    {
        var client = await ArrangeSignedInClientAsync();
        var journeyId = await StartJourneyAsync(client);

        await AppendAsync(
            client,
            journeyId,
            [
                Point("p1", Start, latitude: 23.8103),
                Point("p2", Start.AddSeconds(10), latitude: 23.8104),
                Point("p3", Start.AddSeconds(20), latitude: 23.8105),
            ]);

        var route = await GetRouteAsync(client, journeyId);

        Assert.Equal(journeyId, route.ClientJourneyId);
        Assert.Equal(JourneyStateDto.Recording, route.State);
        Assert.Equal("balanced", route.ProfileName);

        var segment = Assert.Single(route.Segments);

        Assert.Equal(3, segment.PointCount);
        Assert.Equal(3, segment.Points.Count);
        Assert.Equal(0, segment.Index);
        Assert.Equal(3, route.Statistics.AcceptedPointCount);
        Assert.Equal(1, route.Statistics.SegmentCount);
    }

    [Fact]
    public async Task Route_SplitsAtAGapAndNeverBridgesIt()
    {
        // P-08 over the wire. Two lines, with the gap reported beside them rather than drawn.
        var client = await ArrangeSignedInClientAsync();
        var journeyId = await StartJourneyAsync(client);

        await AppendAsync(
            client,
            journeyId,
            [
                Point("p1", Start, latitude: 23.8103),
                Point("p2", Start.AddSeconds(10), latitude: 23.8104),
                Point("p3", Start.AddSeconds(600), latitude: 23.8200),
                Point("p4", Start.AddSeconds(610), latitude: 23.8201),
            ],
            [
                new TrackingGapPayload
                {
                    ClientGapId = "gap-1",
                    StartedAt = Start.AddSeconds(10),
                    EndedAt = Start.AddSeconds(600),
                    Reason = TrackingGapReasonDto.UserPaused,
                },
            ]);

        var route = await GetRouteAsync(client, journeyId);

        Assert.Equal(2, route.Segments.Count);
        Assert.Equal(2, route.Segments[0].Points.Count);
        Assert.Equal(2, route.Segments[1].Points.Count);

        var gap = Assert.Single(route.Gaps);

        Assert.Equal(TrackingGapReasonDto.UserPaused, gap.Reason);
        Assert.Equal(Start.AddSeconds(10), gap.StartedAt);
        Assert.Equal(Start.AddSeconds(600), gap.EndedAt);

        // The kilometre between the two stretches is not travelled distance.
        Assert.InRange(route.Statistics.DistanceMeters, 15, 30);
    }

    [Fact]
    public async Task Route_OrdersPointsAsRecordedEvenWhenBatchesArriveOutOfOrder()
    {
        // The case the database read has to get right. Two batches, the later stretch sent first,
        // which is what a retried queue entry looks like in the field.
        var client = await ArrangeSignedInClientAsync();
        var journeyId = await StartJourneyAsync(client);

        await AppendAsync(
            client,
            journeyId,
            [
                Point("p3", Start.AddSeconds(20), latitude: 23.8105),
                Point("p4", Start.AddSeconds(30), latitude: 23.8106),
            ]);

        await AppendAsync(
            client,
            journeyId,
            [
                Point("p1", Start, latitude: 23.8103),
                Point("p2", Start.AddSeconds(10), latitude: 23.8104),
            ]);

        var route = await GetRouteAsync(client, journeyId);

        var segment = Assert.Single(route.Segments);

        Assert.Equal(
            [Start, Start.AddSeconds(10), Start.AddSeconds(20), Start.AddSeconds(30)],
            segment.Points.Select(point => point.At));
    }

    [Fact]
    public async Task Route_ExcludedFixesAreCountedButNotDrawn()
    {
        var client = await ArrangeSignedInClientAsync();
        var journeyId = await StartJourneyAsync(client);

        await AppendAsync(
            client,
            journeyId,
            [
                Point("p1", Start, latitude: 23.8103),
                Point(
                    "p2",
                    Start.AddSeconds(10),
                    latitude: 28.0000,
                    accuracy: 1_500,
                    exclusionReason: LocationExclusionReasonDto.LowAccuracy),
                Point("p3", Start.AddSeconds(20), latitude: 23.8105),
            ]);

        var route = await GetRouteAsync(client, journeyId);

        Assert.Equal(2, route.Statistics.AcceptedPointCount);
        Assert.Equal(1, route.Statistics.ExcludedPointCount);

        var segment = Assert.Single(route.Segments);

        Assert.DoesNotContain(segment.Points, point => point.Lat > 24);
    }

    [Fact]
    public async Task Route_SimplificationThinsGeometryWithoutChangingAnyFigure()
    {
        var client = await ArrangeSignedInClientAsync();
        var journeyId = await StartJourneyAsync(client);

        var points = new List<LocationPointPayload>();

        for (var i = 0; i < 150; i++)
        {
            points.Add(Point(
                $"p{i:0000}",
                Start.AddSeconds(i * 10),
                latitude: 23.8103 + (i * 0.0001)));
        }

        // Two batches, because the contract caps one request at 200 points and this is about what
        // the read does with a journey assembled from several writes.
        await AppendAsync(client, journeyId, points.Take(100).ToList());
        await AppendAsync(client, journeyId, points.Skip(100).ToList());

        var full = await GetRouteAsync(client, journeyId);
        var thinned = await GetRouteAsync(client, journeyId, simplifyToleranceMeters: 500);

        Assert.Null(full.SimplifyToleranceMeters);
        Assert.Equal(500, thinned.SimplifyToleranceMeters);

        Assert.True(
            thinned.Segments[0].Points.Count < full.Segments[0].Points.Count,
            "a coarse tolerance should have removed points");

        // Everything that is a measurement rather than a picture is identical.
        Assert.Equal(full.Statistics.DistanceMeters, thinned.Statistics.DistanceMeters, 6);
        Assert.Equal(full.Statistics.AcceptedPointCount, thinned.Statistics.AcceptedPointCount);
        Assert.Equal(full.Statistics.RecordedDurationSeconds, thinned.Statistics.RecordedDurationSeconds);
        Assert.Equal(full.Segments[0].DistanceMeters, thinned.Segments[0].DistanceMeters, 6);

        // PointCount reports the geometry being returned, so a client can tell it is holding a
        // thinned line; the recorded total is in the statistics and is unchanged.
        Assert.Equal(thinned.Segments[0].Points.Count, thinned.Segments[0].PointCount);
    }

    [Fact]
    public async Task Route_KeepsTheEndpointsOfEverySegmentWhenSimplifying()
    {
        var client = await ArrangeSignedInClientAsync();
        var journeyId = await StartJourneyAsync(client);

        var points = new List<LocationPointPayload>();

        for (var i = 0; i < 60; i++)
        {
            points.Add(Point(
                $"p{i:0000}",
                Start.AddSeconds(i * 10),
                latitude: 23.8103 + (i * 0.0001)));
        }

        await AppendAsync(client, journeyId, points);

        var thinned = await GetRouteAsync(client, journeyId, simplifyToleranceMeters: 1_000);

        var segment = Assert.Single(thinned.Segments);

        Assert.Equal(Start, segment.Points[0].At);
        Assert.Equal(Start.AddSeconds(590), segment.Points[^1].At);
        Assert.Equal(segment.StartedAt, segment.Points[0].At);
        Assert.Equal(segment.EndedAt, segment.Points[^1].At);
    }

    [Theory]
    [InlineData("notanumber")]
    [InlineData("-5")]
    [InlineData("NaN")]
    public async Task Route_RejectsAnUnusableTolerance(string tolerance)
    {
        var client = await ArrangeSignedInClientAsync();
        var journeyId = await StartJourneyAsync(client);

        var response = await client.GetAsync(
            $"/api/v1/journeys/{journeyId}/route?simplifyToleranceMeters={tolerance}");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Route_ReportsAnEmptyRouteForAJourneyWithNoFixes()
    {
        var client = await ArrangeSignedInClientAsync();
        var journeyId = await StartJourneyAsync(client);

        var route = await GetRouteAsync(client, journeyId);

        Assert.Empty(route.Segments);
        Assert.Empty(route.Gaps);
        Assert.Equal(0, route.Statistics.DistanceMeters);
        Assert.Null(route.Statistics.Bounds);
        Assert.Null(route.Statistics.AverageSpeedMetersPerSecond);
    }

    [Fact]
    public async Task Route_ReportsBoundsAndDeviceSpeed()
    {
        var client = await ArrangeSignedInClientAsync();
        var journeyId = await StartJourneyAsync(client);

        await AppendAsync(
            client,
            journeyId,
            [
                Point("p1", Start, latitude: 23.8103, longitude: 90.4125, speed: 1.2),
                Point("p2", Start.AddSeconds(10), latitude: 23.7805, longitude: 90.4199, speed: 3.4),
            ]);

        var route = await GetRouteAsync(client, journeyId);

        Assert.NotNull(route.Statistics.Bounds);
        Assert.Equal(23.7805, route.Statistics.Bounds!.MinLatitude, 6);
        Assert.Equal(23.8103, route.Statistics.Bounds.MaxLatitude, 6);
        Assert.Equal(3.4, route.Statistics.MaxReportedSpeedMetersPerSecond);
    }

    [Fact]
    public async Task Route_ReportsAStoppedJourneyAsCompletedWithItsEndTime()
    {
        var client = await ArrangeSignedInClientAsync();
        var journeyId = await StartJourneyAsync(client);

        await AppendAsync(client, journeyId, [Point("p1", Start)]);

        var completed = await client.PostAsJsonAsync(
            $"/api/v1/journeys/{journeyId}/complete",
            new CompleteJourneyRequest { EndedAt = Start.AddMinutes(30) },
            JsonOptions);

        Assert.Equal(HttpStatusCode.OK, completed.StatusCode);

        var route = await GetRouteAsync(client, journeyId);

        Assert.Equal(JourneyStateDto.Completed, route.State);
        Assert.Equal(Start.AddMinutes(30), route.EndedAt);
        Assert.Equal(1_800, route.Statistics.ObservedDurationSeconds);
    }

    [Fact]
    public async Task Journeys_CanBeFilteredToAWindow()
    {
        var client = await ArrangeSignedInClientAsync();

        var first = await StartJourneyAsync(client, new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.Zero));
        var second = await StartJourneyAsync(client, new DateTimeOffset(2026, 12, 9, 9, 0, 0, TimeSpan.Zero));

        foreach (var (id, endedAt) in new[]
        {
            (first, new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero)),
            (second, new DateTimeOffset(2026, 12, 9, 10, 0, 0, TimeSpan.Zero)),
        })
        {
            var completed = await client.PostAsJsonAsync(
                $"/api/v1/journeys/{id}/complete",
                new CompleteJourneyRequest { EndedAt = endedAt },
                JsonOptions);

            Assert.Equal(HttpStatusCode.OK, completed.StatusCode);
        }

        var window = await client.GetFromJsonAsync<JourneyListResponse>(
            "/api/v1/journeys?from=2026-12-08T00:00:00Z&to=2026-12-10T00:00:00Z",
            JsonOptions);

        Assert.NotNull(window);
        Assert.Contains(window.Journeys, journey => journey.ClientJourneyId == second);
        Assert.DoesNotContain(window.Journeys, journey => journey.ClientJourneyId == first);
    }

    [Fact]
    public async Task Journeys_FilterFindsAJourneyThatCrossedMidnight()
    {
        var client = await ArrangeSignedInClientAsync();

        var crossing = await StartJourneyAsync(
            client,
            new DateTimeOffset(2026, 12, 4, 23, 40, 0, TimeSpan.Zero));

        var completed = await client.PostAsJsonAsync(
            $"/api/v1/journeys/{crossing}/complete",
            new CompleteJourneyRequest
            {
                EndedAt = new DateTimeOffset(2026, 12, 5, 0, 20, 0, TimeSpan.Zero),
            },
            JsonOptions);

        Assert.Equal(HttpStatusCode.OK, completed.StatusCode);

        var earlierDay = await client.GetFromJsonAsync<JourneyListResponse>(
            "/api/v1/journeys?from=2026-12-04T00:00:00Z&to=2026-12-05T00:00:00Z",
            JsonOptions);

        var laterDay = await client.GetFromJsonAsync<JourneyListResponse>(
            "/api/v1/journeys?from=2026-12-05T00:00:00Z&to=2026-12-06T00:00:00Z",
            JsonOptions);

        Assert.NotNull(earlierDay);
        Assert.NotNull(laterDay);

        Assert.Contains(earlierDay.Journeys, journey => journey.ClientJourneyId == crossing);
        Assert.Contains(laterDay.Journeys, journey => journey.ClientJourneyId == crossing);
    }

    [Fact]
    public async Task Journeys_BackwardsWindowReturnsNothing()
    {
        var client = await ArrangeSignedInClientAsync();

        await StartJourneyAsync(client);

        var backwards = await client.GetFromJsonAsync<JourneyListResponse>(
            "/api/v1/journeys?from=2026-12-09T00:00:00Z&to=2026-12-01T00:00:00Z",
            JsonOptions);

        Assert.NotNull(backwards);
        Assert.Empty(backwards.Journeys);
    }

    [Fact]
    public async Task Route_IsPublishedInTheOpenApiDocument()
    {
        // The published contract has to describe this endpoint, including that the segment points
        // use the short property names. A client is generated from this document.
        var client = factory.CreateClient();

        using var document = JsonDocument.Parse(
            await client.GetStringAsync("/openapi/v1.json"));

        var paths = document.RootElement.GetProperty("paths");

        Assert.True(
            paths.TryGetProperty("/api/v1/journeys/{clientJourneyId}/route", out var route),
            "the route endpoint should be published");

        Assert.True(route.TryGetProperty("get", out _));

        var schemas = document.RootElement.GetProperty("components").GetProperty("schemas");

        Assert.True(schemas.TryGetProperty("RoutePointResponse", out var point));

        var properties = point.GetProperty("properties");

        foreach (var name in new[] { "at", "lat", "lon", "acc" })
        {
            Assert.True(
                properties.TryGetProperty(name, out _),
                $"the point schema should publish '{name}'");
        }
    }
}
