using Microsoft.AspNetCore.Mvc.Testing;

namespace MomentPath.Api.IntegrationTests;

/// <summary>
/// Hosts the real application for testing.
/// <para>
/// Nothing is stubbed out. The health and schema tests are only meaningful if they run against
/// the actual SQL Server instance the developer uses, so these tests fail when the database is
/// unreachable, which is the correct outcome rather than a false pass.
/// </para>
/// </summary>
public sealed class MomentPathApiFactory : WebApplicationFactory<Program>
{
}
