using System.Security.Cryptography;
using System.Text;
using DotNet.Testcontainers.Builders;
using Grimoire.Server.Features.Accounts.Internal.Persistence;
using Grimoire.Server.Infrastructure.Persistence;
using Grimoire.Server.Infrastructure.Persistence.LegacyIdentity;
using Grimoire.Server.Infrastructure.Persistence.TargetDatabase;
using Grimoire.Server.IntegrationTests.Diagnostics;
using Grimoire.Server.IntegrationTests.LegacyIdentity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Npgsql;
using NpgsqlTypes;
using Testcontainers.PostgreSql;

namespace Grimoire.Server.IntegrationTests.Persistence;

public sealed class PostgreSqlFixture : IAsyncLifetime
{
    public const string TargetDatabase = "grimoire_target_test";
    public const string RestoredTargetDatabase = "grimoire_target_restored";
    public const string LegacyDatabase = "grimoire_legacy_fixture";
    public const string TargetMigrator = "target_migrator";
    public const string TargetWeb = "target_web";
    public const string LegacyOwner = "legacy_owner";
    public const string LegacyReader = "legacy_reader";
    public const string AlternateLegacyReader = "legacy_reader_alternate";

    private const string AdminDatabase = "postgres";
    private const string AdminUsername = "postgres";
    private const string AdminPassword = "postgres-test-password";
    private const string TargetMigratorPassword = "target-migrator-test-password";
    private const string TargetWebPassword = "target-web-test-password";
    private const string ReaderPassword = "legacy-reader-test-password";
    private const string AlternateReaderPassword = "legacy-reader-alternate-test-password";

    private readonly SemaphoreSlim _resetGate = new(1, 1);
    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder("postgres:16.14-alpine")
        .WithDatabase(AdminDatabase)
        .WithUsername(AdminUsername)
        .WithPassword(AdminPassword)
        // autovacuum=off: an autovacuum worker on the target database can appear as a
        // hidden session and trip the adoption opt-in's no-other-sessions check.
        // pg_stat_statements: the cross-runtime SQL capture (Task 7.1) sees raw Npgsql
        // statements as well as EF ones. The extension itself lives in the postgres database.
        .WithCommand(
            "-c", "allow_system_table_mods=on",
            "-c", "autovacuum=off",
            "-c", "shared_preload_libraries=pg_stat_statements")
        .WithCleanUp(true)
        .Build();

    public string TargetAdminConnectionString => BuildConnectionString(
        TargetDatabase,
        AdminUsername,
        AdminPassword,
        readOnly: false);

    public string TargetMigratorConnectionString => BuildConnectionString(
        TargetDatabase,
        TargetMigrator,
        TargetMigratorPassword,
        readOnly: false);

    public string TargetWebConnectionString => BuildConnectionString(
        TargetDatabase,
        TargetWeb,
        TargetWebPassword,
        readOnly: false);

    public string LegacyAdminConnectionString => BuildConnectionString(
        LegacyDatabase,
        AdminUsername,
        AdminPassword,
        readOnly: false);

    public string LegacyReaderBaseConnectionString => BuildConnectionString(
        LegacyDatabase,
        LegacyReader,
        ReaderPassword,
        readOnly: false);

    public string LegacyReaderConnectionString => BuildConnectionString(
        LegacyDatabase,
        LegacyReader,
        ReaderPassword,
        readOnly: true);

    public string AlternateLegacyReaderBaseConnectionString => BuildConnectionString(
        LegacyDatabase,
        AlternateLegacyReader,
        AlternateReaderPassword,
        readOnly: false);

    private string ClusterAdminConnectionString => BuildConnectionString(
        AdminDatabase,
        AdminUsername,
        AdminPassword,
        readOnly: false);

    public async ValueTask InitializeAsync()
    {
        await _container.StartAsync();
        await ResetAsync(LegacySchemaVariant.Ready);
    }

    public async ValueTask DisposeAsync()
    {
        _resetGate.Dispose();
        await _container.DisposeAsync();
    }

    public async Task ResetAsync(
        LegacySchemaVariant variant,
        CancellationToken cancellationToken = default)
    {
        await _resetGate.WaitAsync(cancellationToken);
        try
        {
            await RecreateDatabasesAndRolesAsync(cancellationToken);
            await CreateLegacyFixtureAsync(variant, cancellationToken);
        }
        finally
        {
            _resetGate.Release();
        }
    }

    public async Task<LegacyInvariantSnapshot> CaptureLegacyInvariantSnapshotAsync(
        CancellationToken cancellationToken = default)
    {
        await using var connection = new NpgsqlConnection(LegacyAdminConnectionString);
        await connection.OpenAsync(cancellationToken);

        var rows = await ReadCanonicalLinesAsync(connection, RowSnapshotSql, cancellationToken);
        var schema = await ReadCanonicalLinesAsync(connection, SchemaSnapshotSql, cancellationToken);
        var roles = await ReadCanonicalLinesAsync(connection, RoleSnapshotSql, cancellationToken);
        var grants = await ReadCanonicalLinesAsync(connection, GrantSnapshotSql, cancellationToken);
        var privileges = await ReadCanonicalLinesAsync(
            connection,
            EffectivePrivilegeSnapshotSql,
            cancellationToken);

        return new LegacyInvariantSnapshot(
            DigestTableRows(rows, "catalog_imports"),
            DigestTableRows(rows, "catalog_oracle_cards"),
            DigestTableRows(rows, "catalog_prints"),
            DigestTableRows(rows, "schema_migrations"),
            DigestTableRows(rows, "fixture_sentinel"),
            HashLines(schema),
            HashLines(roles),
            HashLines(grants),
            HashLines(privileges));
    }

    public async Task<IReadOnlyList<string>> ReadLegacySecurityFactsAsync(
        CancellationToken cancellationToken = default)
    {
        await using var connection = new NpgsqlConnection(LegacyAdminConnectionString);
        await connection.OpenAsync(cancellationToken);
        return await ReadCanonicalLinesAsync(connection, SecurityFactsSql, cancellationToken);
    }

    public async Task<string> CaptureTargetPrincipalSnapshotAsync(
        CancellationToken cancellationToken = default)
    {
        await using var connection = new NpgsqlConnection(TargetAdminConnectionString);
        await connection.OpenAsync(cancellationToken);
        return HashLines(await ReadCanonicalLinesAsync(
            connection,
            TargetPrincipalSnapshotSql,
            cancellationToken));
    }

    public async Task<TargetSecuritySnapshot> CaptureTargetSecuritySnapshotAsync(
        CancellationToken cancellationToken = default)
    {
        await using var connection = new NpgsqlConnection(TargetAdminConnectionString);
        await connection.OpenAsync(cancellationToken);
        var principals = await ReadCanonicalLinesAsync(
            connection,
            TargetPrincipalSnapshotSql,
            cancellationToken);
        var grants = await ReadCanonicalLinesAsync(
            connection,
            TargetGrantSnapshotSql,
            cancellationToken);
        var privileges = await ReadCanonicalLinesAsync(
            connection,
            TargetEffectivePrivilegeSnapshotSql,
            cancellationToken);
        return new TargetSecuritySnapshot(
            HashLines(principals),
            HashLines(grants),
            HashLines(privileges));
    }

    public async Task<IReadOnlyList<string>> ReadTargetOwnershipAndSecurityFactsAsync(
        CancellationToken cancellationToken = default)
    {
        await using var connection = new NpgsqlConnection(TargetAdminConnectionString);
        await connection.OpenAsync(cancellationToken);
        return await ReadCanonicalLinesAsync(
            connection,
            TargetOwnershipAndSecurityFactsSql,
            cancellationToken);
    }

