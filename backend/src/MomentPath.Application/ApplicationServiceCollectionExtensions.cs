using Microsoft.Extensions.DependencyInjection;
using MomentPath.Application.Authentication;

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

        return services;
    }
}
