using System.Collections.Immutable;
using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.IntegrationTests.Persistence;
using static Grimoire.Server.IntegrationTests.Catalog.DeckSupport.DeckCatalogTestHost;

namespace Grimoire.Server.IntegrationTests.Catalog.DeckSupport;

/// <summary>
/// The deck card reader on the catalog fixture plus the deck supplement: stored card facts,
/// featured and requested prints, the readiness states it refuses, and legality withheld
/// until the catalog data postdates a card's first gameplay release, read with one candidate
/// print per card and a fallback only for cards the candidate does not settle. Each test
/// sets the decisive import's source time itself and restores it to null.
/// </summary>
[Collection(DeckCatalogPostgreSqlTestGroup.Name)]
public sealed class CatalogDeckCardsPostgreSqlTests(PostgreSqlFixture fixture)
{
    private static readonly Guid Atraxa = Guid.Parse("7e6b9b59-cd68-4e3c-827b-38833c92d6eb");
    private static readonly Guid AtraxaDoubleMasters = Guid.Parse("d0d33d52-3d28-4635-b985-51e126289259");
    private static readonly Guid AtraxaCommander2016 = Guid.Parse("c34ae834-775e-447a-a330-0270c227c667");
    private static readonly Guid Forest = Guid.Parse("b34bb2dc-c1af-4d77-b0b3-a0fb342a5fc6");
    private static readonly Guid Jace = Guid.Parse("7f77a84e-5a4b-4834-aefa-3cecc175ae8e");
    private static readonly Guid InvasionOfZendikar = Guid.Parse("4b1874af-4ea5-4e22-a4d4-e718d75fe95e");
    private static readonly Guid NewmoonHerald = Guid.Parse("d0000000-0000-4000-8000-000000000041");
    private static readonly Guid DawnwardPilgrim = Guid.Parse("d0000000-0000-4000-8000-000000000051");
    private static readonly Guid HorizonHerald = Guid.Parse("60000000-0000-4000-8000-000000000002");
    private static readonly Guid CrossSourceSentinel = Guid.Parse("50000000-0000-0000-0000-000000000001");
    private static readonly Guid CrossSourceSentinelPrint = Guid.Parse("50000000-0000-0000-0000-000000000101");

    [Fact]
    public async Task StoredFactsAndTheFeaturedPrintAreReturnedForEachRequestedCard()
    {
        await using var host = await CreateAsync(fixture);

        var result = await host.CardsAsync([Atraxa, Jace, InvasionOfZendikar]);

        var atraxa = result.Cards[Atraxa];
        Assert.Equal("7e6b9b59-cd68-4e3c-827b-38833c92d6eb", atraxa.Facts.OracleCardId);
        Assert.Equal("Atraxa, Praetors' Voice", atraxa.Facts.Name);
        Assert.Empty(atraxa.Facts.FaceNames!.Value);
        Assert.Equal("normal", atraxa.Facts.Layout);
        Assert.StartsWith("Flying, vigilance, deathtouch, lifelink", atraxa.Facts.OracleText, StringComparison.Ordinal);
        Assert.Equal("4", atraxa.Facts.Power);
        Assert.Equal("4", atraxa.Facts.Toughness);
        Assert.Null(atraxa.Facts.Loyalty);
        Assert.Null(atraxa.Facts.Defense);
        Assert.Equal(["Deathtouch", "Flying", "Lifelink", "Vigilance", "Proliferate"], atraxa.Facts.Keywords!.Value);
        Assert.Equal(["B", "G", "U", "W"], atraxa.Facts.ColorIdentity!.Value);
        Assert.Equal(22, atraxa.Facts.Legalities!.Count);
        Assert.Equal("legal", atraxa.Facts.Legalities["commander"]);
        Assert.Equal("not_legal", atraxa.Facts.Legalities["standard"]);
        Assert.Equal(4.0m, atraxa.Facts.Cmc);
        Assert.Equal("Atraxa, Praetors' Voice", atraxa.Facts.PayloadName);
        Assert.Equal("{G}{W}{U}{B}", atraxa.Facts.PayloadManaCost);
        Assert.Equal("Legendary Creature — Phyrexian Angel Horror", atraxa.Facts.PayloadTypeLine);
        Assert.Null(atraxa.Facts.CardFaces);

        var featured = Assert.IsType<DeckCatalogPrint>(atraxa.FeaturedPrint);
        Assert.Equal(AtraxaDoubleMasters, featured.Id);
        Assert.Equal(Atraxa, featured.OracleCardId);
        Assert.Equal("2XM", featured.SetCode);
        Assert.Equal("Double Masters", featured.SetName);
        Assert.Equal("190", featured.CollectorNumber);

        Assert.Equal("3", result.Cards[Jace].Facts.Loyalty);

        var invasion = result.Cards[InvasionOfZendikar].Facts;
        Assert.Equal(["Invasion of Zendikar", "Awakened Skyclave"], invasion.FaceNames!.Value);
        Assert.Equal("transform", invasion.Layout);
        Assert.Null(invasion.PayloadManaCost);
        var faces = invasion.CardFaces!.Value;
        Assert.Equal(2, faces.Length);
        Assert.Equal("Invasion of Zendikar", faces[0].Name);
        Assert.Equal("{3}{G}", faces[0].ManaCost);
        Assert.Equal("Battle — Siege", faces[0].TypeLine);
        Assert.StartsWith("(As a Siege enters", faces[0].OracleText, StringComparison.Ordinal);
        Assert.Equal("Awakened Skyclave", faces[1].Name);
        Assert.Equal(string.Empty, faces[1].ManaCost);
    }

