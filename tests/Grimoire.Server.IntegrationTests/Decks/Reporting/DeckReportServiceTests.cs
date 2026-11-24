using System.Globalization;
using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Collection.Contracts;
using Grimoire.Server.Features.Decks.Internal.Construction;
using Grimoire.Server.Features.Decks.Internal.Reporting;
using Grimoire.Server.IntegrationTests.Catalog;
using Grimoire.Server.IntegrationTests.Persistence;

namespace Grimoire.Server.IntegrationTests.Decks.Reporting;

/// <summary>
/// The workspace report service on PostgreSQL: decks, users, and collection copies seeded as
/// the migration role over the catalog fixture plus the deck supplement, read through the
/// production <see cref="ICatalogDeckCards"/> and <see cref="ICollectionOwnedCopyCounts"/>.
/// Covers the scenarios of "Deck Ownership, Value, And Composition Report" and the report
/// scenarios of "Deck Legality Waits For Current Catalog Data".
/// </summary>
[Collection(DeckReportPostgreSqlTestGroup.Name)]
public sealed class DeckReportServiceTests(PostgreSqlFixture fixture)
{
    private static readonly Guid Krenko = Guid.Parse("68418069-f615-40ef-ae0d-764192acae00");
    private static readonly Guid KrenkoM13 = Guid.Parse("aa078518-0ce2-4c6f-9061-aa7e22ed7493");
    private static readonly Guid KrenkoDuelDeck = Guid.Parse("5a04a833-0ccf-4f59-9d94-2018e2f220e0");
    private static readonly Guid Atraxa = Guid.Parse("7e6b9b59-cd68-4e3c-827b-38833c92d6eb");
    private static readonly Guid AtraxaDoubleMasters = Guid.Parse("d0d33d52-3d28-4635-b985-51e126289259");
    private static readonly Guid AtraxaCommander2016 = Guid.Parse("c34ae834-775e-447a-a330-0270c227c667");
    private static readonly Guid AtraxaCommanderAnthology = Guid.Parse("b2e330dd-7cd3-445d-9c05-56e4a57526e9");
    private static readonly Guid WearTear = Guid.Parse("9842734c-1eac-4509-a731-4c22017ae586");
    private static readonly Guid WearTearLegends = Guid.Parse("0f279560-7e9f-4a6d-9fd6-6c8c6bd94a1b");
    private static readonly Guid CommandTower = Guid.Parse("0895c9b7-ae7d-4bb3-af17-3b75deb50a25");
    private static readonly Guid CommandTowerC13 = Guid.Parse("7b2de1d7-0b13-423b-b0ca-31eb38b5b81f");
    private static readonly Guid Thrasios = Guid.Parse("3d867016-2601-4a37-a73d-308898d3bd37");
    private static readonly Guid ThrasiosCommander2016 = Guid.Parse("21e27b91-c7f1-4709-aa0d-8b5d81b22a0a");
    private static readonly Guid Tymna = Guid.Parse("d15642e4-e61c-4d29-af48-de837991245e");
    private static readonly Guid NewmoonHerald = Guid.Parse("d0000000-0000-4000-8000-000000000041");
    private static readonly Guid DawnwardPilgrim = Guid.Parse("d0000000-0000-4000-8000-000000000051");
    private static readonly Guid HorizonHerald = Guid.Parse("60000000-0000-4000-8000-000000000002");

    private static readonly DateTime T0 = new(2026, 2, 1, 0, 0, 0, DateTimeKind.Unspecified);

