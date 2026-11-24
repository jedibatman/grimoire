using System.Globalization;
using System.Text;
using Grimoire.Server.Features.Decks.Internal.Construction;
using Grimoire.Server.Features.Decks.Internal.Reporting;

namespace Grimoire.Server.IntegrationTests.Decks.Reporting;

/// <summary>
/// The workspace report calculator on in-memory inputs. The cases G1 to G5 and the empty deck
/// compare a whole report with a fixed expected dump; the others cover the scenarios of the
/// requirement "Deck Ownership, Value, And Composition Report" and pinned details.
/// </summary>
public sealed class DeckReportCalculatorTests
{
    private static readonly DateTimeOffset T0 = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private static Guid Oracle(int n) => Id("a0000000", n);

    private static Guid Entry(int n) => Id("e0000000", n);

    private static Guid Print(int n) => Id("b0000000", n);

    private static Guid Id(string prefix, int n) =>
        Guid.Parse($"{prefix}-0000-0000-0000-{n.ToString("D12", CultureInfo.InvariantCulture)}");

    private static DeckCardFacts Card(
        int n,
        string name,
        decimal? manaValue,
        IReadOnlyList<string>? colors,
        IReadOnlyDictionary<string, string>? legalities) =>
        new(Oracle(n), name, colors, manaValue, legalities);

    private static Dictionary<string, string> Legal(string format, string status) =>
        new(StringComparer.Ordinal) { [format] = status };

    private static DeckReportEntry Row(int id, DeckSection section, DeckCardFacts card, int quantity, DateTimeOffset? insertedAt, Guid? print = null) =>
        new(Entry(id), section, card.OracleCardId, print, quantity, insertedAt);

    private static DeckReportInput Input(
        string format,
        IEnumerable<DeckReportEntry> entries,
        IEnumerable<DeckCardFacts> cards,
        IReadOnlyDictionary<Guid, DeckPrintAnchor>? featured = null,
        IReadOnlyDictionary<Guid, DeckPrintAnchor>? exact = null,
        IReadOnlyDictionary<Guid, int>? owned = null) =>
        new(
            format,
            [.. entries],
            cards.ToDictionary(static card => card.OracleCardId),
            featured ?? new Dictionary<Guid, DeckPrintAnchor>(),
            exact ?? new Dictionary<Guid, DeckPrintAnchor>(),
            owned);

    private static readonly Dictionary<Guid, int> NoneOwned = [];

    // ---- Whole reports against fixed expected dumps. ----

    private static readonly DeckCardFacts Bolt = Card(1, "Lightning Bolt", 1m, ["R"], Legal("modern", "legal"));

    /// <summary>G1: owned copies of mixed prints match by Oracle card, and coverage is allocated once.</summary>
    private static DeckReportInput G1(IReadOnlyDictionary<Guid, int>? owned) => Input(
        "modern",
        [
            Row(2, DeckSection.Sideboard, Bolt, 2, T0.AddSeconds(2)),
            Row(1, DeckSection.Mainboard, Bolt, 4, T0.AddSeconds(1))
        ],
        [Bolt],
        featured: new Dictionary<Guid, DeckPrintAnchor> { [Bolt.OracleCardId] = new(Print(1), 2.50m) },
        owned: owned);

    [Fact]
    public void MixedPrintsAllocateCoverageOnce() => AssertDump(
        DeckReportCalculator.Build(G1(new Dictionary<Guid, int> { [Bolt.OracleCardId] = 5 })),
        """
        e0000000-0000-0000-0000-000000000001|mainboard|b0000000-0000-0000-0000-000000000001|4|4|0|2.50|10.00|0|1|1|[R]|legal|Legal
        e0000000-0000-0000-0000-000000000002|sideboard|b0000000-0000-0000-0000-000000000001|2|1|1|2.50|2.50|2.50|1|1|[R]|legal|Legal
        totals|6|5|1|12.50|2.50|0|0|0
        curve|0=0,1=6,2=0,3=0,4=0,5=0,6+=0|unavailable=0
        colors|W:White=0,U:Blue=0,B:Black=0,R:Red=6,G:Green=0,C:Colorless=0|unavailable=0
        legality|modern|Modern|legal:Legal=6,not_legal:Not legal=0,restricted:Restricted=0,banned:Banned=0,unavailable:Unavailable=0
        """);

    private static readonly DeckCardFacts SolRing = Card(2, "Sol Ring", 1m, [], Legal("commander", "legal"));

    /// <summary>G2: an entry's print preference wins over the featured print.</summary>
    private static DeckReportInput G2() => Input(
        "commander",
        [Row(1, DeckSection.Mainboard, SolRing, 1, T0, Print(22))],
        [SolRing],
        featured: new Dictionary<Guid, DeckPrintAnchor> { [SolRing.OracleCardId] = new(Print(21), 1.00m) },
        exact: new Dictionary<Guid, DeckPrintAnchor> { [Print(22)] = new(Print(22), 2.25m) },
        owned: NoneOwned);

