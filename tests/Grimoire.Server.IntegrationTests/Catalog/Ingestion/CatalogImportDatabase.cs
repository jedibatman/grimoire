using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Catalog.Internal.Ingestion;
using Grimoire.Server.Features.Catalog.Internal.Persistence;
using Grimoire.Server.Features.Catalog.Internal.Scryfall;
using Grimoire.Server.Features.Catalog.Internal.Seed;
using Grimoire.Server.Infrastructure.Persistence;
using Grimoire.Server.Infrastructure.Persistence.TargetDatabase;
using Grimoire.Server.IntegrationTests.Diagnostics;
using Grimoire.Server.IntegrationTests.Persistence;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Hosting.Internal;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;

namespace Grimoire.Server.IntegrationTests.Catalog.Ingestion;

/// <summary>One <c>catalog_imports</c> row as the import tests read it.</summary>
internal sealed record CatalogAuditRow(
    Guid Id,
    string SourceKind,
    string Status,
    string? Selection,
    string? DownloadUri,
    DateTime? SourceUpdatedAt,
    long? Size,
    string? SetsSourceUri,
    DateTime? SetsUpdatedAt,
    string? SetsDigest,
    int? CardCount,
    int? OracleCount,
    int? PrintCount,
    int? StandardFamilyPrintCount,
    int? SetCount,
    int SkippedCount,
    string? WarningSummary,
    string? ErrorSummary,
    DateTime StartedAt,
    DateTime? FinishedAt,
    DateTime InsertedAt,
    DateTime UpdatedAt,
    long? TargetJobId);

/// <summary>A clock a test moves.</summary>
internal sealed class MutableClock(DateTimeOffset now) : TimeProvider
{
    public DateTimeOffset Now { get; set; } = now;

    public override DateTimeOffset GetUtcNow() => Now;
}

/// <summary>
/// A migrated target database behind the guarded web-role one-shot provider (the role
/// <c>catalog-bootstrap</c> runs as), with the import engine wired to a scratch seed bundle,
/// a scratch import and cache directory, a stub Scryfall, and a test clock.
/// </summary>
internal sealed class CatalogImportDatabase : IAsyncDisposable
{
    public const string BulkUri = "https://data.example.test/default-cards/default-cards-20261120.json";
    public const string BulkPath = "/default-cards/default-cards-20261120.json";

    private CatalogImportDatabase(PostgreSqlFixture fixture, ServiceProvider services, ScratchDirectory scratch, StubScryfallHandler scryfall, MutableClock clock, TestLogCollectorProvider logs)
    {
        Logs = logs;
        Fixture = fixture;
        Services = services;
        Scratch = scratch;
        Scryfall = scryfall;
        Clock = clock;
    }

    public PostgreSqlFixture Fixture { get; }

    public ServiceProvider Services { get; }

    public ScratchDirectory Scratch { get; }

    public StubScryfallHandler Scryfall { get; }

    public MutableClock Clock { get; }

    public TestLogCollectorProvider Logs { get; }

    public string SeedDirectory => Scratch.Combine("seed");

    public string ImportDirectory => Scratch.Combine("imports");

    public string CacheDirectory => Scratch.Combine("cache");

    public CatalogImportService Imports => Services.GetRequiredService<CatalogImportService>();

    public CatalogBootstrapCommand Bootstrap => (CatalogBootstrapCommand)Services.GetRequiredService<ICatalogBootstrapCommand>();

    public static async Task<CatalogImportDatabase> CreateAsync(
        PostgreSqlFixture fixture,
        CancellationToken cancellationToken,
        string? seedDirectory = null,
        bool runGuard = true)
    {
        await fixture.ResetAsync(cancellationToken);
        await fixture.MigrateAsync(cancellationToken);
        return await ConnectAsync(fixture, cancellationToken, seedDirectory, runGuard);
    }

