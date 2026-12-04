using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Grimoire.Server.Features.Catalog.Internal.Ingestion;
using Grimoire.Server.Features.Catalog.Internal.Scryfall;
using Grimoire.Server.Features.Catalog.Internal.Seed;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using static Grimoire.Server.IntegrationTests.Catalog.Ingestion.IngestionTestSupport;

namespace Grimoire.Server.IntegrationTests.Catalog.Ingestion;

/// <summary>
/// The host-only <c>catalog-seed-refresh</c> command over a stubbed Scryfall source: the
/// descending card order and the manifest, byte-deterministic output,
/// <c>.tmp</c> promotion with the manifest last, and the symbology copy rewrite.
/// </summary>
public sealed class CatalogSeedRefreshCommandTests : IDisposable
{
    private const string Oracle = "20000000-0000-4000-8000-000000000001";
    private const string OtherOracle = "20000000-0000-4000-8000-000000000002";

    private static readonly byte[] SetsBody = Encoding.UTF8.GetBytes(
        "{\"object\":\"list\",\"data\":[{\"code\":\"ldg\",\"name\":\"Legends\",\"set_type\":\"expansion\",\"released_at\":\"2020-01-01\"}],\"has_more\":false}");

    private static readonly byte[] SymbologyBody = Encoding.UTF8.GetBytes(
        "{\"object\":\"list\",\"data\":[{\"symbol\":\"{W}\",\"svg_uri\":\"https://svgs.scryfall.io/card-symbols/W.svg\",\"cmc\":1.0}]}");

    private readonly ScratchDirectory _scratch = new();
    private readonly RecordingScryfallSource _scryfall;

    public CatalogSeedRefreshCommandTests()
    {
        _scryfall = new RecordingScryfallSource(_scratch.Write("bulk.json", JsonArray(SortFixture())));
    }

    public void Dispose() => _scratch.Dispose();

    [Theory]
    [InlineData(new[] { "--output", "out" }, "out", null, false)]
    [InlineData(new[] { "--from-file", "cards.json", "--update-symbology-copy", "--output", "out" }, "out", "cards.json", true)]
    public void ArgumentsParse(string[] arguments, string output, string? fromFile, bool update)
    {
        Assert.True(CatalogSeedRefreshArguments.TryParse(arguments, out var parsed, out var error));
        Assert.Null(error);
        Assert.Equal(new CatalogSeedRefreshArguments(output, fromFile, update), parsed);
    }

    [Theory]
    [InlineData(new string[0], "--output is required.")]
    [InlineData(new[] { "--output" }, "--output requires a value.")]
    [InlineData(new[] { "--output", "out", "--from-file" }, "--from-file requires a value.")]
    [InlineData(new[] { "--output", "out", "--force" }, "Unknown argument --force.")]
    public void BadArgumentsAreRejectedWithUsage(string[] arguments, string message)
    {
        Assert.False(CatalogSeedRefreshArguments.TryParse(arguments, out var parsed, out var error));
        Assert.Null(parsed);
        Assert.StartsWith(message, error, StringComparison.Ordinal);
        Assert.EndsWith(CatalogSeedRefreshArguments.Usage, error, StringComparison.Ordinal);
    }

    /// <summary>
    /// The host registers only the database-free seed refresh services, so it builds under
    /// <c>Development</c>, where the generic host validates every registration on build; the
    /// full ingestion composition, with its database-bound services, would not.
    /// </summary>
    [Fact]
    public void TheHostBuildsWithDevelopmentValidation()
    {
        var builder = CatalogSeedRefreshHost.CreateBuilder(Environments.Development);
        Assert.True(builder.Environment.IsDevelopment());

        using (var host = builder.Build())
        {
            Assert.NotNull(host.Services.GetRequiredService<CatalogSeedRefreshCommand>());
            Assert.IsType<ScryfallHttpSource>(host.Services.GetRequiredService<IScryfallSource>());
        }

        var full = CatalogSeedRefreshHost.CreateBuilder(Environments.Development);
        full.Services.AddCatalogIngestion();
        Assert.Throws<AggregateException>(() => full.Build().Dispose());
    }