    [Fact]
    public void ExactPrintPreferenceWinsOverFeaturedPrint() => AssertDump(
        DeckReportCalculator.Build(G2()),
        """
        e0000000-0000-0000-0000-000000000001|mainboard|b0000000-0000-0000-0000-000000000022|1|0|1|2.25|0|2.25|1|1|[C]|legal|Legal
        totals|1|0|1|0|2.25|0|0|0
        curve|0=0,1=1,2=0,3=0,4=0,5=0,6+=0|unavailable=0
        colors|W:White=0,U:Blue=0,B:Black=0,R:Red=0,G:Green=0,C:Colorless=1|unavailable=0
        legality|commander|Commander|legal:Legal=1,not_legal:Not legal=0,restricted:Restricted=0,banned:Banned=0,unavailable:Unavailable=0
        """);

    private static readonly DeckCardFacts Mystery = Card(3, "Mystery Threat", null, ["G", "U"], Legal("commander", "legal"));

    private static readonly DeckCardFacts Finisher = Card(4, "Expensive Finisher", 7m, [], Legal("modern", "banned"));

    /// <summary>G3: missing prices, missing mana values, and sparse legalities stay explicit.</summary>
    [Fact]
    public void MissingPricesManaValuesAndSparseLegalitiesStayExplicit() => AssertDump(
        DeckReportCalculator.Build(Input(
            "modern",
            [
                Row(1, DeckSection.Mainboard, Mystery, 2, T0.AddSeconds(1)),
                Row(2, DeckSection.Maybeboard, Finisher, 1, T0.AddSeconds(2))
            ],
            [Mystery, Finisher],
            featured: new Dictionary<Guid, DeckPrintAnchor>
            {
                [Mystery.OracleCardId] = new(Print(31), null),
                [Finisher.OracleCardId] = new(Print(41), 1.00m)
            },
            owned: NoneOwned)),
        """
        e0000000-0000-0000-0000-000000000001|mainboard|b0000000-0000-0000-0000-000000000031|2|0|2|nil|nil|nil|nil|nil|[G,U]|unavailable|Unavailable
        e0000000-0000-0000-0000-000000000002|maybeboard|b0000000-0000-0000-0000-000000000041|1|0|1|1.00|0|1.00|7|6+|[C]|banned|Banned
        totals|3|0|3|0|1.00|0|2|1
        curve|0=0,1=0,2=0,3=0,4=0,5=0,6+=1|unavailable=2
        colors|W:White=0,U:Blue=2,B:Black=0,R:Red=0,G:Green=2,C:Colorless=1|unavailable=0
        legality|modern|Modern|legal:Legal=0,not_legal:Not legal=0,restricted:Restricted=0,banned:Banned=1,unavailable:Unavailable=2
        """);

    /// <summary>
    /// G4: composition edges. The stored payloads these facts stand for are, in order: no
    /// <c>color_identity</c> key and <c>cmc</c> 2.5; <c>null</c> colors, <c>cmc</c> -1, and
    /// <c>null</c> legalities; <c>["C"]</c> and a capitalized status; <c>["w"]</c>;
    /// repeated and unknown colors with <c>cmc</c> 7.9; <c>[1]</c>, <c>cmc</c> <c>"3"</c>, and
    /// legalities <c>"legal"</c>; and five colors with <c>cmc</c> 5.0. Each maps to
    /// <see cref="DeckCardFacts"/> as <see cref="DeckReportCalculator"/> documents.
    /// </summary>
    private static DeckReportInput G4()
    {
        DeckCardFacts[] cards =
        [
            Card(10, "Absent Colors", 2.5m, [], Legal("brawl", "restricted")),
            Card(11, "Null Colors", -1m, null, null),
            Card(12, "Literal C", 0m, ["C"], Legal("brawl", "Legal")),
            Card(13, "lowercase w", 6m, ["w"], Legal("brawl", "not_legal")),
            Card(14, "Repeated Colors", 7.9m, ["G", "W", "G", "X"], Legal("brawl", "banned")),
            Card(15, "Numeric Color", null, ["1"], null),
            Card(16, "Five Colors", 5.0m, ["W", "U", "B", "R", "G"], Legal("brawl", "legal"))
        ];

        return Input("brawl", cards.Select((card, index) => Row(index + 1, DeckSection.Mainboard, card, index + 1, T0)), cards, owned: NoneOwned);
    }

