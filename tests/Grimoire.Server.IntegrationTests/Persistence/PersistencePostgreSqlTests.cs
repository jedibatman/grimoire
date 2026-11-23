using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Catalog.Internal.Http;
using Grimoire.Server.Features.Catalog.Internal.Persistence;
using Grimoire.Server.Features.Catalog.Internal.Reading;
using Grimoire.Server.Features.Collection.Internal.Persistence;
using Grimoire.Server.Infrastructure.Persistence;
using Grimoire.Server.Infrastructure.Persistence.TargetDatabase;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Grimoire.Server.IntegrationTests.Persistence;

[Collection(PersistencePostgreSqlTestGroup.Name)]
public sealed class PersistencePostgreSqlTests(PostgreSqlFixture fixture)
{
    private static readonly string[] ExpectedTargetOwnershipAndSecurityFacts =
    [
        "database.owner=target_migrator",
        "migrator.schema_create=true",
        "role.target_migrator=login:true,super:false,createdb:false,createrole:false,replication:false,bypassrls:false",
        "role.target_web=login:true,super:false,createdb:false,createrole:false,replication:false,bypassrls:false",
        "schema.owner=target_migrator",
        "table.__ef_migrations_history.owner=target_migrator",
        "table.data_protection_keys.owner=target_migrator",
        "table.target_database_marker.owner=target_migrator",
        "table.target_shape_versions.owner=target_migrator",
        "web.database_connect=true",
        "web.history_insert=false",
        "web.history_select=true",
        "web.schema_create=false",
        "web.schema_usage=true",
        "web.shape_versions_delete=false",
        "web.shape_versions_insert=false",
        "web.shape_versions_select=true",
        "web.shape_versions_truncate=false",
        "web.shape_versions_update=false"
    ];

    private static readonly string[] TargetDdlDeniedSqlStates = ["42501"];

    private static readonly string[] TargetWebDeniedDdl =
    [
        "CREATE TABLE grimoire_platform.forbidden_create (id integer);",
        "ALTER TABLE grimoire_platform.migrator_ddl_probe ADD COLUMN forbidden text;",
        "DROP TABLE grimoire_platform.migrator_ddl_probe;"
    ];

    [Fact]
    public async Task MigrationCreatesOnlyTargetObjectsAndIsIdempotent()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(cancellationToken);

        // The one principal change migrate makes is the web role's TEMPORARY on the target
        // database (task 3.2), granted by the database owner, so the expected snapshot is
        // taken with that grant made the same way and then revoked.
        var temporary = $"TEMPORARY ON DATABASE {PostgreSqlFixture.TargetDatabase}";
        await fixture.ExecuteTargetMigratorAsync($"GRANT {temporary} TO {PostgreSqlFixture.TargetWeb};", cancellationToken);
        var targetPrincipalsBefore = await fixture.CaptureTargetPrincipalSnapshotAsync(
            cancellationToken);
        await fixture.ExecuteTargetMigratorAsync($"REVOKE {temporary} FROM {PostgreSqlFixture.TargetWeb};", cancellationToken);

        await fixture.MigrateAsync(cancellationToken);

        Assert.Equal(
            targetPrincipalsBefore,
            await fixture.CaptureTargetPrincipalSnapshotAsync(cancellationToken));
        var firstTargetShape = await CaptureTargetShapeAsync(cancellationToken);
        var targetTables = await ReadTargetUserTablesAsync(cancellationToken);
        Assert.NotEmpty(targetTables);
        Assert.All(targetTables, static table => Assert.True(
            table.StartsWith("grimoire_platform.", StringComparison.Ordinal) ||
            table.StartsWith("grimoire_identity.", StringComparison.Ordinal) ||
            table.StartsWith("grimoire_operations.", StringComparison.Ordinal) ||
            table is "public.users" or "public.external_identities" ||
            table == CollectionShape.QualifiedTableName ||
            CatalogShape.QualifiedTableNames.Contains(table),
            table));
        Assert.Contains("grimoire_platform.target_shape_versions", targetTables);
        Assert.DoesNotContain("grimoire_platform.legacy_catalog_verifications", targetTables);
        Assert.Contains("grimoire_platform.target_database_marker", targetTables);
        Assert.Contains("grimoire_platform.data_protection_keys", targetTables);
        Assert.Contains("grimoire_operations.jobs", targetTables);
        Assert.Contains("grimoire_operations.qrtz_triggers", targetTables);
        Assert.All(CatalogShape.QualifiedTableNames, table => Assert.Contains(table, targetTables));
        Assert.Contains(CollectionShape.QualifiedTableName, targetTables);
        Assert.Equal(
            $"{CollectionShape.ManifestVersion}|{CollectionShapeStep.OriginCreated}",
            await fixture.ScalarTargetAdminAsync<string>(
                "SELECT manifest_version || '|' || origin FROM grimoire_platform.target_shape_versions WHERE shape = 'collection';",
                cancellationToken));
        Assert.Contains(targetTables, static table =>
            table.Contains("migrations", StringComparison.OrdinalIgnoreCase));