    /// <summary>A provider over the database as it is, without a reset.</summary>
    public static async Task<CatalogImportDatabase> ConnectAsync(
        PostgreSqlFixture fixture,
        CancellationToken cancellationToken,
        string? seedDirectory = null,
        bool runGuard = true)
    {
        var scratch = new ScratchDirectory();
        Directory.CreateDirectory(scratch.Combine("imports"));
        Directory.CreateDirectory(scratch.Combine("seed"));
        var scryfall = new StubScryfallHandler();
        var clock = new MutableClock(IngestionTestSupport.FixedNow);
        var settings = fixture.TargetSettings();
        settings["Catalog:SeedDirectory"] = seedDirectory ?? scratch.Combine("seed");
        settings["Catalog:ImportDirectory"] = scratch.Combine("imports");
        settings["Catalog:CacheDirectory"] = scratch.Combine("cache");

        var logs = new TestLogCollectorProvider();
        var services = TargetServices.Create(TargetRuntimeMode.CatalogBootstrap, settings, logs, clock, services => AddCatalogSeams(services, scryfall));
        var database = new CatalogImportDatabase(fixture, services, scratch, scryfall, clock, logs);
        try
        {
            if (runGuard)
            {
                await services.GetRequiredService<TargetOneShotGuard>().RunAsync(cancellationToken);
            }

            return database;
        }
        catch
        {
            await database.DisposeAsync();
            throw;
        }
    }

    /// <summary>The host environment and the stub Scryfall, registered before production so they win.</summary>
    public static void AddCatalogSeams(IServiceCollection services, StubScryfallHandler scryfall)
    {
        services.AddSingleton<IHostEnvironment>(new HostingEnvironment
        {
            ApplicationName = "Grimoire.Server",
            EnvironmentName = Environments.Development,
            ContentRootPath = Path.Combine(IngestionTestSupport.RepositoryRoot(), "src", "backend", "Grimoire.Server")
        });
        services.AddSingleton<IScryfallSource>(provider => new ScryfallHttpSource(
            new StubHttpClientFactory(scryfall),
            provider.GetRequiredService<IOptions<CatalogIngestionOptions>>(),
            provider.GetRequiredService<ILogger<ScryfallHttpSource>>()));
    }

    /// <summary>Stubs <c>/bulk-data</c>, the bulk file, and <c>/sets</c> for a live snapshot.</summary>
    public void StubLiveSnapshot(byte[] cards, byte[] sets, string? updatedAt = "2026-11-20T09:10:11.654+00:00", DateTimeOffset? setsDate = null)
    {
        var metadata = new JsonObject
        {
            ["type"] = "default_cards",
            ["download_uri"] = BulkUri,
            ["updated_at"] = updatedAt,
            ["size"] = cards.Length
        };
        Scryfall.Json("/bulk-data", Encoding.UTF8.GetBytes(new JsonObject { ["data"] = new JsonArray(metadata) }.ToJsonString()));
        Scryfall.Json(BulkPath, cards);
        Scryfall.Json("/sets", sets, setsDate);
    }

    /// <summary>Writes a seed bundle: gzipped cards, sets, empty symbology, and a manifest last.</summary>
    public static void WriteSeedBundle(string directory, byte[] cards, byte[] sets, string sourceUpdatedAt = "2026-06-01T21:36:01.654+00:00")
    {
        Directory.CreateDirectory(directory);
        File.WriteAllBytes(Path.Combine(directory, CatalogSeedBundle.CardsFileName), IngestionTestSupport.Gzip(cards));
        File.WriteAllBytes(Path.Combine(directory, CatalogSeedBundle.SetsFileName), sets);
        File.WriteAllBytes(Path.Combine(directory, CatalogSeedBundle.SymbologyFileName), "[]"u8.ToArray());
        var manifest = new JsonObject
        {
            ["dataset_type"] = "default_cards",
            ["game"] = "mtg",
            ["generated_at"] = "2026-06-01T23:44:57Z",
            ["provider"] = "scryfall",
            ["selection"] = "full_default_cards",
            ["sets_digest"] = Convert.ToHexStringLower(SHA256.HashData(sets)),
            ["sets_source_uri"] = "https://api.scryfall.com/sets",
            ["sets_updated_at"] = "2026-06-01T23:44:22Z",
            ["source_download_uri"] = "https://data.scryfall.io/default-cards/default-cards-20260601213601.json",
            ["source_updated_at"] = sourceUpdatedAt
        };
        File.WriteAllText(Path.Combine(directory, CatalogSeedBundle.ManifestFileName), manifest.ToJsonString());
    }

