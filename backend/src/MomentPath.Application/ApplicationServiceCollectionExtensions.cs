using Microsoft.Extensions.DependencyInjection;
using MomentPath.Application.Authentication;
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

        return services;
    }
}
