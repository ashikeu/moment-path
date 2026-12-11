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

        // MomentService is deliberately NOT registered yet. Its IMomentStore and IMediaStore have
        // no implementations until the infrastructure tier is built, and this container validates
        // every registration on build - which is what caught this. Registering it now would mean
        // the API could not start at all, so it is registered in the same change that supplies
        // what it needs.

        return services;
    }
}
