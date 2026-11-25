namespace MomentPath.Contracts.Diagnostics;

/// <summary>Result of a single dependency check.</summary>
/// <param name="Name">The check name, for example <c>sqlserver</c>.</param>
/// <param name="Status">One of <c>healthy</c>, <c>degraded</c> or <c>unhealthy</c>.</param>
/// <param name="DurationMs">How long the check took, in milliseconds.</param>
/// <param name="Description">
/// A short, non-sensitive description. Never contains a connection string, server name,
/// credential or exception text, because this endpoint is reachable through the development
/// tunnel.
/// </param>
public sealed record HealthCheckEntry(
    string Name,
    string Status,
    double DurationMs,
    string? Description);

/// <summary>
/// The payload returned by the health endpoints. Shaped for the in-app diagnostics screen, so
/// that a release build on a real device can show exactly why it cannot reach the backend.
/// </summary>
public sealed class HealthResponse
{
    public required string Status { get; init; }

    public required string Service { get; init; }

    public required string Environment { get; init; }

    public required DateTimeOffset CheckedAt { get; init; }

    public double TotalDurationMs { get; init; }

    public IReadOnlyList<HealthCheckEntry> Checks { get; init; } = [];
}