    [Fact]
    public async Task AnExactPrintPreferencePricesTheEntryAndOtherwiseTheFeaturedPrintDoes()
    {
        await using var host = await DeckReportTestHost.CreateAsync(fixture);
        var unfeatured = Probe(1);
        await host.AddCardAsync(
            unfeatured,
            ProbePrint(1),
            "Unfeatured Probe",
            """{"name": "Unfeatured Probe", "cmc": 1.0, "color_identity": ["B"], "legalities": {"commander": "legal"}}""",
            priceUsd: 5.00m,
            featured: false);
        var owner = await host.AddUserAsync();
        var deck = await host.AddDeckAsync(owner, "commander",
        [
            new(DeckSection.Mainboard, Krenko, KrenkoM13, 2, T0),
            new(DeckSection.Mainboard, WearTear, null, 1, T0),
            new(DeckSection.Mainboard, unfeatured, null, 1, T0)
        ]);
        await host.AddCopiesAsync(owner, KrenkoDuelDeck, 1);

        var report = (await host.BuiltAsync(await host.ReadRequestAsync(deck))).Report;

        // Krenko's exact M13 print (2.41) wins over its featured Duel Decks print (1.66).
        var krenko = EntryFor(report, Krenko);
        Assert.Equal(KrenkoM13, krenko.DisplayPrintId);
        Assert.Equal(2.41m, krenko.UnitPriceUsd);
        Assert.Equal((1, 1), (krenko.OwnedQuantity, krenko.MissingQuantity));
        Assert.Equal((2.41m, 2.41m), (krenko.OwnedValueUsd, krenko.MissingValueUsd));

        var wearTear = EntryFor(report, WearTear);
        Assert.Equal(WearTearLegends, wearTear.DisplayPrintId);
        Assert.Equal(1.87m, wearTear.UnitPriceUsd);
        Assert.Equal((0m, 1.87m), (wearTear.OwnedValueUsd, wearTear.MissingValueUsd));

        // A card without a featured print has no display print and no price anchor, even
        // though one of its prints is priced.
        var probe = EntryFor(report, unfeatured);
        Assert.Null(probe.DisplayPrintId);
        Assert.Null(probe.UnitPriceUsd);
        Assert.Equal((0, 1), (probe.OwnedQuantity, probe.MissingQuantity));
        Assert.Equal((null, null), (probe.OwnedValueUsd, probe.MissingValueUsd));

        Assert.Equal(2.41m, report.CurrentValueUsd);
        Assert.Equal(4.28m, report.MissingValueUsd);
        Assert.Equal(1, report.PriceAnchorUnavailableEntryCount);
        Assert.Equal((0L, 1L), (report.OwnedQuantityWithoutPrice, report.MissingQuantityWithoutPrice));
    }

    [Fact]
    public async Task AnEntryWhoseDisplayPrintHasNoPriceIsCountedWithoutAPriceAnchor()
    {
        await using var host = await DeckReportTestHost.CreateAsync(fixture);
        var owner = await host.AddUserAsync();
        var deck = await host.AddDeckAsync(owner, "commander",
        [
            new(DeckSection.Mainboard, Atraxa, AtraxaCommander2016, 3, T0),
            new(DeckSection.Mainboard, CommandTower, null, 2, T0)
        ]);
        await host.AddCopiesAsync(owner, AtraxaDoubleMasters, 1);
        await host.AddCopiesAsync(owner, CommandTowerC13, 2);

        var report = (await host.BuiltAsync(await host.ReadRequestAsync(deck))).Report;

        // The exact print has no USD price; the featured print's price is not used instead.
        var atraxa = EntryFor(report, Atraxa);
        Assert.Equal(AtraxaCommander2016, atraxa.DisplayPrintId);
        Assert.Null(atraxa.UnitPriceUsd);
        Assert.Equal((1, 2), (atraxa.OwnedQuantity, atraxa.MissingQuantity));
        Assert.Equal((null, null), (atraxa.OwnedValueUsd, atraxa.MissingValueUsd));

        Assert.Equal(1, report.PriceAnchorUnavailableEntryCount);
        Assert.Equal((1L, 2L), (report.OwnedQuantityWithoutPrice, report.MissingQuantityWithoutPrice));
        Assert.Equal((3L, 2L), (report.TotalOwnedQuantity, report.TotalMissingQuantity));
        Assert.Equal(0.64m, report.CurrentValueUsd);
        Assert.Equal(0m, report.MissingValueUsd);
    }