    [Fact]
    public async Task ALiveRefreshFetchesInOrderAndWritesTheBundle()
    {
        var output = _scratch.Combine("out");

        var result = await Command().RunAsync(new CatalogSeedRefreshArguments(output, null, false), TestContext.Current.CancellationToken);

        Assert.Equal(["bulk-data", "sets", "symbology", "download"], _scryfall.Calls);
        Assert.Equal(
            new CatalogSeedRefreshResult(
                OracleCount: 2,
                PrintCount: 6,
                StandardFamilyPrintCount: 5,
                SetCount: 1,
                SymbolCount: 1,
                "https://data.scryfall.io/default-cards/default-cards-20261120091011.json",
                "2026-11-20T09:10:11.654+00:00",
                "https://api.scryfall.com/sets",
                "2026-11-19T08:00:00Z",
                Convert.ToHexStringLower(SHA256.HashData(SetsBody))),
            result);
        Assert.Equal(
            [CatalogSeedBundle.CardsFileName, CatalogSeedBundle.ManifestFileName, CatalogSeedBundle.SetsFileName, CatalogSeedBundle.SymbologyFileName],
            Directory.GetFiles(output).Select(Path.GetFileName).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task CardsKeepEveryValidRowInDescendingOrder()
    {
        var output = _scratch.Combine("out");

        await Command().RunAsync(new CatalogSeedRefreshArguments(output, null, false), TestContext.Current.CancellationToken);

        // No release date sorts as 9999-12-31; a missing set type as "zzz"; equal keys keep
        // reversed input order, so the later duplicate comes first; the row missing its name
        // is dropped.
        Assert.Equal(
            ["undated", "2021", "2020-duplicate-second", "2020-duplicate-first", "2020-core", "other-oracle"],
            Markers(ReadCards(output)));
    }

    [Fact]
    public async Task RowsKeepTheirSourceBytesAndSetsAndSymbologyArePrettyPrinted()
    {
        var output = _scratch.Combine("out");

        await Command().RunAsync(new CatalogSeedRefreshArguments(output, null, false), TestContext.Current.CancellationToken);

        var source = JsonDocument.Parse(File.ReadAllBytes(_scryfall.BulkPath)).RootElement;
        var written = ReadCards(output);
        Assert.Equal(
            source.EnumerateArray().Single(card => Marker(card) == "2021").GetRawText(),
            written.EnumerateArray().Single(card => Marker(card) == "2021").GetRawText());
        Assert.Equal(
            "[\n  {\n    \"symbol\": \"{W}\",\n    \"svg_uri\": \"https://svgs.scryfall.io/card-symbols/W.svg\",\n    \"cmc\": 1.0\n  }\n]",
            File.ReadAllText(Path.Combine(output, CatalogSeedBundle.SymbologyFileName)));
        Assert.Equal(
            "[\n  {\n    \"code\": \"ldg\",\n    \"name\": \"Legends\",\n    \"set_type\": \"expansion\",\n    \"released_at\": \"2020-01-01\"\n  }\n]",
            File.ReadAllText(Path.Combine(output, CatalogSeedBundle.SetsFileName)));
    }

    [Fact]
    public async Task TheManifestHasItsKeysInSortedOrder()
    {
        var output = _scratch.Combine("out");

        await Command().RunAsync(new CatalogSeedRefreshArguments(output, null, false), TestContext.Current.CancellationToken);

        Assert.Equal(
            $$"""
            {
              "dataset_type": "default_cards",
              "game": "mtg",
              "generated_at": "2026-11-20T12:34:56Z",
              "oracle_count": 2,
              "print_count": 6,
              "provider": "scryfall",
              "selection": "full_default_cards",
              "set_count": 1,
              "sets_digest": "{{Convert.ToHexStringLower(SHA256.HashData(SetsBody))}}",
              "sets_source_uri": "https://api.scryfall.com/sets",
              "sets_updated_at": "2026-11-19T08:00:00Z",
              "source_download_uri": "https://data.scryfall.io/default-cards/default-cards-20261120091011.json",
              "source_updated_at": "2026-11-20T09:10:11.654+00:00",
              "standard_family_print_count": 5,
              "symbol_count": 1,
              "symbology_source_uri": "https://api.scryfall.com/symbology"
            }
            """.ReplaceLineEndings("\n"),
            File.ReadAllText(Path.Combine(output, CatalogSeedBundle.ManifestFileName)));
        var manifest = CatalogSeedManifest.Parse(File.ReadAllBytes(Path.Combine(output, CatalogSeedBundle.ManifestFileName)));
        Assert.Equal("full_default_cards", manifest.Selection);
    }

    [Fact]
    public async Task WithoutADateHeaderTheSetUpdateTimeIsTheClockInMicroseconds()
    {
        _scryfall.SetsDate = null;

        var result = await Command().RunAsync(new CatalogSeedRefreshArguments(_scratch.Combine("out"), null, false), TestContext.Current.CancellationToken);

        Assert.Equal("2026-11-20T12:34:56.789000Z", result.SetsUpdatedAt);
    }

    [Fact]
    public async Task TwoRunsWithTheSameInputsAreByteIdentical()
    {
        var first = _scratch.Combine("first");
        var second = _scratch.Combine("second");

        await Command().RunAsync(new CatalogSeedRefreshArguments(first, null, false), TestContext.Current.CancellationToken);
        await Command().RunAsync(new CatalogSeedRefreshArguments(second, null, false), TestContext.Current.CancellationToken);

        foreach (var name in Directory.GetFiles(first).Select(Path.GetFileName))
        {
            Assert.Equal(File.ReadAllBytes(Path.Combine(first, name!)), File.ReadAllBytes(Path.Combine(second, name!)));
        }

        Assert.Equal(4, Directory.GetFiles(second).Length);
    }

    [Fact]
    public async Task AFailedWriteLeavesTheEarlierManifestAndNoTemporaryFiles()
    {
        var output = _scratch.Combine("out");
        await Command().RunAsync(new CatalogSeedRefreshArguments(output, null, false), TestContext.Current.CancellationToken);
        var manifest = File.ReadAllBytes(Path.Combine(output, CatalogSeedBundle.ManifestFileName));

        // Block the symbology rename: the cards and sets are promoted independently, and
        // the manifest, written last, keeps describing the earlier bundle.
        File.Delete(Path.Combine(output, CatalogSeedBundle.SymbologyFileName));
        Directory.CreateDirectory(Path.Combine(output, CatalogSeedBundle.SymbologyFileName));
        var later = new CatalogSeedRefreshCommand(_scryfall, new FixedTimeProvider(FixedNow.AddDays(1)), NullLogger<CatalogSeedRefreshCommand>.Instance, _scratch.Combine("copy.json"));

        await Assert.ThrowsAnyAsync<IOException>(() =>
            later.RunAsync(new CatalogSeedRefreshArguments(output, null, false), TestContext.Current.CancellationToken));

        Assert.Equal(manifest, File.ReadAllBytes(Path.Combine(output, CatalogSeedBundle.ManifestFileName)));
        Assert.DoesNotContain(Directory.GetFiles(output), path => path.EndsWith(".tmp", StringComparison.Ordinal));
    }

    [Fact]
    public async Task UpdatingTheSymbologyCopyRewritesItWithTheNewSeedBytes()
    {
        var output = _scratch.Combine("out");
        var copy = _scratch.Write("copy.json", "stale"u8.ToArray());

        await Command(copy).RunAsync(new CatalogSeedRefreshArguments(output, null, UpdateSymbologyCopy: true), TestContext.Current.CancellationToken);

        Assert.Equal(File.ReadAllBytes(Path.Combine(output, CatalogSeedBundle.SymbologyFileName)), File.ReadAllBytes(copy));
        Assert.False(File.Exists(copy + ".tmp"));
    }

    [Fact]
    public async Task WithoutTheFlagTheSymbologyCopyIsUntouched()
    {
        var copy = _scratch.Write("copy.json", "stale"u8.ToArray());

        await Command(copy).RunAsync(new CatalogSeedRefreshArguments(_scratch.Combine("out"), null, false), TestContext.Current.CancellationToken);

        Assert.Equal("stale", File.ReadAllText(copy));
    }

    [Fact]
    public async Task ALocalCardFileSkipsTheBulkFetchAndDownload()
    {
        var cards = _scratch.Write("default-cards-20260601213601.json.gz", Gzip(JsonArray(SortFixture())));
        File.SetLastWriteTimeUtc(cards, new DateTime(2026, 6, 1, 21, 36, 1, 654, DateTimeKind.Utc));

        var result = await Command().RunAsync(new CatalogSeedRefreshArguments(_scratch.Combine("out"), cards, false), TestContext.Current.CancellationToken);

        Assert.Equal(["sets", "symbology"], _scryfall.Calls);
        Assert.Equal("https://data.scryfall.io/default-cards/default-cards-20260601213601.json", result.SourceDownloadUri);
        Assert.Equal("2026-06-01T21:36:01Z", result.SourceUpdatedAt);
        Assert.Equal(6, result.PrintCount);
    }

    [Fact]
    public async Task ReversiblePrintsAreKeptAndCountedUnderTheirFacesOracleId()
    {
        var cards = _scratch.Write("reversible.json", JsonArray(ReversibleCards()));
        var output = _scratch.Combine("out");

        var result = await Command().RunAsync(new CatalogSeedRefreshArguments(output, cards, false), TestContext.Current.CancellationToken);

        Assert.Equal((3, 2), (result.PrintCount, result.OracleCount));
        using var manifest = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(output, CatalogSeedBundle.ManifestFileName)));
        Assert.Equal((3, 2), (manifest.RootElement.GetProperty("print_count").GetInt32(), manifest.RootElement.GetProperty("oracle_count").GetInt32()));
        Assert.Equal(
            new[] { ReversibleIds.OvergrownTombEcl350, ReversibleIds.EstridSld1327, ReversibleIds.EstridC18 }.Order(StringComparer.Ordinal),
            ReadCards(output).EnumerateArray().Select(static card => card.GetProperty("id").GetString()!).Order(StringComparer.Ordinal));
    }