        Assert.Equal(
            ExpectedTargetOwnershipAndSecurityFacts.Order(StringComparer.Ordinal),
            await fixture.ReadTargetOwnershipAndSecurityFactsAsync(cancellationToken));
        var targetSecurityBefore = await fixture.CaptureTargetSecuritySnapshotAsync(
            cancellationToken);
        await ExecuteTargetCommandAsync(
            fixture.TargetMigratorConnectionString,
            "CREATE TABLE grimoire_platform.migrator_ddl_probe (id integer PRIMARY KEY);",
            cancellationToken);

        foreach (var sql in TargetWebDeniedDdl)
        {
            var exception = await Assert.ThrowsAsync<PostgresException>(() =>
                ExecuteTargetCommandAsync(
                    fixture.TargetWebConnectionString,
                    sql,
                    cancellationToken));
            Assert.Contains(exception.SqlState, TargetDdlDeniedSqlStates);
        }

        await ExecuteTargetCommandAsync(
            fixture.TargetMigratorConnectionString,
            "DROP TABLE grimoire_platform.migrator_ddl_probe;",
            cancellationToken);

        await fixture.MigrateAsync(cancellationToken);

        Assert.Equal(firstTargetShape, await CaptureTargetShapeAsync(cancellationToken));
        Assert.Equal(
            targetSecurityBefore,
            await fixture.CaptureTargetSecuritySnapshotAsync(cancellationToken));
    }

    [Fact]
    public async Task CleanMigratedTargetReportsNotReady()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(cancellationToken);
        await fixture.MigrateAsync(cancellationToken);
        await using var services = await TargetServices.CreateGuardedAsync(
            fixture.TargetSettings(),
            cancellationToken);

        var state = await services
            .GetRequiredService<ICatalogStateProbe>()
            .ObserveAsync(cancellationToken);
        var readiness = await services
            .GetRequiredService<ICatalogReadiness>()
            .GetAsync(cancellationToken);

        Assert.Equal(CatalogState.NotReady, state.State);
        Assert.Equal(CatalogObservationProbe.NotReadyReason, state.Reason);
        Assert.Equal(CatalogShape.ManifestVersion, state.ObservedManifestVersion);
        Assert.False(readiness.GeneralReady);
        Assert.False(readiness.CommanderReady);
    }

    [Fact]
    public async Task ReadinessReportsMigrationsOutOfDateForReachableUnmigratedTarget()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(cancellationToken);
        await using var services = TargetServices.Create(TargetRuntimeMode.Web, fixture.TargetSettings());

        var readiness = await services
            .GetRequiredService<IPlatformReadinessProbe>()
            .CheckAsync(cancellationToken);

        Assert.False(readiness.IsReady);
        Assert.Equal(PlatformReadinessResult.MigrationsOutOfDateReason, readiness.Reason);
    }

    [Fact]
    public async Task ReadinessReportsReadyAfterMigrationAndRuntimeGrants()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(cancellationToken);
        await using var services = TargetServices.Create(TargetRuntimeMode.Web, fixture.TargetSettings());
        await fixture.MigrateAsync(cancellationToken);

        var readiness = await services
            .GetRequiredService<IPlatformReadinessProbe>()
            .CheckAsync(cancellationToken);

        Assert.True(readiness.IsReady);
        Assert.Null(readiness.Reason);
    }

    [Fact]
    public async Task ReadinessReportsStableSanitizedReasonForUnreachableTarget()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(cancellationToken);
        const string unreachable =
            "Host=127.0.0.1;Port=1;Database=private_probe_database;Username=nobody;Password=not-used;Timeout=1";
        await using var services = CreateServices(platformConnectionString: unreachable);

        var readiness = await services
            .GetRequiredService<IPlatformReadinessProbe>()
            .CheckAsync(cancellationToken);

        Assert.False(readiness.IsReady);
        Assert.Contains(
            readiness.Reason,
            new[]
            {
                PlatformReadinessResult.DatabaseUnreachableReason,
                PlatformReadinessResult.ProbeFailedReason
            });
        Assert.DoesNotContain("127.0.0.1", readiness.Reason, StringComparison.Ordinal);
        Assert.DoesNotContain("private_probe_database", readiness.Reason, StringComparison.Ordinal);
        Assert.DoesNotContain("nobody", readiness.Reason, StringComparison.Ordinal);
        Assert.DoesNotContain("not-used", readiness.Reason, StringComparison.Ordinal);
        Assert.DoesNotContain(unreachable, readiness.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task MigrationRunnerRequiresDedicatedMigrationConnection()
    {
        await using var services = CreateServices(includeMigrationConnection: false);

        var exception = await Assert.ThrowsAnyAsync<InvalidOperationException>(() =>
            services
                .GetRequiredService<IPlatformMigrationRunner>()
                .RunAsync(TargetMigrationArguments.None, TestContext.Current.CancellationToken));

        Assert.Contains(
            "ConnectionStrings:PlatformMigrations",
            exception.Message,
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task MigrationRunnerTreatsABlankMigrationConnectionAsMissing()
    {
        await using var services = CreateServices(migrationConnectionString: "   ");

        var exception = await Assert.ThrowsAnyAsync<InvalidOperationException>(() =>
            services
                .GetRequiredService<IPlatformMigrationRunner>()
                .RunAsync(TargetMigrationArguments.None, TestContext.Current.CancellationToken));

        Assert.Equal(
            "ConnectionStrings:PlatformMigrations is required for migration mode.",
            exception.Message);
    }

    [Fact]
    public async Task LatestCompletedImportControlsNotReadyAndAvailableStates()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(cancellationToken);
        await fixture.MigrateAsync(cancellationToken);
        await fixture.LoadCatalogDataAsync(cancellationToken);
        await fixture.SetLatestImportReadyAsync(ready: false, cancellationToken);
        var clock = new ManualTimeProvider(new DateTimeOffset(2026, 11, 17, 0, 0, 0, TimeSpan.Zero));
        await using var services = await TargetServices.CreateGuardedAsync(
            fixture.TargetSettings(),
            cancellationToken,
            timeProvider: clock);
        var stateProbe = services.GetRequiredService<ICatalogStateProbe>();
        var readiness = services.GetRequiredService<ICatalogReadiness>();

        var notReady = await stateProbe.ObserveAsync(cancellationToken);
        Assert.Equal(CatalogState.NotReady, notReady.State);
        Assert.Equal(CatalogState.NotReady, (await readiness.GetAsync(cancellationToken)).State);

        await fixture.SetLatestImportReadyAsync(ready: true, cancellationToken);

        // Cached until the lifetime passes.
        Assert.Equal(CatalogState.NotReady, (await stateProbe.ObserveAsync(cancellationToken)).State);
        clock.Advance(CatalogReadiness.CacheLifetime);

        var available = await stateProbe.ObserveAsync(cancellationToken);
        var snapshot = await readiness.GetAsync(cancellationToken);
        Assert.Equal(CatalogState.Available, available.State);
        Assert.Equal(CatalogObservationProbe.AvailableReason, available.Reason);
        Assert.Equal(CatalogState.Available, snapshot.State);
        Assert.True(snapshot.GeneralReady);
        Assert.True(snapshot.CommanderReady);
        Assert.NotEmpty((await BrowseFirstPageAsync(services, cancellationToken)).Data);
    }

    [Fact]
    public async Task ShapeVersionRowGatesTheCatalogUntilMigrateStampsItAgain()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(cancellationToken);
        await fixture.MigrateAsync(cancellationToken);
        await fixture.LoadCatalogDataAsync(cancellationToken);
        var clock = new ManualTimeProvider(new DateTimeOffset(2026, 11, 17, 0, 0, 0, TimeSpan.Zero));
        await using var services = await TargetServices.CreateGuardedAsync(
            fixture.TargetSettings(),
            cancellationToken,
            timeProvider: clock);
        var stateProbe = services.GetRequiredService<ICatalogStateProbe>();
        Assert.Equal(CatalogState.Available, (await stateProbe.ObserveAsync(cancellationToken)).State);

        await fixture.SetCatalogShapeVersionAsMigratorAsync(null, cancellationToken);
        clock.Advance(CatalogReadiness.CacheLifetime);
        var absent = await stateProbe.ObserveAsync(cancellationToken);
        Assert.Equal(CatalogState.Absent, absent.State);
        Assert.Equal(CatalogObservationProbe.ShapeAbsentReason, absent.Reason);
        Assert.Equal(CatalogObservationProbe.ShapeVersionObjectClass, absent.ObjectClass);
        Assert.Null(absent.ObservedManifestVersion);

        // With no row to keep, a created database records the origin it implies.
        await fixture.MigrateAsync(cancellationToken);
        Assert.Equal("created", await ReadCatalogShapeOriginAsync(cancellationToken));
        await fixture.SetCatalogShapeVersionAsMigratorAsync("v2", cancellationToken);
        clock.Advance(CatalogReadiness.CacheLifetime);
        var incompatible = await stateProbe.ObserveAsync(cancellationToken);
        Assert.Equal(CatalogState.Incompatible, incompatible.State);
        Assert.Equal(CatalogObservationProbe.ShapeIncompatibleReason, incompatible.Reason);
        Assert.Equal("v2", incompatible.ObservedManifestVersion);
        var readiness = await services.GetRequiredService<ICatalogReadiness>().GetAsync(cancellationToken);
        Assert.Equal(CatalogState.Incompatible, readiness.State);
        Assert.False(readiness.GeneralReady);

        await fixture.MigrateAsync(cancellationToken);
        Assert.Equal("created", await ReadCatalogShapeOriginAsync(cancellationToken));
        clock.Advance(CatalogReadiness.CacheLifetime);
        Assert.Equal(CatalogState.Available, (await stateProbe.ObserveAsync(cancellationToken)).State);
    }

    [Fact]
    public async Task CatalogStaysUnavailableUntilTheGuardOpensTheGate()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(cancellationToken);
        await fixture.MigrateAsync(cancellationToken);
        await fixture.LoadCatalogDataAsync(cancellationToken);
        await using var services = TargetServices.Create(TargetRuntimeMode.PromoteAdmin, fixture.TargetSettings());
        var readiness = services.GetRequiredService<CatalogReadiness>();

        var closed = await readiness.ObserveStateAsync(cancellationToken);
        Assert.Equal(CatalogState.Incompatible, closed.State);
        Assert.Equal(CatalogObservationProbe.MarkerUnverifiedReason, closed.Reason);

        await services.GetRequiredService<TargetOneShotGuard>().RunAsync(cancellationToken);
        readiness.Invalidate();

        Assert.Equal(CatalogState.Available, (await readiness.ObserveStateAsync(cancellationToken)).State);
    }

    [Fact]
    public async Task LostCatalogPrivilegeReportsTheCatalogUnavailable()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(cancellationToken);
        await fixture.MigrateAsync(cancellationToken);
        await fixture.LoadCatalogDataAsync(cancellationToken);
        await fixture.ExecuteTargetMigratorAsync(
            "REVOKE SELECT ON public.catalog_imports FROM target_web;",
            cancellationToken);
        await using var services = await TargetServices.CreateGuardedAsync(
            fixture.TargetSettings(),
            cancellationToken);

        var state = await services.GetRequiredService<ICatalogStateProbe>().ObserveAsync(cancellationToken);

        Assert.Equal(CatalogState.Incompatible, state.State);
        Assert.Equal(CatalogReadFailures.PrivilegeDeniedReason, state.Reason);
        Assert.Equal(CatalogReadFailures.PrivilegeObjectClass, state.ObjectClass);
    }

    [Fact]
    public async Task CatalogReadPropagatesRealCommandCancellation()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(cancellationToken);
        await fixture.MigrateAsync(cancellationToken);
        await fixture.LoadCatalogDataAsync(cancellationToken);
        await using var services = await TargetServices.CreateGuardedAsync(
            fixture.TargetSettings(),
            cancellationToken);
        await using (var lockConnection = await fixture.AcquireCatalogAccessExclusiveLockAsync(
                         cancellationToken))
        {
            using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            cancellation.CancelAfter(TimeSpan.FromMilliseconds(300));
            var stopwatch = Stopwatch.StartNew();

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                BrowseFirstPageAsync(services, cancellation.Token));

            Assert.True(
                stopwatch.Elapsed >= TimeSpan.FromMilliseconds(100),
                $"The command returned before the lock-blocked cancellation window: {stopwatch.Elapsed}.");
        }
    }

    /// <summary>A provider with the web-role platform connection and no gate opened.</summary>
    private ServiceProvider CreateServices(
        string? platformConnectionString = null,
        string? migrationConnectionString = null,
        bool includeMigrationConnection = true)
    {
        var values = fixture.TargetSettings();
        values["ConnectionStrings:Platform"] =
            platformConnectionString ?? fixture.TargetWebConnectionString;
        if (includeMigrationConnection)
        {
            values["ConnectionStrings:PlatformMigrations"] =
                migrationConnectionString ?? fixture.TargetMigratorConnectionString;
        }
        else
        {
            values.Remove("ConnectionStrings:PlatformMigrations");
        }

        return TargetServices.Create(TargetRuntimeMode.PromoteAdmin, values);
    }

    private async Task<string> ReadCatalogShapeOriginAsync(CancellationToken cancellationToken)
    {
        return await fixture.ScalarTargetAdminAsync<string>(
            "SELECT origin FROM grimoire_platform.target_shape_versions WHERE shape = 'catalog';",
            cancellationToken);
    }

    private async Task<IReadOnlyList<string>> ReadTargetUserTablesAsync(
        CancellationToken cancellationToken)
    {
        const string sql = """
            SELECT namespace.nspname || '.' || relation.relname
            FROM pg_catalog.pg_class AS relation
            JOIN pg_catalog.pg_namespace AS namespace ON namespace.oid = relation.relnamespace
            WHERE relation.relkind IN ('r', 'p')
              AND namespace.nspname NOT LIKE 'pg_%'
              AND namespace.nspname <> 'information_schema'
            ORDER BY namespace.nspname, relation.relname;
            """;

        return await ReadLinesAsync(fixture.TargetAdminConnectionString, sql, cancellationToken);
    }

    private async Task<string> CaptureTargetShapeAsync(CancellationToken cancellationToken)
    {
        const string sql = """
            SELECT format(
                '%s|%s|%s|%s|%s',
                namespace.nspname,
                relation.relname,
                attribute.attname,
                pg_catalog.format_type(attribute.atttypid, attribute.atttypmod),
                attribute.attnotnull)
            FROM pg_catalog.pg_attribute AS attribute
            JOIN pg_catalog.pg_class AS relation ON relation.oid = attribute.attrelid
            JOIN pg_catalog.pg_namespace AS namespace ON namespace.oid = relation.relnamespace
            WHERE namespace.nspname IN ('grimoire_platform', 'public')
              AND relation.relkind IN ('r', 'p')
              AND attribute.attnum > 0
              AND NOT attribute.attisdropped
            UNION ALL
            SELECT pg_catalog.pg_get_indexdef(index_value.indexrelid)
            FROM pg_catalog.pg_index AS index_value
            JOIN pg_catalog.pg_class AS relation ON relation.oid = index_value.indrelid
            JOIN pg_catalog.pg_namespace AS namespace ON namespace.oid = relation.relnamespace
            WHERE namespace.nspname IN ('grimoire_platform', 'public');
            """;

        var lines = await ReadLinesAsync(fixture.TargetAdminConnectionString, sql, cancellationToken);
        var canonical = string.Concat(lines.Order(StringComparer.Ordinal).Select(static line => line + "\n"));
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)));
    }

    private static async Task ExecuteTargetCommandAsync(
        string connectionString,
        string sql,
        CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task<IReadOnlyList<string>> ReadLinesAsync(
        string connectionString,
        string sql,
        CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var lines = new List<string>();
        while (await reader.ReadAsync(cancellationToken))
        {
            lines.Add(reader.GetString(0));
        }

        return lines;
    }

    /// <summary>
    /// The first browse page from the registered read service. The transports check
    /// readiness before they call it, so callers assert readiness separately.
    /// </summary>
    private static Task<CatalogSearchResponse> BrowseFirstPageAsync(
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        return services
            .GetRequiredService<ICatalogReadService>()
            .SearchAsync(
                new CatalogSearchRequest(Query: null, Page: 1, Sets: [], Rarities: [], Colors: [], Types: []),
                DisplayLocales.EnglishUnitedStates,
                cancellationToken);
    }
}