    public void WriteSeedBundle(byte[] cards, byte[] sets, string sourceUpdatedAt = "2026-06-01T21:36:01.654+00:00") =>
        WriteSeedBundle(SeedDirectory, cards, sets, sourceUpdatedAt);

    public string WriteImportFile(string name, byte[] bytes) => Scratch.Write(Path.Combine("imports", name), bytes);

    public Task<CatalogImportResult> SnapshotAsync(CancellationToken cancellationToken, bool force = false, string? fromFile = null, string? setsFromFile = null) =>
        Imports.RunAsync(
            new CatalogSourceRequest("snapshot", force, fromFile, setsFromFile),
            new CatalogImportRun(CatalogImportService.JobRoute),
            cancellationToken);

    public Task<CatalogImportResult> SeedAsync(CancellationToken cancellationToken, bool force = false) =>
        Imports.RunAsync(
            new CatalogSourceRequest("seed", force),
            new CatalogImportRun(CatalogImportService.BootstrapRoute),
            cancellationToken);

    public async Task<IReadOnlyList<CatalogAuditRow>> AuditsAsync(CancellationToken cancellationToken)
    {
        await using var connection = await OpenAdminAsync(cancellationToken);
        await using var command = new NpgsqlCommand(
            """
            SELECT id, source_kind, status, selection, download_uri, source_updated_at, size,
                   sets_source_uri, sets_updated_at, sets_digest, card_count, oracle_count,
                   print_count, standard_family_print_count, set_count, skipped_count,
                   warning_summary, error_summary, started_at, finished_at, inserted_at,
                   updated_at, target_job_id
            FROM public.catalog_imports
            ORDER BY inserted_at, started_at, id
            """,
            connection);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var rows = new List<CatalogAuditRow>();
        while (await reader.ReadAsync(cancellationToken))
        {
            rows.Add(new CatalogAuditRow(
                reader.GetGuid(0),
                reader.GetString(1),
                reader.GetString(2),
                Nullable<string>(reader, 3),
                Nullable<string>(reader, 4),
                reader.IsDBNull(5) ? null : reader.GetDateTime(5),
                reader.IsDBNull(6) ? null : reader.GetInt64(6),
                Nullable<string>(reader, 7),
                reader.IsDBNull(8) ? null : reader.GetDateTime(8),
                Nullable<string>(reader, 9),
                reader.IsDBNull(10) ? null : reader.GetInt32(10),
                reader.IsDBNull(11) ? null : reader.GetInt32(11),
                reader.IsDBNull(12) ? null : reader.GetInt32(12),
                reader.IsDBNull(13) ? null : reader.GetInt32(13),
                reader.IsDBNull(14) ? null : reader.GetInt32(14),
                reader.GetInt32(15),
                Nullable<string>(reader, 16),
                Nullable<string>(reader, 17),
                reader.GetDateTime(18),
                reader.IsDBNull(19) ? null : reader.GetDateTime(19),
                reader.GetDateTime(20),
                reader.GetDateTime(21),
                reader.IsDBNull(22) ? null : reader.GetInt64(22)));
        }

        return rows;
    }

    /// <summary>A digest of the provider's sets, Oracle concepts, and prints: the catalog an import replaces.</summary>
    public Task<string> CatalogDigestAsync(CancellationToken cancellationToken) =>
        ScalarAsync<string>(
            """
            SELECT md5(
                (SELECT COALESCE(string_agg(t::text, '|' ORDER BY t.code), '') FROM public.catalog_sets AS t) || '#' ||
                (SELECT COALESCE(string_agg(t::text, '|' ORDER BY t.id), '') FROM public.catalog_oracle_cards AS t) || '#' ||
                (SELECT COALESCE(string_agg(t::text, '|' ORDER BY t.id), '') FROM public.catalog_prints AS t))
            """,
            cancellationToken);

    public async Task<IReadOnlyList<string>> PrintIdsAsync(CancellationToken cancellationToken)
    {
        var ids = await ScalarAsync<Guid[]?>("SELECT array_agg(id ORDER BY id) FROM public.catalog_prints", cancellationToken);
        return [.. (ids ?? []).Select(static id => id.ToString())];
    }

