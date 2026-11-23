using System.Data;
using Grimoire.Server.Configuration;
using Grimoire.Server.Features.Accounts.Internal.Persistence;
using Grimoire.Server.Features.Catalog.Internal.Persistence;
using Grimoire.Server.Features.Collection.Internal.Persistence;
using Grimoire.Server.Features.Operations.Internal.Persistence;
using Grimoire.Server.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Grimoire.Server.IntegrationTests.Persistence;

/// <summary>
/// "Keep target writes off the inspection connection": in every runtime mode that opens
/// the platform connection, with an identity inspection connection configured, the
/// Accounts, Catalog, and Operations contexts resolve the mode's target-database
/// connection (the migration role in <c>migrate</c>, the web role elsewhere) and never the
/// inspection connection.
/// </summary>
[Collection(PersistencePostgreSqlTestGroup.Name)]
public sealed class FeatureContextConnectionPostgreSqlTests(PostgreSqlFixture fixture)
{
    // A connection no context may resolve: a distinct server, database, and role.
    private const string InspectionConnectionString =
        "Host=inspection.invalid;Port=5439;Database=phoenix_inspection;Username=phoenix_inspector;Password=inspection-secret;Timeout=1";

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    public static TheoryData<TargetRuntimeMode> PlatformModes() =>
    [
        TargetRuntimeMode.Web,
        TargetRuntimeMode.Migrate,
        TargetRuntimeMode.PromoteAdmin,
        TargetRuntimeMode.Worker,
        TargetRuntimeMode.CatalogBootstrap,
        TargetRuntimeMode.CatalogSync,
        TargetRuntimeMode.Jobs
    ];

    [Theory]
    [MemberData(nameof(PlatformModes))]
    public async Task EveryFeatureContextResolvesTheModesTargetConnectionAndNeverTheInspectionConnection(TargetRuntimeMode mode)
    {
        var settings = fixture.TargetSettings();
        settings[$"ConnectionStrings:{PersistenceConfiguration.LegacyIdentityInspectionConnectionName}"] = InspectionConnectionString;
        var (expected, role) = mode == TargetRuntimeMode.Migrate
            ? (fixture.TargetMigratorConnectionString, PostgreSqlFixture.TargetMigrator)
            : (fixture.TargetWebConnectionString, PostgreSqlFixture.TargetWeb);
        await using var services = TargetServices.Create(mode, settings);

        Assert.Equal(expected, services.GetRequiredService<TargetPlatformConnection>().ConnectionString);
        await AssertBindsAsync<AccountsDbContext>(services, expected, role);
        await AssertBindsAsync<CatalogDbContext>(services, expected, role);
        await AssertBindsAsync<OperationsDbContext>(services, expected, role);
        await AssertBindsAsync<CollectionDbContext>(services, expected, role);
    }

    private static async Task AssertBindsAsync<TContext>(IServiceProvider services, string expected, string role)
        where TContext : DbContext
    {
        await using var context = await services.GetRequiredService<IDbContextFactory<TContext>>().CreateDbContextAsync(Cancellation);
        var configured = context.Database.GetConnectionString();
        Assert.Equal(expected, configured);
        var builder = new NpgsqlConnectionStringBuilder(configured);
        var inspection = new NpgsqlConnectionStringBuilder(InspectionConnectionString);
        Assert.NotEqual(
            (inspection.Host, inspection.Port, inspection.Database, inspection.Username),
            (builder.Host, builder.Port, builder.Database, builder.Username));

        // The session the context opens is the expected role on the target database.
        var connection = context.Database.GetDbConnection();
        await connection.OpenAsync(Cancellation);
        try
        {
            await using var command = connection.CreateCommand();
            command.CommandText = "SELECT current_user || '@' || current_database()";
            Assert.Equal($"{role}@{PostgreSqlFixture.TargetDatabase}", (string?)await command.ExecuteScalarAsync(Cancellation));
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