    [Fact]
    public void CompositionEdges() => AssertDump(
        DeckReportCalculator.Build(G4()),
        """
        e0000000-0000-0000-0000-000000000001|mainboard|nil|1|0|1|nil|nil|nil|2|2|[C]|restricted|Restricted
        e0000000-0000-0000-0000-000000000007|mainboard|nil|7|0|7|nil|nil|nil|5|5|[W,U,B,R,G]|legal|Legal
        e0000000-0000-0000-0000-000000000003|mainboard|nil|3|0|3|nil|nil|nil|0|0|[]|unavailable|Unavailable
        e0000000-0000-0000-0000-000000000004|mainboard|nil|4|0|4|nil|nil|nil|6|6+|[]|not_legal|Not legal
        e0000000-0000-0000-0000-000000000002|mainboard|nil|2|0|2|nil|nil|nil|nil|nil|[]|unavailable|Unavailable
        e0000000-0000-0000-0000-000000000006|mainboard|nil|6|0|6|nil|nil|nil|nil|nil|[]|unavailable|Unavailable
        e0000000-0000-0000-0000-000000000005|mainboard|nil|5|0|5|nil|nil|nil|7|6+|[G,W]|banned|Banned
        totals|28|0|28|0|0|0|28|7
        curve|0=3,1=0,2=1,3=0,4=0,5=7,6+=9|unavailable=8
        colors|W:White=12,U:Blue=7,B:Black=7,R:Red=7,G:Green=12,C:Colorless=1|unavailable=15
        legality|brawl|Brawl|legal:Legal=7,not_legal:Not legal=4,restricted:Restricted=1,banned:Banned=5,unavailable:Unavailable=11
        """);

    private static readonly DeckCardFacts Duplicate = Card(20, "Duplicate", 3m, ["B"], Legal("pauper", "legal"));

    private static readonly DeckCardFacts Negative = Card(21, "Negative", 1m, ["U"], new Dictionary<string, string>());

    /// <summary>
    /// G5: allocation and ordering edges. Three mainboard entries of one Oracle card with a
    /// missing <c>inserted_at</c>, 2026-01-31, and 2026-02-01, which allocation and display
    /// both take in that chronological order; exact prints priced <c>0.10</c>, <c>1.5</c>, and none;
    /// stored quantities of -2 and 0, which leave the remainder larger and unchanged; a
    /// negative owned count; and names whose order needs full lowercasing and code point
    /// order (<c>ﬁ</c> U+FB01 before an emoji, which UTF-16 ordinal order would reverse).
    /// </summary>
    private static DeckReportInput G5(IReadOnlyDictionary<Guid, int>? owned)
    {
        DeckCardFacts[] names =
        [
            Card(22, "Zebra", null, [], null),
            Card(23, "æther", null, [], null),
            Card(24, "Aether", null, [], null),
            Card(25, "\U0001F600 Smile", null, [], null),
            Card(26, "ﬁnal", null, [], null)
        ];

        return Input(
            "pauper",
            [
                Row(30, DeckSection.Mainboard, Duplicate, 3, new DateTimeOffset(2026, 1, 31, 0, 0, 0, TimeSpan.Zero), Print(201)),
                Row(31, DeckSection.Mainboard, Duplicate, 2, new DateTimeOffset(2026, 2, 1, 0, 0, 0, TimeSpan.Zero), Print(202)),
                Row(32, DeckSection.Mainboard, Duplicate, 1, null),
                Row(33, DeckSection.Sideboard, Duplicate, 2, new DateTimeOffset(2025, 3, 1, 5, 0, 0, TimeSpan.Zero)),
                Row(34, DeckSection.Maybeboard, Duplicate, 4, new DateTimeOffset(2025, 3, 1, 4, 59, 59, TimeSpan.Zero), Print(203)),
                Row(40, DeckSection.Mainboard, Negative, -2, T0),
                Row(41, DeckSection.Sideboard, Negative, 0, T0.AddSeconds(1)),
                Row(42, DeckSection.Maybeboard, Negative, 3, T0.AddSeconds(2)),
                .. names.Select((card, index) => Row(50 + index, DeckSection.Sideboard, card, 1, T0))
            ],
            [Duplicate, Negative, .. names],
            featured: new Dictionary<Guid, DeckPrintAnchor>
            {
                [Duplicate.OracleCardId] = new(Print(200), 9.99m),
                [Negative.OracleCardId] = new(Print(210), 0.33m)
            },
            exact: new Dictionary<Guid, DeckPrintAnchor>
            {
                [Print(201)] = new(Print(201), 0.10m),
                [Print(202)] = new(Print(202), 1.5m),
                [Print(203)] = new(Print(203), null)
            },
            owned: owned);
    }

    private static readonly Dictionary<Guid, int> G5Owned = new()
    {
        [Duplicate.OracleCardId] = 5,
        [Negative.OracleCardId] = 1,
        [Oracle(22)] = -3
    };

