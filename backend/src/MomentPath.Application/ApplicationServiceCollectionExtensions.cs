using Microsoft.Extensions.DependencyInjection;

namespace MomentPath.Application;

/// <summary>
/// Composition root for the application layer.
/// <para>
/// Phase 1 registers nothing yet: there are no use cases until authentication arrives in
/// Phase 2. The seam exists now so that later phases add registrations here instead of
/// reaching into the API project, and it is deliberately left honest rather than padded with
/// abstractions that have no implementation behind them.
/// </para>
/// </summary>
public static class ApplicationServiceCollectionExtensions
{
    public static IServiceCollection AddApplication(this IServiceCollection services) => services;
}