    [Fact]
    public async Task OwnedCopiesFillTheMainboardBeforeTheSideboard()
    {
        await using var host = await DeckReportTestHost.CreateAsync(fixture);
        var owner = await host.AddUserAsync();
        var stranger = await host.AddUserAsync();
        var deck = await host.AddDeckAsync(owner, "commander",
        [
            new(DeckSection.Sideboard, Krenko, null, 2, T0),
            new(DeckSection.Mainboard, Krenko, null, 3, T0.AddSeconds(1))
        ]);

        // Four copies across two prints of the Oracle card; print-less copies and another
        // user's copies count for nothing.
        await host.AddCopiesAsync(owner, KrenkoDuelDeck, 3);
        await host.AddCopiesAsync(owner, KrenkoM13, 1);
        await host.AddCopiesAsync(owner, null, 2);
        await host.AddCopiesAsync(stranger, KrenkoDuelDeck, 10);

        var report = (await host.BuiltAsync(await host.ReadRequestAsync(deck))).Report;

        var mainboard = Assert.Single(report.Entries, static entry => entry.Entry.Section == DeckSection.Mainboard);
        var sideboard = Assert.Single(report.Entries, static entry => entry.Entry.Section == DeckSection.Sideboard);
        Assert.Equal((3, 0), (mainboard.OwnedQuantity, mainboard.MissingQuantity));
        Assert.Equal((1, 1), (sideboard.OwnedQuantity, sideboard.MissingQuantity));
        Assert.Equal((4L, 1L), (report.TotalOwnedQuantity, report.TotalMissingQuantity));
        Assert.Equal(owner, Assert.Single(host.OwnedCopyCounts.Requests).OwnerId);
    }

    [Fact]
    public async Task AnotherUsersCopiesNeverCountTowardTheOwnersDeck()
    {
        await using var host = await DeckReportTestHost.CreateAsync(fixture);
        var owner = await host.AddUserAsync();
        var stranger = await host.AddUserAsync();
        SeededEntry[] entries = [new(DeckSection.Mainboard, Atraxa, null, 4, T0)];
        var ownersDeck = await host.AddDeckAsync(owner, "commander", entries);
        var strangersDeck = await host.AddDeckAsync(stranger, "commander", entries);
        await host.AddCopiesAsync(stranger, AtraxaDoubleMasters, 4);

        var ownersReport = (await host.BuiltAsync(await host.ReadRequestAsync(ownersDeck))).Report;
        var strangersReport = (await host.BuiltAsync(await host.ReadRequestAsync(strangersDeck))).Report;

        Assert.Equal((0, 4), (ownersReport.Entries[0].OwnedQuantity, ownersReport.Entries[0].MissingQuantity));
        Assert.Equal((0L, 4L), (ownersReport.TotalOwnedQuantity, ownersReport.TotalMissingQuantity));

        // The same copies do count for their own owner's identical deck.
        Assert.Equal((4, 0), (strangersReport.Entries[0].OwnedQuantity, strangersReport.Entries[0].MissingQuantity));
    }

    [Fact]
    public async Task EarlierCreatedEntriesFillFirstAndSameSecondEntriesFillInIdentifierOrder()
    {
        await using var host = await DeckReportTestHost.CreateAsync(fixture);
        var owner = await host.AddUserAsync();
        var latest = Guid.Parse("e1000000-0000-4000-8000-000000000001");
        var sameSecondHigh = Guid.Parse("e1000000-0000-4000-8000-000000000009");
        var sameSecondLow = Guid.Parse("e1000000-0000-4000-8000-000000000002");
        var deck = await host.AddDeckAsync(owner, "commander",
        [
            new(DeckSection.Mainboard, Atraxa, AtraxaDoubleMasters, 2, T0.AddSeconds(5), latest),
            new(DeckSection.Mainboard, Atraxa, AtraxaCommander2016, 2, T0.AddSeconds(1), sameSecondHigh),
            new(DeckSection.Mainboard, Atraxa, AtraxaCommanderAnthology, 2, T0.AddSeconds(1), sameSecondLow)
        ]);
        await host.AddCopiesAsync(owner, AtraxaCommander2016, 2);
        await host.AddCopiesAsync(owner, AtraxaCommanderAnthology, 1);

        var report = (await host.BuiltAsync(await host.ReadRequestAsync(deck))).Report;

        // Fill order is creation time, then identifier, whatever print each entry prefers,
        // and the report lists the entries in that order.
        Assert.Equal([sameSecondLow, sameSecondHigh, latest], report.Entries.Select(static entry => entry.Entry.Id));
        Assert.Equal(
            [(2, 0), (1, 1), (0, 2)],
            report.Entries.Select(static entry => (entry.OwnedQuantity, entry.MissingQuantity)));
    }