    [Theory]
    [InlineData("default-cards-20260601.json", "https://data.scryfall.io/default-cards/default-cards-20260601.json")]
    [InlineData("default-cards-x.y.json.gz", "https://data.scryfall.io/default-cards/default-cards-x.y.json")]
    [InlineData("cards.json", "local://cards.json")]
    [InlineData("default-cards-.json", "local://default-cards-.json")]
    [InlineData("default-cards-20261121100620.jsonl.gz", "https://data.scryfall.io/default-cards/default-cards-20261121100620.jsonl.gz")]
    [InlineData("default-cards-20261121100620.jsonl", "https://data.scryfall.io/default-cards/default-cards-20261121100620.jsonl.gz")]
    public void LocalCardFileNamesMapToDownloadUris(string name, string expected)
    {
        var path = _scratch.Write(name, "[]"u8.ToArray());

        Assert.Equal(expected, CatalogSeedRefreshCommand.LocalCardsDataset(path).DownloadUri);
    }

    private CatalogSeedRefreshCommand Command(string? symbologyCopy = null) =>
        new(_scryfall, new FixedTimeProvider(FixedNow), NullLogger<CatalogSeedRefreshCommand>.Instance, symbologyCopy ?? _scratch.Combine("copy.json"));

    private static JsonObject[] SortFixture()
    {
        static JsonObject Marked(string id, string marker, string oracle, IDictionary<string, JsonNode?>? extra = null)
        {
            var card = Card(id, oracle, extra: extra);
            card["marker"] = marker;
            return card;
        }

        static Dictionary<string, JsonNode?> Dated2020() => new() { ["released_at"] = "2020-01-01" };

        return
        [
            Marked("00000000-0000-4000-8000-000000000001", "2020-duplicate-first", Oracle, Dated2020()),
            Marked("00000000-0000-4000-8000-000000000002", "2021", Oracle, new Dictionary<string, JsonNode?> { ["released_at"] = "2021-01-01" }),
            Marked("00000000-0000-4000-8000-000000000003", "undated", Oracle),
            Marked("00000000-0000-4000-8000-000000000004", "no-name", Oracle, new Dictionary<string, JsonNode?> { ["name"] = null }),
            Marked("00000000-0000-4000-8000-000000000001", "2020-duplicate-second", Oracle, Dated2020()),
            Marked("00000000-0000-4000-8000-000000000005", "2020-core", Oracle, new Dictionary<string, JsonNode?>
            {
                ["released_at"] = "2020-01-01",
                ["set_type"] = "core"
            }),
            Marked("00000000-0000-4000-8000-000000000006", "other-oracle", OtherOracle, new Dictionary<string, JsonNode?>
            {
                ["released_at"] = "1993-01-01",
                ["set"] = "lea"
            })
        ];
    }

