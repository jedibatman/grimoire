using System.IO.Compression;
using System.Text.Json;
using Grimoire.Server.Features.Catalog.Internal.Scryfall;
using Grimoire.Server.Features.Catalog.Internal.Seed;
using Microsoft.Extensions.Logging.Abstractions;
using static Grimoire.Server.IntegrationTests.Catalog.Ingestion.IngestionTestSupport;

namespace Grimoire.Server.IntegrationTests.Catalog.Ingestion;

/// <summary>
/// Task 4.3, opt-in: <c>catalog-seed-refresh</c> against the bundle Phoenix's
/// <c>SeedBuilder.refresh_mtg_seed/1</c> wrote from the same card file and the same local
/// Scryfall stub (<c>SCRYFALL_API_BASE_URL</c>). Decoded rows and their order must match,
/// and so must every manifest field except <c>generated_at</c> (the clock) and
/// <c>sets_digest</c> (the target hashes the fetched bytes, design Decision 10).
/// </summary>
/// <remarks>
/// Set <c>GRIMOIRE_SEED_COMPARISON_STUB_URL</c>, <c>GRIMOIRE_SEED_COMPARISON_CARDS</c>, and
/// <c>GRIMOIRE_SEED_COMPARISON_PHOENIX_DIR</c>; the target bundle is written to a
/// <c>target</c> directory beside the Phoenix one.
/// </remarks>
public sealed class CatalogSeedRefreshPhoenixComparisonTests
{
    private static readonly string[] UncomparedManifestKeys = ["generated_at", "sets_digest"];

    [Fact]
    public async Task TheTargetBundleMatchesPhoenixSeedBuilderOutput()
    {
        var stubUrl = Environment.GetEnvironmentVariable("GRIMOIRE_SEED_COMPARISON_STUB_URL");
        var cards = Environment.GetEnvironmentVariable("GRIMOIRE_SEED_COMPARISON_CARDS");
        var phoenix = Environment.GetEnvironmentVariable("GRIMOIRE_SEED_COMPARISON_PHOENIX_DIR");
        if (string.IsNullOrWhiteSpace(stubUrl) || string.IsNullOrWhiteSpace(cards) || string.IsNullOrWhiteSpace(phoenix))
        {
            Assert.Skip("Set the GRIMOIRE_SEED_COMPARISON_* variables to compare with a Phoenix SeedBuilder bundle.");
        }

        var target = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(phoenix))!, "target");
        using var handler = new SocketsHttpHandler { AutomaticDecompression = System.Net.DecompressionMethods.All };
        var source = new ScryfallHttpSource(
            new StubHttpClientFactory(handler),
            Options(cacheDirectory: Path.Combine(target, ".cache"), apiBaseUrl: stubUrl),
            NullLogger<ScryfallHttpSource>.Instance);
        var command = new CatalogSeedRefreshCommand(
            source,
            new FixedTimeProvider(FixedNow),
            NullLogger<CatalogSeedRefreshCommand>.Instance,
            Path.Combine(target, "symbology-copy.json"));

        await command.RunAsync(new CatalogSeedRefreshArguments(target, cards, UpdateSymbologyCopy: false), TestContext.Current.CancellationToken);

        AssertRowsEqual(ReadGzip(Path.Combine(phoenix, CatalogSeedBundle.CardsFileName)), ReadGzip(Path.Combine(target, CatalogSeedBundle.CardsFileName)), "card");
        foreach (var name in new[] { CatalogSeedBundle.SetsFileName, CatalogSeedBundle.SymbologyFileName })
        {
            AssertRowsEqual(Read(Path.Combine(phoenix, name)), Read(Path.Combine(target, name)), name);
        }

        var expected = Read(Path.Combine(phoenix, CatalogSeedBundle.ManifestFileName)).RootElement;
        var actual = Read(Path.Combine(target, CatalogSeedBundle.ManifestFileName)).RootElement;
        Assert.Equal(
            expected.EnumerateObject().Select(property => property.Name),
            actual.EnumerateObject().Select(property => property.Name));
        foreach (var property in expected.EnumerateObject().Where(property => !UncomparedManifestKeys.Contains(property.Name)))
        {
            JsonAssert.SemanticallyEqual(property.Value, actual.GetProperty(property.Name), "manifest " + property.Name);
        }
    }

    private static void AssertRowsEqual(JsonDocument expected, JsonDocument actual, string context)
    {
        Assert.Equal(expected.RootElement.GetArrayLength(), actual.RootElement.GetArrayLength());
        var index = 0;
        foreach (var (left, right) in expected.RootElement.EnumerateArray().Zip(actual.RootElement.EnumerateArray()))
        {
            JsonAssert.SemanticallyEqual(left, right, $"{context} {index++}");
        }
    }

    private static JsonDocument Read(string path) => JsonDocument.Parse(File.ReadAllBytes(path));

    private static JsonDocument ReadGzip(string path)
    {
        using var gzip = new GZipStream(File.OpenRead(path), CompressionMode.Decompress);
        return JsonDocument.Parse(gzip, new JsonDocumentOptions { MaxDepth = 256 });
    }
}
