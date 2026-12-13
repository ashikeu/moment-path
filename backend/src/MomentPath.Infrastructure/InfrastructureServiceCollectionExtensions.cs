using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using MomentPath.Application.Authentication;
using MomentPath.Application.Globe;
using MomentPath.Application.Moments;
using MomentPath.Application.Privacy;
using MomentPath.Application.Tracking;
using MomentPath.Infrastructure.Authentication;
using MomentPath.Infrastructure.Media;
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

        services.AddMomentInfrastructure();

        return services;
    }

    /// <summary>
    /// Registers the Moment store and the media store, and with them `MomentService`.
    /// </summary>
    /// <remarks>
    /// <para>
    /// `MomentService` is registered here rather than in `AddApplication`, deliberately. The
    /// container validates every registration when it is built, so a service whose dependencies
    /// have no implementations stops the API from starting at all - which is how it was noticed.
    /// It is registered in the same place as the things it needs, so the two cannot drift apart.
    /// </para>
    /// <para>
    /// The media store is a singleton: it holds a resolved root path and nothing else, and every
    /// operation on it is a file operation. The Moment store is scoped, because it is the
    /// request's unit of work.
    /// </para>
    /// </remarks>
    private static IServiceCollection AddMomentInfrastructure(this IServiceCollection services)
    {
        services.AddOptions<MediaStorageOptions>()
            .BindConfiguration(MediaStorageOptions.SectionName)
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddOptions<MediaMaintenanceOptions>()
            .BindConfiguration(MediaMaintenanceOptions.SectionName)
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddScoped<IMomentStore, MomentStore>();
        services.AddSingleton<FileSystemMediaStore>();

        // One instance behind two interfaces, rather than two registrations of the same class.
        // The store holds a resolved root path, and two instances would be two copies of the same
        // path with no way to notice if they ever stopped agreeing.
        services.AddSingleton<IMediaStore>(provider =>
            provider.GetRequiredService<FileSystemMediaStore>());

        services.AddSingleton<IMediaMaintenance>(provider =>
            provider.GetRequiredService<FileSystemMediaStore>());

        services.AddScoped<IMediaMaintenanceStore, MediaMaintenanceStore>();

        // Scoped, because IMomentStore is.
        services.AddScoped<MomentService>();

        // Scoped for the same reason: it holds the maintenance store, which holds the database
        // context. The background service that drives it makes a scope per cycle.
        services.AddScoped<MediaMaintenanceService>();

        services.AddHostedService<MediaMaintenanceHostedService>();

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

        // The key that approximates every public coordinate (I-38). Validated twice over: the
        // annotation says the setting is there, and the validator says it is a key - base64, and
        // long enough. Both at start-up, because the alternative is discovering it when a user
        // makes something public.
        services.AddOptions<PublicLocationOptions>()
            .BindConfiguration(PublicLocationOptions.SectionName)
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddSingleton<IValidateOptions<PublicLocationOptions>,
            PublicLocationOptionsValidator>();

        // A singleton with one reader of the key, so a rotation has one place to touch and no
        // path exists that publishes with something else.
        services.AddSingleton<PublicLocationPublisher>();

        // Globe: the one read in the product that crosses from one account into another, which is
        // why it is a separate store rather than a method on IMomentStore (every method there takes
        // a user, and that is how ownership scoping is enforced).
        services.AddScoped<IGlobeStore, GlobeStore>();
        services.AddScoped<GlobeService>();

        services.TryAddSingleton(TimeProvider.System);

        services.AddSingleton<IGoogleIdTokenVerifier, GoogleIdTokenVerifier>();
        services.AddSingleton<ITokenService, JwtTokenService>();
        services.AddScoped<IAuthenticationStore, AuthenticationStore>();

        return services;
    }
}