    [Fact]
    public void AllocationAndOrderingEdges() => AssertDump(
        DeckReportCalculator.Build(G5(G5Owned)),
        """
        e0000000-0000-0000-0000-000000000032|mainboard|b0000000-0000-0000-0000-000000000200|1|1|0|9.99|9.99|0|3|3|[B]|legal|Legal
        e0000000-0000-0000-0000-000000000030|mainboard|b0000000-0000-0000-0000-000000000201|3|3|0|0.10|0.30|0|3|3|[B]|legal|Legal
        e0000000-0000-0000-0000-000000000031|mainboard|b0000000-0000-0000-0000-000000000202|2|1|1|1.5|1.5|1.5|3|3|[B]|legal|Legal
        e0000000-0000-0000-0000-000000000040|mainboard|b0000000-0000-0000-0000-000000000210|0|0|0|0.33|0|0|1|1|[U]|unavailable|Unavailable
        e0000000-0000-0000-0000-000000000052|sideboard|nil|1|0|1|nil|nil|nil|nil|nil|[C]|unavailable|Unavailable
        e0000000-0000-0000-0000-000000000033|sideboard|b0000000-0000-0000-0000-000000000200|2|0|2|9.99|0|19.98|3|3|[B]|legal|Legal
        e0000000-0000-0000-0000-000000000041|sideboard|b0000000-0000-0000-0000-000000000210|0|0|0|0.33|0|0|1|1|[U]|unavailable|Unavailable
        e0000000-0000-0000-0000-000000000050|sideboard|nil|1|0|1|nil|nil|nil|nil|nil|[C]|unavailable|Unavailable
        e0000000-0000-0000-0000-000000000051|sideboard|nil|1|0|1|nil|nil|nil|nil|nil|[C]|unavailable|Unavailable
        e0000000-0000-0000-0000-000000000054|sideboard|nil|1|0|1|nil|nil|nil|nil|nil|[C]|unavailable|Unavailable
        e0000000-0000-0000-0000-000000000053|sideboard|nil|1|0|1|nil|nil|nil|nil|nil|[C]|unavailable|Unavailable
        e0000000-0000-0000-0000-000000000034|maybeboard|b0000000-0000-0000-0000-000000000203|4|0|4|nil|nil|nil|3|3|[B]|legal|Legal
        e0000000-0000-0000-0000-000000000042|maybeboard|b0000000-0000-0000-0000-000000000210|3|3|0|0.33|0.99|0|1|1|[U]|unavailable|Unavailable
        totals|20|8|12|12.78|21.48|0|9|6
        curve|0=0,1=3,2=0,3=12,4=0,5=0,6+=0|unavailable=5
        colors|W:White=0,U:Blue=3,B:Black=12,R:Red=0,G:Green=0,C:Colorless=5|unavailable=0
        legality|pauper|Pauper|legal:Legal=12,not_legal:Not legal=0,restricted:Restricted=0,banned:Banned=0,unavailable:Unavailable=8
        """);

    [Fact]
    public void EmptyOathbreakerDeck() => AssertDump(
        DeckReportCalculator.Build(Input("oathbreaker", [], [], owned: NoneOwned)),
        """
        totals|0|0|0|0|0|0|0|0
        curve|0=0,1=0,2=0,3=0,4=0,5=0,6+=0|unavailable=0
        colors|W:White=0,U:Blue=0,B:Black=0,R:Red=0,G:Green=0,C:Colorless=0|unavailable=0
        legality|oathbreaker|Oathbreaker|legal:Legal=0,not_legal:Not legal=0,restricted:Restricted=0,banned:Banned=0,unavailable:Unavailable=0
        """);

    // ---- Spec scenarios: "Deck Ownership, Value, And Composition Report". ----

    [Fact]
    public void PriceAnEntryFromItsExactPrintPreference()
    {
        var entry = Assert.Single(DeckReportCalculator.Build(G2()).Entries);

        Assert.Equal(Print(22), entry.DisplayPrintId);
        Assert.Equal("2.25", Text(entry.UnitPriceUsd));
    }

    [Fact]
    public void PriceAnEntryWithoutAPrintPreference()
    {
        var featured = DeckReportCalculator.Build(G1(NoneOwned)).Entries[0];
        Assert.Equal(Print(1), featured.DisplayPrintId);
        Assert.Equal("2.50", Text(featured.UnitPriceUsd));

        // An Oracle card without a featured print yields no display print and no anchor.
        var none = DeckReportCalculator.Build(Input("modern", [Row(1, DeckSection.Mainboard, Bolt, 1, T0)], [Bolt], owned: NoneOwned)).Entries[0];
        Assert.Null(none.DisplayPrintId);
        Assert.Null(none.UnitPriceUsd);
    }

    [Fact]
    public void AnExactPrintWithoutAPriceDoesNotFallBackToTheFeaturedPrice()
    {
        var report = DeckReportCalculator.Build(G5(G5Owned));
        var unpricedExact = Assert.Single(report.Entries, static entry => entry.Entry.Id == Entry(34));

        Assert.Equal(Print(203), unpricedExact.DisplayPrintId);
        Assert.Null(unpricedExact.UnitPriceUsd);
    }

