using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using DotNet.Testcontainers.Builders;
using Grimoire.Server.Features.Accounts.Internal.Persistence;
using Grimoire.Server.Features.Analytics.Internal.Persistence;
using Grimoire.Server.Features.Catalog.Internal.Persistence;
using Grimoire.Server.Features.Collection.Internal.Persistence;
using Grimoire.Server.Features.Decks.Internal.Persistence;
using Grimoire.Server.Features.Operations.Internal.Persistence;
using Grimoire.Server.Features.Playtesting.Internal.Persistence;
using Grimoire.Server.Infrastructure.Persistence;
using Grimoire.Server.Infrastructure.Persistence.Database;
using Grimoire.Server.IntegrationTests.Catalog.Ingestion;
using Grimoire.Server.IntegrationTests.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Npgsql;
using NpgsqlTypes;
using Testcontainers.PostgreSql;

namespace Grimoire.Server.IntegrationTests.Persistence;

public sealed class PostgreSqlFixture : IAsyncLifetime
{
    public const string DatabaseName = "grimoire_test";
    public const string RestoredDatabaseName = "grimoire_restored";
    public const string MigratorRole = "grimoire_migrator";
    public const string WebRole = "grimoire_web";

    private const string AdminDatabase = "postgres";
    private const string AdminUsername = "postgres";
    private const string AdminPassword = "postgres-test-password";
    private const string MigratorPassword = "migrator-test-password";
    private const string WebPassword = "web-test-password";
    private const int ContainerStartAttempts = 3;

    private readonly SemaphoreSlim _resetGate = new(1, 1);

    // Every connection string this fixture has built, so a reset can close their pooled
    // connections before it drops the database under them. Tests read the string
    // properties from parallel tasks, and may reuse a string from before a reset.
    private readonly ConcurrentDictionary<string, byte> _builtConnectionStrings = new();

    // Part of each string's Application Name, so every reset starts new pool keys: a string
    // built after a reset, or derived from one, never reuses a backend the reset killed.
    private int _poolGeneration;
    private bool _catalogDataLoaded;
    private PostgreSqlContainer _container = BuildContainer();

    public string AdminConnectionString => BuildConnectionString(
        DatabaseName,
        AdminUsername,
        AdminPassword);

    public string MigratorConnectionString => BuildConnectionString(
        DatabaseName,
        MigratorRole,
        MigratorPassword);

    public string WebConnectionString => BuildConnectionString(
        DatabaseName,
        WebRole,
        WebPassword);

    private string ClusterAdminConnectionString => BuildConnectionString(
        AdminDatabase,
        AdminUsername,
        AdminPassword);

    public async ValueTask InitializeAsync()
    {
        await StartContainerAsync();
        await ResetAsync();
    }

    public async ValueTask DisposeAsync()
    {
        _resetGate.Dispose();
        await _container.DisposeAsync();
    }

    private static PostgreSqlContainer BuildContainer() => new PostgreSqlBuilder("postgres:16.14-alpine")
        .WithDatabase(AdminDatabase)
        .WithUsername(AdminUsername)
        .WithPassword(AdminPassword)
        // autovacuum=off: an autovacuum worker on the fixture database can appear as a
        // hidden session and trip the re-stamp's no-other-sessions check.
        // pg_stat_statements: preloaded so statement capture sees raw Npgsql statements
        // as well as EF ones. The extension itself lives in the postgres database.
        .WithCommand(
            "-c", "allow_system_table_mods=on",
            "-c", "autovacuum=off",
            "-c", "shared_preload_libraries=pg_stat_statements")
        .WithCleanUp(true)
        // Publish the port on 127.0.0.1 only. Docker Desktop publishes on the wildcard address by
        // default, and a process may still bind 127.0.0.1 on that port and take the fixture's
        // connections; on 127.0.0.1 that bind fails instead, and a port another process already
        // holds fails the container's start, which StartContainerAsync retries.
        .WithCreateParameterModifier(static parameters =>
        {
            var portBindings = parameters.HostConfig?.PortBindings
                ?? throw new InvalidOperationException("The PostgreSQL container has no port bindings to publish on 127.0.0.1.");
            foreach (var binding in portBindings.Values.SelectMany(static bindings => bindings))
            {
                binding.HostIP = "127.0.0.1";
            }
        })
        .Build();

