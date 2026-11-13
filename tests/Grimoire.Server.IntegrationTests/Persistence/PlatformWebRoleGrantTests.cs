using Grimoire.Server.Infrastructure.Persistence;
using Grimoire.Server.IntegrationTests.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Grimoire.Server.IntegrationTests.Persistence;

[Collection(PersistencePostgreSqlTestGroup.Name)]
public sealed class PlatformWebRoleGrantTests(PostgreSqlFixture fixture)
{
    private static readonly string[] ExpectedWebFacts =
    [
        "web.database_connect=true",
        "web.history_insert=false",
        "web.history_select=true",
        "web.schema_create=false",
        "web.schema_usage=true",
        "web.verification_delete=true",
        "web.verification_insert=true",
        "web.verification_select=true",
        "web.verification_truncate=false",
        "web.verification_update=true"
    ];

    private static readonly string[] HistoryWriteDeniedSql =
    [
        "INSERT INTO grimoire_platform.__ef_migrations_history VALUES ('x', 'y');",
        "UPDATE grimoire_platform.__ef_migrations_history SET \"ProductVersion\" = 'z';",
        "DELETE FROM grimoire_platform.__ef_migrations_history;"
    ];

    [Fact]
    public async Task ConfiguredWebRoleReceivesExactlyTheFixturePrivilegesIdempotently()
    {
        var cancellationToken = TestContext.Current.CancellationToken;

        // Reference: the fixture's hand-written grant, applied after a plain migration.
        await fixture.ResetAsync(LegacySchemaVariant.Absent, cancellationToken);
        await using (var plain = CreateServices(webRole: null))
        {
            await plain.GetRequiredService<IPlatformMigrationRunner>().RunAsync(cancellationToken);
        }

        await fixture.GrantTargetWebPrivilegesAsync(cancellationToken);
        var reference = await fixture.CaptureTargetSecuritySnapshotAsync(cancellationToken);

        // Under test: migration mode with the configured web role, run twice.
        await fixture.ResetAsync(LegacySchemaVariant.Absent, cancellationToken);
        await using var services = CreateServices(PostgreSqlFixture.TargetWeb);
        var runner = services.GetRequiredService<IPlatformMigrationRunner>();

        await runner.RunAsync(cancellationToken);
        var first = await fixture.CaptureTargetSecuritySnapshotAsync(cancellationToken);
        await runner.RunAsync(cancellationToken);
        var second = await fixture.CaptureTargetSecuritySnapshotAsync(cancellationToken);

        Assert.Equal(reference, first);
        Assert.Equal(first, second);
        Assert.Equal(ExpectedWebFacts, await ReadWebFactsAsync(cancellationToken));
        await AssertHistoryWritesDeniedAsync(cancellationToken);
    }

    [Fact]
    public async Task RerunRevokesExcessPrivilegesAndNeverAllowsHistoryDml()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(LegacySchemaVariant.Absent, cancellationToken);
        await using var services = CreateServices(PostgreSqlFixture.TargetWeb);
        var runner = services.GetRequiredService<IPlatformMigrationRunner>();
        await runner.RunAsync(cancellationToken);
        var expected = await fixture.CaptureTargetSecuritySnapshotAsync(cancellationToken);

        await ExecuteAsync(
            fixture.TargetAdminConnectionString,
            """
            GRANT ALL ON SCHEMA grimoire_platform TO target_web;
            GRANT ALL ON ALL TABLES IN SCHEMA grimoire_platform TO target_web;
            """,
            cancellationToken);
        Assert.NotEqual(expected, await fixture.CaptureTargetSecuritySnapshotAsync(cancellationToken));

        await runner.RunAsync(cancellationToken);