    public Task<long> CountAsync(string table, CancellationToken cancellationToken) =>
        ScalarAsync<long>($"SELECT count(*) FROM {table}", cancellationToken);

    public async Task<T> ScalarAsync<T>(string sql, CancellationToken cancellationToken)
    {
        await using var connection = await OpenAdminAsync(cancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        var value = await command.ExecuteScalarAsync(cancellationToken);
        return value is DBNull ? default! : (T)value!;
    }

    public async Task ExecuteAsync(string sql, CancellationToken cancellationToken)
    {
        await using var connection = await OpenAdminAsync(cancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    /// <summary>
    /// Inserts a completed audit as another writer would have, copying the provenance of the
    /// run's own <c>started</c> row, or a completed <c>full_default_cards</c> snapshot.
    /// </summary>
    public Task InsertCompletedLikeStartedAsync(CancellationToken cancellationToken) =>
        ExecuteAsync(
            """
            INSERT INTO public.catalog_imports (
                id, game, provider, dataset_type, source_kind, selection, download_uri,
                source_updated_at, size, sets_source_uri, sets_updated_at, sets_digest, status,
                started_at, finished_at, inserted_at, updated_at)
            SELECT gen_random_uuid(), game, provider, dataset_type, source_kind, selection,
                   download_uri, source_updated_at, size, sets_source_uri, sets_updated_at,
                   sets_digest, 'completed', started_at, started_at, inserted_at, updated_at
            FROM public.catalog_imports
            WHERE status = 'started'
            """,
            cancellationToken);

    public Task InsertCompletedSnapshotAsync(CancellationToken cancellationToken, string selection = "full_default_cards") =>
        ExecuteAsync(
            $"""
            INSERT INTO public.catalog_imports (
                id, game, provider, dataset_type, source_kind, selection, download_uri,
                source_updated_at, size, status, started_at, finished_at, inserted_at, updated_at)
            VALUES (
                gen_random_uuid(), 'mtg', 'scryfall', 'default_cards', 'snapshot', '{selection}',
                'https://data.example.test/other.json', '2026-11-01 00:00:00', 1, 'completed',
                '2026-11-01 00:00:00', '2026-11-01 00:00:00', '2026-11-01 00:00:00', '2026-11-01 00:00:00')
            """,
            cancellationToken);

    /// <summary>Holds the catalog write lock on its own connection until disposed.</summary>
    public async Task<NpgsqlConnection> HoldWriteLockAsync(CancellationToken cancellationToken)
    {
        var connection = await OpenAdminAsync(cancellationToken);
        await using var command = new NpgsqlCommand("BEGIN; SELECT pg_advisory_xact_lock(@key);", connection);
        command.Parameters.AddWithValue("key", CatalogWriteLock.Key);
        await command.ExecuteNonQueryAsync(cancellationToken);
        return connection;
    }

    /// <summary>Waits until some backend waits for the catalog write lock.</summary>
    public async Task WaitForLockWaiterAsync(CancellationToken cancellationToken)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(TimeSpan.FromSeconds(60));
        while (await ScalarAsync<long>(
            "SELECT count(*) FROM pg_catalog.pg_locks WHERE locktype = 'advisory' AND NOT granted",
            limit.Token) == 0)
        {
            await Task.Delay(50, limit.Token);
        }
    }

    public async Task<NpgsqlConnection> OpenAdminAsync(CancellationToken cancellationToken)
    {
        var builder = new NpgsqlConnectionStringBuilder(Fixture.TargetAdminConnectionString) { Pooling = false };
        var connection = new NpgsqlConnection(builder.ConnectionString);
        await connection.OpenAsync(cancellationToken);
        return connection;
    }

    public static DateTime Seconds(DateTimeOffset instant) =>
        new(instant.UtcDateTime.Ticks - (instant.UtcDateTime.Ticks % TimeSpan.TicksPerSecond), DateTimeKind.Unspecified);

    public static string Iso(DateTime value) => value.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture);

    private static T? Nullable<T>(NpgsqlDataReader reader, int ordinal)
        where T : class =>
        reader.IsDBNull(ordinal) ? null : reader.GetFieldValue<T>(ordinal);

    public async ValueTask DisposeAsync()
    {
        await Services.DisposeAsync();
        Scratch.Dispose();
    }
}
