using Grimoire.Server.Features.Catalog.Internal.Rules;

namespace Grimoire.Server.IntegrationTests.Catalog;

/// <summary>
/// The display-print key, families, featured-print choice, grouping, and the special-print
/// rule (design Decision 4 parity hazards and target fix 3). Pure unit tests.
/// </summary>
public sealed class CatalogReadDisplayPrintRuleTests
{
    private static readonly DateOnly Today = new(2026, 11, 17);

    private static PrintOrderFacts Print(
        string id,
        string setCode = "LDG",
        string collectorNumber = "1",
        DateOnly? releasedAt = null,
        bool isSpecial = false,
        bool isStandardFamilyPrint = true,
        string? rootCode = "LDG",
        bool isVariation = false,
        string? variationOf = null,
        string? variationRoot = null)
    {
        return new PrintOrderFacts(
            Guid.Parse(id),
            isSpecial,
            isStandardFamilyPrint,
            releasedAt ?? new DateOnly(2025, 9, 26),
            rootCode,
            setCode,
            collectorNumber,
            isVariation,
            variationOf is null ? null : Guid.Parse(variationOf),
            variationRoot is null ? null : Guid.Parse(variationRoot));
    }

    private static string[] SortedIds(params PrintOrderFacts[] prints)
    {
        return [.. DisplayPrintProductRule.Sort(prints.Reverse(), static print => print, Today).Select(static print => print.Id.ToString())];
    }

    [Fact]
    public void TheKeyOrdersSpecialLastStandardFamilyFirstAndReleasedBeforePreview()
    {
        var special = Print("00000000-0000-4000-8000-000000000001", isSpecial: true, releasedAt: new DateOnly(2026, 1, 1));
        var nonStandard = Print("00000000-0000-4000-8000-000000000002", isStandardFamilyPrint: false, releasedAt: new DateOnly(2026, 1, 1));
        var preview = Print("00000000-0000-4000-8000-000000000003", releasedAt: new DateOnly(2027, 3, 5));
        var older = Print("00000000-0000-4000-8000-000000000004", releasedAt: new DateOnly(2016, 4, 8));
        var newer = Print("00000000-0000-4000-8000-000000000005", releasedAt: new DateOnly(2025, 9, 26));

        Assert.Equal(
            [newer.Id.ToString(), older.Id.ToString(), preview.Id.ToString(), nonStandard.Id.ToString(), special.Id.ToString()],
            SortedIds(special, nonStandard, preview, older, newer));
    }

    [Fact]
    public void AnUndatedPrintSortsAfterEveryDatedPrintInItsBucket()
    {
        var undated = new PrintOrderFacts(Guid.Parse("00000000-0000-4000-8000-000000000001"), false, true, null, "LDG", "LDG", "1", false, null, null);
        var preview = Print("00000000-0000-4000-8000-000000000002", releasedAt: new DateOnly(2027, 3, 5));
        var released = Print("00000000-0000-4000-8000-000000000003", releasedAt: new DateOnly(2001, 4, 11));

        Assert.Equal([released.Id.ToString(), preview.Id.ToString(), undated.Id.ToString()], SortedIds(undated, preview, released));
    }

    [Fact]
    public void APrintReleasedTodaySortsWithReleasedPrints()
    {
        var today = Print("00000000-0000-4000-8000-000000000001", releasedAt: Today);
        var tomorrow = Print("00000000-0000-4000-8000-000000000002", releasedAt: Today.AddDays(1));
        var lastYear = Print("00000000-0000-4000-8000-000000000003", releasedAt: Today.AddYears(-1));

        Assert.Equal([today.Id.ToString(), lastYear.Id.ToString(), tomorrow.Id.ToString()], SortedIds(tomorrow, lastYear, today));
    }

    [Fact]
    public void RootCodeThenSetCodeBreakDateTiesInBinaryOrder()
    {
        var noRoot = Print("00000000-0000-4000-8000-000000000001", setCode: "AAA", rootCode: null);
        var psoi = Print("00000000-0000-4000-8000-000000000002", setCode: "PSOI", rootCode: "SOI");
        var soi = Print("00000000-0000-4000-8000-000000000003", setCode: "SOI", rootCode: "SOI");
        var lowercase = Print("00000000-0000-4000-8000-000000000004", setCode: "SOI", rootCode: "soi");

        Assert.Equal(
            [noRoot.Id.ToString(), psoi.Id.ToString(), soi.Id.ToString(), lowercase.Id.ToString()],
            SortedIds(lowercase, soi, psoi, noRoot));
    }

