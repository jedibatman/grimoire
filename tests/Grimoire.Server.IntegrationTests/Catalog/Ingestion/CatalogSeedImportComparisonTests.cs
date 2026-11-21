using System.Globalization;
using System.Text;
using Grimoire.Server.Features.Catalog.Internal.Ingestion;
using Grimoire.Server.Features.Catalog.Internal.Seed;
using Microsoft.Extensions.Logging.Abstractions;

namespace Grimoire.Server.IntegrationTests.Catalog.Ingestion;

/// <summary>
/// The committed seed bundle through the streaming reader, set resolution, print
/// normalization, and the finalize passes, with no database (tasks 4.2 and 4.3). The counts
/// must match the bundle's manifest. With <c>GRIMOIRE_PHOENIX_IMPORT_ROWS</c> set to the
/// output of the Phoenix dump script, <c>scripts/target/catalog-parity/import-rows.exs</c>
/// (Phoenix's own <c>print_row/4</c>, set family, skip summary, variation roots, and
/// featured print over the same files), every set, Oracle, and print line must match it
/// exactly. That directory's README shows how to run both.
/// </summary>
public sealed class CatalogSeedImportComparisonTests
{
    private const string PhoenixRowsVariable = "GRIMOIRE_PHOENIX_IMPORT_ROWS";
    private const string Null = "∅";

    [Fact]
    public async Task TheCommittedSeedImportsWithTheManifestCounts()
    {
        var bundle = new CatalogSeedBundle(IngestionTestSupport.CommittedSeedDirectory());
        var (lines, result, plan, sets) = await ImportAsync(bundle.CardsPath, bundle.SetsPath, new DateOnly(2026, 11, 20));
        using var manifest = System.Text.Json.JsonDocument.Parse(File.ReadAllBytes(bundle.ManifestPath));
        int Count(string name) => manifest.RootElement.GetProperty(name).GetInt32();

        Assert.Equal(Count("print_count"), result.ValidCount);
        Assert.Equal(Count("print_count"), plan.PrintCount);
        Assert.Equal(Count("oracle_count"), plan.OracleCount);
        Assert.Equal(Count("standard_family_print_count"), plan.StandardFamilyPrintCount);
        Assert.Equal(Count("set_count"), sets.Count);
        Assert.Equal(0, result.SkippedCount);
        Assert.Null(result.WarningSummary);
        Assert.Equal(sets.Count + plan.OracleCount + plan.PrintCount + 3, lines.Count);
    }

    /// <summary>
    /// Edge cases the seed lacks, against rows Phoenix's own code produced from the same
    /// files: skip summary order, duplicate ids, face names, image fallback, JSON-number and
    /// empty prices, finish flags, invalid dates, set fallbacks, parent and cyclic set
    /// families, variation chains, cycles, and outside parents, and the featured pick with
    /// special, preview, and non-Standard prints.
    /// </summary>
    [Fact]
    public async Task EdgeCasesMatchRowsPhoenixProducedFromTheSameFiles()
    {
        var expected = await File.ReadAllLinesAsync(FixturePath("phoenix-edge-rows.tsv"), TestContext.Current.CancellationToken);
        // The one designed difference ("Variation-cycle roots" in the design's deviation
        // table): Phoenix roots the 07 <-> 08 cycle at whichever print its unordered SELECT
        // visits first (08 here); the target always picks the smallest id, 07.
        foreach (var cycleMember in new[] { "c0000000-0000-4000-8000-000000000007", "c0000000-0000-4000-8000-000000000008" })
        {
            var index = Array.FindIndex(expected, line => line.StartsWith($"P\t{cycleMember}\t", StringComparison.Ordinal));
            Assert.EndsWith("\tc0000000-0000-4000-8000-000000000008", expected[index], StringComparison.Ordinal);
            expected[index] = expected[index][..expected[index].LastIndexOf('\t')] + "\tc0000000-0000-4000-8000-000000000007";
        }

        var (actual, _, _, _) = await ImportAsync(FixturePath("phoenix-edge-cards.json"), FixturePath("phoenix-edge-sets.json"), DumpDate(expected));

        AssertSameLines(expected, actual);
    }

    [Fact]
    public async Task TheCommittedSeedMatchesPhoenixRowForRow()
    {
        var phoenixPath = Environment.GetEnvironmentVariable(PhoenixRowsVariable);
        if (string.IsNullOrWhiteSpace(phoenixPath))
        {
            Assert.Skip($"Set {PhoenixRowsVariable} to a Phoenix dump of the committed seed to compare row for row.");
        }

        var expected = await File.ReadAllLinesAsync(phoenixPath, TestContext.Current.CancellationToken);
        var bundle = new CatalogSeedBundle(IngestionTestSupport.CommittedSeedDirectory());

        var (actual, _, _, _) = await ImportAsync(bundle.CardsPath, bundle.SetsPath, DumpDate(expected));

        AssertSameLines(expected, actual);
    }

