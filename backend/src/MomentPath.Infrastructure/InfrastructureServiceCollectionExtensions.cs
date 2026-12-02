using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using MomentPath.Application.Authentication;
using MomentPath.Application.Tracking;
using MomentPath.Infrastructure.Authentication;
using MomentPath.Infrastructure.Persistence;

namespace MomentPath.Infrastructure;

public static class InfrastructureServiceCollectionExtensions
{
    public const string ConnectionStringName = "MomentPathDb";

    /// <summary>
    /// Registers the persistence layer. Throws at startup rather than on first request if the
    /// connection string is missing, because a server that boots and then fails every call is
    /// far harder to diagnose on a real device than one that refuses to start.
    /// </summary>
    public static IServiceCollection AddInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString(ConnectionStringName);

        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException(
                $"Connection string '{ConnectionStringName}' is not configured. Set it in " +
                "appsettings, user-secrets, or the environment variable " +
                $"ConnectionStrings__{ConnectionStringName}.");
        }

        services.AddDbContext<MomentPathDbContext>(options =>
        {
            options.UseSqlServer(connectionString, sql =>
            {
                // Transient SQL faults are expected on a laptop that sleeps, and will be
                // expected again against any hosted database later.
                sql.EnableRetryOnFailure(
                    maxRetryCount: 3,
                    maxRetryDelay: TimeSpan.FromSeconds(5),
                    errorNumbersToAdd: null);

                sql.CommandTimeout(30);

                sql.MigrationsHistoryTable("__MomentPathMigrationsHistory");
            });
        });

        services.AddHealthChecks()
            .AddDbContextCheck<MomentPathDbContext>(
                name: "sqlserver",
                tags: ["db", "ready"]);

        services.AddAuthenticationInfrastructure();

        services.AddScoped<ITrackingStore, TrackingStore>();

        return services;
    }

    /// <summary>
    /// Registers Google token verification, session token issuing, and the authentication store.
    /// </summary>
    /// <remarks>
    /// Both options objects are validated with <c>ValidateOnStart</c>. A missing or too-short JWT
    /// signing key, or a missing Google client ID, therefore fails at start-up rather than on the
    /// first sign-in attempt, where it would look like a client bug.
    /// </remarks>
    private static IServiceCollection AddAuthenticationInfrastructure(
        this IServiceCollection services)
    {
        services.AddOptions<GoogleAuthOptions>()
            .BindConfiguration(GoogleAuthOptions.SectionName)
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddOptions<JwtOptions>()
            .BindConfiguration(JwtOptions.SectionName)
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.TryAddSingleton(TimeProvider.System);

        services.AddSingleton<IGoogleIdTokenVerifier, GoogleIdTokenVerifier>();
        services.AddSingleton<ITokenService, JwtTokenService>();
        services.AddScoped<IAuthenticationStore, AuthenticationStore>();

        return services;
    }
}