    private static JsonElement ReadCards(string output)
    {
        using var gzip = new GZipStream(File.OpenRead(Path.Combine(output, CatalogSeedBundle.CardsFileName)), CompressionMode.Decompress);
        return JsonDocument.Parse(gzip).RootElement.Clone();
    }

    private static string? Marker(JsonElement card) => card.GetProperty("marker").GetString();

    private static List<string?> Markers(JsonElement cards) => [.. cards.EnumerateArray().Select(Marker)];

    private sealed class RecordingScryfallSource(string bulkPath) : IScryfallSource
    {
        public string BulkPath => bulkPath;

        public DateTimeOffset? SetsDate { get; set; } = new DateTimeOffset(2026, 11, 19, 8, 0, 0, TimeSpan.Zero);

        public List<string> Calls { get; } = [];

        public Task<ScryfallBulkDataset> FetchBulkDatasetAsync(string datasetType, CancellationToken cancellationToken)
        {
            Calls.Add("bulk-data");
            return Task.FromResult(new ScryfallBulkDataset(
                datasetType,
                "https://data.scryfall.io/default-cards/default-cards-20261120091011.json",
                "2026-11-20T09:10:11.654+00:00",
                1,
                default));
        }

        public Task<ScryfallFetchedDocument> FetchSetsAsync(CancellationToken cancellationToken)
        {
            Calls.Add("sets");
            return Task.FromResult(new ScryfallFetchedDocument(
                "https://api.scryfall.com/sets",
                SetsBody,
                SetsDate,
                Convert.ToHexStringLower(SHA256.HashData(SetsBody))));
        }

        public Task<ScryfallFetchedDocument> FetchSymbologyAsync(CancellationToken cancellationToken)
        {
            Calls.Add("symbology");
            return Task.FromResult(new ScryfallFetchedDocument(
                "https://api.scryfall.com/symbology",
                SymbologyBody,
                null,
                Convert.ToHexStringLower(SHA256.HashData(SymbologyBody))));
        }

        public Task<ScryfallCachedBulkFile> EnsureBulkFileAsync(ScryfallBulkDataset dataset, CancellationToken cancellationToken)
        {
            Calls.Add("download");
            return Task.FromResult(new ScryfallCachedBulkFile(bulkPath, Reused: true));
        }
    }
}
