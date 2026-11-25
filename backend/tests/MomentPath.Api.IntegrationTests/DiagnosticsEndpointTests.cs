using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MomentPath.Contracts.Common;
using MomentPath.Contracts.Diagnostics;

namespace MomentPath.Api.IntegrationTests;

[Collection(ApiIntegrationCollection.Name)]
public sealed class DiagnosticsEndpointTests(MomentPathApiFactory factory)
{
    private static readonly JsonSerializerOptions JsonOptions =
        new(JsonSerializerDefaults.Web);

    [Fact]
    public async Task Ping_ReturnsTheVersionedContract()
    {
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/api/v1/ping");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var payload = await response.Content.ReadFromJsonAsync<PingResponse>(
            JsonOptions);

        Assert.NotNull(payload);
        Assert.Equal("moment-path-api", payload.Service);
        Assert.Equal("1.0", payload.ApiVersion);
        Assert.NotEqual(default, payload.ServerTime);
    }

    [Fact]
    public async Task Ping_RejectsAnUnknownApiVersion()
    {
        using var client = factory.CreateClient();

        var response = await client.GetAsync(
            "/api/v99/ping");

        Assert.True(
            response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.NotFound,
            $"Expected the request to be refused, got {(int)response.StatusCode}.");
    }

    [Fact]
    public async Task Liveness_ReportsHealthyWithoutTouchingTheDatabase()
    {
        using var client = factory.CreateClient();

        var response = await client.GetAsync(
            "/health/live");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var payload = await response.Content.ReadFromJsonAsync<HealthResponse>(
            JsonOptions);

        Assert.NotNull(payload);
        Assert.Equal("healthy", payload.Status);
        Assert.Equal("moment-path-api", payload.Service);

        // The liveness probe must stay usable while SQL Server is down, so it runs no checks.
        Assert.Empty(payload.Checks);
    }

    [Fact]
    public async Task Readiness_ReachesSqlServer()
    {
        using var client = factory.CreateClient();

        var response = await client.GetAsync(
            "/health/db");

        var payload = await response.Content.ReadFromJsonAsync<HealthResponse>(
            JsonOptions);

        Assert.NotNull(payload);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("healthy", payload.Status);

        var databaseCheck = Assert.Single(payload.Checks);
        Assert.Equal("sqlserver", databaseCheck.Name);
        Assert.Equal("healthy", databaseCheck.Status);
    }

    [Fact]
    public async Task HealthResponse_NeverRevealsConnectionDetails()
    {
        // This endpoint is reachable through the public development tunnel, so a leaked server
        // name, instance or credential mode would be internet-facing.
        using var client = factory.CreateClient();

        var response = await client.GetAsync(
            "/health/db");
        var body = await response.Content.ReadAsStringAsync();

        foreach (var forbidden in new[]
                 {
                     "Server=", "Data Source", "Integrated Security", "Password",
                     "TrustServerCertificate", "MomentPathDb", "Initial Catalog",
                 })
        {
            Assert.DoesNotContain(forbidden, body, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public async Task UnmatchedRoute_ReturnsTheStandardErrorEnvelope()
    {
        using var client = factory.CreateClient();

        var response = await client.GetAsync(
            "/api/v1/does-not-exist");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);

        var payload = await response.Content.ReadFromJsonAsync<ApiErrorResponse>(
            JsonOptions);

        Assert.NotNull(payload);
        Assert.Equal(ErrorCodes.NotFound, payload.Error.Code);
        Assert.False(string.IsNullOrWhiteSpace(payload.Error.Message));
        Assert.False(string.IsNullOrWhiteSpace(payload.Error.TraceId));
    }

    [Fact]
    public async Task ErrorEnvelope_IsJsonEvenForFrameworkLevelFailures()
    {
        using var client = factory.CreateClient();

        var response = await client.GetAsync(
            "/not-an-api-route-at-all");

        Assert.Equal(
            "application/json",
            response.Content.Headers.ContentType?.MediaType);
    }
}