    [Theory]
    [InlineData("2", "7")]
    [InlineData("7", "7a")]
    [InlineData("7a", "7★")]
    [InlineData("7★", "10")]
    [InlineData("10", "123456789012345678901234567890")]
    [InlineData("99999999999999999999999999998", "99999999999999999999999999999")]
    [InlineData("007", "8")]
    [InlineData("265", "265s")]
    [InlineData("265s", "265s†")]
    [InlineData("265†a", "265†b")]
    [InlineData("1", "a")]
    [InlineData("A", "a")]
    [InlineData("CSP-8", "SOI-265")]
    public void CollectorNumbersSortNaturally(string earlier, string later)
    {
        Assert.True(DisplayPrintProductRule.CompareNatural(earlier, later) < 0, $"{earlier} < {later}");
        Assert.True(DisplayPrintProductRule.CompareNatural(later, earlier) > 0, $"{later} > {earlier}");
    }

    [Fact]
    public void DigitRunsWithLeadingZerosCompareByValue()
    {
        Assert.Equal(0, DisplayPrintProductRule.CompareNatural("07", "7"));
        Assert.Equal(0, DisplayPrintProductRule.CompareNatural("7", "7"));
    }

    [Fact]
    public void TheIdTieBreakComparesLowercaseHyphenatedStringsNotGuids()
    {
        // Phoenix held ids as strings, so the tie-break is the ordinal order of the
        // lowercase hyphenated form; the fixture's Ledger Clerk ids straddle the signed
        // 32-bit boundary (7fffffff / 80000000) that a signed Guid comparison would invert.
        var upper = Guid.Parse("000000A0-0000-4000-8000-000000000000");
        Assert.Equal("000000a0-0000-4000-8000-000000000000", DisplayPrintProductRule.IdKey(upper));

        var ids = new[]
        {
            "80000000-0000-4000-8000-000000000001",
            "7fffffff-ffff-4fff-bfff-ffffffffffff",
            "01000000-0000-4000-8000-0000000000a2",
            "00000001-0000-4000-8000-0000000000a1",
            "ffffffff-0000-4000-8000-000000000000",
            "0000000a-0000-4000-8000-000000000000",
            "000000A0-0000-4000-8000-000000000000"
        };

        var sorted = SortedIds([.. ids.Select(id => Print(id, collectorNumber: "7"))]);

        Assert.Equal(ids.Select(static id => id.ToLowerInvariant()).Order(StringComparer.Ordinal), sorted);
        Assert.Equal("00000001-0000-4000-8000-0000000000a1", sorted[0]);
        Assert.Equal("ffffffff-0000-4000-8000-000000000000", sorted[^1]);
        Assert.True(
            Array.IndexOf(sorted, "7fffffff-ffff-4fff-bfff-ffffffffffff") <
            Array.IndexOf(sorted, "80000000-0000-4000-8000-000000000001"));
    }

    [Fact]
    public void FamiliesGroupByRootInDisplayOrderWithTheFirstNonVariationAsBase()
    {
        const string Root = "00000000-0000-4000-8000-000000000010";
        var basePrint = Print(Root, setCode: "SOI", collectorNumber: "265");
        var variationA = Print("00000000-0000-4000-8000-000000000011", setCode: "SOI", collectorNumber: "265†a", isVariation: true, variationOf: Root, variationRoot: Root);
        var variationB = Print("00000000-0000-4000-8000-000000000012", setCode: "SOI", collectorNumber: "265†b", isVariation: true, variationOf: Root);
        var promoBase = Print("00000000-0000-4000-8000-000000000020", setCode: "PSOI", collectorNumber: "265s", rootCode: "SOI");
        var promoVariation = Print("00000000-0000-4000-8000-000000000021", setCode: "PSOI", collectorNumber: "265s†", rootCode: "SOI", isVariation: true, variationRoot: "00000000-0000-4000-8000-000000000020");
        var orphanVariation = Print("00000000-0000-4000-8000-000000000031", setCode: "INR", collectorNumber: "272", releasedAt: new DateOnly(2016, 4, 8), isVariation: true, variationOf: "00000000-0000-4000-8000-000000000099");

        var families = DisplayPrintProductRule.BuildFamilies(
            [variationB, orphanVariation, promoVariation, variationA, basePrint, promoBase],
            static print => print,
            Today);

        // Root code LDG sorts before SOI, and the 2016 print sorts after the 2025 prints.
        Assert.Collection(
            families,
            family =>
            {
                Assert.Equal(Guid.Parse(Root), family.RootPrintId);
                Assert.Same(basePrint, family.BasePrint);
                Assert.Equal([variationA, variationB], family.Variations);
            },
            family =>
            {
                Assert.Same(promoBase, family.BasePrint);
                Assert.Equal([promoVariation], family.Variations);
            },
            family =>
            {
                // Every print in this family is a variation, so its first print is the base.
                Assert.Equal(Guid.Parse("00000000-0000-4000-8000-000000000099"), family.RootPrintId);
                Assert.Same(orphanVariation, family.BasePrint);
                Assert.Empty(family.Variations);
            });
    }

