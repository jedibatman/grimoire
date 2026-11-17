using Grimoire.Server.Infrastructure.Persistence.TargetDatabase;
using Grimoire.Server.IntegrationTests.Persistence;

namespace Grimoire.Server.IntegrationTests.Accounts;

/// <summary>
/// The web role must hold nothing on a Phoenix provider table: <c>migrate</c> adopts no
/// <c>oauth_</c> table, so a grant on one, even through <c>PUBLIC</c>, trips the platform
/// privilege fact check that <c>migrate</c> runs.
/// </summary>
[Collection(PersistencePostgreSqlTestGroup.Name)]
public sealed class LegacyProviderTablePrivilegePostgreSqlTests(PostgreSqlFixture fixture)
{
    [Fact]
    public async Task APublicGrantOnAPhoenixProviderTableTripsTheFactCheck()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(LegacySchemaVariant.Absent, cancellationToken);
        await fixture.CreatePhoenixIdentityAsync(cancellationToken);
        await fixture.MigrateAsync(
            cancellationToken,
            new TargetMigrationArguments(false, await fixture.ReadTargetIdentityAsync(cancellationToken), null));
        await fixture.ExecuteTargetAdminAsync("GRANT SELECT ON TABLE public.oauth_tokens TO PUBLIC;", cancellationToken);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            fixture.MigrateAsync(cancellationToken));

        Assert.Contains("it holds a privilege on an unadopted public table", exception.Message, StringComparison.Ordinal);
    }
}
