using Grimoire.Server.IntegrationTests.Persistence;

namespace Grimoire.Server.IntegrationTests.Accounts;

/// <summary>
/// The upstream OpenID Connect sign-in tests, apart from the rest of the Accounts feature's
/// PostgreSQL tests so the two halves run beside each other, each with its own container.
/// </summary>
[CollectionDefinition(Name)]
public sealed class AccountsExternalPostgreSqlTestGroup : ICollectionFixture<PostgreSqlFixture>
{
    public const string Name = "accounts-external-postgresql";
}