    [Fact]
    public async Task CompositionAndLegalityTotalsSumRequiredQuantitiesInTheirFixedOrders()
    {
        await using var host = await DeckReportTestHost.CreateAsync(fixture);
        (string Name, string Payload)[] probes =
        [
            ("Probe Absent Colors", """{"cmc": 0.0, "legalities": {"vintage": "legal"}}"""),
            ("Probe Empty Colors", """{"cmc": 7.5, "color_identity": [], "legalities": {"vintage": "restricted"}}"""),
            ("Probe Null Colors", """{"color_identity": null, "legalities": {"vintage": "banned"}}"""),
            ("Probe Number Colors", """{"cmc": 2.0, "color_identity": [1], "legalities": {"vintage": "not_legal"}}"""),
            ("Probe Known Colors", """{"cmc": 5.9, "color_identity": ["G", "W", "G", "X"], "legalities": {"commander": "legal"}}"""),
            ("Probe Odd Legality", """{"cmc": -1, "color_identity": ["U"], "legalities": {"vintage": "pending"}}""")
        ];
        var entries = new List<SeededEntry>();
        for (var index = 0; index < probes.Length; index++)
        {
            await host.AddCardAsync(Probe(10 + index), ProbePrint(10 + index), probes[index].Name, probes[index].Payload, 1.00m, featured: true);
            entries.Add(new(DeckSection.Mainboard, Probe(10 + index), null, index + 1, T0));
        }

        entries.Add(new(DeckSection.Mainboard, WearTear, null, 7, T0));
        var owner = await host.AddUserAsync();
        var deck = await host.AddDeckAsync(owner, "vintage", entries);

        var report = (await host.BuiltAsync(await host.ReadRequestAsync(deck))).Report;

        // Entries list by the card name the read supplies, not by identifier: Wear // Tear
        // has the lowest identifier, and the probes' identifiers follow their seeding order.
        Assert.Equal(
            [Probe(10), Probe(11), Probe(14), Probe(12), Probe(13), Probe(15), WearTear],
            report.Entries.Select(static entry => entry.Entry.OracleCardId));

        // A stored price ending in zero keeps its scale through the read and the multiplication.
        var emptyColors = EntryFor(report, Probe(11));
        Assert.Equal("1.00", emptyColors.UnitPriceUsd?.ToString(CultureInfo.InvariantCulture));
        Assert.Equal("2.00", emptyColors.MissingValueUsd?.ToString(CultureInfo.InvariantCulture));

        Assert.Equal(28, report.TotalRequiredQuantity);
        Assert.Equal(
            [("0", 1L), ("1", 0L), ("2", 4L), ("3", 7L), ("4", 0L), ("5", 5L), ("6+", 2L)],
            report.CurveBuckets.Select(static bucket => (bucket.Label, bucket.Quantity)));
        Assert.Equal(9, report.CurveUnavailableQuantity);
        Assert.Equal(
            [("W", 12L), ("U", 6L), ("B", 0L), ("R", 7L), ("G", 5L), ("C", 3L)],
            report.ColorTotals.Select(static total => (total.Symbol, total.Quantity)));
        Assert.Equal(7, report.ColorUnavailableQuantity);
        Assert.Equal(("vintage", "Vintage"), (report.Legality.Format, report.Legality.Label));
        Assert.Equal(
            [("legal", 8L), ("not_legal", 4L), ("restricted", 2L), ("banned", 3L), ("unavailable", 11L)],
            report.Legality.Statuses.Select(static row => (row.Status, row.Quantity)));
    }

