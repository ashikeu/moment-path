using Microsoft.Extensions.DependencyInjection;
using MomentPath.Application.Authentication;
using MomentPath.Application.Moments;
using MomentPath.Application.Tracking;

namespace MomentPath.Application;

/// <summary>
/// Composition root for the application layer.
/// </summary>
public static class ApplicationServiceCollectionExtensions
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        // Scoped: it holds a per-request unit of work through IAuthenticationStore.
        services.AddScoped<AuthenticationService>();

        // Scoped for the same reason: ITrackingStore is the request's unit of work.
        services.AddScoped<JourneyService>();

        // Singleton because it holds nothing and does nothing: until an ad provider is chosen
        // (I-12) the answer to every entitlement question is no. Registered here, rather than
        // left out, so that a missing provider is a refused upload rather than a startup crash -
        // or worse, a boolean on a request.
        services.AddSingleton<IRewardedAdEntitlement, NoRewardedAdProvider>();

        // MomentService is registered by AddInfrastructure, alongside the IMomentStore and
        // IMediaStore it needs. The container validates every registration when it is built, so a
        // service registered here while its dependencies live there would stop the API from
        // starting at all - which is exactly what happened when it was tried.

        return services;
    }
}
