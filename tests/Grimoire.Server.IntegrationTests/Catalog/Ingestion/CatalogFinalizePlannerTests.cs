using System.Text.Json.Nodes;
using Grimoire.Server.Features.Catalog.Internal.Ingestion;
using static Grimoire.Server.IntegrationTests.Catalog.Ingestion.IngestionTestSupport;

namespace Grimoire.Server.IntegrationTests.Catalog.Ingestion;

/// <summary>
/// The in-memory passes the finalize SQL consumes: variation roots, including parents
/// outside the import and cycles, and the featured-print order with the payload-free
/// special rule.
/// </summary>
public sealed class CatalogFinalizePlannerTests
{
    private static readonly DateOnly Today = new(2026, 11, 20);
    private static readonly Guid Oracle = Guid.Parse("10000000-0000-4000-8000-000000000001");

    [Fact]
    public void VariationChainsResolveToTheFirstPrintWithoutAParentInTheImport()
    {
        var outside = Id(99);
        var prints = new[]
        {
            Print(1, variationOf: 2, isVariation: true),
            Print(2, variationOf: 3, isVariation: true),
            Print(3),
            Print(4, variationOf: 99, isVariation: true),
            Print(5, isVariation: true),
            Print(6, variationOf: 3)
        };

        var roots = CatalogFinalizePlanner.ResolveVariationRoots(prints);

        Assert.Equal(Id(3), roots[Id(1)]);
        Assert.Equal(Id(3), roots[Id(2)]);
        Assert.Equal(Id(3), roots[Id(3)]);
        Assert.Equal(outside, roots[Id(4)]);
        Assert.Equal(Id(5), roots[Id(5)]);
        // A parent link without the variation flag is still followed.
        Assert.Equal(Id(3), roots[Id(6)]);
    }

    [Fact]
    public void ACycleAndEveryPrintLeadingIntoItResolveToTheCyclesSmallestId()
    {
        // 0x...c -> 0x...b -> 0x...d -> 0x...c, and 0x...a leads into it.
        var prints = new[]
        {
            Print(0xc, variationOf: 0xb, isVariation: true),
            Print(0xa, variationOf: 0xc, isVariation: true),
            Print(0xb, variationOf: 0xd, isVariation: true),
            Print(0xd, variationOf: 0xc, isVariation: true),
            Print(0xe, variationOf: 0xe, isVariation: true)
        };

        foreach (var ordering in new[] { prints, prints.Reverse().ToArray() })
        {
            var roots = CatalogFinalizePlanner.ResolveVariationRoots(ordering);

            Assert.Equal(Id(0xb), roots[Id(0xa)]);
            Assert.Equal(Id(0xb), roots[Id(0xb)]);
            Assert.Equal(Id(0xb), roots[Id(0xc)]);
            Assert.Equal(Id(0xb), roots[Id(0xd)]);
            Assert.Equal(Id(0xe), roots[Id(0xe)]);
        }
    }

    [Fact]
    public void CycleRootsUseUuidByteOrder()
    {
        // UUID order is byte order, the lowercase hyphenated text compared ordinally.
        var smaller = Guid.Parse("7fffffff-ffff-4fff-bfff-ffffffffffff");
        var larger = Guid.Parse("80000000-0000-4000-8000-000000000000");
        var prints = new[]
        {
            Compact(larger, variationOf: smaller, isVariation: true),
            Compact(smaller, variationOf: larger, isVariation: true)
        };

        var roots = CatalogFinalizePlanner.ResolveVariationRoots(prints);

        Assert.Equal(smaller, roots[larger]);
        Assert.Equal(smaller, roots[smaller]);
    }