    [Fact]
    public void AnExactPrintMissingFromTheAnchorsFallsBackToTheFeaturedPrint()
    {
        // The report service supplies every exact print; one missing from the anchors falls back.
        var input = G2() with { ExactPrints = new Dictionary<Guid, DeckPrintAnchor>() };
        var entry = Assert.Single(DeckReportCalculator.Build(input).Entries);

        Assert.Equal(Print(21), entry.DisplayPrintId);
        Assert.Equal("1.00", Text(entry.UnitPriceUsd));
    }

    [Fact]
    public void ReportWhileOwnershipIsUnavailable()
    {
        var known = DeckReportCalculator.Build(G5(G5Owned));
        var unknown = DeckReportCalculator.Build(G5(owned: null));

        Assert.Null(unknown.TotalOwnedQuantity);
        Assert.Null(unknown.TotalMissingQuantity);
        Assert.Null(unknown.CurrentValueUsd);
        Assert.Null(unknown.MissingValueUsd);
        Assert.Null(unknown.OwnedQuantityWithoutPrice);
        Assert.Null(unknown.MissingQuantityWithoutPrice);
        Assert.All(unknown.Entries, static entry =>
        {
            Assert.Null(entry.OwnedQuantity);
            Assert.Null(entry.MissingQuantity);
            Assert.Null(entry.OwnedValueUsd);
            Assert.Null(entry.MissingValueUsd);
        });

        // Everything that is not an ownership field is still computed, and identical.
        Assert.Equal(known.TotalRequiredQuantity, unknown.TotalRequiredQuantity);
        Assert.Equal(known.PriceAnchorUnavailableEntryCount, unknown.PriceAnchorUnavailableEntryCount);
        Assert.Equal(known.CurveBuckets, unknown.CurveBuckets);
        Assert.Equal(known.CurveUnavailableQuantity, unknown.CurveUnavailableQuantity);
        Assert.Equal(known.ColorTotals, unknown.ColorTotals);
        Assert.Equal(known.ColorUnavailableQuantity, unknown.ColorUnavailableQuantity);
        Assert.Equal(known.Legality.Format, unknown.Legality.Format);
        Assert.Equal(known.Legality.Label, unknown.Legality.Label);
        Assert.Equal(known.Legality.Statuses, unknown.Legality.Statuses);
        Assert.Equal(
            known.Entries.Select(static entry => NonOwnership(entry)),
            unknown.Entries.Select(static entry => NonOwnership(entry)));
    }

    [Fact]
    public void AllocateOwnedCopiesAcrossSections()
    {
        var report = DeckReportCalculator.Build(Input(
            "modern",
            [
                Row(2, DeckSection.Sideboard, Bolt, 2, T0),
                Row(1, DeckSection.Mainboard, Bolt, 3, T0.AddSeconds(5))
            ],
            [Bolt],
            owned: new Dictionary<Guid, int> { [Bolt.OracleCardId] = 4 }));

        var mainboard = Assert.Single(report.Entries, static entry => entry.Entry.Section == DeckSection.Mainboard);
        var sideboard = Assert.Single(report.Entries, static entry => entry.Entry.Section == DeckSection.Sideboard);
        Assert.Equal((3, 0), (mainboard.OwnedQuantity, mainboard.MissingQuantity));
        Assert.Equal((1, 1), (sideboard.OwnedQuantity, sideboard.MissingQuantity));
    }

    /// <summary>
    /// Scenario "Allocate owned copies within a section": the earlier-created entry is filled
    /// first, even when its identifier is higher or its day of the month is later, and entries
    /// created in the same second are filled in identifier order. The report lists the entries
    /// in the order they fill.
    /// </summary>
    [Fact]
    public void AllocateOwnedCopiesWithinASection()
    {
        var earlier = Row(2, DeckSection.Mainboard, Bolt, 2, new DateTimeOffset(2026, 1, 31, 23, 59, 59, TimeSpan.Zero), Print(2));
        var later = Row(1, DeckSection.Mainboard, Bolt, 2, new DateTimeOffset(2026, 2, 1, 0, 0, 0, TimeSpan.Zero), Print(3));

        var byTime = DeckReportCalculator.Build(Input(
            "modern",
            [later, earlier],
            [Bolt],
            owned: new Dictionary<Guid, int> { [Bolt.OracleCardId] = 3 }));

        Assert.Equal((2, 0), Owned(byTime, earlier.Id));
        Assert.Equal((1, 1), Owned(byTime, later.Id));
        Assert.Equal([earlier.Id, later.Id], byTime.Entries.Select(static entry => entry.Entry.Id));

        var highId = Row(5, DeckSection.Mainboard, Bolt, 1, T0, Print(5));
        var lowId = Row(4, DeckSection.Mainboard, Bolt, 1, T0, Print(4));

        var bySecond = DeckReportCalculator.Build(Input(
            "modern",
            [highId, lowId],
            [Bolt],
            owned: new Dictionary<Guid, int> { [Bolt.OracleCardId] = 1 }));

        Assert.Equal((1, 0), Owned(bySecond, lowId.Id));
        Assert.Equal((0, 1), Owned(bySecond, highId.Id));
        Assert.Equal([lowId.Id, highId.Id], bySecond.Entries.Select(static entry => entry.Entry.Id));

        static (int?, int?) Owned(DeckReport report, Guid id)
        {
            var entry = Assert.Single(report.Entries, entry => entry.Entry.Id == id);
            return (entry.OwnedQuantity, entry.MissingQuantity);
        }
    }

