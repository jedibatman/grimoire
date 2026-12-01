using System.Collections.Immutable;
using System.Text.Json;
using System.Text.RegularExpressions;
using Grimoire.GameRules.Compilation;
using Grimoire.GameRules.Tests.Compilation.Seed;

namespace Grimoire.GameRules.Tests.Compilation.Gate;

/// <summary>
/// The switch gate of design Decision 1, over the pinned set and the committed v1 manifest: every
/// pinned card is <c>same</c> and <c>covered</c> except the 13 cost-unpayable exceptions, nothing is
/// <c>records_differ</c> or <c>provider_only</c>, and every gain is listed for review. It is deleted in
/// slice D with the comparison field.
/// </summary>
public sealed partial class CompiledSwitchGateTests(ITestOutputHelper output)
{
    /// <summary>The cost-unpayable exceptions, pinned by Oracle ID (design Decision 1's table).</summary>
    private static readonly ImmutableSortedSet<string> Exceptions = ImmutableSortedSet.Create(
        StringComparer.Ordinal,
        "03220765-8a9d-4d4a-88d5-98df975ce13c",
        "03e04034-48b5-4f1f-9859-2b46dedf4d8b",
        "12a9a9a4-6b8c-48a1-833f-457a7ece8e7e",
        "2fcb1c1c-6157-4955-b899-e8a8b337d188",
        "4503d0fb-842d-49f1-9769-8509ff0f2ce1",
        "45f2af87-0235-49f8-a63d-370faff3a097",
        "4de340bf-eab6-4066-896d-7084a9c13c2d",
        "69ae765d-03c9-46d9-bdad-8e5936df9616",
        "6eabebdf-c1a3-4789-a67f-859f0957c5df",
        "a5207cb5-7519-4802-85c5-ac8c4313693e",
        "ae2329a1-e37b-44aa-8766-077910fa1197",
        "b7523824-8c3e-4735-8fbc-6a5f99d1e1ac",
        "f1534fbf-eab6-4f12-8037-e71d6861b636");

    private static ParsedManifest Committed => SupportManifestBuilder.Parse(File.ReadAllText(SupportManifestBuilder.ManifestPath));

    [Fact]
    public void ThePinnedSetIsKeptExceptTheCostUnpayableExceptions()
    {
        var rows = Committed.Rows.ToLookup(static row => row.OracleId, StringComparer.Ordinal);
        var costs = CatalogSeedReader.CommittedCommanderLegalCards.ToDictionary(static card => card.OracleCardId, PrintedCosts, StringComparer.Ordinal);
        var failures = new List<string>();

        var pinned = SupportedSet.OracleIds;

        Assert.Equal(13, Exceptions.Count);
        Assert.Subset(pinned.ToHashSet(StringComparer.Ordinal), Exceptions.ToHashSet(StringComparer.Ordinal));
        foreach (var id in pinned)
        {
            var card = rows[id].ToImmutableArray();
            if (card.IsEmpty)
            {
                failures.Add(id + ": no manifest row");
                continue;
            }

            if (card.Any(static row => row.Comparison != "same"))
            {
                failures.Add(id + ": comparison " + string.Join(",", card.Select(static row => row.Comparison)));
            }
            else if (Exceptions.Contains(id))
            {
                if (!costs.TryGetValue(id, out var cost) || !UnpayableSymbol().IsMatch(cost))
                {
                    failures.Add(id + ": exception without a hybrid, Phyrexian, or snow symbol in " + cost);
                }

                if (card.Any(static row => row.Tier != SupportTiers.NotSupported || TierReasonCodes(row) is not [SupportTierReasons.ScenarioCostUnpayable]))
                {
                    failures.Add(id + ": exception is not not_supported with scenario_cost_unpayable alone");
                }
            }
            else if (card.Any(static row => row.Tier != SupportTiers.Covered))
            {
                failures.Add(id + " " + card[0].Name + ": " + string.Join(",", card.SelectMany(static row => TierReasonCodes(row))));
            }
        }

        output.WriteLine("Pinned " + SupportedSet.Count + ", kept " + (SupportedSet.Count - Exceptions.Count - failures.Count) + ", exceptions " + Exceptions.Count + ", failures " + failures.Count);
        Assert.Empty(failures);
    }

    [Fact]
    public void NoCardDiffersOrIsProviderOnlyAndEveryGainIsListed()
    {
        var manifest = Committed;
        var pinned = SupportedSet.OracleIds.ToHashSet(StringComparer.Ordinal);
        Assert.DoesNotContain(manifest.Rows, static row => row.Comparison is "records_differ" or "provider_only");

        var gains = manifest.Rows
            .GroupBy(static row => row.OracleId, StringComparer.Ordinal)
            .Where(static card => card.All(static row => row.Comparison == "compiler_only" && row.Tier == SupportTiers.Covered))
            .Select(static card => card.Key + " " + card.First().Name)
            .ToImmutableArray();
        output.WriteLine("Gains " + gains.Length);
        foreach (var gain in gains)
        {
            output.WriteLine(gain);
        }

        Assert.DoesNotContain(gains, gain => pinned.Contains(gain[..36]));
    }

    [Theory]
    [InlineData("{B/G}{R}", true)]
    [InlineData("{2}{U/P}", true)]
    [InlineData("{2/R}", true)]
    [InlineData("{S}{G}", true)]
    [InlineData("{X}{G}", false)]
    [InlineData("{3}{W}{W}", false)]
    [InlineData("", false)]
    public void TheExceptionCheckReadsOnlyHybridPhyrexianAndSnowSymbols(string cost, bool unpayable) =>
        Assert.Equal(unpayable, UnpayableSymbol().IsMatch(cost));

    private static string PrintedCosts(Grimoire.GameRules.Snapshots.CatalogCardFacts card) =>
        string.Concat([card.PayloadManaCost ?? string.Empty, .. (card.CardFaces ?? []).Select(static face => face.ManaCost ?? string.Empty)]);

    private static ImmutableArray<string> TierReasonCodes(ManifestRow row)
    {
        using var document = JsonDocument.Parse(row.Line);
        return [.. document.RootElement.GetProperty("tierReasons").EnumerateArray().Select(static reason => reason.GetProperty("code").GetString()!)];
    }

    [GeneratedRegex(@"\{[^}]*/[^}]*\}|\{S\}", RegexOptions.CultureInvariant)]
    private static partial Regex UnpayableSymbol();
}