    [Fact]
    public async Task OwnershipIsUnknownWhileTheCollectionIsUnavailable()
    {
        await using var host = await DeckReportTestHost.CreateAsync(fixture, collectionUnavailable: true);
        var owner = await host.AddUserAsync();
        var deck = await host.AddDeckAsync(owner, "commander",
        [
            new(DeckSection.Mainboard, Krenko, KrenkoM13, 2, T0),
            new(DeckSection.Mainboard, CommandTower, null, 1, T0)
        ]);
        await host.AddCopiesAsync(owner, KrenkoM13, 2);

        var built = await host.BuiltAsync(await host.ReadRequestAsync(deck));
        var report = built.Report;

        Assert.Equal(
            new CollectionOwnedCopyCountsResult.Unavailable(CollectionState.Absent),
            Assert.Single(host.OwnedCopyCounts.Requests).Result);

        // Every ownership field is unknown, not zero.
        Assert.Null(report.TotalOwnedQuantity);
        Assert.Null(report.TotalMissingQuantity);
        Assert.Null(report.CurrentValueUsd);
        Assert.Null(report.MissingValueUsd);
        Assert.Null(report.OwnedQuantityWithoutPrice);
        Assert.Null(report.MissingQuantityWithoutPrice);
        Assert.All(report.Entries, static entry =>
        {
            Assert.Null(entry.OwnedQuantity);
            Assert.Null(entry.MissingQuantity);
            Assert.Null(entry.OwnedValueUsd);
            Assert.Null(entry.MissingValueUsd);
        });

        // Price anchors, curve, color, and legality are still reported.
        var krenko = EntryFor(report, Krenko);
        Assert.Equal((KrenkoM13, 2.41m), (krenko.DisplayPrintId, krenko.UnitPriceUsd));
        Assert.Equal((CommandTowerC13, 0.32m), (EntryFor(report, CommandTower).DisplayPrintId, EntryFor(report, CommandTower).UnitPriceUsd));
        Assert.Equal(3, report.TotalRequiredQuantity);
        Assert.Equal(0, report.PriceAnchorUnavailableEntryCount);
        Assert.Equal(1, report.CurveBuckets.Single(static bucket => bucket.Label == "0").Quantity);
        Assert.Equal(2, report.CurveBuckets.Single(static bucket => bucket.Label == "4").Quantity);
        Assert.Equal(2, report.ColorTotals.Single(static total => total.Symbol == "R").Quantity);
        Assert.Equal(1, report.ColorTotals.Single(static total => total.Symbol == "C").Quantity);
        Assert.Equal(3, report.Legality.Statuses.Single(static row => row.Status == "legal").Quantity);
    }

    [Theory]
    [InlineData(CatalogState.Absent)]
    [InlineData(CatalogState.Incompatible)]
    public async Task AnUnavailableCatalogBuildsNoReportAndReadsNoCollection(CatalogState state)
    {
        await using var host = await DeckReportTestHost.CreateAsync(fixture, new FakeCatalogReadiness(state));
        var request = new DeckReportRequest(
            Guid.NewGuid(),
            "commander",
            [new DeckReportEntry(Guid.NewGuid(), DeckSection.Mainboard, Krenko, null, 1, DateTimeOffset.UnixEpoch)],
            [new DeckCardReference(Atraxa, null)]);

        var result = await host.BuildAsync(request);

        Assert.Equal(new DeckReportResult.CatalogUnavailable(state), result);
        Assert.Equal(["catalog"], host.Reads);
    }

