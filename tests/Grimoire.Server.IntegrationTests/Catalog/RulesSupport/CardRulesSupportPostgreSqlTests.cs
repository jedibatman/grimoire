using Grimoire.GameRules.Capabilities;
using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Catalog.Internal.DeckSupport;
using Grimoire.Server.Features.Catalog.Internal.RulesSupport;
using Grimoire.Server.IntegrationTests.Catalog.DeckSupport;
using Grimoire.Server.IntegrationTests.Catalog.Support;
using Grimoire.Server.IntegrationTests.Persistence;
using Grimoire.Server.IntegrationTests.Playtesting.Adapter;
using static Grimoire.Server.IntegrationTests.Catalog.DeckSupport.DeckCatalogTestHost;

namespace Grimoire.Server.IntegrationTests.Catalog.RulesSupport;

/// <summary>
/// The per-card rules support read on the deck catalog fixture: the <c>CatalogDeckCards</c>
/// entry point returns the facts the deck validator reads, withheld legalities included, with the
/// card's stored Commander legality from the same transaction, and the reader decides through the
/// bundle's own decision (report-engine-coverage design Decision 2).
/// </summary>
[Collection(DeckCatalogPostgreSqlTestGroup.Name)]
public sealed class CardRulesSupportPostgreSqlTests(PostgreSqlFixture fixture)
{
    private static readonly Guid Atraxa = Guid.Parse("7e6b9b59-cd68-4e3c-827b-38833c92d6eb");
    private static readonly Guid NewmoonHerald = Guid.Parse("d0000000-0000-4000-8000-000000000041");
    private static readonly Guid DawnwardPilgrim = Guid.Parse("d0000000-0000-4000-8000-000000000051");

    [Fact]
    public async Task TheEntryPointReturnsTheDeckFactsAndTheStoredCommanderLegality()
    {
        await using var host = await CreateAsync(fixture);
        await host.SetCatalogDataTimeAsync(new DateTime(2026, 11, 20, 23, 30, 0, DateTimeKind.Utc));
        try
        {
            var deck = (await host.CardsAsync([NewmoonHerald, Atraxa])).Cards;
            var newmoon = Assert.IsType<CatalogRulesSupportCard.Found>(
                await host.Cards.GetRulesSupportCardAsync(NewmoonHerald, TestContext.Current.CancellationToken));
            var atraxa = Assert.IsType<CatalogRulesSupportCard.Found>(
                await host.Cards.GetRulesSupportCardAsync(Atraxa, TestContext.Current.CancellationToken));

            // Newmoon Herald's legalities are withheld; its stored Commander legality is not.
            Assert.Empty(newmoon.Facts.Legalities!);
            Assert.Equal("not_legal", newmoon.StoredCommanderLegality);
            Assert.Equal(Render(deck[NewmoonHerald].Facts), Render(newmoon.Facts));
            Assert.Equal("legal", atraxa.StoredCommanderLegality);
            Assert.Equal(Render(deck[Atraxa].Facts), Render(atraxa.Facts));
            Assert.Equal(new DateTimeOffset(2026, 11, 20, 23, 30, 0, TimeSpan.Zero), atraxa.CatalogDataAsOf);
        }
        finally
        {
            await host.SetCatalogDataTimeAsync(null);
        }
    }

    [Fact]
    public async Task AnUnknownCardIsNotFound()
    {
        await using var host = await CreateAsync(fixture);

        Assert.IsType<CatalogRulesSupportCard.NotFound>(
            await host.Cards.GetRulesSupportCardAsync(Guid.Parse("0f000000-0000-4000-8000-000000000000"), TestContext.Current.CancellationToken));
    }

