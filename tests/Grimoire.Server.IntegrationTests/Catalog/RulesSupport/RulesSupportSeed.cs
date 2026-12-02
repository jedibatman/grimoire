using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Grimoire.Server.Features.Catalog.Internal.DeckSupport;
using Grimoire.Server.Features.Catalog.Internal.Ingestion;
using Grimoire.Server.Features.Catalog.Internal.Rules;
using Grimoire.Server.IntegrationTests.Catalog.Ingestion;

namespace Grimoire.Server.IntegrationTests.Catalog.RulesSupport;

/// <summary>The committed catalog seed, read as the stored rows the server's facts path maps.</summary>
internal static class RulesSupportSeed
{
    public static string Directory { get; } = Path.Combine(IngestionTestSupport.RepositoryRoot(), "src", "catalog-seed", "mtg");

    public static string ManifestPath => Path.Combine(Directory, "rules_support_manifest.jsonl");

    /// <summary>The first print of each Oracle card in the seed, as the stored row <c>CatalogDeckCards.Facts</c> reads.</summary>
    public static List<CatalogDeckCards.CardRow> FirstPrintRows()
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var rows = new List<CatalogDeckCards.CardRow>();
        using var file = File.OpenRead(Path.Combine(Directory, "default_cards_seed.json.gz"));
        using var gzip = new GZipStream(file, CompressionMode.Decompress);
        var index = 0;
        foreach (var print in JsonSerializer.DeserializeAsyncEnumerable<JsonElement>(gzip).ToBlockingEnumerable())
        {
            var payload = new ProviderPayload(print);
            if (payload.GetString("oracle_id") is not { Length: > 0 } oracleId || !seen.Add(oracleId))
            {
                index++;
                continue;
            }

            var raw = print.GetRawText();
            var faceNames = CatalogPrintNormalizer.Normalize(payload, Encoding.UTF8.GetBytes(raw), CatalogResolvedSets.Empty, index++).FaceNames;
            rows.Add(new CatalogDeckCards.CardRow(
                Guid.Parse(oracleId, CultureInfo.InvariantCulture),
                payload.GetString("name")!,
                [.. faceNames],
                raw,
                null, null, null, null, null, null, null, null, null, null, null, null, null));
        }

        return rows;
    }
}
