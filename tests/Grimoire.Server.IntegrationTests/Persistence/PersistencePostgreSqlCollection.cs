namespace Grimoire.Server.IntegrationTests.Persistence;

[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class PersistencePostgreSqlTestGroup : ICollectionFixture<PostgreSqlFixture>
{
    public const string Name = "persistence-postgresql";
}