    /// <summary>
    /// No fixture card is both withheld and stored Commander-legal, so this pins the reader end
    /// to end on stored values; the entry-point test above proves a withheld card still returns
    /// its stored legality, and <c>CardRulesSupportTests</c>' not-assessed theory proves the
    /// reason comes from that stored value when the facts' legalities are empty.
    /// </summary>
    [Fact]
    public async Task ACardWithNoRowIsNotInSeedWhenItsStoredCommanderLegalityIsLegal()
    {
        await using var host = await CreateAsync(fixture);
        var reader = new CardRulesSupportReader(TestSupportManifests.WalkFixture(), host.Cards);

        var pilgrim = Assert.IsType<CardRulesSupportResult.Found>(await reader.ReadAsync(DawnwardPilgrim, TestContext.Current.CancellationToken));
        var newmoon = Assert.IsType<CardRulesSupportResult.Found>(await reader.ReadAsync(NewmoonHerald, TestContext.Current.CancellationToken));

        Assert.Equal(("not_supported", "not_assessed", "not_in_seed"), (pilgrim.Support.Tier, pilgrim.Support.Assessment, pilgrim.Support.NotAssessedReason));
        Assert.Equal("not_commander_legal", newmoon.Support.NotAssessedReason);
    }

    /// <summary>
    /// The read reports covered exactly when a playtest bundle built from the same facts, mapped
    /// as <c>PlaytestAdapter</c> maps them, grants the card, including a card whose legalities are
    /// withheld (Newmoon Herald, with the catalog data date on its release).
    /// </summary>
    [Fact]
    public async Task TheReadCountsACardCoveredExactlyWhenItsPlaytestGrantIs()
    {
        await using var host = await CreateAsync(fixture);
        await host.SetCatalogDataTimeAsync(new DateTime(2026, 11, 20, 23, 30, 0, DateTimeKind.Utc));
        try
        {
            var deck = (await host.CardsAsync([Atraxa, DawnwardPilgrim, NewmoonHerald])).Cards;
            Assert.Empty(deck[NewmoonHerald].Facts.Legalities!);
            var adapter = PlaytestTableFixture.NewAdapter();
            var facts = deck.Values.Select(card => adapter.MapFacts(card.Facts)).ToArray();
            var manifest = TestSupportManifests.Covering(facts);
            var reader = new CardRulesSupportReader(manifest, host.Cards);
            var bundle = TestSupportManifests.Support(manifest).Build(facts, DateTimeOffset.UnixEpoch);

            foreach (var (id, card) in deck)
            {
                var read = Assert.IsType<CardRulesSupportResult.Found>(await reader.ReadAsync(id, TestContext.Current.CancellationToken));
                var granted = bundle.CardsByOracleId[card.Facts.OracleCardId].SupportStatus == SupportStatus.Supported;

                Assert.Equal("current", read.Support.Assessment);
                Assert.Equal(granted, read.Support.Tier is "covered" or "verified");
            }
        }
        finally
        {
            await host.SetCatalogDataTimeAsync(null);
        }
    }

    [Theory]
    [InlineData(CatalogSupportManifestAvailability.ManifestMissing, "manifest_missing")]
    [InlineData(CatalogSupportManifestAvailability.ManifestMalformed, "manifest_malformed")]
    [InlineData(CatalogSupportManifestAvailability.ManifestVersionMismatch, "manifest_version_mismatch")]
    public async Task AnUnavailableManifestAnswersItsReasonBeforeReadingTheCard(CatalogSupportManifestAvailability availability, string reason)
    {
        await using var host = await CreateAsync(fixture);
        var reader = new CardRulesSupportReader(
            new InMemoryCatalogSupportManifest(Grimoire.GameRules.Compilation.SupportManifest.Unavailable, availability),
            host.Cards);
        host.Statements.Clear();

        var result = await reader.ReadAsync(Atraxa, TestContext.Current.CancellationToken);

        Assert.Equal(reason, Assert.IsType<CardRulesSupportResult.SupportUnavailable>(result).Reason);
        Assert.Empty(host.Statements.All);
    }

    private static string Render(DeckCatalogCardFacts facts) => System.Text.Json.JsonSerializer.Serialize(facts);
}
