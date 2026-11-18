using Grimoire.Server.Features.Operations.Internal.Persistence;
using Grimoire.Server.IntegrationTests.Persistence;
using Grimoire.Server.OperationsSpikeHost;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Quartz;

namespace Grimoire.Server.IntegrationTests.Operations;

/// <summary>
/// The spike's Schema check (design Decision 2) and the Operations grants and facts
/// (design Decision 3): the migration role applies the Quartz.NET 4.7.3 script in
/// <c>grimoire_operations</c>; the web role holds exactly <c>SELECT</c>, <c>INSERT</c>,
/// <c>UPDATE</c>, and <c>DELETE</c> on the job record and every <c>qrtz_</c> table and no
/// <c>CREATE</c> on the schema; and a web-role scheduler with
/// <c>SchemaProvisioning.Validate</c> starts on that schema and creates nothing.
/// </summary>
[Collection(PersistencePostgreSqlTestGroup.Name)]
public sealed class OperationsSchemaPostgreSqlTests(PostgreSqlFixture fixture)
{
    private const string AllPrivileges = "SELECT,INSERT,UPDATE,DELETE,TRUNCATE,REFERENCES,TRIGGER";

    private static readonly string[] WebTables =
    [
        OperationsDbContext.JobsTable,
        .. OperationsDbContext.QuartzTables.Select(static table => $"{OperationsDbContext.QuartzTableNamePrefix}{table}")
    ];

    [Fact]
    public async Task MigrateCreatesEveryQuartzTableOwnedByTheMigrationRole()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await OperationsSpikeDatabase.ResetAndMigrateAsync(fixture, cancellationToken);

        var tables = await OperationsSpikeDatabase.ReadLinesAsync(
            fixture.TargetAdminConnectionString,
            """
            SELECT relation.relname || '|' || pg_catalog.pg_get_userbyid(relation.relowner)
            FROM pg_catalog.pg_class AS relation
            JOIN pg_catalog.pg_namespace AS namespace ON namespace.oid = relation.relnamespace
            WHERE namespace.nspname = 'grimoire_operations' AND relation.relkind = 'r'
            ORDER BY relation.relname
            """,
            cancellationToken);