        Assert.Equal(expected, await fixture.CaptureTargetSecuritySnapshotAsync(cancellationToken));
        await AssertHistoryWritesDeniedAsync(cancellationToken);
    }

    [Fact]
    public async Task GrantWorksWhenAnInitScriptPreCreatedTheSchemaForTheMigrator()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(LegacySchemaVariant.Absent, cancellationToken);
        await ExecuteAsync(
            fixture.TargetAdminConnectionString,
            "CREATE SCHEMA grimoire_platform AUTHORIZATION target_migrator;",
            cancellationToken);
        await using var services = CreateServices(PostgreSqlFixture.TargetWeb);

        await services.GetRequiredService<IPlatformMigrationRunner>().RunAsync(cancellationToken);

        Assert.Equal(ExpectedWebFacts, await ReadWebFactsAsync(cancellationToken));
    }

    [Fact]
    public async Task UnsetWebRoleGrantsNothing()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(LegacySchemaVariant.Absent, cancellationToken);
        await using var services = CreateServices(webRole: null);

        await services.GetRequiredService<IPlatformMigrationRunner>().RunAsync(cancellationToken);

        var facts = await ReadWebFactsAsync(cancellationToken);
        Assert.Contains("web.schema_usage=false", facts);
        Assert.Contains("web.history_select=false", facts);
        Assert.Contains("web.verification_select=false", facts);
    }

    [Theory]
    [InlineData("target_web; DROP SCHEMA grimoire_platform")]
    [InlineData("Target_Web")]
    [InlineData("pg_read_all_data")]
    [InlineData("public")]
    [InlineData(PostgreSqlFixture.TargetMigrator)]
    public async Task UnsafeOrSelfReferencingWebRoleIsRefused(string webRole)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(LegacySchemaVariant.Absent, cancellationToken);
        await using var services = CreateServices(webRole);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            services.GetRequiredService<IPlatformMigrationRunner>().RunAsync(cancellationToken));

        Assert.Contains("Target:Platform:WebRole", exception.Message, StringComparison.Ordinal);
        if (webRole == PostgreSqlFixture.TargetMigrator)
        {
            // Refused after migrating but before any grant or revoke.
            Assert.Contains("web.schema_usage=false", await ReadWebFactsAsync(cancellationToken));
        }
        else
        {
            // Name validation happens before any connection, so nothing was created.
            Assert.False(await PlatformSchemaExistsAsync(cancellationToken));
        }
    }

    private async Task<bool> PlatformSchemaExistsAsync(CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(fixture.TargetAdminConnectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(
            "SELECT EXISTS (SELECT 1 FROM pg_catalog.pg_namespace WHERE nspname = 'grimoire_platform');",
            connection);
        return (bool)(await command.ExecuteScalarAsync(cancellationToken))!;
    }

    [Fact]
    public async Task MissingWebRoleFailsWithoutPartialGrants()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(LegacySchemaVariant.Absent, cancellationToken);
        await using var services = CreateServices("target_web_missing");

        var exception = await Assert.ThrowsAsync<PostgresException>(() =>
            services.GetRequiredService<IPlatformMigrationRunner>().RunAsync(cancellationToken));

        Assert.Equal(PostgresErrorCodes.UndefinedObject, exception.SqlState);
        Assert.Contains("web.schema_usage=false", await ReadWebFactsAsync(cancellationToken));
    }

    [Theory]
    [InlineData("ALTER ROLE target_web SUPERUSER;", "it is a superuser")]
    [InlineData("ALTER ROLE target_web BYPASSRLS;", "it bypasses row-level security")]
    [InlineData("GRANT target_migrator TO target_web;", "it is a member of the migration role")]
    public async Task UnsafeWebRoleAttributesRollBackEveryGrant(string setupSql, string violation)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(LegacySchemaVariant.Absent, cancellationToken);
        await ExecuteAsync(fixture.TargetAdminConnectionString, setupSql, cancellationToken);
        await using var services = CreateServices(PostgreSqlFixture.TargetWeb);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            services.GetRequiredService<IPlatformMigrationRunner>().RunAsync(cancellationToken));

        Assert.Contains(violation, exception.Message, StringComparison.Ordinal);
        Assert.Equal(0, await CountWebAclEntriesAsync(cancellationToken));
    }

    [Theory]
    [InlineData(
        "GRANT CREATE ON SCHEMA grimoire_platform TO PUBLIC;",
        "it can create objects in the platform schema")]
    [InlineData(
        "DROP ROLE IF EXISTS schema_creators; CREATE ROLE schema_creators NOLOGIN; GRANT CREATE ON SCHEMA grimoire_platform TO schema_creators; GRANT schema_creators TO target_web;",
        "it can create objects in the platform schema")]
    [InlineData(
        "CREATE TYPE grimoire_platform.web_owned_row AS (id integer); ALTER TYPE grimoire_platform.web_owned_row OWNER TO target_web;",
        "it owns the platform schema or an object in it")]
    [InlineData(
        "CREATE FUNCTION grimoire_platform.web_owned_function() RETURNS integer LANGUAGE sql AS 'SELECT 1'; ALTER FUNCTION grimoire_platform.web_owned_function() OWNER TO target_web;",
        "it owns the platform schema or an object in it")]
    // A web-owned table or sequence is refused by PostgreSQL itself: the migrator
    // cannot revoke on an object it neither owns nor holds a privilege on.
    [InlineData(
        "CREATE TABLE grimoire_platform.web_owned (id integer); ALTER TABLE grimoire_platform.web_owned OWNER TO target_web;",
        null)]
    [InlineData(
        "CREATE SEQUENCE grimoire_platform.web_owned_sequence; ALTER SEQUENCE grimoire_platform.web_owned_sequence OWNER TO target_web;",
        null)]
    public async Task WebRoleSchemaCreateOrOwnershipRollsBackEveryGrant(
        string setupSql,
        string? violation)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(LegacySchemaVariant.Absent, cancellationToken);
        await using (var plain = CreateServices(webRole: null))
        {
            // Create the platform schema without granting the web role anything.
            await plain.GetRequiredService<IPlatformMigrationRunner>().RunAsync(cancellationToken);
        }

        await ExecuteAsync(fixture.TargetAdminConnectionString, setupSql, cancellationToken);
        await using var services = CreateServices(PostgreSqlFixture.TargetWeb);

        try
        {
            var exception = await Assert.ThrowsAnyAsync<Exception>(() =>
                services.GetRequiredService<IPlatformMigrationRunner>().RunAsync(cancellationToken));

            if (violation is null)
            {
                var refusal = Assert.IsType<PostgresException>(exception);
                Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, refusal.SqlState);
            }
            else
            {
                Assert.IsType<InvalidOperationException>(exception);
                Assert.Contains(violation, exception.Message, StringComparison.Ordinal);
            }

            Assert.Equal(0, await CountWebAclEntriesAsync(cancellationToken));
            Assert.Contains("web.schema_usage=false", await ReadWebFactsAsync(cancellationToken));
        }
        finally
        {
            // The helper role is cluster-level, so the per-test database reset keeps it.
            await ExecuteAsync(
                fixture.TargetAdminConnectionString,
                """
                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM pg_catalog.pg_roles WHERE rolname = 'schema_creators') THEN
                        REVOKE ALL ON SCHEMA grimoire_platform FROM schema_creators;
                        DROP ROLE schema_creators;
                    END IF;
                END
                $$;
                """,
                cancellationToken);
        }
    }

    [Fact]
    public async Task GrantAndSkipAreLoggedWithTheirOwnEvents()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(LegacySchemaVariant.Absent, cancellationToken);

        using (var skippedLogs = new TestLogCollectorProvider())
        {
            await using var unset = CreateServices(webRole: null, skippedLogs);
            await unset.GetRequiredService<IPlatformMigrationRunner>().RunAsync(cancellationToken);

            var skipped = Assert.Single(skippedLogs.Entries, static entry => entry.EventId.Id == 1203);
            Assert.Equal(LogLevel.Warning, skipped.Level);
            Assert.Equal("PlatformWebRoleNotConfigured", skipped.EventId.Name);
            Assert.DoesNotContain(skippedLogs.Entries, static entry => entry.EventId.Id == 1202);
        }

        using var grantedLogs = new TestLogCollectorProvider();
        await using var services = CreateServices(PostgreSqlFixture.TargetWeb, grantedLogs);
        await services.GetRequiredService<IPlatformMigrationRunner>().RunAsync(cancellationToken);

        var granted = Assert.Single(grantedLogs.Entries, static entry => entry.EventId.Id == 1202);
        Assert.Equal(LogLevel.Information, granted.Level);
        Assert.Equal(PostgreSqlFixture.TargetWeb, granted.Properties["webRole"]);
        Assert.True((double)granted.Properties["elapsedMs"]! > 0);
        Assert.DoesNotContain(grantedLogs.Entries, static entry => entry.EventId.Id == 1203);
    }

    private async Task<long> CountWebAclEntriesAsync(CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(fixture.TargetAdminConnectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(
            """
            SELECT count(*)
            FROM (
                SELECT (aclexplode(namespace.nspacl)).grantee
                FROM pg_catalog.pg_namespace AS namespace
                WHERE namespace.nspname = 'grimoire_platform'
                UNION ALL
                SELECT (aclexplode(relation.relacl)).grantee
                FROM pg_catalog.pg_class AS relation
                JOIN pg_catalog.pg_namespace AS namespace ON namespace.oid = relation.relnamespace
                WHERE namespace.nspname = 'grimoire_platform'
            ) AS entry
            WHERE entry.grantee = 'target_web'::regrole;
            """,
            connection);
        return (long)(await command.ExecuteScalarAsync(cancellationToken))!;
    }

    private ServiceProvider CreateServices(
        string? webRole,
        TestLogCollectorProvider? logProvider = null)
    {
        var values = new Dictionary<string, string?>
        {
            ["ConnectionStrings:Platform"] = fixture.TargetWebConnectionString,
            ["ConnectionStrings:PlatformMigrations"] = fixture.TargetMigratorConnectionString,
            ["Target:Platform:WebRole"] = webRole
        };
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(values).Build();
        var services = new ServiceCollection();
        if (logProvider is null)
        {
            services.AddLogging();
        }
        else
        {
            services.AddLogging(logging => logging.AddProvider(logProvider));
        }

        services.AddSingleton<IConfiguration>(configuration);
        services.AddTargetPersistence(configuration);
        return services.BuildServiceProvider(validateScopes: true);
    }

    private async Task<IReadOnlyList<string>> ReadWebFactsAsync(CancellationToken cancellationToken)
    {
        var facts = await fixture.ReadTargetOwnershipAndSecurityFactsAsync(cancellationToken);
        return [.. facts.Where(static fact => fact.StartsWith("web.", StringComparison.Ordinal))];
    }

    private async Task AssertHistoryWritesDeniedAsync(CancellationToken cancellationToken)
    {
        foreach (var sql in HistoryWriteDeniedSql)
        {
            var exception = await Assert.ThrowsAsync<PostgresException>(() =>
                ExecuteAsync(fixture.TargetWebConnectionString, sql, cancellationToken));
            Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, exception.SqlState);
        }
    }

    private static async Task ExecuteAsync(
        string connectionString,
        string sql,
        CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }
}
