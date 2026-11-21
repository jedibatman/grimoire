using System.Data;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Grimoire.Server.Features.Catalog.Internal.Persistence;
using Grimoire.Server.Features.Catalog.Internal.Scryfall;
using Grimoire.Server.Features.Operations.Contracts;
using Grimoire.Server.Infrastructure.Persistence;
using Grimoire.Server.Infrastructure.Persistence.TargetDatabase;
using Grimoire.Server.IntegrationTests.Diagnostics;
using Grimoire.Server.IntegrationTests.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Npgsql;

namespace Grimoire.Server.IntegrationTests.Catalog.Summaries;

/// <summary>
/// Lane R's database host: a reset, migrated target database; the production registrations
/// for one runtime mode with a fake clock, a scripted Scryfall source, and a temporary import
/// directory; and the readiness gate opened, so catalog writes are allowed. Web mode builds
/// the enqueuer's scheduler on first use and never starts it, so nothing runs a job.
/// </summary>
internal sealed class RecurringWorkTestHost : IAsyncDisposable
{
    /// <summary>The fixed start: 2026-06-01 12:00:00 UTC.</summary>
    public static readonly DateTimeOffset Start = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);

    private RecurringWorkTestHost(PostgreSqlFixture fixture, string directory)
    {
        Fixture = fixture;
        Directory = directory;
    }

    public PostgreSqlFixture Fixture { get; }

    /// <summary>The configured import directory, removed on dispose.</summary>
    public string Directory { get; }

    public FakeTimeProvider Clock { get; } = new(Start);

    public FakeScryfallSource Scryfall { get; } = new();

    public TestLogCollectorProvider Logs { get; } = new();

    public ServiceProvider Services { get; private set; } = null!;

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    public static async Task<RecurringWorkTestHost> CreateAsync(
        PostgreSqlFixture fixture,
        Action<IServiceCollection>? configure = null,
        TargetRuntimeMode mode = TargetRuntimeMode.Web)
    {
        await fixture.ResetAsync(Cancellation);
        await fixture.MigrateAsync(Cancellation);

        var directory = System.IO.Directory.CreateTempSubdirectory("grimoire-recurring-").FullName;
        var host = new RecurringWorkTestHost(fixture, directory);
        var settings = fixture.TargetSettings();
        settings["Catalog:ImportDirectory"] = directory;
        settings["Catalog:CacheDirectory"] = Path.Combine(directory, "cache");
        host.Services = TargetServices.Create(mode, settings, host.Logs, host.Clock, services =>
        {
            // The production composition declares catalog.refresh (Lane I's real handler), so
            // a signal can enqueue its snapshot job. Web mode never runs it.
            services.AddSingleton<IScryfallSource>(host.Scryfall);
            configure?.Invoke(services);
        });

        var readiness = await host.Services.GetRequiredService<TargetReadinessMonitor>().CheckNowAsync(Cancellation);
        Assert.Equal(TargetReadinessState.Open, readiness.State);
        return host;
    }

    public T Get<T>()
        where T : notnull => Services.GetRequiredService<T>();

    public Task SeedAsync(string sql) => Fixture.ExecuteTargetMigratorAsync(sql, Cancellation);

    public Task<T> ScalarAsync<T>(string sql) => Fixture.ScalarTargetAdminAsync<T>(sql, Cancellation);

    public async Task<CatalogDbContext> ContextAsync() =>
        await Get<IDbContextFactory<CatalogDbContext>>().CreateDbContextAsync(Cancellation);

    public async Task<List<CatalogPricingRefreshRow>> PricingAuditsAsync()
    {
        await using var context = await ContextAsync();
        return await context.PricingRefreshes.AsNoTracking().OrderBy(static row => row.InsertedAt).ThenBy(static row => row.StartedAt).ToListAsync(Cancellation);
    }

    public async Task<List<CatalogRefreshSignalEvaluationRow>> EvaluationsAsync()
    {
        await using var context = await ContextAsync();
        return await context.RefreshSignalEvaluations.AsNoTracking().OrderBy(static row => row.InsertedAt).ToListAsync(Cancellation);
    }

    public async Task<CatalogPrintRow> PrintAsync(Guid id)
    {
        await using var context = await ContextAsync();
        return await context.Prints.AsNoTracking().SingleAsync(print => print.Id == id, Cancellation);
    }

    public async Task<IReadOnlyList<JobSummary>> JobsAsync(string kind) =>
        await Get<IJobReader>().ListAsync(new JobListQuery(Kinds: [kind]), Cancellation);

    /// <summary>Enqueues on its own committed <c>READ COMMITTED</c> transaction.</summary>
    public async Task<JobSummary> EnqueueAsync<TArgs>(string kind, TArgs args, string? uniqueKey)
    {
        await using var connection = new NpgsqlConnection(Get<TargetPlatformConnection>().ConnectionString);
        await connection.OpenAsync(Cancellation);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, Cancellation);
        using var result = await Get<IJobEnqueuer>().EnqueueAsync(transaction, new JobRequest<TArgs>(kind, args, uniqueKey), Cancellation);
        await transaction.CommitAsync(Cancellation);
        return result.Job;
    }

    /// <summary>Writes <paramref name="cards"/> as a JSON array file in the import directory.</summary>
    public string WriteCardFile(string name, params JsonNode[] cards)
    {
        var path = Path.Combine(Directory, name);
        File.WriteAllText(path, new JsonArray([.. cards.Select(static card => card.DeepClone())]).ToJsonString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        return path;
    }

    /// <summary>A gzipped JSON Lines card file, as Scryfall's <c>jsonl_download_uri</c> serves.</summary>
    public string WriteJsonLinesCardFile(string name, params JsonNode[] cards)
    {
        var path = Path.Combine(Directory, name);
        using (var gzip = new System.IO.Compression.GZipStream(File.Create(path), System.IO.Compression.CompressionLevel.Fastest))
        {
            gzip.Write(Encoding.UTF8.GetBytes(string.Concat(cards.Select(static card => card.ToJsonString() + "\n"))));
        }

        return path;
    }

    public IEnumerable<CapturedLogEntry> Events(int id) => Logs.Entries.Where(entry => entry.EventId.Id == id);

    public async ValueTask DisposeAsync()
    {
        await Services.DisposeAsync();
        try
        {
            System.IO.Directory.Delete(Directory, recursive: true);
        }
        catch (IOException)
        {
        }
    }
}