    [Fact]
    public void TheFeaturedPrintIsTheFirstFamilyBaseByTheDisplayKey()
    {
        // The variation sorts first, but its family's base is the older print; the
        // variation whose parent lies outside the import is its own family's base.
        var basePrint = Print(1, releasedAt: new DateOnly(2020, 1, 1));
        var variation = Print(2, variationOf: 1, isVariation: true, releasedAt: new DateOnly(2026, 1, 1));
        var outsideVariation = Print(3, variationOf: 99, isVariation: true, releasedAt: new DateOnly(2019, 1, 1));

        var plan = CatalogFinalizePlanner.Plan([outsideVariation, variation, basePrint], Today);

        var oracle = Assert.Single(plan.Oracles);
        Assert.Equal(Id(1), oracle.FeaturedPrintId);
        Assert.Equal(3, oracle.PrintCount);
        Assert.Equal(Id(1), plan.VariationRoots[Id(2)]);
        Assert.Equal(Id(99), plan.VariationRoots[Id(3)]);
    }

    [Fact]
    public async Task ATokenPrintWithOracleTextIsSpecialInTheFeaturedPick()
    {
        var token = Card(Id(1).ToString(), Oracle.ToString(), extra: new Dictionary<string, JsonNode?>
        {
            ["layout"] = "token",
            ["oracle_text"] = "Flying",
            ["type_line"] = "Token Creature",
            ["released_at"] = "2026-06-01"
        });
        var normal = Card(Id(2).ToString(), Oracle.ToString(), extra: new Dictionary<string, JsonNode?>
        {
            ["layout"] = "normal",
            ["released_at"] = "2001-01-01"
        });

        var (result, _) = await StreamAsync(JsonArray([token, normal]), Sets(Set("ldg")));
        var plan = CatalogFinalizePlanner.Plan(result.Prints, Today);

        Assert.Equal(Id(2), Assert.Single(plan.Oracles).FeaturedPrintId);
    }

    [Fact]
    public async Task AReversiblePrintIsSpecialInTheFeaturedPick()
    {
        // Estrid, the Masked: the Secret Lair reversible print is newer, so the display key alone
        // would feature it over the ordinary Commander 2018 print.
        var (result, _) = await StreamAsync(JsonArray(ReversibleCards()), Sets(Set("ecl"), Set("sld", "box"), Set("c18", "commander")));
        var plan = CatalogFinalizePlanner.Plan(result.Prints, Today);

        var estrid = Assert.Single(plan.Oracles, static oracle => oracle.OracleCardId == Guid.Parse(ReversibleIds.EstridOracle));
        Assert.Equal(Guid.Parse(ReversibleIds.EstridC18), estrid.FeaturedPrintId);
        Assert.Equal(2, estrid.PrintCount);
        // A concept with only a reversible print still features it.
        var tomb = Assert.Single(plan.Oracles, static oracle => oracle.OracleCardId == Guid.Parse(ReversibleIds.OvergrownTombOracle));
        Assert.Equal(Guid.Parse(ReversibleIds.OvergrownTombEcl350), tomb.FeaturedPrintId);
    }

    [Fact]
    public void BetweenAReversiblePrintAndAStandardFamilyTokenTheTokenIsFeatured()
    {
        // Mechtitan's shape: a newer non-Standard reversible print and an older Standard-family
        // token. Both are special in the pick, so Standard-family membership decides.
        var reversible = Print(1, releasedAt: new DateOnly(2025, 1, 1), standard: false, setCode: "SLD", layout: "reversible_card", setType: "box", setName: "Secret Lair Drop");
        var token = Print(2, releasedAt: new DateOnly(2022, 2, 18), setCode: "TNEO", root: "NEO", layout: "token", setType: "token", setName: "Neon Dynasty Tokens");

        var plan = CatalogFinalizePlanner.Plan([reversible, token], Today);

        Assert.Equal(Id(2), Assert.Single(plan.Oracles).FeaturedPrintId);
    }

