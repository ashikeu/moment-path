using System.Collections.Concurrent;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using MomentPath.Application.Authentication;
using MomentPath.Infrastructure;
using MomentPath.Infrastructure.Persistence;
using System.Text;

namespace MomentPath.Api.IntegrationTests;

/// <summary>
/// A Google ID token verifier whose outcome the test chooses.
/// </summary>
/// <remarks>
/// <para>
/// Only the verifier is substituted. Everything else — routing, versioning, authentication
/// middleware, the real token service, the real store, the real SQL Server — is production code.
/// </para>
/// <para>
/// It has to be substituted because exercising the real one would require minting tokens signed
/// by Google's private keys, which is not possible. The consequence is stated plainly in
/// TESTING.md: the live <c>GoogleJsonWebSignature</c> path is covered by manual sign-in on a
/// device, not by these tests.
/// </para>
/// </remarks>
public sealed class StubGoogleIdTokenVerifier : IGoogleIdTokenVerifier
{
    private readonly ConcurrentDictionary<string, VerifiedGoogleIdentity> _accepted = new();

    /// <summary>Makes <paramref name="idToken"/> verify as <paramref name="identity"/>.</summary>
    public void Accept(string idToken, VerifiedGoogleIdentity identity) =>
        _accepted[idToken] = identity;

    public Task<VerifiedGoogleIdentity> VerifyAsync(
        string idToken,
        CancellationToken cancellationToken)
    {
        if (_accepted.TryGetValue(idToken, out var identity))
        {
            return Task.FromResult(identity);
        }

        throw new GoogleTokenVerificationException(
            GoogleTokenRejection.InvalidSignature,
            "The stub was not told to accept this token.");
    }
}

/// <summary>
/// Hosts the real application for testing.
/// </summary>
/// <remarks>
/// Runs against a dedicated <c>MomentPath_Tests</c> database on the same SQL Server instance, so
/// that tests never write rows into the development database, and migrates it on start-up. If
/// SQL Server is unreachable the tests fail, which is the correct outcome: a readiness test that
/// passes while the database is down tests nothing.
/// </remarks>
public sealed class MomentPathApiFactory : WebApplicationFactory<Program>
{
    public const string TestConnectionString =
        "Server=localhost;Database=MomentPath_Tests;Integrated Security=true;Encrypt=true;" +
        "TrustServerCertificate=true;MultipleActiveResultSets=true;Application Name=MomentPath.Tests";

    /// <summary>A disposable media root, one per factory instance.</summary>
    public static readonly string MediaRoot = Path.Combine(
        Path.GetTempPath(),
        "moment-path-api-tests-media",
        Guid.CreateVersion7().ToString("N"));

    public StubGoogleIdTokenVerifier GoogleVerifier =>
        Services.GetRequiredService<StubGoogleIdTokenVerifier>();

    /// <summary>
    /// Every setting the host refuses to start without, for any factory in this suite.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <strong>Shared because four factories configure their own hosts, and a new required setting
    /// used to mean finding all four.</strong> Adding the public-location key (I-38) broke three of
    /// them at once with an `OptionsValidationException` thrown before any test ran - which is the
    /// guard working, and also a chore that will recur every time a setting becomes required. The
    /// baseline lives in one place so that the next one is added once.
    /// </para>
    /// <para>
    /// Supplied explicitly so the suite never depends on a developer's user-secrets being present.
    /// None of these values is used by any running environment.
    /// </para>
    /// </remarks>
    public static void ApplyRequiredSettings(IWebHostBuilder builder)
    {
        builder.UseSetting(
            $"ConnectionStrings:{InfrastructureServiceCollectionExtensions.ConnectionStringName}",
            TestConnectionString);

        builder.UseSetting("Jwt:SigningKey", "integration-test-signing-key-long-enough-for-hs256");
        builder.UseSetting("Jwt:Issuer", "moment-path-api");
        builder.UseSetting("Jwt:Audience", "moment-path-app");
        builder.UseSetting("GoogleAuth:ClientId", "test-client-id.apps.googleusercontent.com");

        // A fixed throwaway key, so a published point is the same from run to run and a test may
        // assert an exact pair. Thirty-two bytes, base64: the validator accepts it and no
        // deployment would ever hold it.
        builder.UseSetting(
            "PublicLocation:Secret",
            Convert.ToBase64String(Encoding.UTF8.GetBytes("integration-test-public-location")));
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        ApplyRequiredSettings(builder);

        // Media goes somewhere disposable. The default root is a real path on this machine
        // (C:\Moment_Files), and a test suite must never write into it - or delete out of it.
        builder.UseSetting("MediaStorage:RootPath", MediaRoot);

        // The maintenance passes are driven by the tests that test them, never by the clock. Left
        // on, the background service would be walking the same media root the suite is writing to
        // and deleting out of, and the one thing worse than an untested sweep is a sweep racing the
        // test that was meant to prove it safe.
        builder.UseSetting("MediaMaintenance:Enabled", "false");

        // Raised for the suite. Every test shares one client IP, so production limits would make
        // the suite throttle itself rather than test anything. The limiter is still active, and
        // RateLimitEndpointTests drives a deliberately tiny limit to prove it rejects.
        builder.UseSetting("RateLimits:AuthenticationPermitLimit", "10000");
        builder.UseSetting("RateLimits:GlobalPermitLimit", "10000");

        builder.ConfigureTestServices(services =>
        {
            services.AddSingleton<StubGoogleIdTokenVerifier>();
            services.RemoveAll<IGoogleIdTokenVerifier>();
            services.AddSingleton<IGoogleIdTokenVerifier>(
                provider => provider.GetRequiredService<StubGoogleIdTokenVerifier>());
        });
    }

    protected override IHost CreateHost(IHostBuilder builder)
    {
        var host = base.CreateHost(builder);

        using var scope = host.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<MomentPathDbContext>().Database.Migrate();

        return host;
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);

        if (disposing && Directory.Exists(MediaRoot))
        {
            Directory.Delete(MediaRoot, recursive: true);
        }
    }
}