/// <summary>A scripted <see cref="IScryfallSource"/>; each call counts and may fail.</summary>
internal sealed class FakeScryfallSource : IScryfallSource
{
    public string BulkJson { get; set; } = Bulk("https://data.scryfall.io/default-cards/default-cards-1.json", "2026-05-31T09:00:00.000+00:00", 1000);

    public Exception? BulkFailure { get; set; }

    public byte[] SetsBody { get; set; } = Encoding.UTF8.GetBytes("[]");

    public DateTimeOffset? SetsResponseDate { get; set; } = new DateTimeOffset(2026, 6, 1, 11, 59, 30, TimeSpan.Zero);

    public Exception? SetsFailure { get; set; }

    /// <summary>The file <see cref="EnsureBulkFileAsync"/> returns.</summary>
    public string? BulkFilePath { get; set; }

    public int BulkFetches { get; private set; }

    public int SetsFetches { get; private set; }

    public int Downloads { get; private set; }

    /// <summary>
    /// A <c>default_cards</c> row; <paramref name="jsonLines"/> writes Scryfall's current
    /// <c>jsonl_download_uri</c> and <c>compressed_size</c> fields instead of Phoenix's.
    /// </summary>
    public static string Bulk(string? downloadUri, string? updatedAt, long? size, bool jsonLines = false)
    {
        var row = new JsonObject { ["object"] = "bulk_data", ["type"] = "default_cards" };
        if (downloadUri is not null)
        {
            row[jsonLines ? ScryfallBulkFields.JsonLinesDownloadUri : ScryfallBulkFields.DownloadUri] = downloadUri;
        }

        if (updatedAt is not null)
        {
            row["updated_at"] = updatedAt;
        }

        if (size is not null)
        {
            row[jsonLines ? ScryfallBulkFields.CompressedSize : ScryfallBulkFields.Size] = size;
        }

        return row.ToJsonString();
    }

    public static byte[] SetsDocument(params JsonObject[] sets) =>
        Encoding.UTF8.GetBytes(new JsonObject { ["object"] = "list", ["data"] = new JsonArray([.. sets]) }.ToJsonString());

    public static JsonObject Set(string code, string setType = "expansion", string? releasedAt = "2026-01-01", string? parent = null)
    {
        var set = new JsonObject
        {
            ["object"] = "set",
            ["id"] = Guid.NewGuid().ToString(),
            ["code"] = code,
            ["name"] = code.ToUpperInvariant() + " Set",
            ["set_type"] = setType,
            ["released_at"] = releasedAt
        };
        if (parent is not null)
        {
            set["parent_set_code"] = parent;
        }

        return set;
    }