    [Fact]
    public async Task OneCatalogReadCoversEntriesAndCommandersAndTheCollectionReadCoversOnlyEntries()
    {
        await using var host = await DeckReportTestHost.CreateAsync(fixture);
        var owner = await host.AddUserAsync();
        var deck = await host.AddDeckAsync(
            owner,
            "commander",
            [
                new(DeckSection.Mainboard, Krenko, KrenkoM13, 1, T0),
                new(DeckSection.Mainboard, Krenko, null, 2, T0),
                new(DeckSection.Mainboard, CommandTower, null, 1, T0)
            ],
            [new(Thrasios, ThrasiosCommander2016), new(Tymna, null)]);
        await host.AddCopiesAsync(owner, ThrasiosCommander2016, 1);

        var built = await host.BuiltAsync(await host.ReadRequestAsync(deck));

        Assert.Equal(["catalog", "collection"], host.Reads);
        var (oracleCardIds, printIds) = Assert.Single(host.CatalogCards.Requests);
        Assert.Equal(
            new[] { Krenko, CommandTower, Thrasios, Tymna }.Order(),
            oracleCardIds.Order());
        Assert.Equal(new[] { KrenkoM13, ThrasiosCommander2016 }.Order(), printIds.Order());

        var counted = Assert.Single(host.OwnedCopyCounts.Requests);
        Assert.Equal(owner, counted.OwnerId);
        Assert.Equal(new[] { Krenko, CommandTower }.Order(), counted.OracleCardIds.Order());

        // Commanders are presented from the same read and never counted.
        Assert.Equal("Thrasios, Triton Hero", built.Cards[Thrasios].Facts.Name);
        Assert.Equal("Tymna the Weaver", built.Cards[Tymna].Facts.Name);
        Assert.Equal(Thrasios, built.Prints[ThrasiosCommander2016].OracleCardId);
        Assert.Equal(3, built.Report.Entries.Count);
        Assert.Equal(4, built.Report.TotalRequiredQuantity);
        Assert.Equal(0L, built.Report.TotalOwnedQuantity);
    }

    [Fact]
    public async Task CardsAndPrintsTheCatalogNoLongerHoldsAreLeftOutWithoutFailing()
    {
        await using var host = await DeckReportTestHost.CreateAsync(fixture);
        var vanishingCard = Probe(30);
        var vanishingCommander = Probe(31);
        var vanishingPrint = ProbePrint(32);
        await host.AddCardAsync(
            vanishingCard,
            ProbePrint(30),
            "Vanishing Probe",
            """{"name": "Vanishing Probe", "cmc": 2.0, "color_identity": ["U"], "legalities": {"commander": "legal"}}""",
            3.00m,
            featured: true);
        await host.AddCardAsync(
            vanishingCommander,
            ProbePrint(31),
            "Vanishing Commander",
            """{"name": "Vanishing Commander", "cmc": 4.0, "color_identity": ["U"], "legalities": {"commander": "legal"}}""",
            3.00m,
            featured: true);
        await host.CopyPrintAsync(KrenkoM13, vanishingPrint, priceUsd: 9.99m);
        var owner = await host.AddUserAsync();
        var deck = await host.AddDeckAsync(
            owner,
            "commander",
            [
                new(DeckSection.Mainboard, vanishingCard, null, 2, T0),
                new(DeckSection.Mainboard, Krenko, vanishingPrint, 1, T0)
            ],
            [new(vanishingCommander, null)]);
        await host.AddCopiesAsync(owner, KrenkoDuelDeck, 1);

        // The workspace read the deck; then a catalog replacement removed two cards and a print.
        var request = await host.ReadRequestAsync(deck);
        await host.DeleteCatalogRowsAsync([vanishingCard, vanishingCommander], [vanishingPrint]);

        var built = await host.BuiltAsync(request);

        Assert.Contains(vanishingCard, Assert.Single(host.CatalogCards.Requests).OracleCardIds);
        Assert.DoesNotContain(vanishingCard, built.Cards.Keys);
        Assert.DoesNotContain(vanishingCommander, built.Cards.Keys);
        Assert.Empty(built.Prints);

        // The removed card has no row and counts in no total; the removed print falls back
        // to the featured print.
        var krenko = Assert.Single(built.Report.Entries);
        Assert.Equal(Krenko, krenko.Entry.OracleCardId);
        Assert.Equal(vanishingPrint, krenko.Entry.CatalogPrintId);
        Assert.Equal((KrenkoDuelDeck, 1.66m), (krenko.DisplayPrintId, krenko.UnitPriceUsd));
        Assert.Equal((1, 0), (krenko.OwnedQuantity, krenko.MissingQuantity));
        Assert.Equal(1, built.Report.TotalRequiredQuantity);
        Assert.Equal(0, built.Report.CurveBuckets.Single(static bucket => bucket.Label == "2").Quantity);
        Assert.Equal([Krenko], Assert.Single(host.OwnedCopyCounts.Requests).OracleCardIds);
    }

