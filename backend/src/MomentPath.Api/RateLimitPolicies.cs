using System.ComponentModel.DataAnnotations;

namespace MomentPath.Api;

public static class RateLimitPolicies
{
    /// <summary>Policy name for the authentication endpoints.</summary>
    public const string Authentication = "authentication";
}

/// <summary>
/// Request limits, bound from the <c>RateLimits</c> configuration section.
/// </summary>
/// <remarks>
/// Configurable rather than hard-coded for two reasons: the right limit depends on where the API
/// is deployed and how many users share an egress IP, and the integration suite needs to drive
/// the limiter deliberately — both to stay within it, and in one focused test to exceed it and
/// assert the rejection shape. Hard-coded limits would have meant either a flaky suite or an
/// untested limiter.
/// </remarks>
public sealed class RateLimitOptions
{
    public const string SectionName = "RateLimits";

    /// <summary>Requests per window for ordinary endpoints, per client IP.</summary>
    [Range(1, 100_000)]
    public int GlobalPermitLimit { get; init; } = 300;

    [Range(1, 1440)]
    public int GlobalWindowMinutes { get; init; } = 1;

    /// <summary>
    /// Requests per window for sign-in and refresh, per client IP. Much tighter: these are the
    /// endpoints worth attacking, each one costs the server real work, and a legitimate client
    /// signs in rarely and refreshes about once per access-token lifetime.
    /// </summary>
    [Range(1, 100_000)]
    public int AuthenticationPermitLimit { get; init; } = 20;

    [Range(1, 1440)]
    public int AuthenticationWindowMinutes { get; init; } = 5;

    public TimeSpan GlobalWindow => TimeSpan.FromMinutes(GlobalWindowMinutes);

    public TimeSpan AuthenticationWindow => TimeSpan.FromMinutes(AuthenticationWindowMinutes);
}