    public Task<ScryfallBulkDataset> FetchBulkDatasetAsync(string datasetType, CancellationToken cancellationToken)
    {
        BulkFetches++;
        if (BulkFailure is not null)
        {
            throw BulkFailure;
        }

        using var document = JsonDocument.Parse(BulkJson);
        var root = document.RootElement;
        var (uriField, sizeField) = ScryfallBulkFields.Pair(root);
        return Task.FromResult(new ScryfallBulkDataset(
            datasetType,
            root.TryGetProperty(uriField, out var uri) && uri.ValueKind == JsonValueKind.String ? uri.GetString() : null,
            root.TryGetProperty("updated_at", out var stamp) && stamp.ValueKind == JsonValueKind.String ? stamp.GetString() : null,
            root.TryGetProperty(sizeField, out var size) && size.ValueKind == JsonValueKind.Number && size.TryGetInt64(out var bytes) ? bytes : null,
            Encoding.UTF8.GetBytes(BulkJson)));
    }

    public Task<ScryfallFetchedDocument> FetchSetsAsync(CancellationToken cancellationToken)
    {
        SetsFetches++;
        if (SetsFailure is not null)
        {
            throw SetsFailure;
        }

        return Task.FromResult(new ScryfallFetchedDocument("https://api.scryfall.com/sets", SetsBody, SetsResponseDate, "digest"));
    }

    public Task<ScryfallFetchedDocument> FetchSymbologyAsync(CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    public Task<ScryfallCachedBulkFile> EnsureBulkFileAsync(ScryfallBulkDataset dataset, CancellationToken cancellationToken)
    {
        Downloads++;
        return Task.FromResult(new ScryfallCachedBulkFile(
            BulkFilePath ?? throw new ScryfallSourceException("No bulk file is scripted."),
            false));
    }
}

/// <summary>SQL builders for the catalog rows Lane R's tests seed, as the migration role.</summary>
internal static class RecurringWorkSeed
{
    public static readonly Guid OracleId = Guid.Parse("00000000-0000-0000-0000-0000000000aa");

    public static string Timestamp(DateTimeOffset? value) =>
        value is { } instant
            ? "TIMESTAMP '" + instant.UtcDateTime.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) + "'"
            : "NULL";

    public static string Text(string? value) => value is null ? "NULL" : "'" + value.Replace("'", "''", StringComparison.Ordinal) + "'";

    public static string Number(decimal? value) =>
        value is { } number ? number.ToString(CultureInfo.InvariantCulture) : "NULL";

    /// <summary>A catalog import audit; a completed one with a positive set count makes the catalog ready.</summary>
    public static string Import(
        Guid id,
        string status = "completed",
        string sourceKind = "snapshot",
        DateTimeOffset? finishedAt = null,
        DateTimeOffset? insertedAt = null,
        string? downloadUri = "https://data.scryfall.io/default-cards/default-cards-1.json",
        DateTimeOffset? sourceUpdatedAt = null,
        long? size = 1000,
        int? setCount = 1,
        long? targetJobId = null,
        string? errorSummary = null)
    {
        var inserted = insertedAt ?? finishedAt ?? RecurringWorkTestHost.Start.AddDays(-1);
        return $"""
            INSERT INTO public.catalog_imports
                (id, game, provider, dataset_type, download_uri, source_updated_at, size, status, started_at, finished_at,
                 inserted_at, updated_at, source_kind, selection, set_count, target_job_id, error_summary)
            VALUES ('{id}', 'mtg', 'scryfall', 'default_cards', {Text(downloadUri)},
                    {Timestamp(sourceUpdatedAt ?? new DateTimeOffset(2026, 5, 31, 9, 0, 0, TimeSpan.Zero))}, {size?.ToString(CultureInfo.InvariantCulture) ?? "NULL"},
                    {Text(status)}, {Timestamp(inserted)}, {Timestamp(finishedAt)}, {Timestamp(inserted)}, {Timestamp(inserted)},
                    {Text(sourceKind)}, 'full_default_cards', {setCount?.ToString(CultureInfo.InvariantCulture) ?? "NULL"},
                    {targetJobId?.ToString(CultureInfo.InvariantCulture) ?? "NULL"}, {Text(errorSummary)});
            """;
    }

