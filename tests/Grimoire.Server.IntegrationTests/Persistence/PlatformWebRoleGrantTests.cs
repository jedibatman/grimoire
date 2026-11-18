using Grimoire.Server.Configuration;
using Grimoire.Server.Infrastructure.Persistence;
using Grimoire.Server.Infrastructure.Persistence.TargetDatabase;
using Grimoire.Server.IntegrationTests.Diagnostics;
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
        "DELETE FROM grimoire_platform.__ef_migrations_history;",
        "INSERT INTO grimoire_identity.__ef_migrations_history VALUES ('x', 'y');",
        "DELETE FROM grimoire_identity.__ef_migrations_history;",
        "UPDATE grimoire_platform.target_database_marker SET origin = 'adopted';",
        "DELETE FROM grimoire_platform.data_protection_keys;",
        "DELETE FROM grimoire_identity.credentials;",
        "DELETE FROM public.users;"
    ];

    [Fact]
    public async Task ConfiguredWebRoleReceivesExactlyTheFixturePrivilegesIdempotently()
    {
        var cancellationToken = TestContext.Current.CancellationToken;

        // Reference: the EF migrations and create DDL applied directly, then the
        // fixture's hand-written grant.
        await fixture.ResetAsync(LegacySchemaVariant.Absent, cancellationToken);
        await fixture.ApplyTargetMigrationsDirectlyAsync(cancellationToken);
        await fixture.GrantTargetWebPrivilegesAsync(cancellationToken);
        var reference = await fixture.CaptureTargetSecuritySnapshotAsync(cancellationToken);

        // Under test: the full migrate with the configured web role, run twice.
        await fixture.ResetAsync(LegacySchemaVariant.Absent, cancellationToken);
        await fixture.MigrateAsync(cancellationToken);
        var first = await fixture.CaptureTargetSecuritySnapshotAsync(cancellationToken);
        await fixture.MigrateAsync(cancellationToken);
        var second = await fixture.CaptureTargetSecuritySnapshotAsync(cancellationToken);

        Assert.Equal(reference, first);
        Assert.Equal(first, second);
        Assert.Equal(ExpectedWebFacts, await ReadWebFactsAsync(cancellationToken));
        await AssertWritesDeniedAsync(cancellationToken);
    }

    [Fact]
    public async Task RerunRevokesExcessPrivilegesAndNeverAllowsHistoryDml()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(LegacySchemaVariant.Absent, cancellationToken);
        await fixture.MigrateAsync(cancellationToken);
        var expected = await fixture.CaptureTargetSecuritySnapshotAsync(cancellationToken);

        await fixture.ExecuteTargetAdminAsync(
            """
            GRANT ALL ON SCHEMA grimoire_platform TO target_web;
            GRANT ALL ON ALL TABLES IN SCHEMA grimoire_platform TO target_web;
            GRANT ALL ON SCHEMA grimoire_identity TO target_web;
            GRANT ALL ON ALL TABLES IN SCHEMA grimoire_identity TO target_web;
            GRANT ALL ON TABLE public.users, public.external_identities TO target_web;
            """,
            cancellationToken);
        Assert.NotEqual(expected, await fixture.CaptureTargetSecuritySnapshotAsync(cancellationToken));

        await fixture.MigrateAsync(cancellationToken);

        Assert.Equal(expected, await fixture.CaptureTargetSecuritySnapshotAsync(cancellationToken));
        await AssertWritesDeniedAsync(cancellationToken);
    }

    [Fact]
    public async Task GrantWorksWhenAnInitScriptPreCreatedTheSchemaForTheMigrator()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(LegacySchemaVariant.Absent, cancellationToken);
        await fixture.ExecuteTargetAdminAsync(
            "CREATE SCHEMA grimoire_platform AUTHORIZATION target_migrator;",
            cancellationToken);

        await fixture.MigrateAsync(cancellationToken);

        Assert.Equal(ExpectedWebFacts, await ReadWebFactsAsync(cancellationToken));
    }

    [Fact]
    public async Task UnsetWebRoleFailsWithAConfigurationErrorBeforeAnyStep()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(LegacySchemaVariant.Absent, cancellationToken);
        var settings = fixture.TargetSettings();
        settings["Target:Platform:WebRole"] = null;

        var exception = await Assert.ThrowsAsync<MissingWebRoleException>(() =>
            TargetServices.MigrateAsync(settings, cancellationToken));

        Assert.Contains("Target:Platform:WebRole", exception.Message, StringComparison.Ordinal);
        Assert.False(await PlatformSchemaExistsAsync(cancellationToken));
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

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            MigrateWithWebRoleAsync(webRole, cancellationToken));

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

    [Fact]
    public async Task MissingWebRoleFailsWithoutPartialGrants()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(LegacySchemaVariant.Absent, cancellationToken);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            MigrateWithWebRoleAsync("target_web_missing", cancellationToken));

        Assert.Contains("does not exist", exception.Message, StringComparison.Ordinal);
        Assert.Contains("web.schema_usage=false", await ReadWebFactsAsync(cancellationToken));
        Assert.Equal(0, await CountWebAclEntriesAsync(cancellationToken));
    }

    [Theory]
    [InlineData("ALTER ROLE target_web SUPERUSER;", "it is a superuser")]
    [InlineData("ALTER ROLE target_web BYPASSRLS;", "it bypasses row-level security")]
    [InlineData("GRANT target_migrator TO target_web;", "it is a member of the migration role")]
    public async Task UnsafeWebRoleAttributesRollBackEveryGrant(string setupSql, string violation)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(LegacySchemaVariant.Absent, cancellationToken);
        await fixture.ExecuteTargetAdminAsync(setupSql, cancellationToken);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            fixture.MigrateAsync(cancellationToken));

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

        // Create the platform schema without granting the web role anything.
        await fixture.ApplyPlatformMigrationsDirectlyAsync(cancellationToken);
        await fixture.ExecuteTargetAdminAsync(setupSql, cancellationToken);

        try
        {
            var exception = await Assert.ThrowsAnyAsync<Exception>(() =>
                fixture.MigrateAsync(cancellationToken));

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
            await DropSchemaCreatorsAsync(cancellationToken);
        }
    }

    /// <summary>
    /// Each forbidden privilege reached some other way than the web role's own grants
    /// (through PUBLIC, which <c>migrate</c> never revokes) fails the post-grant check
    /// and leaves the previous grants in place.
    /// </summary>
    [Theory]
    [InlineData("GRANT CREATE ON SCHEMA public TO PUBLIC;", "it can create objects in the public schema")]
    [InlineData("GRANT CREATE ON SCHEMA grimoire_identity TO PUBLIC;", "it can create objects in the identity schema")]
    [InlineData("GRANT DELETE ON TABLE public.users TO PUBLIC;", "it can delete users")]
    [InlineData("GRANT TRUNCATE ON TABLE public.users TO PUBLIC;", "it can delete users")]
    [InlineData("GRANT INSERT ON TABLE grimoire_platform.target_database_marker TO PUBLIC;", "it can write the target-database marker")]
    [InlineData("GRANT UPDATE ON TABLE grimoire_platform.data_protection_keys TO PUBLIC;", "it can update or delete Data Protection keys")]
    [InlineData("GRANT DELETE ON TABLE grimoire_platform.data_protection_keys TO PUBLIC;", "it can update or delete Data Protection keys")]
    [InlineData("GRANT INSERT ON TABLE grimoire_platform.__ef_migrations_history TO PUBLIC;", "it can write the migration history")]
    [InlineData("GRANT INSERT ON TABLE grimoire_identity.__ef_migrations_history TO PUBLIC;", "it can write credentials, the client or scope store, or the identity migration history")]
    [InlineData("GRANT UPDATE ON TABLE grimoire_identity.credentials TO PUBLIC;", "it can write credentials, the client or scope store, or the identity migration history")]
    [InlineData("GRANT INSERT ON TABLE grimoire_identity.openiddict_applications TO PUBLIC;", "it can write credentials, the client or scope store, or the identity migration history")]
    [InlineData("GRANT DELETE ON TABLE grimoire_identity.openiddict_scopes TO PUBLIC;", "it can write credentials, the client or scope store, or the identity migration history")]
    [InlineData("CREATE TABLE public.stray (id integer); GRANT SELECT (id) ON public.stray TO PUBLIC;", "it holds a privilege on an unadopted public table")]
    [InlineData("CREATE TABLE public.stray (id integer); GRANT SELECT ON public.stray TO PUBLIC;", "it holds a privilege on an unadopted public table")]
    public async Task EachForbiddenWebPrivilegeTripsTheFactCheck(string setupSql, string violation)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(LegacySchemaVariant.Absent, cancellationToken);
        await fixture.MigrateAsync(cancellationToken);
        await fixture.ExecuteTargetAdminAsync(setupSql, cancellationToken);
        var beforeRerun = await fixture.CaptureTargetSecuritySnapshotAsync(cancellationToken);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            fixture.MigrateAsync(cancellationToken));

        Assert.Contains(violation, exception.Message, StringComparison.Ordinal);
        Assert.Equal(beforeRerun, await fixture.CaptureTargetSecuritySnapshotAsync(cancellationToken));
    }

    /// <summary>
    /// With every object present and nothing granted, each required-privilege fact
    /// reports its own violation.
    /// </summary>
    [Fact]
    public async Task EachMissingRequiredPrivilegeTripsTheFactCheck()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(LegacySchemaVariant.Absent, cancellationToken);
        await fixture.ApplyTargetMigrationsDirectlyAsync(cancellationToken);
        await fixture.ExecuteTargetAdminAsync("REVOKE ALL ON SCHEMA public FROM PUBLIC;", cancellationToken);
        await using var services = TargetServices.Create(TargetRuntimeMode.Migrate, fixture.TargetSettings());
        var runner = (PlatformMigrationRunner)services.GetRequiredService<IPlatformMigrationRunner>();
        await using var connection = new NpgsqlConnection(fixture.TargetMigratorConnectionString);
        await connection.OpenAsync(cancellationToken);

        var violations = await runner.FindViolationsAsync(
            connection,
            null,
            PostgreSqlFixture.TargetWeb,
            runner.Steps,
            cancellationToken);

        var required = PlatformMigrationRunner.PlatformFacts([])
            .Concat(runner.Steps.SelectMany(static step => step.PrivilegeFacts))
            .Where(static fact => fact.Violation.StartsWith("it lacks", StringComparison.Ordinal))
            .Select(static fact => fact.Violation)
            .Where(static violation => !violation.Contains("sequence an identity table", StringComparison.Ordinal))
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        Assert.True(required.Length >= 10, "Every required-privilege fact is listed.");
        Assert.All(required, fact => Assert.Contains(fact, violations));
    }

    [Fact]
    public async Task GrantIsLoggedWithItsEventAndTheRetiredSkipEventNeverAppears()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(LegacySchemaVariant.Absent, cancellationToken);
        using var logs = new TestLogCollectorProvider();

        await fixture.MigrateAsync(cancellationToken, logs: logs);

        var granted = Assert.Single(logs.Entries, static entry => entry.EventId.Id == 1202);
        Assert.Equal(LogLevel.Information, granted.Level);
        Assert.Equal(PostgreSqlFixture.TargetWeb, granted.Properties["webRole"]);
        Assert.True((double)granted.Properties["elapsedMs"]! > 0);
        Assert.DoesNotContain(logs.Entries, static entry => entry.EventId.Id == 1203);
        var stamped = Assert.Single(logs.Entries, static entry => entry.EventId.Id == 1208);
        Assert.Equal("created", stamped.Properties["outcome"]);
        var credentials = Assert.Single(logs.Entries, static entry => entry.EventId.Id == 1209);
        Assert.Equal(2, credentials.Properties["provisioned"]);
    }

    private Task MigrateWithWebRoleAsync(string webRole, CancellationToken cancellationToken)
    {
        var settings = fixture.TargetSettings();
        settings["Target:Platform:WebRole"] = webRole;
        return TargetServices.MigrateAsync(settings, cancellationToken);
    }

    private async Task<bool> PlatformSchemaExistsAsync(CancellationToken cancellationToken)
    {
        return await fixture.ScalarTargetAdminAsync<bool>(
            "SELECT EXISTS (SELECT 1 FROM pg_catalog.pg_namespace WHERE nspname = 'grimoire_platform');",
            cancellationToken);
    }

    private async Task<long> CountWebAclEntriesAsync(CancellationToken cancellationToken)
    {
        return await fixture.ScalarTargetAdminAsync<long>(
            """
            SELECT count(*)
            FROM (
                SELECT (aclexplode(namespace.nspacl)).grantee
                FROM pg_catalog.pg_namespace AS namespace
                WHERE namespace.nspname IN ('grimoire_platform', 'grimoire_identity', 'grimoire_operations', 'public')
                UNION ALL
                SELECT (aclexplode(relation.relacl)).grantee
                FROM pg_catalog.pg_class AS relation
                JOIN pg_catalog.pg_namespace AS namespace ON namespace.oid = relation.relnamespace
                WHERE namespace.nspname IN ('grimoire_platform', 'grimoire_identity', 'grimoire_operations', 'public')
            ) AS entry
            WHERE entry.grantee = 'target_web'::regrole;
            """,
            cancellationToken);
    }

    private async Task DropSchemaCreatorsAsync(CancellationToken cancellationToken)
    {
        await fixture.ExecuteTargetAdminAsync(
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

    private async Task<IReadOnlyList<string>> ReadWebFactsAsync(CancellationToken cancellationToken)
    {
        var facts = await fixture.ReadTargetOwnershipAndSecurityFactsAsync(cancellationToken);
        return [.. facts.Where(static fact => fact.StartsWith("web.", StringComparison.Ordinal))];
    }

    private async Task AssertWritesDeniedAsync(CancellationToken cancellationToken)
    {
        foreach (var sql in HistoryWriteDeniedSql)
        {
            await using var connection = new NpgsqlConnection(fixture.TargetWebConnectionString);
            await connection.OpenAsync(cancellationToken);
            await using var command = new NpgsqlCommand(sql, connection);
            var exception = await Assert.ThrowsAsync<PostgresException>(() =>
                command.ExecuteNonQueryAsync(cancellationToken));
            Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, exception.SqlState);
        }
    }
}