    private static DateOnly DumpDate(string[] lines) =>
        DateOnly.ParseExact(lines[0]["D\t".Length..], "yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static string FixturePath(string name) => Path.Combine(
        IngestionTestSupport.RepositoryRoot(), "tests", "Grimoire.Server.IntegrationTests", "Catalog", "Ingestion", "Fixtures", name);

    private static void AssertSameLines(string[] expected, List<string> actual)
    {
        var mismatches = expected.Zip(actual).Where(pair => pair.First != pair.Second).Take(5).ToList();
        Assert.True(
            mismatches.Count == 0,
            string.Join("\n", mismatches.Select(pair => $"phoenix: {pair.First}\ntarget:  {pair.Second}")));
        Assert.Equal(expected.Length, actual.Count);
    }

    /// <summary>The canonical lines the Phoenix dump script writes, in the same order.</summary>
    private static async Task<(List<string> Lines, CatalogStreamResult Result, CatalogFinalizePlan Plan, CatalogResolvedSets Sets)> ImportAsync(
        string cardsPath,
        string setsPath,
        DateOnly today)
    {
        var sets = CatalogSetResolver.Load(await File.ReadAllBytesAsync(setsPath, TestContext.Current.CancellationToken));
        var sink = new LastOccurrenceSink();
        CatalogStreamResult result;
        await using (var cards = CatalogCardFileReader.OpenFile(cardsPath, out var format))
        {
            result = await CatalogCardStreamProcessor.ProcessAsync(cards, format, sets, sink, NullLogger.Instance, TestContext.Current.CancellationToken);
        }

        var plan = CatalogFinalizePlanner.Plan(result.Prints, today);

        var lines = new List<string>
        {
            "D\t" + today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            $"C\tprints={sink.Rows.Count}\tvalid={result.ValidCount}\toracles={plan.OracleCount}\tstandard={sink.Rows.Values.Count(row => row.IsStandardFamilyPrint)}\tsets={sets.Count}\tskipped={result.SkippedCount}",
            "W\t" + (result.WarningSummary ?? Null)
        };
        lines.AddRange(Sorted(sets.Rows.Select(SetLine)));
        lines.AddRange(Sorted(plan.Oracles.Select(oracle =>
            $"O\t{oracle.OracleCardId}\t{oracle.FeaturedPrintId}\t{oracle.PrintCount}\t{oracle.StandardFamilyPrintCount}")));
        lines.AddRange(Sorted(sink.Rows.Values.Select(row => PrintLine(
            row,
            plan.VariationRoots.TryGetValue(row.Id, out var root) ? root : row.VariationRootPrintId))));
        return (lines, result, plan, sets);
    }

    private static IEnumerable<string> Sorted(IEnumerable<string> lines) => lines.Order(StringComparer.Ordinal);

    private static string SetLine(ResolvedCatalogSet set) => Line(
        "S",
        set.Code,
        set.ScryfallId,
        set.Name,
        set.SetType,
        set.ReleasedAt,
        set.ParentSetCode,
        set.IconSvgUri,
        set.SearchUri,
        set.CardCount,
        set.Digital,
        set.StandardReleaseRootCode,
        set.IsMainlineStandardRelease,
        set.IsStandardReleaseMember);

    private static string PrintLine(NormalizedCatalogPrint row, Guid root) => Line(
        "P",
        row.Id,
        row.OracleCardId,
        row.Game,
        row.Provider,
        row.Name,
        string.Join('\u001f', row.FaceNames),
        row.SetCode,
        row.SetName,
        row.CollectorNumber,
        row.ReleasedAt,
        row.SetType,
        row.Layout,
        row.Rarity,
        row.PriceUsd,
        row.PriceUsdFoil,
        row.PriceUsdEtched,
        row.PriceEur,
        row.PriceEurFoil,
        row.PriceTix,
        row.IsNonfoilAvailable,
        row.IsFoilAvailable,
        row.IsEtchedAvailable,
        row.ScryfallUri,
        row.ImageUri,
        row.SearchText,
        row.ParentSetCode,
        row.IconSvgUri,
        row.StandardReleaseRootCode,
        row.IsStandardFamilyPrint,
        row.IsVariation,
        row.VariationOfPrintId,
        root);

    private static string Line(string tag, params object?[] values)
    {
        var line = new StringBuilder(tag);
        foreach (var value in values)
        {
            line.Append('\t').Append(value switch
            {
                null => Null,
                bool flag => flag ? "true" : "false",
                DateOnly date => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
                _ => value.ToString()
            });
        }

        return line.ToString();
    }

    /// <summary>Keeps the last occurrence of each print id, as staging does; payloads are dropped.</summary>
    private sealed class LastOccurrenceSink : ICatalogPrintSink
    {
        public Dictionary<Guid, NormalizedCatalogPrint> Rows { get; } = [];

        public ValueTask WriteAsync(NormalizedCatalogPrint row, int sourceOrdinal, CancellationToken cancellationToken)
        {
            Rows[row.Id] = row with { Payload = default };
            return ValueTask.CompletedTask;
        }
    }
}