    public async Task SetLatestImportReadyAsync(
        bool ready,
        CancellationToken cancellationToken = default)
    {
        const string sql = """
            UPDATE public.catalog_imports
            SET set_count = @setCount
            WHERE id = '10000000-0000-0000-0000-000000000002';
            """;

        await using var connection = new NpgsqlConnection(LegacyAdminConnectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        command.Parameters.AddWithValue("setCount", NpgsqlDbType.Integer, ready ? 42 : 0);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    /// <summary>
    /// The hand-written reference for the web-role grants <c>migrate</c> applies
    /// (design Decision 4, step 7), for comparison with its privilege snapshot.
    /// </summary>
    public async Task GrantTargetWebPrivilegesAsync(
        CancellationToken cancellationToken = default)
    {
        const string sql = """
            GRANT USAGE ON SCHEMA grimoire_platform TO target_web;
            GRANT SELECT ON TABLE grimoire_platform.__ef_migrations_history TO target_web;
            GRANT SELECT ON TABLE grimoire_platform.target_database_marker TO target_web;
            GRANT SELECT, INSERT, UPDATE, DELETE
                ON TABLE grimoire_platform.legacy_catalog_verifications
                TO target_web;
            GRANT SELECT, INSERT ON TABLE grimoire_platform.data_protection_keys TO target_web;
            GRANT USAGE, SELECT
                ON SEQUENCE grimoire_platform.data_protection_keys_id_seq
                TO target_web;
            GRANT USAGE ON SCHEMA public TO target_web;
            GRANT SELECT, INSERT, UPDATE ON TABLE public.users TO target_web;
            GRANT SELECT, INSERT, UPDATE, DELETE ON TABLE public.external_identities TO target_web;
            GRANT USAGE ON SCHEMA grimoire_identity TO target_web;
            GRANT SELECT, INSERT, UPDATE, DELETE ON TABLE
                grimoire_identity.browser_sessions,
                grimoire_identity.one_time_tokens,
                grimoire_identity.openiddict_authorizations,
                grimoire_identity.openiddict_tokens
                TO target_web;
            GRANT SELECT ON TABLE
                grimoire_identity.credentials,
                grimoire_identity.openiddict_applications,
                grimoire_identity.openiddict_scopes,
                grimoire_identity.__ef_migrations_history
                TO target_web;
            """;

        await ExecuteTargetAdminAsync(sql, cancellationToken);
    }

    /// <summary>
    /// The settings every target mode reads, pointed at this fixture, plus the checked-in
    /// issuer and client manifest from the server's <c>appsettings.json</c>, so every
    /// <c>migrate</c> run reconciles the real manifest.
    /// </summary>
    public Dictionary<string, string?> TargetSettings(string? legacyCatalogConnectionString = null)
    {
        var settings = new Dictionary<string, string?>
        {
            ["ConnectionStrings:Platform"] = TargetWebConnectionString,
            ["ConnectionStrings:PlatformMigrations"] = TargetMigratorConnectionString,
            ["ConnectionStrings:LegacyCatalog"] = legacyCatalogConnectionString,
            ["Target:Platform:WebRole"] = TargetWeb
        };
        foreach (var (key, value) in CheckedInIdentitySettings.Value)
        {
            settings[key] = value;
        }

        return settings;
    }

    private static readonly Lazy<IReadOnlyList<KeyValuePair<string, string?>>> CheckedInIdentitySettings = new(static () =>
    {
        var configuration = new ConfigurationBuilder()
            .AddJsonFile(Path.Combine(Path.GetDirectoryName(typeof(Program).Assembly.Location)!, "appsettings.json"))
            .Build();
        return
        [
            new("Identity:Issuer", configuration["Identity:Issuer"]),
            .. configuration.GetSection("Identity:Clients").AsEnumerable()
                .Where(static entry => entry.Value is not null)
        ];
    });

    /// <summary>Runs the full <c>migrate</c>, including the marker, against the target.</summary>
    internal Task MigrateAsync(
        CancellationToken cancellationToken,
        TargetMigrationArguments? arguments = null,
        TestLogCollectorProvider? logs = null,
        string? legacyCatalogConnectionString = null)
    {
        return TargetServices.MigrateAsync(
            TargetSettings(legacyCatalogConnectionString),
            cancellationToken,
            arguments,
            logs);
    }

    /// <summary>Applies only the platform EF migrations, as the migration role.</summary>
    public async Task ApplyPlatformMigrationsDirectlyAsync(CancellationToken cancellationToken)
    {
        var options = new DbContextOptionsBuilder<PlatformDbContext>();
        PlatformDbContextOptions.Configure(options, TargetMigratorConnectionString);
        await using var context = new PlatformDbContext(options.Options);
        await context.Database.MigrateAsync(cancellationToken);
    }

    /// <summary>
    /// Builds every target object without <c>migrate</c>: the platform migrations, the
    /// adopted shape's create DDL, and the identity migrations, as the migration role,
    /// with no marker and no grant.
    /// </summary>
    public async Task ApplyTargetMigrationsDirectlyAsync(CancellationToken cancellationToken)
    {
        await ApplyPlatformMigrationsDirectlyAsync(cancellationToken);
        await using (var connection = new NpgsqlConnection(TargetMigratorConnectionString))
        {
            await connection.OpenAsync(cancellationToken);
            await ExecuteAsync(connection, LegacyIdentityShapeDdl.CreateSql, cancellationToken);
        }

        var options = new DbContextOptionsBuilder<AccountsDbContext>();
        AccountsDbContextOptions.Configure(options, TargetMigratorConnectionString);
        await using var context = new AccountsDbContext(options.Options);
        await context.Database.MigrateAsync(cancellationToken);
    }

    /// <summary>
    /// Makes the target database Phoenix-shaped: the Phoenix identity tables, ledger,
    /// and Boruta store with their sentinel rows, owned by the migration role as the
    /// canonical database's tables would be at cutover.
    /// </summary>
    public async Task CreatePhoenixIdentityAsync(CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(TargetAdminConnectionString);
        await connection.OpenAsync(cancellationToken);
        await ExecuteAsync(connection, "CREATE EXTENSION IF NOT EXISTS citext;", cancellationToken);
        await ExecuteAsync(connection, $"SET ROLE {TargetMigrator};", cancellationToken);
        await PhoenixIdentityDatabase.CreateAsync(connection, cancellationToken);
        await ExecuteAsync(connection, "RESET ROLE;", cancellationToken);
    }

    /// <summary>The target database's server identity, as the preflight prints it.</summary>
    public async Task<TargetDatabaseIdentity> ReadTargetIdentityAsync(CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(TargetAdminConnectionString);
        await connection.OpenAsync(cancellationToken);
        return await TargetDatabaseIdentity.TryReadAsync(connection, null, cancellationToken)
            ?? throw new InvalidOperationException("The target identity is unreadable.");
    }

    /// <summary>A full schema-and-data <c>pg_dump</c> of the target database.</summary>
    public Task<string> DumpTargetAsync(CancellationToken cancellationToken)
    {
        return DumpAsync(TargetDatabase, cancellationToken);
    }

    private async Task<string> DumpAsync(string database, CancellationToken cancellationToken)
    {
        // A fixed restrict key: pg_dump otherwise writes a random one into every dump,
        // so two dumps of an unchanged database would differ.
        var result = await _container.ExecAsync(
            ["pg_dump", "--username", AdminUsername, "--dbname", database, "--restrict-key", "grimoiretargettest"],
            cancellationToken);
        if (result.ExitCode != 0)
        {
            throw new InvalidOperationException("pg_dump failed: " + result.Stderr);
        }

        return result.Stdout;
    }

    /// <summary>
    /// Connects a logical-replication walsender, a non-client backend, to the target
    /// database as the migration role (temporarily granted <c>REPLICATION</c>, over the
    /// container's local socket), so the role can see its backend type. Disposing the
    /// result terminates it and takes the attribute back.
    /// </summary>
    public async Task<IAsyncDisposable> ConnectTargetWalSenderAsync(CancellationToken cancellationToken)
    {
        await ExecuteClusterCommandAsync($"ALTER ROLE {TargetMigrator} REPLICATION;", cancellationToken);
        var session = _container.ExecAsync(
            [
                "psql", "--no-psqlrc", "--username", TargetMigrator,
                "--dbname", $"dbname={TargetDatabase} replication=database application_name=target_walsender_test",
                "--command", "SELECT pg_sleep(120)"
            ],
            CancellationToken.None);
        var walSender = new TargetWalSender(this, session);

        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(TimeSpan.FromSeconds(20));
        try
        {
            while (await ScalarTargetAdminAsync<long>(TargetWalSender.CountSql, limit.Token) == 0)
            {
                if (session.IsCompleted)
                {
                    var result = await session;
                    throw new InvalidOperationException("The walsender session ended early: " + result.Stderr);
                }

                await Task.Delay(TimeSpan.FromMilliseconds(100), limit.Token);
            }
        }
        catch
        {
            await walSender.DisposeAsync();
            throw;
        }

        return walSender;
    }

    private sealed class TargetWalSender(PostgreSqlFixture fixture, Task session) : IAsyncDisposable
    {
        public const string CountSql = $"""
            SELECT count(*) FROM pg_catalog.pg_stat_activity
            WHERE datname = '{TargetDatabase}' AND backend_type = 'walsender'
              AND application_name = 'target_walsender_test'
            """;

        public async ValueTask DisposeAsync()
        {
            await fixture.ExecuteClusterCommandAsync(
                """
                SELECT pg_catalog.pg_terminate_backend(pid) FROM pg_catalog.pg_stat_activity
                WHERE application_name = 'target_walsender_test';
                """,
                CancellationToken.None);
            try
            {
                await session.WaitAsync(TimeSpan.FromSeconds(20));
            }
            finally
            {
                await fixture.ExecuteClusterCommandAsync(
                    $"ALTER ROLE {TargetMigrator} NOREPLICATION;",
                    CancellationToken.None);
            }
        }
    }

    public async Task ExecuteTargetAdminAsync(string sql, CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(TargetAdminConnectionString);
        await connection.OpenAsync(cancellationToken);
        await ExecuteAsync(connection, sql, cancellationToken);
    }

    public async Task<T> ScalarTargetAdminAsync<T>(string sql, CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(TargetAdminConnectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        return (T)(await command.ExecuteScalarAsync(cancellationToken))!;
    }

    /// <summary>
    /// Copies the target database to <see cref="RestoredTargetDatabase"/> with
    /// <c>CREATE DATABASE ... TEMPLATE</c>, as a restore under a new name would, and
    /// returns the settings that point every target connection at the copy.
    /// </summary>
    public async Task<Dictionary<string, string?>> RestoreTargetCopyAsync(CancellationToken cancellationToken)
    {
        await ExecuteClusterCommandAsync(
            $"DROP DATABASE IF EXISTS {RestoredTargetDatabase} WITH (FORCE);",
            cancellationToken);
        await ExecuteClusterCommandAsync(
            $"CREATE DATABASE {RestoredTargetDatabase} TEMPLATE {TargetDatabase} OWNER {TargetMigrator};",
            cancellationToken);
        await ExecuteClusterCommandAsync(
            $"GRANT CONNECT ON DATABASE {RestoredTargetDatabase} TO {TargetWeb};",
            cancellationToken);

        var settings = TargetSettings();
        settings["ConnectionStrings:Platform"] =
            BuildConnectionString(RestoredTargetDatabase, TargetWeb, TargetWebPassword, readOnly: false);
        settings["ConnectionStrings:PlatformMigrations"] =
            BuildConnectionString(RestoredTargetDatabase, TargetMigrator, TargetMigratorPassword, readOnly: false);
        return settings;
    }

    /// <summary>A full schema-and-data <c>pg_dump</c> of the restored copy.</summary>
    public Task<string> DumpRestoredTargetAsync(CancellationToken cancellationToken)
    {
        return DumpAsync(RestoredTargetDatabase, cancellationToken);
    }

    /// <summary>A target-database connection string for another login role.</summary>
    public string BuildTargetConnectionString(string username, string password)
    {
        return BuildConnectionString(TargetDatabase, username, password, readOnly: false);
    }

    public async Task<NpgsqlConnection> AcquireCatalogAccessExclusiveLockAsync(
        CancellationToken cancellationToken = default)
    {
        var connection = new NpgsqlConnection(LegacyAdminConnectionString);
        await connection.OpenAsync(cancellationToken);

        try
        {
            await using var command = new NpgsqlCommand(
                "BEGIN; LOCK TABLE public.catalog_oracle_cards IN ACCESS EXCLUSIVE MODE;",
                connection);
            await command.ExecuteNonQueryAsync(cancellationToken);
            return connection;
        }
        catch
        {
            await connection.DisposeAsync();
            throw;
        }
    }

    private async Task RecreateDatabasesAndRolesAsync(CancellationToken cancellationToken)
    {
        await ExecuteClusterCommandAsync(
            $"DROP DATABASE IF EXISTS {RestoredTargetDatabase} WITH (FORCE);",
            cancellationToken);
        await ExecuteClusterCommandAsync(
            $"DROP DATABASE IF EXISTS {TargetDatabase} WITH (FORCE);",
            cancellationToken);
        await ExecuteClusterCommandAsync(
            $"DROP DATABASE IF EXISTS {LegacyDatabase} WITH (FORCE);",
            cancellationToken);
        await ExecuteClusterCommandAsync(
            $"DROP ROLE IF EXISTS {AlternateLegacyReader};",
            cancellationToken);
        await ExecuteClusterCommandAsync($"DROP ROLE IF EXISTS {LegacyReader};", cancellationToken);
        await ExecuteClusterCommandAsync($"DROP ROLE IF EXISTS {LegacyOwner};", cancellationToken);
        await ExecuteClusterCommandAsync($"DROP ROLE IF EXISTS {TargetWeb};", cancellationToken);
        await ExecuteClusterCommandAsync($"DROP ROLE IF EXISTS {TargetMigrator};", cancellationToken);

        await ExecuteClusterCommandAsync(
            $"CREATE ROLE {TargetMigrator} LOGIN PASSWORD '{TargetMigratorPassword}' NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS;",
            cancellationToken);
        await ExecuteClusterCommandAsync(
            $"CREATE ROLE {TargetWeb} LOGIN PASSWORD '{TargetWebPassword}' NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS;",
            cancellationToken);

        await ExecuteClusterCommandAsync(
            $"CREATE ROLE {LegacyOwner} NOLOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS;",
            cancellationToken);
        await ExecuteClusterCommandAsync(
            $"CREATE ROLE {LegacyReader} LOGIN PASSWORD '{ReaderPassword}' NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS;",
            cancellationToken);
        await ExecuteClusterCommandAsync(
            $"CREATE ROLE {AlternateLegacyReader} LOGIN PASSWORD '{AlternateReaderPassword}' NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS;",
            cancellationToken);
        await ExecuteClusterCommandAsync(
            $"CREATE DATABASE {TargetDatabase} OWNER {TargetMigrator};",
            cancellationToken);
        await ExecuteClusterCommandAsync(
            $"CREATE DATABASE {LegacyDatabase} OWNER {LegacyOwner};",
            cancellationToken);
        await ExecuteClusterCommandAsync(
            $"REVOKE ALL ON DATABASE {TargetDatabase} FROM PUBLIC;",
            cancellationToken);
        await ExecuteClusterCommandAsync(
            $"GRANT CONNECT ON DATABASE {TargetDatabase} TO {TargetWeb};",
            cancellationToken);
        await ExecuteClusterCommandAsync(
            $"REVOKE ALL ON DATABASE {LegacyDatabase} FROM PUBLIC;",
            cancellationToken);
        await ExecuteClusterCommandAsync(
            $"GRANT CONNECT ON DATABASE {LegacyDatabase} TO {LegacyReader};",
            cancellationToken);
        await ExecuteClusterCommandAsync(
            $"GRANT CONNECT ON DATABASE {LegacyDatabase} TO {AlternateLegacyReader};",
            cancellationToken);
        await ExecuteClusterCommandAsync(
            $"ALTER ROLE {LegacyReader} IN DATABASE {LegacyDatabase} SET default_transaction_read_only = on;",
            cancellationToken);
        await ExecuteClusterCommandAsync(
            $"ALTER ROLE {AlternateLegacyReader} IN DATABASE {LegacyDatabase} SET default_transaction_read_only = on;",
            cancellationToken);
    }

    private async Task CreateLegacyFixtureAsync(
        LegacySchemaVariant variant,
        CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(LegacyAdminConnectionString);
        await connection.OpenAsync(cancellationToken);

        await ExecuteAsync(connection, $"SET ROLE {LegacyOwner};", cancellationToken);
        try
        {
            await ExecuteAsync(connection, BaseFixtureDdl, cancellationToken);

            if (variant is not LegacySchemaVariant.Absent)
            {
                await ExecuteAsync(connection, CatalogImportsDdl, cancellationToken);
            }

            if (variant is not (LegacySchemaVariant.Absent or LegacySchemaVariant.Partial))
            {
                var oracleNameType = variant is LegacySchemaVariant.TypeDrift
                    ? "text"
                    : "character varying(255)";
                var oracleDdl = OracleCardsDdl.Replace(
                    "__NAME_TYPE__",
                    oracleNameType,
                    StringComparison.Ordinal);
                await ExecuteAsync(connection, oracleDdl, cancellationToken);
                if (variant is LegacySchemaVariant.WrongPrincipalSchemaForeignKey)
                {
                    await ExecuteAsync(connection, WrongPrincipalSchemaDdl, cancellationToken);
                }

                var principalSchema = variant is LegacySchemaVariant.WrongPrincipalSchemaForeignKey
                    ? "legacy_shadow"
                    : "public";
                await ExecuteAsync(
                    connection,
                    CatalogPrintsDdl.Replace(
                        "__PRINCIPAL_SCHEMA__",
                        principalSchema,
                        StringComparison.Ordinal),
                    cancellationToken);

                var btreeIndexDdl = variant is LegacySchemaVariant.UniqueIndexDrift
                    ? "CREATE UNIQUE INDEX catalog_oracle_cards_game_provider_name_index ON public.catalog_oracle_cards (game, provider, name);"
                    : RequiredBtreeIndexesDdl;
                await ExecuteAsync(connection, btreeIndexDdl, cancellationToken);

                var searchIndexDdl = variant is LegacySchemaVariant.IndexDrift
                    ? "CREATE INDEX catalog_oracle_cards_search_text_trgm_index ON public.catalog_oracle_cards (search_text);"
                    : "CREATE INDEX catalog_oracle_cards_search_text_trgm_index ON public.catalog_oracle_cards USING gin (search_text gin_trgm_ops);";
                await ExecuteAsync(connection, searchIndexDdl, cancellationToken);
                if (variant is LegacySchemaVariant.WrongPrincipalSchemaForeignKey)
                {
                    await ExecuteAsync(connection, SeedWrongPrincipalSchemaSql, cancellationToken);
                }

                await SeedLegacyCatalogAsync(connection, variant, cancellationToken);
            }
        }
        finally
        {
            await ExecuteAsync(connection, "RESET ROLE;", cancellationToken);
        }

        if (variant is LegacySchemaVariant.UnusableIndex)
        {
            await ExecuteAsync(connection, MarkRequiredIndexUnusableSql, cancellationToken);
        }

        await ExecuteAsync(
            connection,
            "REVOKE CREATE ON SCHEMA public FROM PUBLIC; REVOKE ALL ON ALL TABLES IN SCHEMA public FROM PUBLIC;",
            cancellationToken);
        await ExecuteAsync(
            connection,
            $"GRANT USAGE ON SCHEMA public TO {LegacyReader};",
            cancellationToken);
        await ExecuteAsync(
            connection,
            $"GRANT USAGE ON SCHEMA public TO {AlternateLegacyReader};",
            cancellationToken);

        string[] readableTables = variant switch
        {
            LegacySchemaVariant.Absent => [],
            LegacySchemaVariant.Partial => ["catalog_imports"],
            _ => ["catalog_imports", "catalog_oracle_cards", "catalog_prints"]
        };

        foreach (var table in readableTables)
        {
            await ExecuteAsync(
                connection,
                $"GRANT SELECT ON TABLE public.{table} TO {LegacyReader};",
                cancellationToken);
            await ExecuteAsync(
                connection,
                $"GRANT SELECT ON TABLE public.{table} TO {AlternateLegacyReader};",
                cancellationToken);
        }
    }

    private static async Task SeedLegacyCatalogAsync(
        NpgsqlConnection connection,
        LegacySchemaVariant variant,
        CancellationToken cancellationToken)
    {
        var latestSetCount = variant is LegacySchemaVariant.NotReady ? 0 : 42;
        await using (var imports = new NpgsqlCommand(SeedImportsSql, connection))
        {
            imports.Parameters.AddWithValue("latestSetCount", NpgsqlDbType.Integer, latestSetCount);
            await imports.ExecuteNonQueryAsync(cancellationToken);
        }

        var cards = new List<SeedCard>
        {
            new(
                Guid.Parse("20000000-0000-0000-0000-000000000001"),
                "Alpha Card",
                ["Alpha Card"],
                "alpha card",
                Guid.Parse("30000000-0000-0000-0000-000000000001")),
            new(
                Guid.Parse("20000000-0000-0000-0000-000000000002"),
                variant is LegacySchemaVariant.UniqueIndexDrift
                    ? "Alpha Card Alternate"
                    : "Alpha Card",
                variant is LegacySchemaVariant.UniqueIndexDrift
                    ? ["Alpha Card Alternate"]
                    : ["Alpha Card"],
                variant is LegacySchemaVariant.UniqueIndexDrift
                    ? "alpha card alternate"
                    : "alpha card",
                null),
            new(
                Guid.Parse("20000000-0000-0000-0000-000000000003"),
                "Fire // Ice",
                ["Fire", "Ice"],
                "fire ice",
                null),
            new(
                Guid.Parse("20000000-0000-0000-0000-000000000004"),
                "Percent % Mage",
                ["Percent % Mage"],
                "percent % mage",
                null),
            new(
                Guid.Parse("20000000-0000-0000-0000-000000000005"),
                "Under_score Adept",
                ["Under_score Adept"],
                "under_score adept",
                null),
            new(
                Guid.Parse("20000000-0000-0000-0000-000000000006"),
                "Back\\slash Familiar",
                ["Back\\slash Familiar"],
                "back\\slash familiar",
                null),
            new(
                Guid.Parse("20000000-0000-0000-0000-000000000007"),
                "Mismatched Feature",
                ["Mismatched Feature"],
                "mismatched feature",
                Guid.Parse("30000000-0000-0000-0000-000000000001"))
        };

        for (var index = 1; index <= 22; index++)
        {
            cards.Add(new SeedCard(
                Guid.Parse($"40000000-0000-0000-0000-{index:D12}"),
                $"Paged Card {index:D2}",
                [$"Paged Card {index:D2}"],
                $"paged card {index:D2}",
                null));
        }

        foreach (var card in cards)
        {
            await using var command = new NpgsqlCommand(InsertCardSql, connection);
            command.Parameters.AddWithValue("id", NpgsqlDbType.Uuid, card.Id);
            command.Parameters.AddWithValue("name", NpgsqlDbType.Varchar, card.Name);
            command.Parameters.AddWithValue(
                "faceNames",
                NpgsqlDbType.Array | NpgsqlDbType.Varchar,
                card.FaceNames);
            command.Parameters.AddWithValue("searchText", NpgsqlDbType.Text, card.SearchText);
            command.Parameters.AddWithValue(
                "featuredPrintId",
                NpgsqlDbType.Uuid,
                card.FeaturedPrintId is null ? DBNull.Value : card.FeaturedPrintId.Value);
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        await ExecuteAsync(connection, SeedOtherSourceCardSql, cancellationToken);
        await ExecuteAsync(connection, SeedPrintsSql, cancellationToken);
    }

    private string BuildConnectionString(
        string database,
        string username,
        string password,
        bool readOnly)
    {
        var builder = new NpgsqlConnectionStringBuilder(_container.GetConnectionString())
        {
            Database = database,
            Username = username,
            Password = password,
            Pooling = false,
            ApplicationName = readOnly ? "grimoire-legacy-integration" : "grimoire-integration",
            IncludeErrorDetail = false,
            LogParameters = false
        };

        if (readOnly)
        {
            builder.Options = "-c default_transaction_read_only=on";
        }

        return builder.ConnectionString;
    }

    private async Task ExecuteClusterCommandAsync(
        string sql,
        CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(ClusterAdminConnectionString);
        await connection.OpenAsync(cancellationToken);
        await ExecuteAsync(connection, sql, cancellationToken);
    }

    private static async Task ExecuteAsync(
        NpgsqlConnection connection,
        string sql,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task<IReadOnlyList<string>> ReadCanonicalLinesAsync(
        NpgsqlConnection connection,
        string sql,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var lines = new List<string>();
        while (await reader.ReadAsync(cancellationToken))
        {
            lines.Add(reader.GetString(0));
        }

        lines.Sort(StringComparer.Ordinal);
        return lines;
    }

    private static string HashLines(IReadOnlyList<string> lines)
    {
        var canonical = string.Concat(lines.Select(static line => line + "\n"));
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)));
    }

    private static TableRowDigest DigestTableRows(
        IReadOnlyList<string> rows,
        string table)
    {
        var prefix = table + '|';
        var tableRows = rows
            .Where(row => row.StartsWith(prefix, StringComparison.Ordinal))
            .ToArray();
        return new TableRowDigest(tableRows.Length, HashLines(tableRows));
    }

    private sealed record SeedCard(
        Guid Id,
        string Name,
        string[] FaceNames,
        string SearchText,
        Guid? FeaturedPrintId);

    private const string BaseFixtureDdl = """
        ALTER SCHEMA public OWNER TO legacy_owner;
        CREATE EXTENSION pg_trgm;

        CREATE TABLE public.schema_migrations (
            version bigint PRIMARY KEY,
            inserted_at timestamp(0) without time zone NOT NULL
        );

        CREATE TABLE public.fixture_sentinel (
            id integer PRIMARY KEY,
            marker text NOT NULL
        );

        INSERT INTO public.schema_migrations (version, inserted_at)
        VALUES (20260326234500, TIMESTAMP '2026-03-26 23:45:00');

        INSERT INTO public.fixture_sentinel (id, marker)
        VALUES (1, 'must remain byte-for-byte stable');

        ALTER DEFAULT PRIVILEGES FOR ROLE legacy_owner IN SCHEMA public
            REVOKE ALL ON TABLES FROM PUBLIC;
        """;

    private const string CatalogImportsDdl = """
        CREATE TABLE public.catalog_imports (
            id uuid PRIMARY KEY,
            game character varying(255) NOT NULL,
            provider character varying(255) NOT NULL,
            dataset_type character varying(255) NOT NULL,
            status character varying(255) NOT NULL,
            set_count integer NULL,
            finished_at timestamp(0) without time zone NULL,
            inserted_at timestamp(0) without time zone NOT NULL
        );

        CREATE INDEX catalog_imports_game_provider_dataset_type_status_index
            ON public.catalog_imports (game, provider, dataset_type, status);
        """;

    private const string OracleCardsDdl = """
        CREATE TABLE public.catalog_oracle_cards (
            id uuid PRIMARY KEY,
            game character varying(255) NOT NULL,
            provider character varying(255) NOT NULL,
            name __NAME_TYPE__ NOT NULL,
            face_names character varying(255)[] NOT NULL,
            search_text text NOT NULL,
            featured_print_id uuid NULL
        );
        """;

    private const string CatalogPrintsDdl = """
        CREATE TABLE public.catalog_prints (
            id uuid PRIMARY KEY,
            oracle_card_id uuid NOT NULL,
            set_code character varying(255) NOT NULL,
            set_name character varying(255) NOT NULL,
            collector_number character varying(255) NOT NULL,
            released_at date NULL,
            image_uri character varying(255) NULL,
            scryfall_uri character varying(255) NULL,
            CONSTRAINT catalog_prints_oracle_card_id_fkey
                FOREIGN KEY (oracle_card_id)
                REFERENCES __PRINCIPAL_SCHEMA__.catalog_oracle_cards(id)
                ON DELETE CASCADE
        );
        """;

    private const string RequiredBtreeIndexesDdl = """
        CREATE INDEX catalog_oracle_cards_game_provider_name_index
            ON public.catalog_oracle_cards (game, provider, name);
        """;

    private const string WrongPrincipalSchemaDdl = """
        CREATE SCHEMA legacy_shadow AUTHORIZATION legacy_owner;
        CREATE TABLE legacy_shadow.catalog_oracle_cards (
            id uuid PRIMARY KEY
        );
        """;

    private const string SeedWrongPrincipalSchemaSql = """
        INSERT INTO legacy_shadow.catalog_oracle_cards (id)
        VALUES ('20000000-0000-0000-0000-000000000001');
        """;

    private const string MarkRequiredIndexUnusableSql = """
        UPDATE pg_catalog.pg_index
        SET indisvalid = false,
            indisready = false
        WHERE indexrelid =
            'public.catalog_oracle_cards_game_provider_name_index'::regclass;
        """;

    private const string SeedImportsSql = """
        INSERT INTO public.catalog_imports
            (id, game, provider, dataset_type, status, set_count, finished_at, inserted_at)
        VALUES
            ('10000000-0000-0000-0000-000000000001', 'mtg', 'scryfall', 'default_cards', 'completed', 99,
                TIMESTAMP '2026-01-01 00:00:00', TIMESTAMP '2026-01-01 00:00:00'),
            ('10000000-0000-0000-0000-000000000002', 'mtg', 'scryfall', 'default_cards', 'completed', @latestSetCount,
                TIMESTAMP '2026-02-01 00:00:00', TIMESTAMP '2026-02-01 00:00:00'),
            ('10000000-0000-0000-0000-000000000003', 'mtg', 'other', 'default_cards', 'completed', 99,
                TIMESTAMP '2026-03-01 00:00:00', TIMESTAMP '2026-03-01 00:00:00');
        """;

    private const string InsertCardSql = """
        INSERT INTO public.catalog_oracle_cards
            (id, game, provider, name, face_names, search_text, featured_print_id)
        VALUES
            (@id, 'mtg', 'scryfall', @name, @faceNames, @searchText, @featuredPrintId);
        """;

    private const string SeedPrintsSql = """
        INSERT INTO public.catalog_prints
            (id, oracle_card_id, set_code, set_name, collector_number, released_at, image_uri, scryfall_uri)
        VALUES
            ('30000000-0000-0000-0000-000000000001',
             '20000000-0000-0000-0000-000000000001',
             'tst', 'Test Set', '1', DATE '2026-01-15',
             'https://example.invalid/alpha.jpg', 'https://example.invalid/cards/alpha');
        """;

    private const string SeedOtherSourceCardSql = """
        INSERT INTO public.catalog_oracle_cards
            (id, game, provider, name, face_names, search_text, featured_print_id)
        VALUES
            ('50000000-0000-0000-0000-000000000001',
             'other-game', 'other-provider', 'Cross Source Sentinel',
             ARRAY['Cross Source Sentinel']::character varying(255)[],
             'cross source sentinel', NULL);
        """;

    private const string RowSnapshotSql = """
        SELECT 'catalog_imports|' || to_jsonb(row_value)::text
        FROM public.catalog_imports AS row_value
        UNION ALL
        SELECT 'catalog_oracle_cards|' || to_jsonb(row_value)::text
        FROM public.catalog_oracle_cards AS row_value
        UNION ALL
        SELECT 'catalog_prints|' || to_jsonb(row_value)::text
        FROM public.catalog_prints AS row_value
        UNION ALL
        SELECT 'schema_migrations|' || to_jsonb(row_value)::text
        FROM public.schema_migrations AS row_value
        UNION ALL
        SELECT 'fixture_sentinel|' || to_jsonb(row_value)::text
        FROM public.fixture_sentinel AS row_value;
        """;

    private const string SchemaSnapshotSql = """
        SELECT format(
            'column|%s|%s|%s|%s|%s|%s',
            namespace.nspname,
            relation.relname,
            attribute.attnum,
            attribute.attname,
            pg_catalog.format_type(attribute.atttypid, attribute.atttypmod),
            CASE WHEN attribute.attnotnull THEN 'not-null' ELSE 'nullable' END)
        FROM pg_catalog.pg_attribute AS attribute
        JOIN pg_catalog.pg_class AS relation ON relation.oid = attribute.attrelid
        JOIN pg_catalog.pg_namespace AS namespace ON namespace.oid = relation.relnamespace
        WHERE namespace.nspname = 'public'
          AND relation.relkind IN ('r', 'p')
          AND attribute.attnum > 0
          AND NOT attribute.attisdropped
        UNION ALL
        SELECT format(
            'default|%s|%s|%s|%s',
            namespace.nspname,
            relation.relname,
            attribute.attname,
            pg_catalog.pg_get_expr(default_value.adbin, default_value.adrelid))
        FROM pg_catalog.pg_attrdef AS default_value
        JOIN pg_catalog.pg_attribute AS attribute
          ON attribute.attrelid = default_value.adrelid
         AND attribute.attnum = default_value.adnum
        JOIN pg_catalog.pg_class AS relation ON relation.oid = attribute.attrelid
        JOIN pg_catalog.pg_namespace AS namespace ON namespace.oid = relation.relnamespace
        WHERE namespace.nspname = 'public'
        UNION ALL
        SELECT format(
            'constraint|%s|%s|%s|%s',
            namespace.nspname,
            relation.relname,
            constraint_value.contype,
            pg_catalog.pg_get_constraintdef(constraint_value.oid, true))
        FROM pg_catalog.pg_constraint AS constraint_value
        JOIN pg_catalog.pg_class AS relation ON relation.oid = constraint_value.conrelid
        JOIN pg_catalog.pg_namespace AS namespace ON namespace.oid = relation.relnamespace
        WHERE namespace.nspname = 'public'
        UNION ALL
        SELECT format(
            'index|%s|%s|%s',
            namespace.nspname,
            relation.relname,
            pg_catalog.pg_get_indexdef(index_value.indexrelid))
        FROM pg_catalog.pg_index AS index_value
        JOIN pg_catalog.pg_class AS relation ON relation.oid = index_value.indrelid
        JOIN pg_catalog.pg_namespace AS namespace ON namespace.oid = relation.relnamespace
        WHERE namespace.nspname = 'public'
        UNION ALL
        SELECT format('extension|%s|%s', extension_value.extname, extension_value.extversion)
        FROM pg_catalog.pg_extension AS extension_value
        WHERE extension_value.extname NOT IN ('plpgsql');
        """;

    private const string RoleSnapshotSql = """
        SELECT format(
            'role|%s|%s|%s|%s|%s|%s|%s|%s|%s',
            role_value.rolname,
            role_value.rolsuper,
            role_value.rolinherit,
            role_value.rolcreaterole,
            role_value.rolcreatedb,
            role_value.rolcanlogin,
            role_value.rolreplication,
            role_value.rolbypassrls,
            role_value.rolconnlimit)
        FROM pg_catalog.pg_roles AS role_value
        WHERE role_value.rolname IN ('legacy_owner', 'legacy_reader', 'legacy_reader_alternate')
        UNION ALL
        SELECT format(
            'setting|%s|%s|%s',
            role_value.rolname,
            database_value.datname,
            array_to_string(setting_value.setconfig, ','))
        FROM pg_catalog.pg_db_role_setting AS setting_value
        JOIN pg_catalog.pg_roles AS role_value ON role_value.oid = setting_value.setrole
        JOIN pg_catalog.pg_database AS database_value ON database_value.oid = setting_value.setdatabase
        WHERE role_value.rolname IN ('legacy_owner', 'legacy_reader', 'legacy_reader_alternate')
        UNION ALL
        SELECT format('membership|%s|%s|%s', member.rolname, granted.rolname, membership.admin_option)
        FROM pg_catalog.pg_auth_members AS membership
        JOIN pg_catalog.pg_roles AS member ON member.oid = membership.member
        JOIN pg_catalog.pg_roles AS granted ON granted.oid = membership.roleid
        WHERE member.rolname IN ('legacy_owner', 'legacy_reader', 'legacy_reader_alternate')
           OR granted.rolname IN ('legacy_owner', 'legacy_reader', 'legacy_reader_alternate');
        """;

    private const string GrantSnapshotSql = """
        SELECT format(
            'database|%s|%s|%s',
            database_value.datname,
            pg_catalog.pg_get_userbyid(database_value.datdba),
            COALESCE(database_value.datacl::text, '<null>'))
        FROM pg_catalog.pg_database AS database_value
        WHERE database_value.datname = 'grimoire_legacy_fixture'
        UNION ALL
        SELECT format(
            'schema|%s|%s|%s',
            namespace.nspname,
            pg_catalog.pg_get_userbyid(namespace.nspowner),
            COALESCE(namespace.nspacl::text, '<null>'))
        FROM pg_catalog.pg_namespace AS namespace
        WHERE namespace.nspname = 'public'
        UNION ALL
        SELECT format(
            'relation|%s|%s|%s|%s',
            namespace.nspname,
            relation.relname,
            pg_catalog.pg_get_userbyid(relation.relowner),
            COALESCE(relation.relacl::text, '<null>'))
        FROM pg_catalog.pg_class AS relation
        JOIN pg_catalog.pg_namespace AS namespace ON namespace.oid = relation.relnamespace
        WHERE namespace.nspname = 'public'
          AND relation.relkind IN ('r', 'p', 'S')
        UNION ALL
        SELECT format(
            'default|%s|%s|%s|%s',
            owner_role.rolname,
            COALESCE(namespace.nspname, '<all>'),
            default_acl.defaclobjtype,
            COALESCE(default_acl.defaclacl::text, '<null>'))
        FROM pg_catalog.pg_default_acl AS default_acl
        JOIN pg_catalog.pg_roles AS owner_role ON owner_role.oid = default_acl.defaclrole
        LEFT JOIN pg_catalog.pg_namespace AS namespace ON namespace.oid = default_acl.defaclnamespace
        WHERE owner_role.rolname IN ('legacy_owner', 'legacy_reader', 'legacy_reader_alternate');
        """;

    private const string EffectivePrivilegeSnapshotSql = """
        SELECT concat_ws(
            '|',
            'effective',
            has_database_privilege('legacy_reader', 'grimoire_legacy_fixture', 'CONNECT'),
            has_schema_privilege('legacy_reader', 'public', 'USAGE'),
            has_schema_privilege('legacy_reader', 'public', 'CREATE'),
            has_table_privilege('legacy_reader', 'public.catalog_imports', 'SELECT'),
            has_table_privilege('legacy_reader', 'public.catalog_oracle_cards', 'SELECT'),
            has_table_privilege('legacy_reader', 'public.catalog_prints', 'SELECT'),
            has_table_privilege('legacy_reader', 'public.fixture_sentinel', 'SELECT'),
            has_table_privilege('legacy_reader', 'public.catalog_oracle_cards', 'INSERT'),
            has_table_privilege('legacy_reader', 'public.catalog_oracle_cards', 'UPDATE'),
            has_table_privilege('legacy_reader', 'public.catalog_oracle_cards', 'DELETE'),
            has_table_privilege('legacy_reader', 'public.catalog_oracle_cards', 'TRUNCATE'),
            has_table_privilege('legacy_reader', 'public.catalog_oracle_cards', 'REFERENCES'),
            has_table_privilege('legacy_reader', 'public.catalog_oracle_cards', 'TRIGGER'));
        """;

    private const string SecurityFactsSql = """
        SELECT 'role.can_login=' || role_value.rolcanlogin::text
        FROM pg_catalog.pg_roles AS role_value
        WHERE role_value.rolname = 'legacy_reader'
        UNION ALL
        SELECT 'role.superuser=' || role_value.rolsuper::text
        FROM pg_catalog.pg_roles AS role_value
        WHERE role_value.rolname = 'legacy_reader'
        UNION ALL
        SELECT 'role.create_db=' || role_value.rolcreatedb::text
        FROM pg_catalog.pg_roles AS role_value
        WHERE role_value.rolname = 'legacy_reader'
        UNION ALL
        SELECT 'role.create_role=' || role_value.rolcreaterole::text
        FROM pg_catalog.pg_roles AS role_value
        WHERE role_value.rolname = 'legacy_reader'
        UNION ALL
        SELECT 'role.replication=' || role_value.rolreplication::text
        FROM pg_catalog.pg_roles AS role_value
        WHERE role_value.rolname = 'legacy_reader'
        UNION ALL
        SELECT 'role.bypass_rls=' || role_value.rolbypassrls::text
        FROM pg_catalog.pg_roles AS role_value
        WHERE role_value.rolname = 'legacy_reader'
        UNION ALL
        SELECT 'role.memberships=' || count(*)::text
        FROM pg_catalog.pg_auth_members AS membership
        JOIN pg_catalog.pg_roles AS member ON member.oid = membership.member
        WHERE member.rolname = 'legacy_reader'
        UNION ALL
        SELECT 'setting.default_transaction_read_only=' ||
               COALESCE((
                   SELECT split_part(setting, '=', 2)
                   FROM pg_catalog.pg_db_role_setting AS role_setting
                   JOIN pg_catalog.pg_roles AS role_value ON role_value.oid = role_setting.setrole
                   JOIN pg_catalog.pg_database AS database_value ON database_value.oid = role_setting.setdatabase
                   CROSS JOIN LATERAL unnest(role_setting.setconfig) AS setting
                   WHERE role_value.rolname = 'legacy_reader'
                     AND database_value.datname = 'grimoire_legacy_fixture'
                     AND setting LIKE 'default_transaction_read_only=%'
                   LIMIT 1
               ), '<missing>')
        UNION ALL
        SELECT 'database.connect=' ||
               has_database_privilege('legacy_reader', 'grimoire_legacy_fixture', 'CONNECT')::text
        UNION ALL
        SELECT 'schema.usage=' || has_schema_privilege('legacy_reader', 'public', 'USAGE')::text
        UNION ALL
        SELECT 'schema.create=' || has_schema_privilege('legacy_reader', 'public', 'CREATE')::text
        UNION ALL
        SELECT 'table.catalog_imports.select=' ||
               has_table_privilege('legacy_reader', 'public.catalog_imports', 'SELECT')::text
        UNION ALL
        SELECT 'table.catalog_oracle_cards.select=' ||
               has_table_privilege('legacy_reader', 'public.catalog_oracle_cards', 'SELECT')::text
        UNION ALL
        SELECT 'table.catalog_prints.select=' ||
               has_table_privilege('legacy_reader', 'public.catalog_prints', 'SELECT')::text
        UNION ALL
        SELECT 'table.fixture_sentinel.select=' ||
               has_table_privilege('legacy_reader', 'public.fixture_sentinel', 'SELECT')::text
        UNION ALL
        SELECT 'table.catalog_oracle_cards.insert=' ||
               has_table_privilege('legacy_reader', 'public.catalog_oracle_cards', 'INSERT')::text
        UNION ALL
        SELECT 'table.catalog_oracle_cards.update=' ||
               has_table_privilege('legacy_reader', 'public.catalog_oracle_cards', 'UPDATE')::text
        UNION ALL
        SELECT 'table.catalog_oracle_cards.delete=' ||
               has_table_privilege('legacy_reader', 'public.catalog_oracle_cards', 'DELETE')::text
        UNION ALL
        SELECT 'table.catalog_oracle_cards.truncate=' ||
               has_table_privilege('legacy_reader', 'public.catalog_oracle_cards', 'TRUNCATE')::text
        UNION ALL
        SELECT 'table.catalog_oracle_cards.references=' ||
               has_table_privilege('legacy_reader', 'public.catalog_oracle_cards', 'REFERENCES')::text
        UNION ALL
        SELECT 'table.catalog_oracle_cards.trigger=' ||
               has_table_privilege('legacy_reader', 'public.catalog_oracle_cards', 'TRIGGER')::text;
        """;

    private const string TargetPrincipalSnapshotSql = """
        SELECT format(
            'role|%s|%s|%s|%s|%s|%s|%s|%s|%s',
            role_value.rolname,
            role_value.rolsuper,
            role_value.rolinherit,
            role_value.rolcreaterole,
            role_value.rolcreatedb,
            role_value.rolcanlogin,
            role_value.rolreplication,
            role_value.rolbypassrls,
            role_value.rolconnlimit)
        FROM pg_catalog.pg_roles AS role_value
        WHERE role_value.rolname IN ('target_migrator', 'target_web')
        UNION ALL
        SELECT format(
            'membership|%s|%s|%s',
            member.rolname,
            granted.rolname,
            membership.admin_option)
        FROM pg_catalog.pg_auth_members AS membership
        JOIN pg_catalog.pg_roles AS member ON member.oid = membership.member
        JOIN pg_catalog.pg_roles AS granted ON granted.oid = membership.roleid
        WHERE member.rolname IN ('target_migrator', 'target_web')
           OR granted.rolname IN ('target_migrator', 'target_web')
        UNION ALL
        SELECT format(
            'setting|%s|%s|%s',
            role_value.rolname,
            database_value.datname,
            array_to_string(setting_value.setconfig, ','))
        FROM pg_catalog.pg_db_role_setting AS setting_value
        JOIN pg_catalog.pg_roles AS role_value ON role_value.oid = setting_value.setrole
        JOIN pg_catalog.pg_database AS database_value ON database_value.oid = setting_value.setdatabase
        WHERE role_value.rolname IN ('target_migrator', 'target_web')
        UNION ALL
        SELECT format(
            'database|%s|%s|%s',
            database_value.datname,
            pg_catalog.pg_get_userbyid(database_value.datdba),
            COALESCE(database_value.datacl::text, '<null>'))
        FROM pg_catalog.pg_database AS database_value
        WHERE database_value.datname = 'grimoire_target_test';
        """;

    private const string TargetGrantSnapshotSql = """
        SELECT format(
            'schema|%s|%s|%s',
            namespace.nspname,
            pg_catalog.pg_get_userbyid(namespace.nspowner),
            COALESCE(namespace.nspacl::text, '<null>'))
        FROM pg_catalog.pg_namespace AS namespace
        WHERE namespace.nspname IN ('grimoire_platform', 'grimoire_identity', 'public')
        UNION ALL
        SELECT format(
            'relation|%s|%s|%s|%s|%s',
            namespace.nspname,
            relation.relname,
            relation.relkind,
            pg_catalog.pg_get_userbyid(relation.relowner),
            COALESCE(relation.relacl::text, '<null>'))
        FROM pg_catalog.pg_class AS relation
        JOIN pg_catalog.pg_namespace AS namespace ON namespace.oid = relation.relnamespace
        WHERE namespace.nspname IN ('grimoire_platform', 'grimoire_identity', 'public')
          AND relation.relkind IN ('r', 'p', 'S', 'i');
        """;

    private const string TargetEffectivePrivilegeSnapshotSql = """
        SELECT concat_ws(
            '|',
            'effective',
            has_database_privilege('target_web', 'grimoire_target_test', 'CONNECT'),
            has_schema_privilege('target_web', 'grimoire_platform', 'USAGE'),
            has_schema_privilege('target_web', 'grimoire_platform', 'CREATE'),
            has_table_privilege(
                'target_web',
                'grimoire_platform.__ef_migrations_history',
                'SELECT'),
            has_table_privilege(
                'target_web',
                'grimoire_platform.__ef_migrations_history',
                'INSERT'),
            has_table_privilege(
                'target_web',
                'grimoire_platform.legacy_catalog_verifications',
                'SELECT'),
            has_table_privilege(
                'target_web',
                'grimoire_platform.legacy_catalog_verifications',
                'INSERT'),
            has_table_privilege(
                'target_web',
                'grimoire_platform.legacy_catalog_verifications',
                'UPDATE'),
            has_table_privilege(
                'target_web',
                'grimoire_platform.legacy_catalog_verifications',
                'DELETE'),
            has_table_privilege(
                'target_web',
                'grimoire_platform.legacy_catalog_verifications',
                'TRUNCATE'),
            has_table_privilege(
                'target_web',
                'grimoire_platform.legacy_catalog_verifications',
                'REFERENCES'),
            has_table_privilege(
                'target_web',
                'grimoire_platform.legacy_catalog_verifications',
                'TRIGGER'));
        """;

    private const string TargetOwnershipAndSecurityFactsSql = """
        SELECT 'database.owner=' || pg_catalog.pg_get_userbyid(database_value.datdba)
        FROM pg_catalog.pg_database AS database_value
        WHERE database_value.datname = 'grimoire_target_test'
        UNION ALL
        SELECT 'role.' || role_value.rolname ||
               '=login:' || role_value.rolcanlogin::text ||
               ',super:' || role_value.rolsuper::text ||
               ',createdb:' || role_value.rolcreatedb::text ||
               ',createrole:' || role_value.rolcreaterole::text ||
               ',replication:' || role_value.rolreplication::text ||
               ',bypassrls:' || role_value.rolbypassrls::text
        FROM pg_catalog.pg_roles AS role_value
        WHERE role_value.rolname IN ('target_migrator', 'target_web')
        UNION ALL
        SELECT 'schema.owner=' || pg_catalog.pg_get_userbyid(namespace.nspowner)
        FROM pg_catalog.pg_namespace AS namespace
        WHERE namespace.nspname = 'grimoire_platform'
        UNION ALL
        SELECT 'table.' || relation.relname || '.owner=' ||
               pg_catalog.pg_get_userbyid(relation.relowner)
        FROM pg_catalog.pg_class AS relation
        JOIN pg_catalog.pg_namespace AS namespace ON namespace.oid = relation.relnamespace
        WHERE namespace.nspname = 'grimoire_platform'
          AND relation.relkind IN ('r', 'p')
        UNION ALL
        SELECT 'migrator.schema_create=' ||
               has_schema_privilege('target_migrator', 'grimoire_platform', 'CREATE')::text
        UNION ALL
        SELECT 'web.database_connect=' ||
               has_database_privilege('target_web', 'grimoire_target_test', 'CONNECT')::text
        UNION ALL
        SELECT 'web.schema_usage=' ||
               has_schema_privilege('target_web', 'grimoire_platform', 'USAGE')::text
        UNION ALL
        SELECT 'web.schema_create=' ||
               has_schema_privilege('target_web', 'grimoire_platform', 'CREATE')::text
        UNION ALL
        SELECT 'web.history_select=' || has_table_privilege(
            'target_web',
            'grimoire_platform.__ef_migrations_history',
            'SELECT')::text
        UNION ALL
        SELECT 'web.history_insert=' || has_table_privilege(
            'target_web',
            'grimoire_platform.__ef_migrations_history',
            'INSERT')::text
        UNION ALL
        SELECT 'web.verification_select=' || has_table_privilege(
            'target_web',
            'grimoire_platform.legacy_catalog_verifications',
            'SELECT')::text
        UNION ALL
        SELECT 'web.verification_insert=' || has_table_privilege(
            'target_web',
            'grimoire_platform.legacy_catalog_verifications',
            'INSERT')::text
        UNION ALL
        SELECT 'web.verification_update=' || has_table_privilege(
            'target_web',
            'grimoire_platform.legacy_catalog_verifications',
            'UPDATE')::text
        UNION ALL
        SELECT 'web.verification_delete=' || has_table_privilege(
            'target_web',
            'grimoire_platform.legacy_catalog_verifications',
            'DELETE')::text
        UNION ALL
        SELECT 'web.verification_truncate=' || has_table_privilege(
            'target_web',
            'grimoire_platform.legacy_catalog_verifications',
            'TRUNCATE')::text;
        """;
}

public enum LegacySchemaVariant
{
    Ready,
    NotReady,
    Absent,
    Partial,
    TypeDrift,
    IndexDrift,
    WrongPrincipalSchemaForeignKey,
    UnusableIndex,
    UniqueIndexDrift
}

public sealed record LegacyInvariantSnapshot(
    TableRowDigest CatalogImportsRows,
    TableRowDigest CatalogOracleCardsRows,
    TableRowDigest CatalogPrintsRows,
    TableRowDigest SchemaMigrationsRows,
    TableRowDigest FixtureSentinelRows,
    string SchemaSha256,
    string RolesSha256,
    string GrantsSha256,
    string EffectivePrivilegesSha256);

public sealed record TableRowDigest(int Count, string Sha256);

public sealed record TargetSecuritySnapshot(
    string PrincipalsSha256,
    string GrantsAndOwnershipSha256,
    string EffectivePrivilegesSha256);
