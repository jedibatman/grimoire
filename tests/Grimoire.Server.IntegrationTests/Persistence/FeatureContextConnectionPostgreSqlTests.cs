using System.Data;
using Grimoire.Server.Features.Accounts.Internal.Persistence;
using Grimoire.Server.Features.Analytics.Internal.Persistence;
using Grimoire.Server.Features.Catalog.Internal.Persistence;
using Grimoire.Server.Features.Collection.Internal.Persistence;
using Grimoire.Server.Features.Decks.Internal.Persistence;
using Grimoire.Server.Features.Operations.Internal.Persistence;
using Grimoire.Server.Features.Playtesting.Internal.Persistence;
using Grimoire.Server.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Grimoire.Server.IntegrationTests.Persistence;

/// <summary>
/// In every runtime mode that opens the platform connection, the Accounts, Catalog,
/// Operations, Collection, Decks, Analytics, and Playtesting contexts resolve the mode's
/// database connection (the migration role in <c>migrate</c>, the web role elsewhere), and
/// only the read-only <c>playtest-coverage</c> mode opens read-only sessions.
/// </summary>
[Collection(PersistencePostgreSqlTestGroup.Name)]
public sealed class FeatureContextConnectionPostgreSqlTests(PostgreSqlFixture fixture)
{
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    public static TheoryData<RuntimeMode> PlatformModes() =>
    [
        RuntimeMode.Web,
        RuntimeMode.Migrate,
        RuntimeMode.PromoteAdmin,
        RuntimeMode.Worker,
        RuntimeMode.CatalogBootstrap,
        RuntimeMode.CatalogSync,
        RuntimeMode.Jobs,
        RuntimeMode.GrantAnalytics,
        RuntimeMode.RulesIngest,
        RuntimeMode.BanlistIngest,
        RuntimeMode.PlaytestCoverage
    ];

    [Theory]
    [MemberData(nameof(PlatformModes))]
    public async Task EveryFeatureContextResolvesTheModesConnection(RuntimeMode mode)
    {
        var settings = fixture.ServerSettings();
        var (expected, role) = mode == RuntimeMode.Migrate
            ? (fixture.MigratorConnectionString, PostgreSqlFixture.MigratorRole)
            : (fixture.WebConnectionString, PostgreSqlFixture.WebRole);
        var readOnly = mode == RuntimeMode.PlaytestCoverage;
        if (readOnly)
        {
            expected = PersistenceServiceCollectionExtensions.ReadOnlySessions(expected);
        }

        await using var services = ServerServices.Create(mode, settings);

        Assert.Equal(expected, services.GetRequiredService<PlatformConnection>().ConnectionString);
        await AssertBindsAsync<AccountsDbContext>(services, expected, role, readOnly);
        await AssertBindsAsync<CatalogDbContext>(services, expected, role, readOnly);
        await AssertBindsAsync<OperationsDbContext>(services, expected, role, readOnly);
        await AssertBindsAsync<CollectionDbContext>(services, expected, role, readOnly);
        await AssertBindsAsync<DecksDbContext>(services, expected, role, readOnly);
        await AssertBindsAsync<AnalyticsDbContext>(services, expected, role, readOnly);
        await AssertBindsAsync<PlaytestingDbContext>(services, expected, role, readOnly);
    }

    private static async Task AssertBindsAsync<TContext>(IServiceProvider services, string expected, string role, bool readOnly)
        where TContext : DbContext
    {
        await using var context = await services.GetRequiredService<IDbContextFactory<TContext>>().CreateDbContextAsync(Cancellation);
        var configured = context.Database.GetConnectionString();
        Assert.Equal(expected, configured);
        // The session the context opens is the expected role on the fixture database.
        var connection = context.Database.GetDbConnection();
        await connection.OpenAsync(Cancellation);
        try
        {
            await using var command = connection.CreateCommand();
            command.CommandText = "SELECT current_user || '@' || current_database() || ':' || current_setting('default_transaction_read_only')";
            Assert.Equal(
                $"{role}@{PostgreSqlFixture.DatabaseName}:{(readOnly ? "on" : "off")}",
                (string?)await command.ExecuteScalarAsync(Cancellation));
        }
        finally
        {
            if (connection.State != ConnectionState.Closed)
            {
                await connection.CloseAsync();
            }
        }
    }
}
