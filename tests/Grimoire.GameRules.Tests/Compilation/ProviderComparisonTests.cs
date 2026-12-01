using Grimoire.GameRules.Canonical;
using Grimoire.GameRules.Capabilities;
using Grimoire.GameRules.Compilation;
using Grimoire.GameRules.Snapshots;
using Grimoire.GameRules.Tests.Compilation.Seed;

namespace Grimoire.GameRules.Tests.Compilation;

public sealed class ProviderComparisonTests
{
    /// <summary>One card per pattern family, a basic land, and both Wastes, by Oracle ID.</summary>
    private static readonly (string OracleId, string Name)[] SameCardRows =
    [
        ("6eb74f6e-1c9d-4caf-a0d8-fa472d435346", "Abbey Griffin"), // CombatKeywords
        ("db85ba13-f00d-4cdd-99e1-22a4d39c8837", "Giant Strength"), // SimpleAuras
        ("c6a3a882-a127-4590-93d7-679ef4313efe", "Elvish Visionary"), // EnterDrawTriggers
        ("86e3c86c-d50e-4aa9-b080-f68b6afee87c", "Alpine Grizzly"), // OrdinaryPermanents
        ("b34bb2dc-c1af-4d77-b0b3-a0fb342a5fc6", "Forest"),
        ("05d24b0c-904a-46b6-b42a-96a4d91a0dd4", "Wastes"),
        ("46a07b53-ff58-4bd6-80dd-ded2eb0e29a3", "Snow-Covered Wastes"),
    ];

    public static TheoryData<string, string> SameCards => [.. SameCardRows];

    private static Dictionary<string, CatalogCardFacts> Seed { get; } =
        CatalogSeedReader.CommittedCommanderLegalCards.ToDictionary(static card => card.OracleCardId, StringComparer.Ordinal);

    [Theory]
    [MemberData(nameof(SameCards))]
    public void EachPatternFamilyABasicLandAndWastesCompareSame(string oracleId, string name)
    {
        var facts = Seed[oracleId];

        Assert.Equal(name, facts.Name);
        Assert.Equal(ProviderComparison.Same, ProviderComparison.Compare(facts));
    }

    [Fact]
    public void AProviderCardTheCompilerCannotCompleteIsProviderOnly()
    {
        // Every provider card now compiles, so a grammar without productions stands in for one the compiler cannot complete.
        var naturesLore = Seed["78826359-fe63-44ad-adc4-a17ffcd710e4"];
        var compiled = OracleCompiler.Compile(naturesLore, OracleGrammar.Starter with { Productions = [] });

        Assert.Equal("Nature's Lore", naturesLore.Name);
        Assert.Equal(ProviderComparison.Same, ProviderComparison.Compare(naturesLore));
        Assert.Equal(ProviderComparison.ProviderOnly, ProviderComparison.Compare(compiled, ProviderComparison.ProviderCapability(CardSnapshotNormalizer.Normalize(naturesLore))));
    }

    [Fact]
    public void ACardOnlyTheCompilerCompletesIsCompilerOnly()
    {
        // The provider's pattern does not admit Web's reminder text; the compiler removes it first.
        var web = Seed["5aa12aff-db3c-4be5-822b-3afdf536b33e"];

        Assert.Equal("Web", web.Name);
        Assert.Equal(ProviderComparison.CompilerOnly, ProviderComparison.Compare(web));
    }

    [Fact]
    public void ACardNeitherSupportsIsNeither()
    {
        var tarmogoyf = Seed["45900b2f-f6a9-4c42-9642-008f3c1cf6dd"];

        Assert.Equal("Tarmogoyf", tarmogoyf.Name);
        Assert.Equal(ProviderComparison.Neither, ProviderComparison.Compare(tarmogoyf));
    }

    [Fact]
    public void SupportedCapabilitiesWithDifferentRecordsDiffer()
    {
        var facts = Seed["c6a3a882-a127-4590-93d7-679ef4313efe"];
        var compiled = OracleCompiler.Compile(facts);
        var provider = ProviderComparison.ProviderCapability(CardSnapshotNormalizer.Normalize(facts));

        Assert.Equal(ProviderComparison.Same, ProviderComparison.Compare(compiled, provider));
        Assert.Equal(ProviderComparison.RecordsDiffer, ProviderComparison.Compare(compiled, provider with { Effects = [] }));
        Assert.Equal(ProviderComparison.ProviderOnly, ProviderComparison.Compare(compiled with { Outcome = CompilationOutcome.Partial }, provider));
    }

    [Fact]
    public void CompilingLeavesTheProviderBuiltBundleUnchanged()
    {
        var snapshots = SameCardRows.Select(static row => CardSnapshotNormalizer.Normalize(Seed[row.OracleId])).ToArray();
        var before = CanonicalHash.OfRecord("bundle", CapabilityBundle.Build(snapshots, "unchanged-v1", true, default));

        foreach (var (oracleId, _) in SameCardRows)
        {
            Assert.Equal(CompilationOutcome.Complete, OracleCompiler.Compile(Seed[oracleId]).Outcome);
        }

        Assert.Equal(before, CanonicalHash.OfRecord("bundle", CapabilityBundle.Build(snapshots, "unchanged-v1", true, default)));
    }
}