    /// <summary>
    /// The calculator counts exactly the copies it is given, per Oracle card; the exclusion of
    /// another user's copies is the owned-copy contract's.
    /// </summary>
    [Fact]
    public void CountOnlyTheSuppliedOwnedCopies()
    {
        var report = DeckReportCalculator.Build(Input(
            "modern",
            [Row(1, DeckSection.Mainboard, Bolt, 2, T0)],
            [Bolt],
            owned: new Dictionary<Guid, int> { [Oracle(99)] = 7 }));

        var entry = Assert.Single(report.Entries);
        Assert.Equal((0, 2), (entry.OwnedQuantity, entry.MissingQuantity));
        Assert.Equal(0, report.TotalOwnedQuantity);
    }

    [Fact]
    public void ReportAnEntryWithoutAPriceAnchor()
    {
        var report = DeckReportCalculator.Build(Input(
            "modern",
            [Row(1, DeckSection.Mainboard, Mystery, 3, T0)],
            [Mystery],
            featured: new Dictionary<Guid, DeckPrintAnchor> { [Mystery.OracleCardId] = new(Print(31), null) },
            owned: new Dictionary<Guid, int> { [Mystery.OracleCardId] = 1 }));

        var entry = Assert.Single(report.Entries);
        Assert.Null(entry.OwnedValueUsd);
        Assert.Null(entry.MissingValueUsd);
        Assert.Equal("0", Text(report.CurrentValueUsd));
        Assert.Equal("0", Text(report.MissingValueUsd));
        Assert.Equal(1, report.OwnedQuantityWithoutPrice);
        Assert.Equal(2, report.MissingQuantityWithoutPrice);
        Assert.Equal(1, report.PriceAnchorUnavailableEntryCount);
    }

    [Fact]
    public void ReportCompositionAndLegality()
    {
        var report = DeckReportCalculator.Build(G4());

        Assert.Equal(["0", "1", "2", "3", "4", "5", "6+"], report.CurveBuckets.Select(static row => row.Label));
        Assert.Equal(["W", "U", "B", "R", "G", "C"], report.ColorTotals.Select(static row => row.Symbol));
        Assert.Equal(["White", "Blue", "Black", "Red", "Green", "Colorless"], report.ColorTotals.Select(static row => row.Label));
        Assert.Equal(
            ["legal", "not_legal", "restricted", "banned", "unavailable"],
            report.Legality.Statuses.Select(static row => row.Status));
        Assert.Equal(
            ["Legal", "Not legal", "Restricted", "Banned", "Unavailable"],
            report.Legality.Statuses.Select(static row => row.Label));
        Assert.Equal(report.TotalRequiredQuantity, report.CurveBuckets.Sum(static row => row.Quantity) + report.CurveUnavailableQuantity);
        Assert.Equal(report.TotalRequiredQuantity, report.Legality.Statuses.Sum(static row => row.Quantity));

        // An absent key (an empty list) is colorless; null, or no known color, is unavailable.
        Assert.Equal(["C"], DeckReportCalculator.NormalizeColorIdentity([]));
        Assert.Empty(DeckReportCalculator.NormalizeColorIdentity(null));
        Assert.Empty(DeckReportCalculator.NormalizeColorIdentity(["C"]));
        Assert.Empty(DeckReportCalculator.NormalizeColorIdentity(["1"]));
        Assert.Equal(["G", "W"], DeckReportCalculator.NormalizeColorIdentity(["G", "W", "G", "X"]));

        // No mana value, or no legality for the format, is unavailable.
        Assert.Null(DeckReportCalculator.NormalizeManaValue(null));
        Assert.Equal(DeckLegalityStatuses.Unavailable, DeckReportCalculator.LegalityStatus(Legal("modern", "legal"), "brawl"));
        Assert.Equal(DeckLegalityStatuses.Unavailable, DeckReportCalculator.LegalityStatus(null, "brawl"));
    }

    // ---- Workspace numbers: ownership coverage, explicit price anchors, and legality. ----