    [Fact]
    public async Task AnEmptyDeckReportsZeroTotalsWithOwnershipKnown()
    {
        await using var host = await DeckReportTestHost.CreateAsync(fixture);
        var owner = await host.AddUserAsync();
        var deck = await host.AddDeckAsync(owner, "commander", []);

        var report = (await host.BuiltAsync(await host.ReadRequestAsync(deck))).Report;

        Assert.Empty(report.Entries);
        Assert.Equal(0, report.TotalRequiredQuantity);
        Assert.Equal((0L, 0L), (report.TotalOwnedQuantity, report.TotalMissingQuantity));
        Assert.Equal((0m, 0m), (report.CurrentValueUsd, report.MissingValueUsd));
        Assert.Equal(["catalog", "collection"], host.Reads);
    }

    /// <summary>
    /// Newmoon Herald's stored Commander legality is the provider's <c>not_legal</c>
    /// placeholder and its earliest gameplay print came out on 2026-11-20. Dawnward Pilgrim
    /// was first released in 2019 and reprinted on 2026-11-20; Horizon Herald has no released
    /// gameplay print.
    /// </summary>
    [Theory]
    [InlineData(19, true)]
    [InlineData(20, true)]
    [InlineData(21, false)]
    [InlineData(null, false)]
    public async Task LegalityWaitsForCatalogDataThatPostdatesTheCardsRelease(int? dataDay, bool withheld)
    {
        await using var host = await DeckReportTestHost.CreateAsync(fixture);
        await host.SetCatalogDataTimeAsync(
            dataDay is { } day ? new DateTime(2026, 11, day, 23, 30, 0, DateTimeKind.Utc) : null);
        try
        {
            var owner = await host.AddUserAsync();
            var deck = await host.AddDeckAsync(owner, "commander",
            [
                new(DeckSection.Mainboard, NewmoonHerald, null, 1, T0),
                new(DeckSection.Mainboard, DawnwardPilgrim, null, 2, T0),
                new(DeckSection.Mainboard, HorizonHerald, null, 4, T0),
                new(DeckSection.Mainboard, Atraxa, null, 8, T0)
            ]);

            var report = (await host.BuiltAsync(await host.ReadRequestAsync(deck))).Report;

            var newmoon = EntryFor(report, NewmoonHerald);
            Assert.Equal(withheld ? "unavailable" : "not_legal", newmoon.FormatLegalityStatus);
            Assert.Equal(withheld ? "Unavailable" : "Not legal", newmoon.FormatLegalityLabel);
            Assert.Equal("legal", EntryFor(report, DawnwardPilgrim).FormatLegalityStatus);
            Assert.Equal("unavailable", EntryFor(report, HorizonHerald).FormatLegalityStatus);
            Assert.Equal(
                [("legal", 10L), ("not_legal", withheld ? 0L : 1L), ("restricted", 0L), ("banned", 0L), ("unavailable", withheld ? 5L : 4L)],
                report.Legality.Statuses.Select(static row => (row.Status, row.Quantity)));
        }
        finally
        {
            await host.SetCatalogDataTimeAsync(null);
        }
    }

    private static DeckEntryReport EntryFor(DeckReport report, Guid oracleCardId) =>
        Assert.Single(report.Entries, entry => entry.Entry.OracleCardId == oracleCardId);

    private static Guid Probe(int n) => Guid.Parse("e0000000-0000-4000-8000-" + n.ToString("D12", CultureInfo.InvariantCulture));

    private static Guid ProbePrint(int n) => Probe(1000 + n);
}