    [Theory]
    [InlineData("art_series", null, null)]
    [InlineData(null, "memorabilia", null)]
    [InlineData(null, "art_series", null)]
    [InlineData(null, null, "Modern Horizons ART SERIES")]
    public void ArtSeriesAndMemorabiliaPrintsAreSpecial(string? layout, string? setType, string? setName)
    {
        var special = Print(1, releasedAt: new DateOnly(2026, 1, 1), layout: layout, setType: setType, setName: setName);
        var ordinary = Print(2, releasedAt: new DateOnly(2001, 1, 1), standard: false);

        var plan = CatalogFinalizePlanner.Plan([special, ordinary], Today);

        Assert.Equal(Id(2), plan.Oracles[0].FeaturedPrintId);
    }

    [Fact]
    public void TheReleaseBucketComesFromTheInjectedDate()
    {
        var preview = Print(1, releasedAt: new DateOnly(2026, 12, 5));
        var released = Print(2, releasedAt: new DateOnly(2026, 1, 1));

        Assert.Equal(Id(2), CatalogFinalizePlanner.Plan([preview, released], Today).Oracles[0].FeaturedPrintId);
        Assert.Equal(Id(1), CatalogFinalizePlanner.Plan([preview, released], new DateOnly(2026, 12, 5)).Oracles[0].FeaturedPrintId);
    }

    [Fact]
    public void StandardFamilyPrintsComeFirstThenRootSetAndNaturalCollectorNumber()
    {
        var date = new DateOnly(2025, 1, 1);
        var nonStandard = Print(1, releasedAt: date, standard: false, setCode: "AAA", root: null);
        var later = Print(2, releasedAt: date, setCode: "LDG", collectorNumber: "10");
        var earlier = Print(3, releasedAt: date, setCode: "LDG", collectorNumber: "9");

        Assert.Equal(Id(3), CatalogFinalizePlanner.Plan([nonStandard, later, earlier], Today).Oracles[0].FeaturedPrintId);
    }

    [Fact]
    public void CountsAreOverDistinctPrintsPerOracle()
    {
        var other = Guid.Parse("10000000-0000-4000-8000-000000000002");
        var plan = CatalogFinalizePlanner.Plan(
            [Print(1), Print(2, standard: false), Compact(Id(3), oracle: other)],
            Today);

        Assert.Equal(3, plan.PrintCount);
        Assert.Equal(2, plan.StandardFamilyPrintCount);
        Assert.Equal(2, plan.OracleCount);
        Assert.Equal((2, 1), (plan.Oracles[0].PrintCount, plan.Oracles[0].StandardFamilyPrintCount));
        Assert.Equal((1, 1), (plan.Oracles[1].PrintCount, plan.Oracles[1].StandardFamilyPrintCount));
    }

    private static Guid Id(int value) => Guid.Parse($"00000000-0000-4000-8000-{value:x12}");

    private static CompactCatalogPrint Print(
        int id,
        int? variationOf = null,
        bool isVariation = false,
        DateOnly? releasedAt = null,
        bool standard = true,
        string setCode = "LDG",
        string? root = "LDG",
        string collectorNumber = "1",
        string? layout = "normal",
        string? setType = "expansion",
        string? setName = "Legends")
    {
        return Compact(
            Id(id),
            variationOf is null ? null : Id(variationOf.Value),
            isVariation,
            releasedAt ?? new DateOnly(2025, 1, 1),
            standard,
            setCode,
            standard ? root : null,
            collectorNumber,
            layout,
            setType,
            setName);
    }

    private static CompactCatalogPrint Compact(
        Guid id,
        Guid? variationOf = null,
        bool isVariation = false,
        DateOnly? releasedAt = null,
        bool standard = true,
        string setCode = "LDG",
        string? root = "LDG",
        string collectorNumber = "1",
        string? layout = "normal",
        string? setType = "expansion",
        string? setName = "Legends",
        Guid? oracle = null)
    {
        return new CompactCatalogPrint(
            id,
            oracle ?? Oracle,
            isVariation,
            variationOf,
            standard,
            releasedAt,
            root,
            setCode,
            collectorNumber,
            layout,
            setType,
            setName);
    }
}