    public static string Set(
        string code,
        string setType = "expansion",
        string? releasedAt = "2026-01-01",
        string? parent = null,
        string? root = null,
        bool mainline = true,
        bool member = true)
    {
        var released = releasedAt is null ? "NULL" : $"DATE '{releasedAt}'";
        return $"""
            INSERT INTO public.catalog_sets
                (code, scryfall_id, name, set_type, released_at, parent_set_code, standard_release_root_code,
                 is_mainline_standard_release, is_standard_release_member, inserted_at, updated_at)
            VALUES ({Text(code)}, '{Guid.NewGuid()}', {Text(code + " Set")}, {Text(setType)}, {released}, {Text(parent)},
                    {Text(root ?? (mainline ? code : null))}, {(mainline ? "true" : "false")}, {(member ? "true" : "false")},
                    TIMESTAMP '2026-01-01 00:00:00', TIMESTAMP '2026-01-01 00:00:00');
            """;
    }

    public static string Oracle() => $"""
        INSERT INTO public.catalog_oracle_cards (id, game, provider, name, search_text, payload, inserted_at, updated_at)
        VALUES ('{OracleId}', 'mtg', 'scryfall', 'Card', 'card', '{"{}"}'::jsonb, TIMESTAMP '2026-01-01 00:00:00', TIMESTAMP '2026-01-01 00:00:00');
        """;

    /// <summary>A print with stored prices, flags, and payload; <c>updated_at</c> is 2026-01-01.</summary>
    public static string Print(
        Guid id,
        decimal? usd = null,
        decimal? usdFoil = null,
        decimal? eur = null,
        bool nonfoil = false,
        bool foil = false,
        bool etched = false,
        string payload = "{}",
        string game = "mtg")
    {
        return $"""
            INSERT INTO public.catalog_prints
                (id, oracle_card_id, game, provider, name, set_code, set_name, collector_number, search_text, payload,
                 inserted_at, updated_at, price_usd, price_usd_foil, price_eur,
                 is_nonfoil_available, is_foil_available, is_etched_available)
            VALUES ('{id}', '{OracleId}', {Text(game)}, 'scryfall', 'Card', 'TST', 'Test Set', '1', 'card', {Text(payload)}::jsonb,
                    TIMESTAMP '2026-01-01 00:00:00', TIMESTAMP '2026-01-01 00:00:00', {Number(usd)}, {Number(usdFoil)}, {Number(eur)},
                    {(nonfoil ? "true" : "false")}, {(foil ? "true" : "false")}, {(etched ? "true" : "false")});
            """;
    }

    /// <summary>A pricing audit row.</summary>
    public static string PricingRefresh(
        Guid id,
        string status,
        DateTimeOffset startedAt,
        DateTimeOffset? finishedAt,
        string? downloadUri = "https://data.scryfall.io/default-cards/default-cards-1.json",
        DateTimeOffset? sourceUpdatedAt = null,
        long? size = 1000,
        long? targetJobId = null,
        string? errorSummary = null)
    {
        return $"""
            INSERT INTO public.catalog_pricing_refreshes
                (id, game, provider, dataset_type, download_uri, source_updated_at, size, status, error_summary,
                 started_at, finished_at, inserted_at, updated_at, target_job_id)
            VALUES ('{id}', 'mtg', 'scryfall', 'default_cards', {Text(downloadUri)},
                    {Timestamp(sourceUpdatedAt ?? new DateTimeOffset(2026, 5, 31, 9, 0, 0, TimeSpan.Zero))},
                    {size?.ToString(CultureInfo.InvariantCulture) ?? "NULL"}, {Text(status)}, {Text(errorSummary)},
                    {Timestamp(startedAt)}, {Timestamp(finishedAt)}, {Timestamp(startedAt)}, {Timestamp(startedAt)},
                    {targetJobId?.ToString(CultureInfo.InvariantCulture) ?? "NULL"});
            """;
    }

    /// <summary>A scryfall card source element with the pricing fields.</summary>
    public static JsonObject Card(
        Guid id,
        string? usd = null,
        string? usdFoil = null,
        string? eur = null,
        string[]? finishes = null,
        JsonObject? extraPrices = null)
    {
        var prices = new JsonObject { ["usd"] = usd, ["usd_foil"] = usdFoil, ["eur"] = eur };
        if (extraPrices is not null)
        {
            foreach (var (key, value) in extraPrices)
            {
                prices[key] = value?.DeepClone();
            }
        }

        return new JsonObject
        {
            ["object"] = "card",
            ["id"] = id.ToString(),
            ["oracle_id"] = OracleId.ToString(),
            ["name"] = "Card",
            ["set"] = "tst",
            ["collector_number"] = "1",
            ["prices"] = prices,
            ["finishes"] = new JsonArray([.. (finishes ?? ["nonfoil"]).Select(static finish => JsonValue.Create(finish))])
        };
    }
}
