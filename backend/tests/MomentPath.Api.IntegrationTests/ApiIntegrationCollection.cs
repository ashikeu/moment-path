namespace MomentPath.Api.IntegrationTests;

/// <summary>
/// Puts every integration test class in one collection, sharing a single host.
/// </summary>
/// <remarks>
/// xUnit runs test classes in parallel by default. Two hosts starting at once both call
/// <c>Database.Migrate()</c> against the same test database, which races. Sharing one host also
/// means the schema is migrated exactly once per run.
/// </remarks>
[CollectionDefinition(Name)]
public sealed class ApiIntegrationCollection : ICollectionFixture<MomentPathApiFactory>
{
    public const string Name = "api-integration";
}
