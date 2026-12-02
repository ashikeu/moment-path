using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using MomentPath.Application.Authentication;
using MomentPath.Contracts.Authentication;
using MomentPath.Contracts.Common;
using MomentPath.Contracts.Tracking;

namespace MomentPath.Api.IntegrationTests;

/// <summary>
/// Journey recording end to end: the real host, the real controller, the real EF Core store and
/// the real SQL Server, including the unique indexes that make synchronisation idempotent.
/// </summary>
/// <remarks>
/// Only Google's token verification is substituted, so every request below carries an access
/// token this API actually issued and validated.
/// </remarks>
[Collection(ApiIntegrationCollection.Name)]
public sealed class JourneyEndpointTests(MomentPathApiFactory factory)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    private static readonly DateTimeOffset Start =
        new(2026, 11, 26, 9, 0, 0, TimeSpan.Zero);

    private static string NewClientId() => $"id-{Guid.CreateVersion7():N}";

    /// <summary>Signs a fresh account in and returns a client that carries its access token.</summary>
    private async Task<HttpClient> ArrangeSignedInClientAsync()
    {
        var idToken = $"stub-id-token-{Guid.CreateVersion7():N}";

        factory.GoogleVerifier.Accept(
            idToken,
            new VerifiedGoogleIdentity(
                $"test-subject-{Guid.CreateVersion7():N}",
                $"user-{Guid.CreateVersion7():N}@example.com",
                "Tracking User",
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
        string? clientJourneyId = null,
        DateTimeOffset? startedAt = null)
    {
        var id = clientJourneyId ?? NewClientId();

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
        LocationExclusionReasonDto? exclusionReason = null) =>
        new()
        {
            ClientPointId = id,
            RecordedAt = recordedAt,
            Latitude = latitude,
            Longitude = longitude,
            AccuracyMeters = accuracy,
            ExclusionReason = exclusionReason,
        };

    private static async Task<AppendTrackingDataResponse> AppendAsync(
        HttpClient client,
        string journeyId,
        IReadOnlyList<LocationPointPayload>? points = null,
        IReadOnlyList<TrackingGapPayload>? gaps = null)
    {
        var response = await client.PostAsJsonAsync(
            $"/api/v1/journeys/{journeyId}/points",
            new AppendTrackingDataRequest
            {
                Points = points ?? [],
                Gaps = gaps ?? [],
            },
            JsonOptions);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var body = await response.Content
            .ReadFromJsonAsync<AppendTrackingDataResponse>(JsonOptions);

        Assert.NotNull(body);

        return body;
    }

    [Fact]
    public async Task Journeys_RequireAuthentication()
    {
        var anonymous = factory.CreateClient();

        var response = await anonymous.GetAsync("/api/v1/journeys");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);

        var error = await response.Content.ReadFromJsonAsync<ApiErrorResponse>(JsonOptions);

        Assert.Equal(ErrorCodes.Unauthenticated, error!.Error.Code);
    }

    [Fact]
    public async Task Start_ReturnsCreatedThenOkForTheSameDeviceIdentifier()
    {
        var client = await ArrangeSignedInClientAsync();
        var id = NewClientId();

        var request = new StartJourneyRequest
        {
            ClientJourneyId = id,
            ProfileName = "balanced",
            StartedAt = Start,
        };

        var first = await client.PostAsJsonAsync("/api/v1/journeys", request, JsonOptions);
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);

        // Exactly what a retry after a lost response looks like.
        var second = await client.PostAsJsonAsync("/api/v1/journeys", request, JsonOptions);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);

        var body = await second.Content.ReadFromJsonAsync<JourneySummaryResponse>(JsonOptions);
        Assert.Equal(id, body!.ClientJourneyId);
        Assert.Equal(JourneyStateDto.Recording, body.State);
        Assert.Equal(Start, body.StartedAt);
    }

    [Fact]
    public async Task Start_RejectsAnIdentifierOutsideTheAllowedCharacterSet()
    {
        var client = await ArrangeSignedInClientAsync();

        var response = await client.PostAsJsonAsync(
            "/api/v1/journeys",
            new StartJourneyRequest
            {
                ClientJourneyId = "not valid",
                ProfileName = "balanced",
                StartedAt = Start,
            },
            JsonOptions);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

        var error = await response.Content.ReadFromJsonAsync<ApiErrorResponse>(JsonOptions);

        Assert.Equal(ErrorCodes.ValidationFailed, error!.Error.Code);
        Assert.Contains(
            error.Error.Details ?? [],
            detail => detail.Field.Contains("ClientJourneyId", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Append_StoresPointsAndReportsARetryAsDuplicates()
    {
        var client = await ArrangeSignedInClientAsync();
        var id = await StartJourneyAsync(client);

        LocationPointPayload[] batch =
        [
            Point($"{id}-p1", Start.AddSeconds(10)),
            Point($"{id}-p2", Start.AddSeconds(30), latitude: 23.8113),
        ];

        var first = await AppendAsync(client, id, batch);

        Assert.Equal(2, first.PointsStored);
        Assert.Equal(0, first.PointsDuplicate);
        Assert.Empty(first.PointsRejected);
        Assert.Equal(2, first.Journey.AcceptedPointCount);
        Assert.InRange(first.Journey.DistanceMeters, 105, 118);

        // The unique index on (UserId, ClientPointId) is what makes this safe, and it is the
        // real index here, not a fake.
        var second = await AppendAsync(client, id, batch);

        Assert.Equal(0, second.PointsStored);
        Assert.Equal(2, second.PointsDuplicate);
        Assert.Equal(2, second.Journey.PointCount);
    }

    [Fact]
    public async Task Append_StoresAnExcludedFixWithoutCountingItTowardsTheRoute()
    {
        var client = await ArrangeSignedInClientAsync();
        var id = await StartJourneyAsync(client);

        var result = await AppendAsync(client, id,
        [
            Point($"{id}-good", Start.AddSeconds(10)),
            Point(
                $"{id}-poor",
                Start.AddSeconds(20),
                latitude: 23.9103,
                accuracy: 480,
                exclusionReason: LocationExclusionReasonDto.LowAccuracy),
        ]);

        Assert.Equal(2, result.PointsStored);
        Assert.Equal(2, result.Journey.PointCount);
        Assert.Equal(1, result.Journey.AcceptedPointCount);
        Assert.Equal(0, result.Journey.DistanceMeters);
    }

    [Fact]
    public async Task Append_ReportsRejectedPointsRatherThanFailingTheWholeBatch()
    {
        var client = await ArrangeSignedInClientAsync();
        var id = await StartJourneyAsync(client);

        var result = await AppendAsync(client, id,
        [
            Point($"{id}-ok", Start.AddSeconds(10)),
            Point($"{id}-early", Start.AddSeconds(-30)),
        ]);

        Assert.Equal(1, result.PointsStored);
        var rejected = Assert.Single(result.PointsRejected);
        Assert.Equal($"{id}-early", rejected.ClientPointId);
        Assert.Equal(PointRejectionReasonDto.OutsideJourneyWindow, rejected.Reason);
    }

    [Fact]
    public async Task Append_ReturnsNotFoundForAnUnknownJourney()
    {
        var client = await ArrangeSignedInClientAsync();

        var response = await client.PostAsJsonAsync(
            $"/api/v1/journeys/{NewClientId()}/points",
            new AppendTrackingDataRequest { Points = [Point("p1", Start)] },
            JsonOptions);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);

        var error = await response.Content.ReadFromJsonAsync<ApiErrorResponse>(JsonOptions);

        Assert.Equal(ErrorCodes.NotFound, error!.Error.Code);
    }

    [Fact]
    public async Task Append_RefusesABatchLargerThanTheContractAllows()
    {
        var client = await ArrangeSignedInClientAsync();
        var id = await StartJourneyAsync(client);

        var tooMany = Enumerable
            .Range(0, TrackingLimits.MaxPointsPerRequest + 1)
            .Select(index => Point($"{id}-p{index}", Start.AddSeconds(index)))
            .ToArray();

        var response = await client.PostAsJsonAsync(
            $"/api/v1/journeys/{id}/points",
            new AppendTrackingDataRequest { Points = tooMany },
            JsonOptions);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

        var error = await response.Content.ReadFromJsonAsync<ApiErrorResponse>(JsonOptions);

        Assert.Equal(ErrorCodes.ValidationFailed, error!.Error.Code);
    }

    [Fact]
    public async Task Append_RejectsACoordinateOutsideTheValidRange()
    {
        var client = await ArrangeSignedInClientAsync();
        var id = await StartJourneyAsync(client);

        var response = await client.PostAsJsonAsync(
            $"/api/v1/journeys/{id}/points",
            new AppendTrackingDataRequest
            {
                Points = [Point($"{id}-bad", Start.AddSeconds(5), latitude: 120)],
            },
            JsonOptions);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Gaps_AreStoredAsRowsAndClosedOnTheSecondReport()
    {
        var client = await ArrangeSignedInClientAsync();
        var id = await StartJourneyAsync(client);

        var opened = await AppendAsync(client, id, gaps:
        [
            new TrackingGapPayload
            {
                ClientGapId = $"{id}-g1",
                StartedAt = Start.AddMinutes(5),
                Reason = TrackingGapReasonDto.ServiceStopped,
            },
        ]);

        Assert.Equal(1, opened.GapsStored);
        Assert.Equal(1, opened.Journey.GapCount);

        var closed = await AppendAsync(client, id, gaps:
        [
            new TrackingGapPayload
            {
                ClientGapId = $"{id}-g1",
                StartedAt = Start.AddMinutes(5),
                EndedAt = Start.AddMinutes(9),
                Reason = TrackingGapReasonDto.ServiceStopped,
            },
        ]);

        Assert.Equal(0, closed.GapsStored);
        Assert.Equal(1, closed.GapsUpdated);

        // One gap, not two covering the same minutes.
        Assert.Equal(1, closed.Journey.GapCount);

        var detail = await client.GetFromJsonAsync<JourneyDetailResponse>(
            $"/api/v1/journeys/{id}",
            JsonOptions);

        var gap = Assert.Single(detail!.Gaps);
        Assert.Equal(Start.AddMinutes(9), gap.EndedAt);
        Assert.Equal(TrackingGapReasonDto.ServiceStopped, gap.Reason);
    }

    [Fact]
    public async Task Lifecycle_PauseResumeAndCompleteAreIdempotent()
    {
        var client = await ArrangeSignedInClientAsync();
        var id = await StartJourneyAsync(client);

        async Task<JourneySummaryResponse> PostAsync(string path, HttpContent? content = null)
        {
            var response = await client.PostAsync($"/api/v1/journeys/{id}/{path}", content);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            var body = await response.Content
                .ReadFromJsonAsync<JourneySummaryResponse>(JsonOptions);

            Assert.NotNull(body);

            return body;
        }

        Assert.Equal(JourneyStateDto.Paused, (await PostAsync("pause")).State);
        Assert.Equal(JourneyStateDto.Paused, (await PostAsync("pause")).State);
        Assert.Equal(JourneyStateDto.Recording, (await PostAsync("resume")).State);

        var endedAt = Start.AddMinutes(30);

        var completeBody = JsonContent.Create(
            new CompleteJourneyRequest { EndedAt = endedAt },
            options: JsonOptions);

        var completed = await PostAsync("complete", completeBody);
        Assert.Equal(JourneyStateDto.Completed, completed.State);
        Assert.Equal(endedAt, completed.EndedAt);

        // A retried stop must not move the end time: the first stop is when the user stopped.
        var retried = await PostAsync(
            "complete",
            JsonContent.Create(
                new CompleteJourneyRequest { EndedAt = Start.AddHours(4) },
                options: JsonOptions));

        Assert.Equal(endedAt, retried.EndedAt);
    }

    [Fact]
    public async Task Pause_ReturnsConflictForAStoppedJourney()
    {
        var client = await ArrangeSignedInClientAsync();
        var id = await StartJourneyAsync(client);

        var complete = await client.PostAsJsonAsync(
            $"/api/v1/journeys/{id}/complete",
            new CompleteJourneyRequest { EndedAt = Start.AddMinutes(10) },
            JsonOptions);

        Assert.Equal(HttpStatusCode.OK, complete.StatusCode);

        var pause = await client.PostAsync($"/api/v1/journeys/{id}/pause", null);

        Assert.Equal(HttpStatusCode.Conflict, pause.StatusCode);

        var error = await pause.Content.ReadFromJsonAsync<ApiErrorResponse>(JsonOptions);

        Assert.Equal(ErrorCodes.Conflict, error!.Error.Code);
    }

    [Fact]
    public async Task Append_AcceptsPointsThatArriveAfterTheJourneyWasStopped()
    {
        // The outbox is not ordered by success: a failed batch can land after the stop that
        // succeeded. Refusing those points would strand real recorded data in a dead queue
        // entry, so a bounded window is allowed.
        var client = await ArrangeSignedInClientAsync();
        var id = await StartJourneyAsync(client);

        await client.PostAsJsonAsync(
            $"/api/v1/journeys/{id}/complete",
            new CompleteJourneyRequest { EndedAt = Start.AddMinutes(10) },
            JsonOptions);

        var result = await AppendAsync(client, id,
        [
            Point($"{id}-late", Start.AddMinutes(9)),
            Point($"{id}-stale", Start.AddHours(6)),
        ]);

        Assert.Equal(1, result.PointsStored);
        var rejected = Assert.Single(result.PointsRejected);
        Assert.Equal($"{id}-stale", rejected.ClientPointId);
    }

    [Fact]
    public async Task OneAccountCannotSeeOrTouchAnotherAccountsJourney()
    {
        var owner = await ArrangeSignedInClientAsync();
        var stranger = await ArrangeSignedInClientAsync();

        var id = await StartJourneyAsync(owner);

        // Not found rather than forbidden: a journey belonging to someone else must be
        // indistinguishable from one that does not exist.
        var read = await stranger.GetAsync($"/api/v1/journeys/{id}");
        Assert.Equal(HttpStatusCode.NotFound, read.StatusCode);

        var append = await stranger.PostAsJsonAsync(
            $"/api/v1/journeys/{id}/points",
            new AppendTrackingDataRequest { Points = [Point($"{id}-x", Start.AddSeconds(5))] },
            JsonOptions);
        Assert.Equal(HttpStatusCode.NotFound, append.StatusCode);

        var pause = await stranger.PostAsync($"/api/v1/journeys/{id}/pause", null);
        Assert.Equal(HttpStatusCode.NotFound, pause.StatusCode);

        var list = await stranger.GetFromJsonAsync<JourneyListResponse>(
            "/api/v1/journeys",
            JsonOptions);
        Assert.DoesNotContain(list!.Journeys, journey => journey.ClientJourneyId == id);

        // The owner still has it, so the refusals above were about ownership and not about the
        // journey having been lost.
        var ownerRead = await owner.GetAsync($"/api/v1/journeys/{id}");
        Assert.Equal(HttpStatusCode.OK, ownerRead.StatusCode);
    }

    [Fact]
    public async Task List_ReturnsTheCallersJourneysNewestFirst()
    {
        var client = await ArrangeSignedInClientAsync();

        var older = await StartJourneyAsync(client, startedAt: Start);
        var newer = await StartJourneyAsync(client, startedAt: Start.AddHours(2));

        var list = await client.GetFromJsonAsync<JourneyListResponse>(
            "/api/v1/journeys?limit=10",
            JsonOptions);

        Assert.Equal(2, list!.Journeys.Count);
        Assert.Equal(newer, list.Journeys[0].ClientJourneyId);
        Assert.Equal(older, list.Journeys[1].ClientJourneyId);
    }

    [Fact]
    public async Task Enums_TravelAsNamesNotNumbers()
    {
        // The wire format is part of the contract. A device reading `"recording"` cannot
        // misinterpret it; `1` silently changes meaning the day a value is inserted.
        var client = await ArrangeSignedInClientAsync();
        var id = await StartJourneyAsync(client);

        var response = await client.GetAsync($"/api/v1/journeys/{id}");
        var json = await response.Content.ReadAsStringAsync();

        Assert.Contains("\"state\":\"recording\"", json, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ExactCoordinatesAreNeverEchoedByTheJourneyContracts()
    {
        // Journeys are owner-only in this phase and carry no coordinates at all in their
        // responses: counts, times and a distance, nothing a leak could expose. This test is
        // what keeps a future convenience field from quietly adding one.
        var client = await ArrangeSignedInClientAsync();
        var id = await StartJourneyAsync(client);

        await AppendAsync(client, id, [Point($"{id}-p1", Start.AddSeconds(10), 23.8103, 90.4125)]);

        var summary = await client.GetStringAsync($"/api/v1/journeys/{id}");
        var list = await client.GetStringAsync("/api/v1/journeys");

        foreach (var payload in new[] { summary, list })
        {
            Assert.DoesNotContain("23.8103", payload, StringComparison.Ordinal);
            Assert.DoesNotContain("90.4125", payload, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task OpenApiDocument_DescribesEnumsWithTheValuesActuallySent()
    {
        // This test exists because the document and the traffic disagreed once. A global JSON
        // converter made the API send names while the generated schema went on claiming
        // integers, and a published contract that contradicts the traffic is worse than either
        // format on its own. The wire values are now declared on each enum member, and this
        // asserts that the document shows exactly those.
        var client = factory.CreateClient();

        var document = await client.GetFromJsonAsync<JsonDocument>("/openapi/v1.json");

        Assert.NotNull(document);

        var schemas = document.RootElement
            .GetProperty("components")
            .GetProperty("schemas");

        static string[] ValuesOf(JsonElement schemas, string name)
        {
            var values = schemas.GetProperty(name).GetProperty("enum");

            return [.. values.EnumerateArray()
                .Where(value => value.ValueKind == JsonValueKind.String)
                .Select(value => value.GetString()!)];
        }

        Assert.Equal(
            ["recording", "paused", "completed"],
            ValuesOf(schemas, nameof(JourneyStateDto)));

        Assert.Equal(
            [
                "unknown",
                "userPaused",
                "permissionRevoked",
                "locationServicesDisabled",
                "serviceStopped",
                "appRestarted",
                "noFixAvailable",
            ],
            ValuesOf(schemas, nameof(TrackingGapReasonDto)));

        Assert.Equal(
            [
                "lowAccuracy",
                "implausibleSpeed",
                "outOfOrderTimestamp",
                "mockLocation",
                "invalidCoordinate",
            ],
            ValuesOf(schemas, nameof(LocationExclusionReasonDto)));

        Assert.Equal(
            ["outsideJourneyWindow", "invalid"],
            ValuesOf(schemas, nameof(PointRejectionReasonDto)));

        // The other half of the guarantee — that a real response actually serialises those same
        // values — is asserted by Enums_TravelAsNamesNotNumbers. Together the two make the
        // document and the traffic unable to drift apart silently.
    }

    [Fact]
    public async Task Append_RejectsMalformedJsonWithTheStandardErrorEnvelope()
    {
        var client = await ArrangeSignedInClientAsync();
        var id = await StartJourneyAsync(client);

        var response = await client.PostAsync(
            $"/api/v1/journeys/{id}/points",
            new StringContent("{ not json", Encoding.UTF8, "application/json"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

        var error = await response.Content.ReadFromJsonAsync<ApiErrorResponse>(JsonOptions);

        Assert.NotNull(error);
        Assert.False(string.IsNullOrWhiteSpace(error.Error.Code));
    }
}