    [Fact]
    public async Task RequestedPrintsAreReturnedAndUnknownOrOtherGameIdsAreLeftOut()
    {
        await using var host = await CreateAsync(fixture);

        var result = await host.CardsAsync(
            [Atraxa, CrossSourceSentinel, Guid.Parse("d0000000-0000-4000-8000-0000000000ff")],
            [AtraxaCommander2016, CrossSourceSentinelPrint, Guid.Parse("d0000000-0000-4000-8000-00000000ffff")]);

        Assert.Equal([Atraxa], result.Cards.Keys);
        var print = Assert.Single(result.Prints).Value;
        Assert.Equal(AtraxaCommander2016, print.Id);
        Assert.Equal(Atraxa, print.OracleCardId);
        Assert.Equal("C16", print.SetCode);
        Assert.Equal("Commander 2016", print.SetName);
        Assert.Equal("28", print.CollectorNumber);
    }

    [Fact]
    public async Task OnlyPrintsCanBeRequested()
    {
        await using var host = await CreateAsync(fixture);
        host.Statements.Clear();

        var result = await host.CardsAsync([], [AtraxaCommander2016]);

        Assert.Empty(result.Cards);
        Assert.Equal([AtraxaCommander2016], result.Prints.Keys);
        Assert.DoesNotContain(host.Statements.All, static statement => statement.Contains("LEFT JOIN LATERAL", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AnEmptyRequestReadsNothing()
    {
        var readiness = new FakeCatalogReadiness(CatalogState.Available);
        await using var host = await CreateAsync(fixture, readiness);

        var result = await host.CardsAsync([], []);

        Assert.Empty(result.Cards);
        Assert.Empty(result.Prints);
        Assert.Empty(host.Statements.All);
        Assert.Equal(0, readiness.Calls);
    }

    [Theory]
    [InlineData(CatalogState.Absent)]
    [InlineData(CatalogState.Incompatible)]
    public async Task AnAbsentOrIncompatibleCatalogIsUnavailable(CatalogState state)
    {
        await using var host = await CreateAsync(fixture, new FakeCatalogReadiness(state));

        var result = await host.Cards.GetAsync([Atraxa], [AtraxaDoubleMasters], TestContext.Current.CancellationToken);

        Assert.Equal(new DeckCatalogCardsResult.Unavailable(state), result);
        Assert.Empty(host.Statements.All);
    }

    [Fact]
    public async Task ACatalogThatIsNotReadyStillReadsWhatItHolds()
    {
        await using var host = await CreateAsync(fixture, new FakeCatalogReadiness(CatalogState.NotReady));

        var result = await host.CardsAsync([Atraxa]);

        Assert.Equal("Atraxa, Praetors' Voice", result.Cards[Atraxa].Facts.Name);
    }

    [Fact]
    public async Task TheCatalogDataDateIsReadBeforeTheCards()
    {
        await using var host = await CreateAsync(fixture);
        host.Statements.Clear();

        await host.CardsAsync([Atraxa], [AtraxaDoubleMasters]);

        var statements = host.Statements.All;
        Assert.Contains("catalog_imports", statements[0], StringComparison.Ordinal);
        Assert.Contains("LEFT JOIN LATERAL", statements[1], StringComparison.Ordinal);
    }

    [Fact]
    public async Task EveryReadRunsInOneReadOnlyRepeatableReadTransaction()
    {
        await using var host = await CreateAsync(fixture);
        await host.SetCatalogDataTimeAsync(new DateTime(2026, 11, 20, 0, 0, 0, DateTimeKind.Utc));
        try
        {
            host.Statements.Clear();
            host.Statements.RecordTransactionModes = true;

            // The date, the cards, the prints, and the fallback read for Newmoon Herald.
            await host.CardsAsync([Atraxa, NewmoonHerald], [AtraxaDoubleMasters]);

            Assert.Equal(4, host.Statements.All.Count);
            var modes = host.Statements.TransactionModes;
            Assert.Equal(4, modes.Count);
            Assert.All(modes, static mode => Assert.Equal(("repeatable read", "on"), (mode.Isolation, mode.ReadOnly)));

            // now() is the transaction's start time, so one value means one transaction.
            Assert.Single(modes.Select(static mode => mode.TransactionStart).Distinct());
        }
        finally
        {
            host.Statements.RecordTransactionModes = false;
            await host.SetCatalogDataTimeAsync(null);
        }
    }

    [Theory]
    [InlineData(19, true)]
    [InlineData(20, true)]
    [InlineData(21, false)]
    public async Task ACardFirstReleasedOnOrAfterTheCatalogDataDateHasItsLegalitiesWithheld(int dataDay, bool withheld)
    {
        await using var host = await CreateAsync(fixture);
        await host.SetCatalogDataTimeAsync(new DateTime(2026, 11, dataDay, 23, 30, 0, DateTimeKind.Utc));
        try
        {
            var facts = (await host.CardsAsync([NewmoonHerald])).Cards[NewmoonHerald].Facts;

            // The stored map is the provider's placeholder: every format not legal.
            if (withheld)
            {
                Assert.Empty(facts.Legalities!);
            }
            else
            {
                AssertPlaceholderLegalities(facts.Legalities);
            }

            // Only the legality map is withheld; every other fact stands.
            Assert.Equal("Newmoon Herald", facts.Name);
            Assert.Equal("Flying", facts.OracleText);
            Assert.Equal(3.0m, facts.Cmc);
        }
        finally
        {
            await host.SetCatalogDataTimeAsync(null);
        }
    }

    [Fact]
    public async Task AnUnknownCatalogDataDateKeepsTheLegalitiesOfAReleasedCard()
    {
        await using var host = await CreateAsync(fixture);
        await host.SetCatalogDataTimeAsync(null);

        var facts = (await host.CardsAsync([NewmoonHerald])).Cards[NewmoonHerald].Facts;

        AssertPlaceholderLegalities(facts.Legalities);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(20)]
    public async Task ARecentReprintDoesNotWithholdTheLegalitiesOfAnOlderCard(int? dataDay)
    {
        await using var host = await CreateAsync(fixture);
        await host.SetCatalogDataTimeAsync(dataDay is { } day ? new DateTime(2026, 11, day, 0, 0, 0, DateTimeKind.Utc) : null);
        try
        {
            var facts = (await host.CardsAsync([DawnwardPilgrim])).Cards[DawnwardPilgrim].Facts;

            Assert.Equal(5, facts.Legalities!.Count);
            Assert.Equal("legal", facts.Legalities["commander"]);
        }
        finally
        {
            await host.SetCatalogDataTimeAsync(null);
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData(24)]
    public async Task ACardWithNoReleasedGameplayPrintHasItsLegalitiesWithheld(int? dataDay)
    {
        await using var host = await CreateAsync(fixture);
        await host.SetCatalogDataTimeAsync(dataDay is { } day ? new DateTime(2026, 11, day, 0, 0, 0, DateTimeKind.Utc) : null);
        try
        {
            var facts = (await host.CardsAsync([HorizonHerald])).Cards[HorizonHerald].Facts;

            Assert.Empty(facts.Legalities!);
            Assert.Equal("Horizon Herald", facts.Name);
        }
        finally
        {
            await host.SetCatalogDataTimeAsync(null);
        }
    }

    [Fact]
    public async Task AnOldCardWithManyPrintsIsSettledByOneCandidateWithoutReadingItsPrints()
    {
        await using var host = await CreateAsync(fixture);
        await host.SetCatalogDataTimeAsync(new DateTime(2026, 11, 21, 0, 0, 0, DateTimeKind.Utc));
        try
        {
            host.Statements.Clear();
            var result = await host.CardsAsync([Forest, Atraxa, DawnwardPilgrim]);

            Assert.Equal("legal", result.Cards[Forest].Facts.Legalities!["standard"]);
            Assert.Equal(22, result.Cards[Atraxa].Facts.Legalities!.Count);
            Assert.Equal(5, result.Cards[DawnwardPilgrim].Facts.Legalities!.Count);
            Assert.Equal(2, host.Statements.All.Count);
            Assert.DoesNotContain(host.Statements.All, IsReleaseInputsRead);
        }
        finally
        {
            await host.SetCatalogDataTimeAsync(null);
        }
    }

    [Fact]
    public async Task OnlyCardsTheCandidateDoesNotSettleReadTheirPrints()
    {
        await using var host = await CreateAsync(fixture);
        await host.SetCatalogDataTimeAsync(new DateTime(2026, 11, 20, 0, 0, 0, DateTimeKind.Utc));
        try
        {
            host.Statements.Clear();
            var result = await host.CardsAsync([Forest, NewmoonHerald]);

            Assert.Equal("legal", result.Cards[Forest].Facts.Legalities!["standard"]);
            Assert.Empty(result.Cards[NewmoonHerald].Facts.Legalities!);
            Assert.Equal(3, host.Statements.All.Count);
            Assert.True(IsReleaseInputsRead(host.Statements.All[2]));
        }
        finally
        {
            await host.SetCatalogDataTimeAsync(null);
        }
    }

    [Fact]
    public async Task ColorIdentityKeepsTheShapeTheReportDistinguishes()
    {
        await using var host = await CreateAsync(fixture);
        Guid missingKey = Guid.Parse("c0000000-0000-4000-8000-000000000001"),
            jsonNull = Guid.Parse("c0000000-0000-4000-8000-000000000002"),
            notArray = Guid.Parse("c0000000-0000-4000-8000-000000000003"),
            numberItem = Guid.Parse("c0000000-0000-4000-8000-000000000004");
        var cancellationToken = TestContext.Current.CancellationToken;
        await fixture.ExecuteMigratorAsync(
            $$"""
            INSERT INTO public.catalog_oracle_cards
                (id, game, provider, name, face_names, search_text, featured_print_id, print_count,
                 standard_family_print_count, payload, inserted_at, updated_at)
            VALUES
                ('{{missingKey}}', 'mtg', 'scryfall', 'Color Probe Missing', '{}', 'color probe missing', NULL, 0, 0,
                 '{"name": "Color Probe Missing"}', TIMESTAMP '2026-01-15 00:00:00', TIMESTAMP '2026-01-15 00:00:00'),
                ('{{jsonNull}}', 'mtg', 'scryfall', 'Color Probe Null', '{}', 'color probe null', NULL, 0, 0,
                 '{"name": "Color Probe Null", "color_identity": null}', TIMESTAMP '2026-01-15 00:00:00', TIMESTAMP '2026-01-15 00:00:00'),
                ('{{notArray}}', 'mtg', 'scryfall', 'Color Probe Text', '{}', 'color probe text', NULL, 0, 0,
                 '{"name": "Color Probe Text", "color_identity": "G"}', TIMESTAMP '2026-01-15 00:00:00', TIMESTAMP '2026-01-15 00:00:00'),
                ('{{numberItem}}', 'mtg', 'scryfall', 'Color Probe Number', '{}', 'color probe number', NULL, 0, 0,
                 '{"name": "Color Probe Number", "color_identity": [1]}', TIMESTAMP '2026-01-15 00:00:00', TIMESTAMP '2026-01-15 00:00:00')
            """,
            cancellationToken);
        try
        {
            var cards = (await host.CardsAsync([missingKey, jsonNull, notArray, numberItem])).Cards;

            // No key is colorless; null or a non-array is unavailable; [1] keeps its element.
            Assert.Empty(cards[missingKey].Facts.ColorIdentity!.Value);
            Assert.Null(cards[jsonNull].Facts.ColorIdentity);
            Assert.Null(cards[notArray].Facts.ColorIdentity);
            Assert.Equal(["1"], cards[numberItem].Facts.ColorIdentity!.Value);
        }
        finally
        {
            await fixture.ExecuteMigratorAsync(
                $"DELETE FROM public.catalog_oracle_cards WHERE id IN ('{missingKey}', '{jsonNull}', '{notArray}', '{numberItem}')",
                cancellationToken);
        }
    }

    private static void AssertPlaceholderLegalities(ImmutableSortedDictionary<string, string>? legalities)
    {
        Assert.NotNull(legalities);
        Assert.Equal(5, legalities.Count);
        Assert.All(legalities.Values, static value => Assert.Equal("not_legal", value));
    }

    private static bool IsReleaseInputsRead(string statement)
    {
        return statement.Contains("AS \"ReleasedAt\"", StringComparison.Ordinal);
    }
}