    // Starts the container and checks that PostgreSQL answers on its published port: if another
    // process answers there ("Received unknown response H for SSLRequest"), or the start fails,
    // the fixture disposes the container and starts a new one, up to three in all.
    private async Task StartContainerAsync()
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await _container.StartAsync();
                await ProbeContainerAsync();
                return;
            }
            catch (Exception exception) when (attempt < ContainerStartAttempts && exception is not OperationCanceledException)
            {
                var collection = TestContext.Current.TestCollection?.TestCollectionDisplayName ?? "an unknown collection";
                var reason = exception.Message.Split('\n', 2)[0].Trim();
                await ReportRetryAsync(
                    $"PostgreSqlFixture ({collection}): container attempt {attempt} of {ContainerStartAttempts} failed, starting a new one: {exception.GetType().Name}: {reason}");
                try
                {
                    await _container.DisposeAsync();
                }
                catch (Exception disposeException) when (disposeException is not OperationCanceledException)
                {
                    await Console.Error.WriteLineAsync($"PostgreSqlFixture: could not dispose the failed container: {disposeException.Message}");
                }

                _container = BuildContainer();
            }
        }
    }

    // Standard error reaches the console only when the test app runs on its own: `dotnet test`
    // shows the app's output only when a test fails. So each retry is also appended to
    // .tmp/validate/fixture-retries.log, which `pnpm validate` clears when it starts.
    private static async Task ReportRetryAsync(string line)
    {
        await Console.Error.WriteLineAsync(line);
        try
        {
            var directory = Path.Combine(IngestionTestSupport.RepositoryRoot(), ".tmp", "validate");
            Directory.CreateDirectory(directory);
            await File.AppendAllTextAsync(
                Path.Combine(directory, "fixture-retries.log"),
                $"{DateTimeOffset.UtcNow:O} {line}{Environment.NewLine}");
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            await Console.Error.WriteLineAsync($"PostgreSqlFixture: could not write fixture-retries.log: {exception.Message}");
        }
    }

    private async Task ProbeContainerAsync()
    {
        var probe = new NpgsqlConnectionStringBuilder(_container.GetConnectionString())
        {
            Pooling = false,
            Timeout = 5,
            CommandTimeout = 5,
        };
        await using var connection = new NpgsqlConnection(probe.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand("SELECT 1", connection);
        await command.ExecuteScalarAsync();
    }

    /// <summary>Recreates the two roles and an empty fixture database the migration role owns.</summary>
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
    /// Makes the fixture database a migrated one holding the catalog read fixture, unless it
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

    /// <summary>Resets the fixture database, runs <c>migrate</c>, and loads the catalog read fixture.</summary>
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
        return await ScalarAdminAsync<string>(
            $"SELECT pg_catalog.string_agg(name || '=' || digest, ';' ORDER BY name) FROM ({tables}) AS digests",
            cancellationToken);
    }

    public async Task<string> CapturePrincipalSnapshotAsync(
        CancellationToken cancellationToken = default)
    {
        await using var connection = new NpgsqlConnection(AdminConnectionString);
        await connection.OpenAsync(cancellationToken);
        return HashLines(await ReadCanonicalLinesAsync(
            connection,
            PrincipalSnapshotSql,
            cancellationToken));
    }

    public async Task<SecuritySnapshot> CaptureSecuritySnapshotAsync(
        CancellationToken cancellationToken = default)
    {
        await using var connection = new NpgsqlConnection(AdminConnectionString);
        await connection.OpenAsync(cancellationToken);
        var principals = await ReadCanonicalLinesAsync(
            connection,
            PrincipalSnapshotSql,
            cancellationToken);
        var grants = await ReadCanonicalLinesAsync(
            connection,
            GrantSnapshotSql,
            cancellationToken);
        var privileges = await ReadCanonicalLinesAsync(
            connection,
            EffectivePrivilegeSnapshotSql,
            cancellationToken);
        return new SecuritySnapshot(
            HashLines(principals),
            HashLines(grants),
            HashLines(privileges));
    }

    public async Task<IReadOnlyList<string>> ReadOwnershipAndSecurityFactsAsync(
        CancellationToken cancellationToken = default)
    {
        await using var connection = new NpgsqlConnection(AdminConnectionString);
        await connection.OpenAsync(cancellationToken);
        return await ReadCanonicalLinesAsync(
            connection,
            OwnershipAndSecurityFactsSql,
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

        await using var connection = new NpgsqlConnection(MigratorConnectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        command.Parameters.AddWithValue("setCount", NpgsqlDbType.Integer, ready ? 42 : 0);
        Assert.Equal(1, await command.ExecuteNonQueryAsync(cancellationToken));
    }

    /// <summary>
    /// Sets one <c>catalog_imports</c> row's <c>source_updated_at</c> (UTC wall-clock time,
    /// or <c>null</c>) as the migration role. Tests that call it restore the fixture's
    /// <c>null</c> values when they finish.
    /// </summary>
    public async Task SetImportSourceUpdatedAtAsync(
        Guid importId,
        DateTime? sourceUpdatedAt,
        CancellationToken cancellationToken = default)
    {
        const string sql = """
            UPDATE public.catalog_imports
            SET source_updated_at = @sourceUpdatedAt
            WHERE id = @id;
            """;

        await using var connection = new NpgsqlConnection(MigratorConnectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        command.Parameters.AddWithValue("id", NpgsqlDbType.Uuid, importId);
        command.Parameters.Add(new NpgsqlParameter("sourceUpdatedAt", NpgsqlDbType.Timestamp)
        {
            Value = sourceUpdatedAt is { } value ? DateTime.SpecifyKind(value, DateTimeKind.Unspecified) : DBNull.Value
        });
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
        await using var connection = new NpgsqlConnection(MigratorConnectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(
            manifestVersion is null
                ? "DELETE FROM grimoire_platform.shape_versions WHERE shape = 'catalog';"
                : "UPDATE grimoire_platform.shape_versions SET manifest_version = @version WHERE shape = 'catalog';",
            connection);
        if (manifestVersion is not null)
        {
            command.Parameters.AddWithValue("version", NpgsqlDbType.Text, manifestVersion);
        }

        Assert.Equal(1, await command.ExecuteNonQueryAsync(cancellationToken));
    }

    /// <summary>Runs SQL as the migration role, which owns the fixture database's objects.</summary>
    public async Task ExecuteMigratorAsync(string sql, CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(MigratorConnectionString);
        await connection.OpenAsync(cancellationToken);
        await ExecuteAsync(connection, sql, cancellationToken);
    }

    /// <summary>
    /// Loads the data-only catalog read fixture into a fixture database <c>migrate</c> has
    /// already given the catalog shape, as the migration role.
    /// </summary>
    public Task LoadCatalogDataAsync(CancellationToken cancellationToken)
    {
        return ExecuteMigratorAsync(CatalogDataFixtureSql.Value, cancellationToken);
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

    public static string CatalogDataFixturePath => FixturePath("catalog", "catalog.v1.data.sql");

    private static readonly Lazy<string> CatalogDataFixtureSql = new(static () =>
        File.ReadAllText(CatalogDataFixturePath, Encoding.UTF8));

    /// <summary>
    /// The hand-written reference for the web-role grants <c>migrate</c> applies, for
    /// comparison with its privilege snapshot.
    /// </summary>
    public async Task GrantWebPrivilegesAsync(
        CancellationToken cancellationToken = default)
    {
        const string sql = """
            GRANT USAGE ON SCHEMA grimoire_platform TO grimoire_web;
            GRANT SELECT ON TABLE grimoire_platform.__ef_migrations_history TO grimoire_web;
            GRANT SELECT ON TABLE grimoire_platform.database_marker TO grimoire_web;
            GRANT SELECT ON TABLE grimoire_platform.shape_versions TO grimoire_web;
            GRANT SELECT, INSERT ON TABLE grimoire_platform.data_protection_keys TO grimoire_web;
            GRANT USAGE, SELECT
                ON SEQUENCE grimoire_platform.data_protection_keys_id_seq
                TO grimoire_web;
            GRANT USAGE ON SCHEMA public TO grimoire_web;
            GRANT SELECT, INSERT, UPDATE ON TABLE public.users TO grimoire_web;
            GRANT SELECT, INSERT, UPDATE, DELETE ON TABLE public.external_identities TO grimoire_web;
            GRANT USAGE ON SCHEMA grimoire_identity TO grimoire_web;
            GRANT SELECT, INSERT, UPDATE, DELETE ON TABLE
                grimoire_identity.browser_sessions,
                grimoire_identity.one_time_tokens,
                grimoire_identity.openiddict_authorizations,
                grimoire_identity.openiddict_tokens
                TO grimoire_web;
            GRANT SELECT ON TABLE
                grimoire_identity.credentials,
                grimoire_identity.openiddict_applications,
                grimoire_identity.openiddict_scopes,
                grimoire_identity.__ef_migrations_history
                TO grimoire_web;
            GRANT USAGE ON SCHEMA grimoire_operations TO grimoire_web;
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
                TO grimoire_web;
            GRANT USAGE, SELECT ON SEQUENCE grimoire_operations.jobs_id_seq TO grimoire_web;
            GRANT SELECT ON TABLE grimoire_operations.__ef_migrations_history TO grimoire_web;
            GRANT SELECT, INSERT, UPDATE, DELETE ON TABLE
                public.catalog_imports,
                public.catalog_oracle_cards,
                public.catalog_pricing_refreshes,
                public.catalog_prints,
                public.catalog_refresh_signal_evaluations,
                public.catalog_sets
                TO grimoire_web;
            GRANT TEMPORARY ON DATABASE grimoire_test TO grimoire_web;
            GRANT SELECT, INSERT, UPDATE, DELETE ON TABLE public.cards TO grimoire_web;
            GRANT SELECT, INSERT, UPDATE, DELETE ON TABLE
                public.decks,
                public.deck_entries,
                public.deck_commanders
                TO grimoire_web;
            GRANT SELECT ON TABLE public.mtg_banlist_snapshots, public.mtg_banlist_entries TO grimoire_web;
            GRANT SELECT, INSERT, UPDATE ON TABLE public.collection_value_snapshots TO grimoire_web;
            GRANT SELECT, INSERT, DELETE ON TABLE public.collection_value_snapshot_positions TO grimoire_web;
            GRANT SELECT, INSERT ON TABLE public.product_events TO grimoire_web;
            GRANT SELECT, INSERT ON TABLE public.mtg_rulesets, public.mtg_rule_entries TO grimoire_web;
            GRANT SELECT, INSERT ON TABLE public.mtg_rule_texts TO grimoire_web;
            GRANT INSERT ON TABLE public.mtg_banlist_snapshots, public.mtg_banlist_entries TO grimoire_web;
            """;

        await ExecuteAdminAsync(sql, cancellationToken);
    }

    /// <summary>
    /// The settings every target mode reads, pointed at this fixture, plus the checked-in
    /// issuer and client manifest from the server's <c>appsettings.json</c>, so every
    /// <c>migrate</c> run reconciles the real manifest.
    /// </summary>
    public Dictionary<string, string?> ServerSettings()
    {
        var settings = new Dictionary<string, string?>
        {
            ["ConnectionStrings:Platform"] = WebConnectionString,
            ["ConnectionStrings:PlatformMigrations"] = MigratorConnectionString,
            ["Platform:WebRole"] = WebRole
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

    /// <summary>Runs the full <c>migrate</c>, including the marker, against the fixture database.</summary>
    internal Task MigrateAsync(
        CancellationToken cancellationToken,
        MigrationArguments? arguments = null,
        TestLogCollectorProvider? logs = null)
    {
        return ServerServices.MigrateAsync(
            ServerSettings(),
            cancellationToken,
            arguments,
            logs);
    }

    /// <summary>Applies only the platform EF migrations, as the migration role.</summary>
    public async Task ApplyPlatformMigrationsDirectlyAsync(CancellationToken cancellationToken)
    {
        var options = new DbContextOptionsBuilder<PlatformDbContext>();
        PlatformDbContextOptions.Configure(options, MigratorConnectionString);
        await using var context = new PlatformDbContext(options.Options);
        await context.Database.MigrateAsync(cancellationToken);
    }

    /// <summary>
    /// Builds every target object without <c>migrate</c>: the platform migrations, the
    /// identity shape's create DDL, the identity and Operations migrations, and
    /// the v1 catalog, collection, deck, analytics, and rules shapes' create DDL, as the migration
    /// role, with no marker, no shape-version row, and no grant.
    /// </summary>
    public async Task ApplyMigrationsDirectlyAsync(CancellationToken cancellationToken)
    {
        await ApplyPlatformMigrationsDirectlyAsync(cancellationToken);
        await using (var connection = new NpgsqlConnection(MigratorConnectionString))
        {
            await connection.OpenAsync(cancellationToken);
            await ExecuteAsync(connection, IdentityShapeDdl.CreateSql, cancellationToken);
        }

        var options = new DbContextOptionsBuilder<AccountsDbContext>();
        AccountsDbContextOptions.Configure(options, MigratorConnectionString);
        await using (var context = new AccountsDbContext(options.Options))
        {
            await context.Database.MigrateAsync(cancellationToken);
        }

        await ApplyOperationsMigrationsDirectlyAsync(cancellationToken);
        await ExecuteMigratorAsync(
            CatalogShapeDdl.ExtensionsSql + CatalogShapeDdl.CreateSql,
            cancellationToken);
        await ExecuteMigratorAsync(CollectionShapeDdl.CreateSql, cancellationToken);
        await ExecuteMigratorAsync(DeckShapeDdl.CreateSql, cancellationToken);
        await ExecuteMigratorAsync(AnalyticsShapeDdl.CreateSql, cancellationToken);
        await ExecuteMigratorAsync(RulesShapeDdl.CreateSql, cancellationToken);
        await ExecuteMigratorAsync(RulesTextShapeDdl.CreateSql, cancellationToken);
    }

    /// <summary>
    /// Applies only the <c>grimoire_operations</c> EF migrations (the job record and the
    /// Quartz.NET store), as the migration role, with no grant.
    /// </summary>
    public async Task ApplyOperationsMigrationsDirectlyAsync(CancellationToken cancellationToken)
    {
        var options = new DbContextOptionsBuilder<OperationsDbContext>();
        OperationsDbContextOptions.Configure(options, MigratorConnectionString);
        await using var context = new OperationsDbContext(options.Options);
        await context.Database.MigrateAsync(cancellationToken);
    }

    /// <summary>The fixture database's server identity, as the preflight prints it.</summary>
    public async Task<DatabaseIdentity> ReadDatabaseIdentityAsync(CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(AdminConnectionString);
        await connection.OpenAsync(cancellationToken);
        return await DatabaseIdentity.TryReadAsync(connection, null, cancellationToken)
            ?? throw new InvalidOperationException("The database identity is unreadable.");
    }

    /// <summary>A full schema-and-data <c>pg_dump</c> of the fixture database.</summary>
    public Task<string> DumpDatabaseAsync(CancellationToken cancellationToken)
    {
        return DumpAsync(DatabaseName, cancellationToken);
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
    /// Connects a logical-replication walsender, a non-client backend, to the fixture
    /// database as the migration role (temporarily granted <c>REPLICATION</c>, over the
    /// container's local socket), so the role can see its backend type. Disposing the
    /// result terminates it and takes the attribute back.
    /// </summary>
    public async Task<IAsyncDisposable> ConnectWalSenderAsync(CancellationToken cancellationToken)
    {
        await ExecuteClusterCommandAsync($"ALTER ROLE {MigratorRole} REPLICATION;", cancellationToken);
        var session = _container.ExecAsync(
            [
                "psql", "--no-psqlrc", "--username", MigratorRole,
                "--dbname", $"dbname={DatabaseName} replication=database application_name=walsender_test",
                "--command", "SELECT pg_sleep(120)"
            ],
            CancellationToken.None);
        var walSender = new WalSender(this, session);

        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(TimeSpan.FromSeconds(20));
        try
        {
            while (await ScalarAdminAsync<long>(WalSender.CountSql, limit.Token) == 0)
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

    private sealed class WalSender(PostgreSqlFixture fixture, Task session) : IAsyncDisposable
    {
        public const string CountSql = $"""
            SELECT count(*) FROM pg_catalog.pg_stat_activity
            WHERE datname = '{DatabaseName}' AND backend_type = 'walsender'
              AND application_name = 'walsender_test'
            """;

        public async ValueTask DisposeAsync()
        {
            await fixture.ExecuteClusterCommandAsync(
                """
                SELECT pg_catalog.pg_terminate_backend(pid) FROM pg_catalog.pg_stat_activity
                WHERE application_name = 'walsender_test';
                """,
                CancellationToken.None);
            try
            {
                await session.WaitAsync(TimeSpan.FromSeconds(20));
            }
            finally
            {
                await fixture.ExecuteClusterCommandAsync(
                    $"ALTER ROLE {MigratorRole} NOREPLICATION;",
                    CancellationToken.None);
            }
        }
    }

    public async Task ExecuteAdminAsync(string sql, CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(AdminConnectionString);
        await connection.OpenAsync(cancellationToken);
        await ExecuteAsync(connection, sql, cancellationToken);
    }

    public async Task<T> ScalarAdminAsync<T>(string sql, CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(AdminConnectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        return (T)(await command.ExecuteScalarAsync(cancellationToken))!;
    }

    /// <summary>
    /// Copies the fixture database to <see cref="RestoredDatabaseName"/> with
    /// <c>CREATE DATABASE ... TEMPLATE</c>, as a restore under a new name would, and
    /// returns the settings that point every application connection at the copy.
    /// </summary>
    public async Task<Dictionary<string, string?>> RestoreDatabaseCopyAsync(CancellationToken cancellationToken)
    {
        // The drop kills the old copy's sessions, and the copy needs no session on the template.
        ClearPools();
        await ExecuteClusterCommandAsync(
            $"DROP DATABASE IF EXISTS {RestoredDatabaseName} WITH (FORCE);",
            cancellationToken);
        await ExecuteClusterCommandAsync(
            $"CREATE DATABASE {RestoredDatabaseName} TEMPLATE {DatabaseName} OWNER {MigratorRole};",
            cancellationToken);
        await ExecuteClusterCommandAsync(
            $"GRANT CONNECT ON DATABASE {RestoredDatabaseName} TO {WebRole};",
            cancellationToken);

        var settings = ServerSettings();
        settings["ConnectionStrings:Platform"] =
            BuildConnectionString(RestoredDatabaseName, WebRole, WebPassword);
        settings["ConnectionStrings:PlatformMigrations"] =
            BuildConnectionString(RestoredDatabaseName, MigratorRole, MigratorPassword);
        return settings;
    }

    /// <summary>A full schema-and-data <c>pg_dump</c> of the restored copy.</summary>
    public Task<string> DumpRestoredDatabaseAsync(CancellationToken cancellationToken)
    {
        return DumpAsync(RestoredDatabaseName, cancellationToken);
    }

    /// <summary>A fixture-database connection string for another login role.</summary>
    public string BuildConnectionString(string username, string password)
    {
        return BuildConnectionString(DatabaseName, username, password);
    }

    public async Task<NpgsqlConnection> AcquireCatalogAccessExclusiveLockAsync(
        CancellationToken cancellationToken = default)
    {
        var connection = new NpgsqlConnection(AdminConnectionString);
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
            $"DROP DATABASE IF EXISTS {RestoredDatabaseName} WITH (FORCE);",
            cancellationToken);
        await ExecuteClusterCommandAsync(
            $"DROP DATABASE IF EXISTS {DatabaseName} WITH (FORCE);",
            cancellationToken);
        await ExecuteClusterCommandAsync($"DROP ROLE IF EXISTS {WebRole};", cancellationToken);
        await ExecuteClusterCommandAsync($"DROP ROLE IF EXISTS {MigratorRole};", cancellationToken);

        await ExecuteClusterCommandAsync(
            $"CREATE ROLE {MigratorRole} LOGIN PASSWORD '{MigratorPassword}' NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS;",
            cancellationToken);
        await ExecuteClusterCommandAsync(
            $"CREATE ROLE {WebRole} LOGIN PASSWORD '{WebPassword}' NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS;",
            cancellationToken);

        await ExecuteClusterCommandAsync(
            $"CREATE DATABASE {DatabaseName} OWNER {MigratorRole};",
            cancellationToken);
        await ExecuteClusterCommandAsync(
            $"REVOKE ALL ON DATABASE {DatabaseName} FROM PUBLIC;",
            cancellationToken);
        await ExecuteClusterCommandAsync(
            $"GRANT CONNECT ON DATABASE {DatabaseName} TO {WebRole};",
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

    private const string PrincipalSnapshotSql = """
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
        WHERE role_value.rolname IN ('grimoire_migrator', 'grimoire_web')
        UNION ALL
        SELECT format(
            'membership|%s|%s|%s',
            member.rolname,
            granted.rolname,
            membership.admin_option)
        FROM pg_catalog.pg_auth_members AS membership
        JOIN pg_catalog.pg_roles AS member ON member.oid = membership.member
        JOIN pg_catalog.pg_roles AS granted ON granted.oid = membership.roleid
        WHERE member.rolname IN ('grimoire_migrator', 'grimoire_web')
           OR granted.rolname IN ('grimoire_migrator', 'grimoire_web')
        UNION ALL
        SELECT format(
            'setting|%s|%s|%s',
            role_value.rolname,
            database_value.datname,
            array_to_string(setting_value.setconfig, ','))
        FROM pg_catalog.pg_db_role_setting AS setting_value
        JOIN pg_catalog.pg_roles AS role_value ON role_value.oid = setting_value.setrole
        JOIN pg_catalog.pg_database AS database_value ON database_value.oid = setting_value.setdatabase
        WHERE role_value.rolname IN ('grimoire_migrator', 'grimoire_web')
        UNION ALL
        SELECT format(
            'database|%s|%s|%s',
            database_value.datname,
            pg_catalog.pg_get_userbyid(database_value.datdba),
            COALESCE(database_value.datacl::text, '<null>'))
        FROM pg_catalog.pg_database AS database_value
        WHERE database_value.datname = 'grimoire_test';
        """;

    private const string GrantSnapshotSql = """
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

    private const string EffectivePrivilegeSnapshotSql = """
        SELECT concat_ws(
            '|',
            'effective',
            has_database_privilege('grimoire_web', 'grimoire_test', 'CONNECT'),
            has_schema_privilege('grimoire_web', 'grimoire_platform', 'USAGE'),
            has_schema_privilege('grimoire_web', 'grimoire_platform', 'CREATE'),
            has_table_privilege(
                'grimoire_web',
                'grimoire_platform.__ef_migrations_history',
                'SELECT'),
            has_table_privilege(
                'grimoire_web',
                'grimoire_platform.__ef_migrations_history',
                'INSERT'),
            has_table_privilege(
                'grimoire_web',
                'grimoire_platform.shape_versions',
                'SELECT'),
            has_table_privilege(
                'grimoire_web',
                'grimoire_platform.shape_versions',
                'INSERT'),
            has_table_privilege(
                'grimoire_web',
                'grimoire_platform.shape_versions',
                'UPDATE'),
            has_table_privilege(
                'grimoire_web',
                'grimoire_platform.shape_versions',
                'DELETE'),
            has_table_privilege(
                'grimoire_web',
                'grimoire_platform.shape_versions',
                'TRUNCATE'),
            has_table_privilege(
                'grimoire_web',
                'grimoire_platform.shape_versions',
                'REFERENCES'),
            has_table_privilege(
                'grimoire_web',
                'grimoire_platform.shape_versions',
                'TRIGGER'),
            has_table_privilege('grimoire_web', 'public.catalog_imports', 'SELECT'),
            has_table_privilege('grimoire_web', 'public.catalog_imports', 'INSERT'),
            has_table_privilege('grimoire_web', 'public.catalog_imports', 'UPDATE'),
            has_table_privilege('grimoire_web', 'public.catalog_imports', 'DELETE'),
            has_table_privilege('grimoire_web', 'public.catalog_imports', 'TRUNCATE'),
            has_table_privilege('grimoire_web', 'public.catalog_imports', 'REFERENCES'),
            has_table_privilege('grimoire_web', 'public.catalog_imports', 'TRIGGER'),
            has_table_privilege('grimoire_web', 'public.catalog_oracle_cards', 'SELECT'),
            has_table_privilege('grimoire_web', 'public.catalog_oracle_cards', 'INSERT'),
            has_table_privilege('grimoire_web', 'public.catalog_oracle_cards', 'UPDATE'),
            has_table_privilege('grimoire_web', 'public.catalog_oracle_cards', 'DELETE'),
            has_table_privilege('grimoire_web', 'public.catalog_oracle_cards', 'TRUNCATE'),
            has_table_privilege('grimoire_web', 'public.catalog_oracle_cards', 'REFERENCES'),
            has_table_privilege('grimoire_web', 'public.catalog_oracle_cards', 'TRIGGER'),
            has_table_privilege('grimoire_web', 'public.catalog_pricing_refreshes', 'SELECT'),
            has_table_privilege('grimoire_web', 'public.catalog_pricing_refreshes', 'INSERT'),
            has_table_privilege('grimoire_web', 'public.catalog_pricing_refreshes', 'UPDATE'),
            has_table_privilege('grimoire_web', 'public.catalog_pricing_refreshes', 'DELETE'),
            has_table_privilege('grimoire_web', 'public.catalog_pricing_refreshes', 'TRUNCATE'),
            has_table_privilege('grimoire_web', 'public.catalog_pricing_refreshes', 'REFERENCES'),
            has_table_privilege('grimoire_web', 'public.catalog_pricing_refreshes', 'TRIGGER'),
            has_table_privilege('grimoire_web', 'public.catalog_prints', 'SELECT'),
            has_table_privilege('grimoire_web', 'public.catalog_prints', 'INSERT'),
            has_table_privilege('grimoire_web', 'public.catalog_prints', 'UPDATE'),
            has_table_privilege('grimoire_web', 'public.catalog_prints', 'DELETE'),
            has_table_privilege('grimoire_web', 'public.catalog_prints', 'TRUNCATE'),
            has_table_privilege('grimoire_web', 'public.catalog_prints', 'REFERENCES'),
            has_table_privilege('grimoire_web', 'public.catalog_prints', 'TRIGGER'),
            has_table_privilege('grimoire_web', 'public.catalog_refresh_signal_evaluations', 'SELECT'),
            has_table_privilege('grimoire_web', 'public.catalog_refresh_signal_evaluations', 'INSERT'),
            has_table_privilege('grimoire_web', 'public.catalog_refresh_signal_evaluations', 'UPDATE'),
            has_table_privilege('grimoire_web', 'public.catalog_refresh_signal_evaluations', 'DELETE'),
            has_table_privilege('grimoire_web', 'public.catalog_refresh_signal_evaluations', 'TRUNCATE'),
            has_table_privilege('grimoire_web', 'public.catalog_refresh_signal_evaluations', 'REFERENCES'),
            has_table_privilege('grimoire_web', 'public.catalog_refresh_signal_evaluations', 'TRIGGER'),
            has_table_privilege('grimoire_web', 'public.catalog_sets', 'SELECT'),
            has_table_privilege('grimoire_web', 'public.catalog_sets', 'INSERT'),
            has_table_privilege('grimoire_web', 'public.catalog_sets', 'UPDATE'),
            has_table_privilege('grimoire_web', 'public.catalog_sets', 'DELETE'),
            has_table_privilege('grimoire_web', 'public.catalog_sets', 'TRUNCATE'),
            has_table_privilege('grimoire_web', 'public.catalog_sets', 'REFERENCES'),
            has_table_privilege('grimoire_web', 'public.catalog_sets', 'TRIGGER'),
            has_database_privilege('grimoire_web', 'grimoire_test', 'TEMPORARY'),
            has_database_privilege('grimoire_web', 'grimoire_test', 'CREATE'));
        """;

    private const string OwnershipAndSecurityFactsSql = """
        SELECT 'database.owner=' || pg_catalog.pg_get_userbyid(database_value.datdba)
        FROM pg_catalog.pg_database AS database_value
        WHERE database_value.datname = 'grimoire_test'
        UNION ALL
        SELECT 'role.' || role_value.rolname ||
               '=login:' || role_value.rolcanlogin::text ||
               ',super:' || role_value.rolsuper::text ||
               ',createdb:' || role_value.rolcreatedb::text ||
               ',createrole:' || role_value.rolcreaterole::text ||
               ',replication:' || role_value.rolreplication::text ||
               ',bypassrls:' || role_value.rolbypassrls::text
        FROM pg_catalog.pg_roles AS role_value
        WHERE role_value.rolname IN ('grimoire_migrator', 'grimoire_web')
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
               has_schema_privilege('grimoire_migrator', 'grimoire_platform', 'CREATE')::text
        UNION ALL
        SELECT 'web.database_connect=' ||
               has_database_privilege('grimoire_web', 'grimoire_test', 'CONNECT')::text
        UNION ALL
        SELECT 'web.schema_usage=' ||
               has_schema_privilege('grimoire_web', 'grimoire_platform', 'USAGE')::text
        UNION ALL
        SELECT 'web.schema_create=' ||
               has_schema_privilege('grimoire_web', 'grimoire_platform', 'CREATE')::text
        UNION ALL
        SELECT 'web.history_select=' || has_table_privilege(
            'grimoire_web',
            'grimoire_platform.__ef_migrations_history',
            'SELECT')::text
        UNION ALL
        SELECT 'web.history_insert=' || has_table_privilege(
            'grimoire_web',
            'grimoire_platform.__ef_migrations_history',
            'INSERT')::text
        UNION ALL
        SELECT 'web.shape_versions_select=' || has_table_privilege(
            'grimoire_web',
            'grimoire_platform.shape_versions',
            'SELECT')::text
        UNION ALL
        SELECT 'web.shape_versions_insert=' || has_table_privilege(
            'grimoire_web',
            'grimoire_platform.shape_versions',
            'INSERT')::text
        UNION ALL
        SELECT 'web.shape_versions_update=' || has_table_privilege(
            'grimoire_web',
            'grimoire_platform.shape_versions',
            'UPDATE')::text
        UNION ALL
        SELECT 'web.shape_versions_delete=' || has_table_privilege(
            'grimoire_web',
            'grimoire_platform.shape_versions',
            'DELETE')::text
        UNION ALL
        SELECT 'web.shape_versions_truncate=' || has_table_privilege(
            'grimoire_web',
            'grimoire_platform.shape_versions',
            'TRUNCATE')::text;
        """;
}

public sealed record SecuritySnapshot(
    string PrincipalsSha256,
    string GrantsAndOwnershipSha256,
    string EffectivePrivilegesSha256);