    [Fact]
    public void TheFeaturedPrintWinsOnlyAsAFamilyRepresentativeWithoutPrintFilters()
    {
        const string Root = "00000000-0000-4000-8000-000000000010";
        var basePrint = Print(Root, collectorNumber: "265");
        var variation = Print("00000000-0000-4000-8000-000000000011", collectorNumber: "265†a", isVariation: true, variationOf: Root);
        var promo = Print("00000000-0000-4000-8000-000000000020", setCode: "ALP", collectorNumber: "265s");
        var candidates = new[] { basePrint, variation, promo };

        // The featured base print wins over an earlier representative.
        Assert.Same(basePrint, DisplayPrintProductRule.ChooseDisplayPrint(candidates, static p => p, basePrint.Id, false, Today));

        // A featured variation is not a representative, so the first representative wins.
        Assert.Same(promo, DisplayPrintProductRule.ChooseDisplayPrint(candidates, static p => p, variation.Id, false, Today));

        // No featured print: the first representative.
        Assert.Same(promo, DisplayPrintProductRule.ChooseDisplayPrint(candidates, static p => p, null, false, Today));

        // Print filters active: the first matching representative, ignoring the featured print.
        Assert.Same(promo, DisplayPrintProductRule.ChooseDisplayPrint(candidates, static p => p, basePrint.Id, true, Today));
        Assert.Same(basePrint, DisplayPrintProductRule.ChooseDisplayPrint([basePrint, variation], static p => p, promo.Id, true, Today));

        Assert.Null(DisplayPrintProductRule.ChooseDisplayPrint(Array.Empty<PrintOrderFacts>(), static p => p, basePrint.Id, false, Today));
    }

    [Fact]
    public void GroupingSeparatesSpecialPrintsInDisplayOrder()
    {
        var ordinary = Print("00000000-0000-4000-8000-000000000001", releasedAt: new DateOnly(2020, 1, 1));
        var newerSpecial = Print("00000000-0000-4000-8000-000000000002", isSpecial: true, releasedAt: new DateOnly(2025, 1, 1));
        var olderSpecial = Print("00000000-0000-4000-8000-000000000003", isSpecial: true, releasedAt: new DateOnly(2019, 1, 1));

        var grouped = DisplayPrintProductRule.Group([olderSpecial, ordinary, newerSpecial], static p => p, Today);

        Assert.Equal([ordinary], grouped.Families.Select(static family => family.BasePrint));
        Assert.Equal([newerSpecial, olderSpecial], grouped.SpecialPrints);
    }

    [Theory]
    [InlineData("""{"layout":"normal","type_line":"Creature"}""", null, "memorabilia", null, true)]
    [InlineData("""{"layout":"normal","type_line":"Creature"}""", null, "art_series", null, true)]
    [InlineData("""{"layout":"art_series","type_line":"Card"}""", "normal", "expansion", null, true)]
    [InlineData("""{"type_line":"Card"}""", "art_series", "expansion", null, true)]
    [InlineData("""{"layout":"normal","type_line":"Card"}""", null, "expansion", "Modern Horizons ART SERIES", true)]
    [InlineData("""{"layout":"token","type_line":"","oracle_text":"   ","mana_cost":null}""", null, "token", "Tokens", true)]
    [InlineData("""{"layout":"token"}""", null, "token", "Tokens", true)]
    [InlineData("""{"layout":"token","type_line":"Token Artifact — Treasure"}""", null, "token", "Tokens", false)]
    [InlineData("""{"layout":"normal"}""", null, "expansion", "Ledger", false)]
    [InlineData("""{"layout":"transform","type_line":"","oracle_text":"","mana_cost":""}""", null, "expansion", "Ledger", false)]
    [InlineData("""{"layout":"normal","set_type":"memorabilia"}""", null, null, null, true)]
    [InlineData("""{"layout":"normal","set_type":"memorabilia"}""", null, "expansion", null, false)]
    [InlineData("""{"layout":"normal","set_name":"Kaldheim Art Series"}""", null, "expansion", null, true)]
    public void TheSpecialPrintRuleIsTheFullGroupingRule(
        string payload,
        string? columnLayout,
        string? columnSetType,
        string? columnSetName,
        bool expected)
    {
        // Target fix 3: every reported is_special_print uses this one rule.
        Assert.Equal(
            expected,
            SpecialPrintProductRule.IsSpecial(ProviderPayload.Parse(payload), columnLayout, columnSetType, columnSetName));
    }
}