    [Fact]
    public void WorkspaceReportNumbersCoverOwnershipPriceAndLegality()
    {
        var report = DeckReportCalculator.Build(Input(
            "modern",
            [
                Row(1, DeckSection.Mainboard, Bolt, 4, T0),
                Row(2, DeckSection.Sideboard, Bolt, 2, T0.AddSeconds(1)),
                Row(3, DeckSection.Mainboard, Mystery, 2, T0.AddSeconds(2)),
                Row(4, DeckSection.Maybeboard, Finisher, 1, T0.AddSeconds(3))
            ],
            [Bolt, Mystery, Finisher],
            featured: new Dictionary<Guid, DeckPrintAnchor>
            {
                [Bolt.OracleCardId] = new(Print(1), 2.50m),
                [Mystery.OracleCardId] = new(Print(31), null),
                [Finisher.OracleCardId] = new(Print(41), 1.00m)
            },
            owned: new Dictionary<Guid, int> { [Bolt.OracleCardId] = 5 }));

        Assert.Equal((5L, 9L, 4L), (report.TotalOwnedQuantity!.Value, report.TotalRequiredQuantity, report.TotalMissingQuantity!.Value));
        Assert.Equal("12.50", Text(report.CurrentValueUsd));
        Assert.Equal("Modern", report.Legality.Label);
        Assert.Equal(2, report.CurveUnavailableQuantity);
        Assert.Equal(1, report.CurveBuckets.Single(static row => row.Label == "6+").Quantity);
        Assert.Equal(
            [(Entry(1), 4, 4), (Entry(3), 0, 2), (Entry(2), 1, 2), (Entry(4), 0, 1)],
            report.Entries.Select(static entry => (entry.Entry.Id, entry.OwnedQuantity!.Value, entry.RequiredQuantity)));
        Assert.Equal("1.00", Text(report.Entries.Single(static entry => entry.Entry.Id == Entry(4)).MissingValueUsd));
    }

    // ---- Pinned details. ----

    [Fact]
    public void ValuesKeepTheScaleOfTheMultiplication()
    {
        var report = DeckReportCalculator.Build(G5(G5Owned));

        Assert.Equal("0.30", Text(report.Entries.Single(static entry => entry.Entry.Id == Entry(30)).OwnedValueUsd));
        Assert.Equal("1.5", Text(report.Entries.Single(static entry => entry.Entry.Id == Entry(31)).OwnedValueUsd));
        Assert.Equal("0", Text(report.Entries.Single(static entry => entry.Entry.Id == Entry(32)).MissingValueUsd));
        Assert.Equal("12.78", Text(report.CurrentValueUsd));
    }

    [Theory]
    [InlineData("commander", "Commander")]
    [InlineData("standard", "Standard")]
    [InlineData("pioneer", "Pioneer")]
    [InlineData("modern", "Modern")]
    [InlineData("legacy", "Legacy")]
    [InlineData("vintage", "Vintage")]
    [InlineData("pauper", "Pauper")]
    [InlineData("explorer", "Explorer")]
    [InlineData("historic", "Historic")]
    [InlineData("timeless", "Timeless")]
    [InlineData("alchemy", "Alchemy")]
    [InlineData("brawl", "Brawl")]
    [InlineData("oathbreaker", "Oathbreaker")]
    [InlineData("two_headed_GIANT", "Two headed giant")]
    public void FormatLabelCapitalizesTheFormat(string format, string label) =>
        Assert.Equal(label, DeckReportCalculator.FormatLabel(format));

    [Theory]
    [InlineData("0", 0L, "0")]
    [InlineData("2.5", 2L, "2")]
    [InlineData("5.0", 5L, "5")]
    [InlineData("5.99", 5L, "5")]
    [InlineData("6", 6L, "6+")]
    [InlineData("1000000", 1000000L, "6+")]
    [InlineData("-0.0", 0L, "0")]
    [InlineData("79228162514264337593543950335", long.MaxValue, "6+")]
    public void ManaValueTruncatesAndBuckets(string raw, long manaValue, string bucket)
    {
        var normalized = DeckReportCalculator.NormalizeManaValue(decimal.Parse(raw, CultureInfo.InvariantCulture));

        Assert.Equal(manaValue, normalized);
        Assert.Equal(bucket, DeckReportCalculator.CurveBucket(normalized));
    }

    [Theory]
    [InlineData("-1")]
    [InlineData("-0.5")]
    public void NegativeManaValueIsUnavailable(string raw) =>
        Assert.Null(DeckReportCalculator.NormalizeManaValue(decimal.Parse(raw, CultureInfo.InvariantCulture)));