        string[] expected =
        [
            .. WebTables.Append(OperationsDbContext.MigrationsHistoryTableName)
                .Order(StringComparer.Ordinal)
                .Select(static table => $"{table}|{PostgreSqlFixture.TargetMigrator}")
        ];
        Assert.Equal(expected, tables);
        Assert.Equal(
            PostgreSqlFixture.TargetMigrator,
            await OperationsSpikeDatabase.ScalarAsync<string>(
                fixture.TargetAdminConnectionString,
                "SELECT pg_catalog.pg_get_userbyid(nspowner)::text FROM pg_catalog.pg_namespace WHERE nspname = 'grimoire_operations'",
                cancellationToken));
        Assert.False(await OperationsSpikeDatabase.ScalarAsync<bool>(
            fixture.TargetAdminConnectionString,
            "SELECT rolsuper FROM pg_catalog.pg_roles WHERE rolname = 'target_migrator'",
            cancellationToken));
        Assert.Equal(
            ["20261118220913_InitialOperations", "20261118220943_QuartzStore"],
            await OperationsSpikeDatabase.ReadLinesAsync(
                fixture.TargetAdminConnectionString,
                "SELECT \"MigrationId\" FROM grimoire_operations.__ef_migrations_history ORDER BY 1",
                cancellationToken));
    }

    [Fact]
    public async Task WebRoleHoldsExactlyDmlOnTheJobRecordAndEveryQuartzTable()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await OperationsSpikeDatabase.ResetAndMigrateAsync(fixture, cancellationToken);

        foreach (var table in WebTables)
        {
            Assert.Equal(
                $"{table}|SELECT=true,INSERT=true,UPDATE=true,DELETE=true,TRUNCATE=false,REFERENCES=false,TRIGGER=false",
                await EffectivePrivilegesAsync(table, cancellationToken));
        }

        Assert.Equal(
            $"{OperationsDbContext.MigrationsHistoryTableName}|SELECT=true,INSERT=false,UPDATE=false,DELETE=false,TRUNCATE=false,REFERENCES=false,TRIGGER=false",
            await EffectivePrivilegesAsync(OperationsDbContext.MigrationsHistoryTableName, cancellationToken));

        // The granted privileges themselves, as information_schema reports them.
        var grants = await OperationsSpikeDatabase.ReadLinesAsync(
            fixture.TargetAdminConnectionString,
            """
            SELECT table_name || '|' || string_agg(privilege_type, ',' ORDER BY privilege_type)
            FROM information_schema.role_table_grants
            WHERE grantee = 'target_web' AND table_schema = 'grimoire_operations'
            GROUP BY table_name
            ORDER BY table_name
            """,
            cancellationToken);
        Assert.Equal(
            [
                .. WebTables.Select(static table => $"{table}|DELETE,INSERT,SELECT,UPDATE")
                    .Append($"{OperationsDbContext.MigrationsHistoryTableName}|SELECT")
                    .Order(StringComparer.Ordinal)
            ],
            grants);

        Assert.Equal(
            "usage=true,create=false,sequence_usage=true",
            await OperationsSpikeDatabase.ScalarAsync<string>(
                fixture.TargetAdminConnectionString,
                """
                SELECT 'usage=' || has_schema_privilege('target_web', 'grimoire_operations', 'USAGE')
                    || ',create=' || has_schema_privilege('target_web', 'grimoire_operations', 'CREATE')
                    || ',sequence_usage=' || has_sequence_privilege(
                        'target_web',
                        pg_catalog.pg_get_serial_sequence('grimoire_operations.jobs', 'id'),
                        'USAGE')
                """,
                cancellationToken));

        // And PostgreSQL itself refuses what the facts forbid.
        foreach (var sql in new[]
                 {
                     "TRUNCATE grimoire_operations.qrtz_locks",
                     "CREATE TABLE grimoire_operations.web_owned (id integer)",
                     "INSERT INTO grimoire_operations.__ef_migrations_history VALUES ('x', 'y')"
                 })
        {
            var exception = await Assert.ThrowsAsync<PostgresException>(() =>
                OperationsSpikeDatabase.ScalarAsync<object>(fixture.TargetWebConnectionString, sql, cancellationToken));
            Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, exception.SqlState);
        }

        // The identity column needs nothing beyond the grants: web inserts a job row.
        Assert.True(await OperationsSpikeDatabase.InsertJobAsync(
            fixture.TargetWebConnectionString,
            "spike.schema",
            cancellationToken) > 0);
    }

    [Fact]
    public async Task WebRoleSchedulerValidatesTheMigratedSchemaAndStartsWithoutCreatingAnything()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await OperationsSpikeDatabase.ResetAndMigrateAsync(fixture, cancellationToken);
        var before = await SchemaObjectsAsync(cancellationToken);

        await using var factory = SpikeSchedulers.Build(fixture.TargetWebConnectionString, "web-validate", new SpikeProbe());
        var scheduler = await factory.GetScheduler(cancellationToken);
        await scheduler.Start(cancellationToken);

        Assert.Equal(SchedulerStatus.Running, scheduler.Status);
        Assert.Equal("grimoire", scheduler.SchedulerName);
        Assert.Equal(1, await OperationsSpikeDatabase.ScalarAsync<long>(
            fixture.TargetAdminConnectionString,
            "SELECT count(*) FROM grimoire_operations.qrtz_scheduler_state WHERE sched_name = 'grimoire' AND instance_name = 'web-validate'",
            cancellationToken));

        await scheduler.Shutdown(true, cancellationToken);
        Assert.Equal(before, await SchemaObjectsAsync(cancellationToken));
    }

    /// <summary>
    /// EF always sends <c>max_attempts</c>: the entity default 5 and an explicit value are
    /// stored as given, an explicit 0 reaches <c>ck_jobs_max_attempts</c> instead of
    /// becoming the database default, and a raw insert that omits the column gets 5.
    /// </summary>
    [Fact]
    public async Task MaxAttemptsIsAlwaysSentAndMustBeAtLeastOne()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await OperationsSpikeDatabase.ResetAndMigrateAsync(fixture, cancellationToken);

        long defaultedId;
        long threeId;
        await using (var context = OperationsSpikeDatabase.CreateContext(fixture.TargetWebConnectionString))
        {
            var defaulted = OperationsSpikeDatabase.NewJob("spike.max-default");
            var three = OperationsSpikeDatabase.NewJob("spike.max-three");
            three.MaxAttempts = 3;
            context.Jobs.AddRange(defaulted, three);
            await context.SaveChangesAsync(cancellationToken);
            defaultedId = defaulted.Id;
            threeId = three.Id;
        }

        var rawId = await OperationsSpikeDatabase.InsertJobAsync(
            fixture.TargetWebConnectionString, "spike.max-raw", cancellationToken);
        Assert.Equal(5, await MaxAttemptsAsync(defaultedId, cancellationToken));
        Assert.Equal(3, await MaxAttemptsAsync(threeId, cancellationToken));
        Assert.Equal(5, await MaxAttemptsAsync(rawId, cancellationToken));

        await using var zeroContext = OperationsSpikeDatabase.CreateContext(fixture.TargetWebConnectionString);
        var zero = OperationsSpikeDatabase.NewJob("spike.max-zero");
        zero.MaxAttempts = 0;
        zeroContext.Jobs.Add(zero);
        var exception = await Assert.ThrowsAsync<DbUpdateException>(() => zeroContext.SaveChangesAsync(cancellationToken));
        var postgres = Assert.IsType<PostgresException>(exception.InnerException);
        Assert.Equal(PostgresErrorCodes.CheckViolation, postgres.SqlState);
        Assert.Equal("ck_jobs_max_attempts", postgres.ConstraintName);
        Assert.Equal(0, await OperationsSpikeDatabase.ScalarAsync<long>(
            fixture.TargetAdminConnectionString,
            "SELECT count(*) FROM grimoire_operations.jobs WHERE kind = 'spike.max-zero'",
            cancellationToken));
    }

    private Task<int> MaxAttemptsAsync(long jobId, CancellationToken cancellationToken)
    {
        return OperationsSpikeDatabase.ScalarAsync<int>(
            fixture.TargetAdminConnectionString,
            "SELECT max_attempts FROM grimoire_operations.jobs WHERE id = @id",
            cancellationToken,
            ("id", jobId));
    }

    /// <summary>
    /// A missing core table refuses startup and is not created. Quartz validates its core
    /// tables only; <c>qrtz_execution_history</c>, <c>qrtz_misfire_history</c>, and
    /// <c>qrtz_job_status</c> are validated only when the store keeps execution history.
    /// </summary>
    [Fact]
    public async Task ValidateRefusesAMissingQuartzTableInsteadOfCreatingIt()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await OperationsSpikeDatabase.ResetAndMigrateAsync(fixture, cancellationToken);
        await fixture.ExecuteTargetAdminAsync("DROP TABLE grimoire_operations.qrtz_locks;", cancellationToken);

        await using var factory = SpikeSchedulers.Build(fixture.TargetWebConnectionString, "web-refused", new SpikeProbe());
        var exception = await Record.ExceptionAsync(async () =>
        {
            var scheduler = await factory.GetScheduler(cancellationToken);
            await scheduler.Start(cancellationToken);
        });

        Assert.NotNull(exception);
        Assert.Contains("locks", exception.ToString(), StringComparison.OrdinalIgnoreCase);
        Assert.False(await OperationsSpikeDatabase.ScalarAsync<bool>(
            fixture.TargetAdminConnectionString,
            "SELECT to_regclass('grimoire_operations.qrtz_locks') IS NOT NULL",
            cancellationToken));
    }

    /// <summary>
    /// Each forbidden privilege reached through PUBLIC, which <c>migrate</c> never revokes,
    /// fails the post-grant check and rolls the rerun's grants back.
    /// </summary>
    [Theory]
    [InlineData("GRANT TRUNCATE ON TABLE grimoire_operations.qrtz_triggers TO PUBLIC;", "it can truncate, reference, or add a trigger to the job record or a Quartz table")]
    [InlineData("GRANT REFERENCES ON TABLE grimoire_operations.jobs TO PUBLIC;", "it can truncate, reference, or add a trigger to the job record or a Quartz table")]
    [InlineData("GRANT REFERENCES (id) ON TABLE grimoire_operations.jobs TO PUBLIC;", "it can truncate, reference, or add a trigger to the job record or a Quartz table")]
    [InlineData("GRANT TRIGGER ON TABLE grimoire_operations.qrtz_locks TO PUBLIC;", "it can truncate, reference, or add a trigger to the job record or a Quartz table")]
    [InlineData("GRANT TRUNCATE ON TABLE grimoire_operations.jobs TO PUBLIC;", "it can truncate, reference, or add a trigger to the job record or a Quartz table")]
    [InlineData("GRANT CREATE ON SCHEMA grimoire_operations TO PUBLIC;", "it can create objects in the operations schema")]
    [InlineData("GRANT INSERT ON TABLE grimoire_operations.__ef_migrations_history TO PUBLIC;", "it can write the operations migration history")]
    [InlineData("CREATE TYPE grimoire_operations.web_owned_row AS (id integer); ALTER TYPE grimoire_operations.web_owned_row OWNER TO target_web;", "it owns the operations schema or an object in it")]
    public async Task EachForbiddenOperationsPrivilegeTripsTheFactCheck(string setupSql, string violation)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await OperationsSpikeDatabase.ResetAndMigrateAsync(fixture, cancellationToken);
        await fixture.ExecuteTargetAdminAsync(setupSql, cancellationToken);
        var beforeRerun = await fixture.CaptureTargetSecuritySnapshotAsync(cancellationToken);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            fixture.MigrateAsync(cancellationToken));

        Assert.Contains(violation, exception.Message, StringComparison.Ordinal);
        Assert.Equal(beforeRerun, await fixture.CaptureTargetSecuritySnapshotAsync(cancellationToken));
    }

    /// <summary>
    /// Decision 3, Extensions: the migration role, a non-superuser database owner with
    /// <c>public</c> closed to PUBLIC as the Compose init script leaves it, installs the
    /// trusted <c>pg_trgm</c> and <c>fuzzystrmatch</c> extensions in <c>public</c>.
    /// </summary>
    [Fact]
    public async Task MigrationRoleInstallsTheTrustedCatalogExtensionsInPublic()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(LegacySchemaVariant.Absent, cancellationToken);
        await fixture.ExecuteTargetAdminAsync("REVOKE ALL ON SCHEMA public FROM PUBLIC;", cancellationToken);

        await using (var connection = new NpgsqlConnection(fixture.TargetMigratorConnectionString))
        {
            await connection.OpenAsync(cancellationToken);
            Assert.False(await OperationsSpikeDatabase.ScalarAsync<bool>(
                connection,
                null,
                "SELECT rolsuper FROM pg_catalog.pg_roles WHERE rolname = current_user",
                cancellationToken));
            await using var command = new NpgsqlCommand(
                """
                CREATE EXTENSION IF NOT EXISTS pg_trgm WITH SCHEMA public;
                CREATE EXTENSION IF NOT EXISTS fuzzystrmatch WITH SCHEMA public;
                """,
                connection);
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        Assert.Equal(
            ["fuzzystrmatch|public|target_migrator", "pg_trgm|public|target_migrator"],
            await OperationsSpikeDatabase.ReadLinesAsync(
                fixture.TargetAdminConnectionString,
                """
                SELECT extension.extname || '|' || namespace.nspname || '|' || pg_catalog.pg_get_userbyid(extension.extowner)
                FROM pg_catalog.pg_extension AS extension
                JOIN pg_catalog.pg_namespace AS namespace ON namespace.oid = extension.extnamespace
                WHERE extension.extname IN ('pg_trgm', 'fuzzystrmatch')
                ORDER BY extension.extname
                """,
                cancellationToken));
        Assert.Equal(
            "1|1",
            await OperationsSpikeDatabase.ScalarAsync<string>(
                fixture.TargetMigratorConnectionString,
                "SELECT public.similarity('grimoire', 'grimoire')::text || '|' || public.levenshtein('grimoire', 'grimoir')::text",
                cancellationToken));
    }

    private async Task<string> EffectivePrivilegesAsync(string table, CancellationToken cancellationToken)
    {
        return await OperationsSpikeDatabase.ScalarAsync<string>(
            fixture.TargetAdminConnectionString,
            $"""
            SELECT @table || '|' || string_agg(
                privilege || '=' || has_table_privilege('target_web', 'grimoire_operations.' || @table, privilege),
                ',' ORDER BY ordinal)
            FROM unnest(string_to_array('{AllPrivileges}', ',')) WITH ORDINALITY AS item(privilege, ordinal)
            """,
            cancellationToken,
            ("table", table));
    }

    private Task<List<string>> SchemaObjectsAsync(CancellationToken cancellationToken)
    {
        return OperationsSpikeDatabase.ReadLinesAsync(
            fixture.TargetAdminConnectionString,
            """
            SELECT relation.relname || '|' || relation.relkind::text
            FROM pg_catalog.pg_class AS relation
            JOIN pg_catalog.pg_namespace AS namespace ON namespace.oid = relation.relnamespace
            WHERE namespace.nspname = 'grimoire_operations'
            ORDER BY 1
            """,
            cancellationToken);
    }
}
