using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using DotNet.Testcontainers.Builders;
using Grimoire.Server.Features.Accounts.Internal.Persistence;
using Grimoire.Server.Features.Catalog.Internal.Persistence;
using Grimoire.Server.Features.Collection.Internal.Persistence;
using Grimoire.Server.Features.Operations.Internal.Persistence;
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
    public const string TargetMigrator = "target_migrator";
    public const string TargetWeb = "target_web";

    private const string AdminDatabase = "postgres";
    private const string AdminUsername = "postgres";
    private const string AdminPassword = "postgres-test-password";
    private const string TargetMigratorPassword = "target-migrator-test-password";
    private const string TargetWebPassword = "target-web-test-password";

    private readonly SemaphoreSlim _resetGate = new(1, 1);

    // Every connection string this fixture has built, so a reset can close their pooled
    // connections before it drops the database under them. Tests read the string
    // properties from parallel tasks, and may reuse a string from before a reset.
    private readonly ConcurrentDictionary<string, byte> _builtConnectionStrings = new();

    // Part of each string's Application Name, so every reset starts new pool keys: a string
    // built after a reset, or derived from one, never reuses a backend the reset killed.
    private int _poolGeneration;
    private bool _catalogDataLoaded;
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
        AdminPassword);

    public string TargetMigratorConnectionString => BuildConnectionString(
        TargetDatabase,
        TargetMigrator,
        TargetMigratorPassword);

    public string TargetWebConnectionString => BuildConnectionString(
        TargetDatabase,
        TargetWeb,
        TargetWebPassword);

    private string ClusterAdminConnectionString => BuildConnectionString(
        AdminDatabase,
        AdminUsername,
        AdminPassword);

    public async ValueTask InitializeAsync()
    {
        await _container.StartAsync();
        await ResetAsync();
    }

    public async ValueTask DisposeAsync()
    {
        _resetGate.Dispose();
        await _container.DisposeAsync();
    }

    /// <summary>Recreates the two roles and an empty target database the migration role owns.</summary>
    public async Task ResetAsync(CancellationToken cancellationToken = default)
    {
        await _resetGate.WaitAsync(cancellationToken);
        try
        {
            _catalogDataLoaded = false;
            Interlocked.Increment(ref _poolGeneration);
            ClearPools();
            await RecreateDatabasesAndRolesAsync(cancellationToken);
        }
        finally
        {
            _resetGate.Release();
        }
    }

    /// <summary>
    /// Makes the target database a migrated one holding the v3 read fixture, unless it
    /// already is one since the last reset: the catalog read tests' starting state.
    /// </summary>
    public async Task EnsureCatalogDataAsync(CancellationToken cancellationToken = default)
    {
        if (_catalogDataLoaded)
        {
            return;
        }

        await ResetWithCatalogDataAsync(cancellationToken);
    }

    /// <summary>Resets the target database, runs <c>migrate</c>, and loads the v3 read fixture.</summary>
    public async Task ResetWithCatalogDataAsync(CancellationToken cancellationToken = default)
    {
        await ResetAsync(cancellationToken);
        await MigrateAsync(cancellationToken);
        await LoadCatalogDataAsync(cancellationToken);
        _catalogDataLoaded = true;
    }

    /// <summary>
    /// A digest of every row of the six catalog tables, read as the cluster administrator,
    /// so a test can prove a read changed no catalog row.
    /// </summary>
    public async Task<string> CaptureCatalogRowDigestAsync(CancellationToken cancellationToken = default)
    {
        var tables = string.Join(
            " UNION ALL ",
            CatalogShape.QualifiedTableNames.Select(static table =>
                $"SELECT '{table}' AS name, pg_catalog.md5(COALESCE(pg_catalog.string_agg(t::text, '|' ORDER BY t::text), '')) AS digest FROM {table} AS t"));
        return await ScalarTargetAdminAsync<string>(
            $"SELECT pg_catalog.string_agg(name || '=' || digest, ';' ORDER BY name) FROM ({tables}) AS digests",
            cancellationToken);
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

    /// <summary>
    /// Sets the decisive import's set count, as the migration role. A count of zero
    /// leaves the catalog <c>not_ready</c>; a positive one makes it <c>available</c>.
    /// </summary>
    public async Task SetLatestImportReadyAsync(
        bool ready,
        CancellationToken cancellationToken = default)
    {
        const string sql = """
            UPDATE public.catalog_imports
            SET set_count = @setCount
            WHERE id = '10000000-0000-0000-0000-000000000002';
            """;

        await using var connection = new NpgsqlConnection(TargetMigratorConnectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        command.Parameters.AddWithValue("setCount", NpgsqlDbType.Integer, ready ? 42 : 0);
        Assert.Equal(1, await command.ExecuteNonQueryAsync(cancellationToken));
    }

    /// <summary>
    /// Rewrites the <c>catalog</c> shape-version row as the migration role, which owns
    /// <c>grimoire_platform</c>: a null version deletes the row (catalog <c>absent</c>),
    /// another version makes the catalog <c>incompatible</c>.
    /// </summary>
    public async Task SetCatalogShapeVersionAsMigratorAsync(
        string? manifestVersion,
        CancellationToken cancellationToken = default)
    {
        await using var connection = new NpgsqlConnection(TargetMigratorConnectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(
            manifestVersion is null
                ? "DELETE FROM grimoire_platform.target_shape_versions WHERE shape = 'catalog';"
                : "UPDATE grimoire_platform.target_shape_versions SET manifest_version = @version WHERE shape = 'catalog';",
            connection);
        if (manifestVersion is not null)
        {
            command.Parameters.AddWithValue("version", NpgsqlDbType.Text, manifestVersion);
        }

        Assert.Equal(1, await command.ExecuteNonQueryAsync(cancellationToken));
    }

    /// <summary>Runs SQL as the migration role, which owns the target database's objects.</summary>
    public async Task ExecuteTargetMigratorAsync(string sql, CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(TargetMigratorConnectionString);
        await connection.OpenAsync(cancellationToken);
        await ExecuteAsync(connection, sql, cancellationToken);
    }

    /// <summary>
    /// Loads the data-only v3 read fixture into a target database <c>migrate</c> has
    /// already given the v3 catalog shape, as the migration role.
    /// </summary>
    public Task LoadCatalogDataAsync(CancellationToken cancellationToken)
    {
        return ExecuteTargetMigratorAsync(CatalogDataFixtureSql.Value, cancellationToken);
    }

    /// <summary>
    /// Makes the empty target database the one Phoenix's own migrations build, from the
    /// pinned schema-only dump, as the migration role, so the role owns every table as
    /// it would own the canonical tables at cutover.
    /// </summary>
    public Task LoadPhoenixMigratedSchemaAsync(CancellationToken cancellationToken)
    {
        return ExecuteTargetMigratorAsync(PhoenixMigratedSchemaSql.Value, cancellationToken);
    }

    /// <summary>A checked-in file under the repository's <c>tests/Fixtures</c> folder.</summary>
    public static string FixturePath(params string[] relative)
    {
        var path = Path.Combine(["tests", "Fixtures", .. relative]);
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory);
             directory is not null;
             directory = directory.Parent)
        {
            var candidate = Path.Combine(directory.FullName, path);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        throw new FileNotFoundException($"Could not find {path} above the test output directory.");
    }

    public static string CatalogDataFixturePath => FixturePath("catalog", "catalog.v3.data.sql");

    private static readonly Lazy<string> CatalogDataFixtureSql = new(static () =>
        File.ReadAllText(CatalogDataFixturePath, Encoding.UTF8));

    private static readonly Lazy<string> PhoenixMigratedSchemaSql = new(static () =>
        File.ReadAllText(FixturePath("catalog", "phoenix-migrated.schema.sql"), Encoding.UTF8));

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
            GRANT SELECT ON TABLE grimoire_platform.target_shape_versions TO target_web;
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
            GRANT USAGE ON SCHEMA grimoire_operations TO target_web;
            GRANT SELECT, INSERT, UPDATE, DELETE ON TABLE
                grimoire_operations.jobs,
                grimoire_operations.qrtz_job_details,
                grimoire_operations.qrtz_triggers,
                grimoire_operations.qrtz_simple_triggers,
                grimoire_operations.qrtz_cron_triggers,
                grimoire_operations.qrtz_simprop_triggers,
                grimoire_operations.qrtz_blob_triggers,
                grimoire_operations.qrtz_calendars,
                grimoire_operations.qrtz_paused_trigger_grps,
                grimoire_operations.qrtz_paused_job_grps,
                grimoire_operations.qrtz_fired_triggers,
                grimoire_operations.qrtz_scheduler_state,
                grimoire_operations.qrtz_locks,
                grimoire_operations.qrtz_execution_history,
                grimoire_operations.qrtz_misfire_history,
                grimoire_operations.qrtz_job_status
                TO target_web;
            GRANT USAGE, SELECT ON SEQUENCE grimoire_operations.jobs_id_seq TO target_web;
            GRANT SELECT ON TABLE grimoire_operations.__ef_migrations_history TO target_web;
            GRANT SELECT, INSERT, UPDATE, DELETE ON TABLE
                public.catalog_imports,
                public.catalog_oracle_cards,
                public.catalog_pricing_refreshes,
                public.catalog_prints,
                public.catalog_refresh_signal_evaluations,
                public.catalog_sets
                TO target_web;
            GRANT TEMPORARY ON DATABASE grimoire_target_test TO target_web;
            GRANT SELECT, INSERT, UPDATE, DELETE ON TABLE public.cards TO target_web;
            """;

        await ExecuteTargetAdminAsync(sql, cancellationToken);
    }

    /// <summary>
    /// The settings every target mode reads, pointed at this fixture, plus the checked-in
    /// issuer and client manifest from the server's <c>appsettings.json</c>, so every
    /// <c>migrate</c> run reconciles the real manifest.
    /// </summary>
    public Dictionary<string, string?> TargetSettings()
    {
        var settings = new Dictionary<string, string?>
        {
            ["ConnectionStrings:Platform"] = TargetWebConnectionString,
            ["ConnectionStrings:PlatformMigrations"] = TargetMigratorConnectionString,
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
        TestLogCollectorProvider? logs = null)
    {
        return TargetServices.MigrateAsync(
            TargetSettings(),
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
    /// adopted identity shape's create DDL, the identity and Operations migrations, and
    /// the v3 catalog shape's and v1 collection shape's create DDL, as the migration role, with no marker, no
    /// shape-version row, and no grant.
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
        await using (var context = new AccountsDbContext(options.Options))
        {
            await context.Database.MigrateAsync(cancellationToken);
        }

        await ApplyOperationsMigrationsDirectlyAsync(cancellationToken);
        await ExecuteTargetMigratorAsync(
            CatalogShapeDdl.ExtensionsSql + CatalogShapeDdl.CreatePhoenixShapeSql + CatalogShapeDdl.TargetAdditionsSql,
            cancellationToken);
        await ExecuteTargetMigratorAsync(CollectionShapeDdl.CreateSql, cancellationToken);
    }

    /// <summary>
    /// Applies only the <c>grimoire_operations</c> EF migrations (the job record and the
    /// Quartz.NET store), as the migration role, with no grant.
    /// </summary>
    public async Task ApplyOperationsMigrationsDirectlyAsync(CancellationToken cancellationToken)
    {
        var options = new DbContextOptionsBuilder<OperationsDbContext>();
        OperationsDbContextOptions.Configure(options, TargetMigratorConnectionString);
        await using var context = new OperationsDbContext(options.Options);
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
        // The drop kills the old copy's sessions, and the copy needs no session on the template.
        ClearPools();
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
            BuildConnectionString(RestoredTargetDatabase, TargetWeb, TargetWebPassword);
        settings["ConnectionStrings:PlatformMigrations"] =
            BuildConnectionString(RestoredTargetDatabase, TargetMigrator, TargetMigratorPassword);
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
        return BuildConnectionString(TargetDatabase, username, password);
    }

    public async Task<NpgsqlConnection> AcquireCatalogAccessExclusiveLockAsync(
        CancellationToken cancellationToken = default)
    {
        var connection = new NpgsqlConnection(TargetAdminConnectionString);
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
        await ExecuteClusterCommandAsync($"DROP ROLE IF EXISTS {TargetWeb};", cancellationToken);
        await ExecuteClusterCommandAsync($"DROP ROLE IF EXISTS {TargetMigrator};", cancellationToken);

        await ExecuteClusterCommandAsync(
            $"CREATE ROLE {TargetMigrator} LOGIN PASSWORD '{TargetMigratorPassword}' NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS;",
            cancellationToken);
        await ExecuteClusterCommandAsync(
            $"CREATE ROLE {TargetWeb} LOGIN PASSWORD '{TargetWebPassword}' NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS;",
            cancellationToken);

        await ExecuteClusterCommandAsync(
            $"CREATE DATABASE {TargetDatabase} OWNER {TargetMigrator};",
            cancellationToken);
        await ExecuteClusterCommandAsync(
            $"REVOKE ALL ON DATABASE {TargetDatabase} FROM PUBLIC;",
            cancellationToken);
        await ExecuteClusterCommandAsync(
            $"GRANT CONNECT ON DATABASE {TargetDatabase} TO {TargetWeb};",
            cancellationToken);
    }

    /// <summary>
    /// Closes the idle pooled connections of every connection string this fixture has
    /// built. A connection in use closes when it returns to its pool.
    /// </summary>
    public void ClearPools()
    {
        foreach (var connectionString in _builtConnectionStrings.Keys)
        {
            using var connection = new NpgsqlConnection(connectionString);
            NpgsqlConnection.ClearPool(connection);
        }
    }

    private string BuildConnectionString(
        string database,
        string username,
        string password)
    {
        var builder = new NpgsqlConnectionStringBuilder(_container.GetConnectionString())
        {
            Database = database,
            Username = username,
            Password = password,
            ApplicationName = $"grimoire-integration-{Volatile.Read(ref _poolGeneration)}",
            // Npgsql's default is 300 seconds; a pool nothing clears, such as one for a
            // string a test derived, lets its idle sessions go well before the 100-connection
            // limit matters.
            ConnectionIdleLifetime = 30,
            IncludeErrorDetail = false,
            LogParameters = false
        };

        var connectionString = builder.ConnectionString;
        _builtConnectionStrings.TryAdd(connectionString, 0);
        return connectionString;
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
        WHERE namespace.nspname IN ('grimoire_platform', 'grimoire_identity', 'grimoire_operations', 'public')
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
        WHERE namespace.nspname IN ('grimoire_platform', 'grimoire_identity', 'grimoire_operations', 'public')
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
                'grimoire_platform.target_shape_versions',
                'SELECT'),
            has_table_privilege(
                'target_web',
                'grimoire_platform.target_shape_versions',
                'INSERT'),
            has_table_privilege(
                'target_web',
                'grimoire_platform.target_shape_versions',
                'UPDATE'),
            has_table_privilege(
                'target_web',
                'grimoire_platform.target_shape_versions',
                'DELETE'),
            has_table_privilege(
                'target_web',
                'grimoire_platform.target_shape_versions',
                'TRUNCATE'),
            has_table_privilege(
                'target_web',
                'grimoire_platform.target_shape_versions',
                'REFERENCES'),
            has_table_privilege(
                'target_web',
                'grimoire_platform.target_shape_versions',
                'TRIGGER'),
            has_table_privilege('target_web', 'public.catalog_imports', 'SELECT'),
            has_table_privilege('target_web', 'public.catalog_imports', 'INSERT'),
            has_table_privilege('target_web', 'public.catalog_imports', 'UPDATE'),
            has_table_privilege('target_web', 'public.catalog_imports', 'DELETE'),
            has_table_privilege('target_web', 'public.catalog_imports', 'TRUNCATE'),
            has_table_privilege('target_web', 'public.catalog_imports', 'REFERENCES'),
            has_table_privilege('target_web', 'public.catalog_imports', 'TRIGGER'),
            has_table_privilege('target_web', 'public.catalog_oracle_cards', 'SELECT'),
            has_table_privilege('target_web', 'public.catalog_oracle_cards', 'INSERT'),
            has_table_privilege('target_web', 'public.catalog_oracle_cards', 'UPDATE'),
            has_table_privilege('target_web', 'public.catalog_oracle_cards', 'DELETE'),
            has_table_privilege('target_web', 'public.catalog_oracle_cards', 'TRUNCATE'),
            has_table_privilege('target_web', 'public.catalog_oracle_cards', 'REFERENCES'),
            has_table_privilege('target_web', 'public.catalog_oracle_cards', 'TRIGGER'),
            has_table_privilege('target_web', 'public.catalog_pricing_refreshes', 'SELECT'),
            has_table_privilege('target_web', 'public.catalog_pricing_refreshes', 'INSERT'),
            has_table_privilege('target_web', 'public.catalog_pricing_refreshes', 'UPDATE'),
            has_table_privilege('target_web', 'public.catalog_pricing_refreshes', 'DELETE'),
            has_table_privilege('target_web', 'public.catalog_pricing_refreshes', 'TRUNCATE'),
            has_table_privilege('target_web', 'public.catalog_pricing_refreshes', 'REFERENCES'),
            has_table_privilege('target_web', 'public.catalog_pricing_refreshes', 'TRIGGER'),
            has_table_privilege('target_web', 'public.catalog_prints', 'SELECT'),
            has_table_privilege('target_web', 'public.catalog_prints', 'INSERT'),
            has_table_privilege('target_web', 'public.catalog_prints', 'UPDATE'),
            has_table_privilege('target_web', 'public.catalog_prints', 'DELETE'),
            has_table_privilege('target_web', 'public.catalog_prints', 'TRUNCATE'),
            has_table_privilege('target_web', 'public.catalog_prints', 'REFERENCES'),
            has_table_privilege('target_web', 'public.catalog_prints', 'TRIGGER'),
            has_table_privilege('target_web', 'public.catalog_refresh_signal_evaluations', 'SELECT'),
            has_table_privilege('target_web', 'public.catalog_refresh_signal_evaluations', 'INSERT'),
            has_table_privilege('target_web', 'public.catalog_refresh_signal_evaluations', 'UPDATE'),
            has_table_privilege('target_web', 'public.catalog_refresh_signal_evaluations', 'DELETE'),
            has_table_privilege('target_web', 'public.catalog_refresh_signal_evaluations', 'TRUNCATE'),
            has_table_privilege('target_web', 'public.catalog_refresh_signal_evaluations', 'REFERENCES'),
            has_table_privilege('target_web', 'public.catalog_refresh_signal_evaluations', 'TRIGGER'),
            has_table_privilege('target_web', 'public.catalog_sets', 'SELECT'),
            has_table_privilege('target_web', 'public.catalog_sets', 'INSERT'),
            has_table_privilege('target_web', 'public.catalog_sets', 'UPDATE'),
            has_table_privilege('target_web', 'public.catalog_sets', 'DELETE'),
            has_table_privilege('target_web', 'public.catalog_sets', 'TRUNCATE'),
            has_table_privilege('target_web', 'public.catalog_sets', 'REFERENCES'),
            has_table_privilege('target_web', 'public.catalog_sets', 'TRIGGER'),
            has_database_privilege('target_web', 'grimoire_target_test', 'TEMPORARY'),
            has_database_privilege('target_web', 'grimoire_target_test', 'CREATE'));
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
        SELECT 'web.shape_versions_select=' || has_table_privilege(
            'target_web',
            'grimoire_platform.target_shape_versions',
            'SELECT')::text
        UNION ALL
        SELECT 'web.shape_versions_insert=' || has_table_privilege(
            'target_web',
            'grimoire_platform.target_shape_versions',
            'INSERT')::text
        UNION ALL
        SELECT 'web.shape_versions_update=' || has_table_privilege(
            'target_web',
            'grimoire_platform.target_shape_versions',
            'UPDATE')::text
        UNION ALL
        SELECT 'web.shape_versions_delete=' || has_table_privilege(
            'target_web',
            'grimoire_platform.target_shape_versions',
            'DELETE')::text
        UNION ALL
        SELECT 'web.shape_versions_truncate=' || has_table_privilege(
            'target_web',
            'grimoire_platform.target_shape_versions',
            'TRUNCATE')::text;
        """;
}

public sealed record TargetSecuritySnapshot(
    string PrincipalsSha256,
    string GrantsAndOwnershipSha256,
    string EffectivePrivilegesSha256);
