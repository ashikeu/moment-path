using Microsoft.Extensions.Diagnostics.HealthChecks;
using MomentPath.Contracts.Diagnostics;

namespace MomentPath.Api.Diagnostics;

/// <summary>
/// Writes health results as <see cref="HealthResponse"/>.
/// <para>
/// The default health endpoint returns the bare word "Healthy", which tells a release APK on a
/// real device nothing useful. This writer returns structured results the in-app diagnostics
/// screen can display, while deliberately discarding the exception text and descriptions that
/// health checks attach: a failed SQL Server check otherwise reports the server name, instance
/// and sometimes the credential mode, and this endpoint is reachable through a public tunnel.
/// </para>
/// </summary>
public static class HealthResponseWriter
{
    public static Task WriteAsync(HttpContext context, HealthReport report)
    {
        context.Response.ContentType = "application/json; charset=utf-8";

        var environment = context.RequestServices
            .GetRequiredService<IHostEnvironment>()
            .EnvironmentName;

        var response = new HealthResponse
        {
            Status = Describe(report.Status),
            Service = "moment-path-api",
            Environment = environment,
            CheckedAt = DateTimeOffset.UtcNow,
            TotalDurationMs = Math.Round(report.TotalDuration.TotalMilliseconds, 1),
            Checks = report.Entries
                .Select(entry => new HealthCheckEntry(
                    entry.Key,
                    Describe(entry.Value.Status),
                    Math.Round(entry.Value.Duration.TotalMilliseconds, 1),
                    SafeDescription(entry.Value)))
                .ToList(),
        };

        return context.Response.WriteAsJsonAsync(response);
    }

    private static string Describe(HealthStatus status) => status switch
    {
        HealthStatus.Healthy => "healthy",
        HealthStatus.Degraded => "degraded",
        _ => "unhealthy",
    };

    /// <summary>
    /// Returns a fixed, non-sensitive summary. Never the check's own description or exception,
    /// which routinely contain connection details.
    /// </summary>
    private static string? SafeDescription(HealthReportEntry entry) => entry.Status switch
    {
        HealthStatus.Healthy => null,
        HealthStatus.Degraded => "The dependency responded but is degraded.",
        _ => "The dependency could not be reached. See the server log for details.",
    };
}