    [Fact]
    public void InsertedAtOrderIsChronological()
    {
        var jan31 = new DateTimeOffset(2026, 1, 31, 0, 0, 0, TimeSpan.Zero);
        var feb01 = new DateTimeOffset(2026, 2, 1, 0, 0, 0, TimeSpan.Zero);
        var dec02 = new DateTimeOffset(2025, 12, 2, 0, 0, 0, TimeSpan.Zero);

        Assert.Equal(
            [dec02, jan31, feb01],
            new[] { jan31, feb01, dec02 }.Order(Comparer<DateTimeOffset>.Create(static (x, y) => DeckReportCalculator.CompareInsertedAt(x, y))));

        // A missing timestamp is 0001-01-01T00:00:00Z, and offsets compare in UTC.
        Assert.Equal(0, DeckReportCalculator.CompareInsertedAt(null, new DateTimeOffset(1, 1, 1, 0, 0, 0, TimeSpan.Zero)));
        Assert.True(DeckReportCalculator.CompareInsertedAt(null, dec02) < 0);
        Assert.Equal(0, DeckReportCalculator.CompareInsertedAt(
            new DateTimeOffset(2026, 1, 1, 2, 0, 0, TimeSpan.FromHours(2)),
            new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero)));
    }

    [Fact]
    public void IdentifiersTieBreakAsLowercaseUuidText()
    {
        var card = Card(1, "Same", 1m, ["R"], null);
        var high = new DeckReportEntry(Guid.Parse("ffffffff-0000-0000-0000-000000000000"), DeckSection.Mainboard, card.OracleCardId, null, 1, T0);
        var low = new DeckReportEntry(Guid.Parse("0fffffff-ffff-ffff-ffff-ffffffffffff"), DeckSection.Mainboard, card.OracleCardId, null, 1, T0);

        var report = DeckReportCalculator.Build(Input("modern", [high, low], [card], owned: new Dictionary<Guid, int> { [card.OracleCardId] = 1 }));

        Assert.Equal([low.Id, high.Id], report.Entries.Select(static entry => entry.Entry.Id));
        Assert.Equal([1, 0], report.Entries.Select(static entry => entry.OwnedQuantity!.Value));
    }

    [Fact]
    public void AnEntryWithoutCardFactsIsRejected()
    {
        var input = Input("modern", [Row(1, DeckSection.Mainboard, Bolt, 1, T0)], [], owned: NoneOwned);

        Assert.Throws<ArgumentException>(() => DeckReportCalculator.Build(input));
    }

    // ---- Helpers. ----

    private static (DeckReportEntry, Guid?, int, decimal?, long?, string?, string, string, string) NonOwnership(DeckEntryReport entry) =>
        (entry.Entry, entry.DisplayPrintId, entry.RequiredQuantity, entry.UnitPriceUsd, entry.ManaValue, entry.CurveBucket,
            string.Join(',', entry.ColorIdentity), entry.FormatLegalityStatus, entry.FormatLegalityLabel);

    private static string Text(object? value) => value switch
    {
        null => "nil",
        decimal number => number.ToString(CultureInfo.InvariantCulture),
        IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString() ?? "nil"
    };

    /// <summary>Compares a report with an expected dump: one line per entry, then the totals, curve, colors, and legality.</summary>
    private static void AssertDump(DeckReport report, string expected)
    {
        var lines = new StringBuilder();
        foreach (var entry in report.Entries)
        {
            lines.AppendLine(string.Join('|',
                entry.Entry.Id.ToString("D", CultureInfo.InvariantCulture),
                entry.Entry.Section.ToString().ToLowerInvariant(),
                entry.DisplayPrintId?.ToString("D", CultureInfo.InvariantCulture) ?? "nil",
                Text(entry.RequiredQuantity),
                Text(entry.OwnedQuantity),
                Text(entry.MissingQuantity),
                Text(entry.UnitPriceUsd),
                Text(entry.OwnedValueUsd),
                Text(entry.MissingValueUsd),
                Text(entry.ManaValue),
                entry.CurveBucket ?? "nil",
                $"[{string.Join(',', entry.ColorIdentity)}]",
                entry.FormatLegalityStatus,
                entry.FormatLegalityLabel));
        }

        lines.AppendLine(string.Join('|',
            "totals",
            Text(report.TotalRequiredQuantity),
            Text(report.TotalOwnedQuantity),
            Text(report.TotalMissingQuantity),
            Text(report.CurrentValueUsd),
            Text(report.MissingValueUsd),
            Text(report.OwnedQuantityWithoutPrice),
            Text(report.MissingQuantityWithoutPrice),
            Text(report.PriceAnchorUnavailableEntryCount)));
        lines.AppendLine(
            CultureInfo.InvariantCulture,
            $"curve|{string.Join(',', report.CurveBuckets.Select(static row => $"{row.Label}={row.Quantity}"))}|unavailable={report.CurveUnavailableQuantity}");
        lines.AppendLine(
            CultureInfo.InvariantCulture,
            $"colors|{string.Join(',', report.ColorTotals.Select(static row => $"{row.Symbol}:{row.Label}={row.Quantity}"))}|unavailable={report.ColorUnavailableQuantity}");
        lines.Append(
            CultureInfo.InvariantCulture,
            $"legality|{report.Legality.Format}|{report.Legality.Label}|{string.Join(',', report.Legality.Statuses.Select(static row => $"{row.Status}:{row.Label}={row.Quantity}"))}");

        Assert.Equal(expected.ReplaceLineEndings("\n"), lines.ToString().ReplaceLineEndings("\n"));
    }
}
