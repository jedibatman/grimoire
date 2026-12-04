namespace Grimoire.Server.IntegrationTests.Persistence;

// The PostgreSQL collections that once shared one container, split by feature. Each owns its
// own PostgreSqlFixture and container, and runs beside the other collections; tests inside one
// collection still run one at a time.

/// <summary>Platform persistence, readiness, the database guard, and HTTP checks that need PostgreSQL.</summary>
[CollectionDefinition(Name)]
public sealed class PersistencePostgreSqlTestGroup : ICollectionFixture<PostgreSqlFixture>
{
    public const string Name = "persistence-postgresql";
}

/// <summary>The Accounts feature's PostgreSQL tests, except the OIDC provider's and the upstream sign-in tests.</summary>
[CollectionDefinition(Name)]
public sealed class AccountsPostgreSqlTestGroup : ICollectionFixture<PostgreSqlFixture>
{
    public const string Name = "accounts-postgresql";
}

/// <summary>The first-party OIDC provider's PostgreSQL tests (<c>Accounts/Provider</c>).</summary>
[CollectionDefinition(Name)]
public sealed class AccountsProviderPostgreSqlTestGroup : ICollectionFixture<PostgreSqlFixture>
{
    public const string Name = "accounts-provider-postgresql";
}

/// <summary>The Operations feature's PostgreSQL tests: the job store, worker, and scheduler.</summary>
[CollectionDefinition(Name)]
public sealed class OperationsPostgreSqlTestGroup : ICollectionFixture<PostgreSqlFixture>
{
    public const string Name = "operations-postgresql";
}
