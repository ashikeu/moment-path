using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using MomentPath.Contracts.Authentication;
using MomentPath.Contracts.Common;
using MomentPath.Infrastructure;
using MomentPath.Infrastructure.Persistence;

namespace MomentPath.Api.IntegrationTests;

/// <summary>
/// A host with a deliberately tiny authentication limit, so the limiter can be driven past it.
/// </summary>
internal sealed class ThrottledApiFactory : WebApplicationFactory<Program>
{
    public const int AuthPermitLimit = 3;

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting(
            $"ConnectionStrings:{InfrastructureServiceCollectionExtensions.ConnectionStringName}",
            MomentPathApiFactory.TestConnectionString);

        builder.UseSetting("Jwt:SigningKey", "integration-test-signing-key-long-enough-for-hs256");
        builder.UseSetting("Jwt:Issuer", "moment-path-api");
        builder.UseSetting("Jwt:Audience", "moment-path-app");
        builder.UseSetting("GoogleAuth:ClientId", "test-client-id.apps.googleusercontent.com");

        builder.UseSetting(
            "RateLimits:AuthenticationPermitLimit",
            AuthPermitLimit.ToString());

        builder.UseSetting("RateLimits:AuthenticationWindowMinutes", "5");
    }

    protected override IHost CreateHost(IHostBuilder builder)
    {
        var host = base.CreateHost(builder);

        using var scope = host.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<MomentPathDbContext>().Database.Migrate();

        return host;
    }
}

/// <summary>
/// Proves the authentication rate limiter actually rejects, and rejects in the standard error
/// envelope rather than with an empty body or a framework default page.
/// </summary>
/// <remarks>
/// In the same collection as the other integration tests so that it never runs concurrently with
/// them: it shares the test database, and it would otherwise consume the limiter budget of a host
/// other tests are using.
/// </remarks>
[Collection(ApiIntegrationCollection.Name)]
public sealed class RateLimitEndpointTests
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    [Fact]
    public async Task Authentication_RejectsBeyondItsLimitWithTheStandardEnvelope()
    {
        await using var throttled = new ThrottledApiFactory();
        using var client = throttled.CreateClient();

        var request = () => client.PostAsJsonAsync(
            "/api/v1/auth/google",
            new GoogleSignInRequest { IdToken = "a-token-that-will-never-verify" });

        // Within the limit: rejected on credentials, not on throttling.
        for (var attempt = 0; attempt < ThrottledApiFactory.AuthPermitLimit; attempt++)
        {
            var allowed = await request();

            Assert.Equal(HttpStatusCode.Unauthorized, allowed.StatusCode);
        }

        var throttledResponse = await request();

        Assert.Equal(HttpStatusCode.TooManyRequests, throttledResponse.StatusCode);

        var error = await throttledResponse.Content
            .ReadFromJsonAsync<ApiErrorResponse>(JsonOptions);

        Assert.NotNull(error);
        Assert.Equal(ErrorCodes.RateLimited, error.Error.Code);
        Assert.False(string.IsNullOrWhiteSpace(error.Error.TraceId));
    }

    [Fact]
    public async Task HealthEndpointsAreExemptFromThrottling()
    {
        // The diagnostics screen polls these. If they were throttled, the one tool for
        // diagnosing a connectivity problem would stop working exactly when it is needed.
        await using var throttled = new ThrottledApiFactory();
        using var client = throttled.CreateClient();

        for (var attempt = 0; attempt < ThrottledApiFactory.AuthPermitLimit + 5; attempt++)
        {
            var response = await client.GetAsync("/health/live");

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }
    }
}
