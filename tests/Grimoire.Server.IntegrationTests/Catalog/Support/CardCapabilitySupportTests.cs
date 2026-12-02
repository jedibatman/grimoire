using Grimoire.GameRules.Capabilities;
using Grimoire.GameRules.Compilation;
using Grimoire.GameRules.Snapshots;
using Grimoire.Server.Features.Decks.Contracts;
using Grimoire.Server.Features.Decks.Internal.Validation;
using Grimoire.Server.IntegrationTests.Decks.Validation;
using Grimoire.Server.IntegrationTests.Playtesting.Game;
using Grimoire.Server.IntegrationTests.Playtesting.Readiness;

namespace Grimoire.Server.IntegrationTests.Catalog.Support;

/// <summary>
/// Each support outcome through the server's card capability support contract: a stale row,
/// a card with no row, a <c>not_supported</c> row, a card with withheld legality, and a
/// legality-only change. The unavailable manifests are the loader tests'.
/// </summary>
public sealed class CardCapabilitySupportTests
{
    /// <summary>A walk card that compiles Complete and is <c>verified</c> in the walk manifest.</summary>
    private static readonly CatalogCardFacts ArcaneSignet = PlaytestGameFixtures.Facts(PlaytestGameFixtures.Card("arcane-signet"));

    private static readonly ICardCapabilitySupport Walk = TestSupportManifests.Support(TestSupportManifests.WalkFixture());

    [Fact]
    public void AVerifiedCardWhoseCompileAgreesIsGranted()
    {
        var decision = Assert.Single(Walk.Decide([ArcaneSignet]));

        Assert.Equal((SupportAssessmentState.Current, TestSupportManifests.Verified), (decision.Assessment.State, decision.Assessment.Tier));
        Assert.True(decision.Granted);
        Assert.Null(decision.UnsupportedReason);
    }

    [Fact]
    public void ACardWhoseTextChangedSinceItsRowIsStale()
    {
        var changed = ArcaneSignet with { OracleText = ArcaneSignet.OracleText + "\nDraw a card." };

        var decision = Assert.Single(Walk.Decide([changed]));

        Assert.Equal(SupportAssessmentState.Stale, decision.Assessment.State);
        Assert.Equal(CapabilityUnsupportedReasons.SupportManifestStale, decision.UnsupportedReason);
        Assert.Contains(CapabilityUnsupportedReasons.SupportManifestStale, Walk.Build([changed], DateTimeOffset.UnixEpoch).CardsByOracleId[changed.OracleCardId].UnsupportedReasons);
    }

    [Fact]
    public void ACardWithNoRowIsNotAssessed()
    {
        var decision = Assert.Single(Walk.Decide([TestCards.Counterspell]));

        Assert.Equal(SupportAssessmentState.NotAssessed, decision.Assessment.State);
        Assert.Equal(CapabilityUnsupportedReasons.CapabilityNotAssessed, decision.UnsupportedReason);
    }

    [Fact]
    public void ACompleteCardWithANotSupportedRowIsNotCovered()
    {
        var row = TestSupportManifests.RowOf(ArcaneSignet) with { Tier = TestSupportManifests.NotSupported };
        Assert.NotNull(row.RecordsDigest);
        var support = TestSupportManifests.Support(new InMemoryCatalogSupportManifest(SupportManifest.FromRows([row])));

        var decision = Assert.Single(support.Decide([ArcaneSignet]));

        Assert.Equal((SupportAssessmentState.Current, TestSupportManifests.NotSupported), (decision.Assessment.State, decision.Assessment.Tier));
        Assert.Equal(CapabilityUnsupportedReasons.CapabilityNotCovered, decision.UnsupportedReason);
    }

    /// <summary>
    /// A card whose legalities the Catalog withholds assesses against the row built from its
    /// stored legalities exactly as the stored card does: the assessment never reads them.
    /// </summary>
    [Fact]
    public void ACardWithWithheldLegalityIsCurrentAndGranted()
    {
        var stored = ArcaneSignet with { Legalities = TestCards.CommanderLegal };
        var withheld = ArcaneSignet with { Legalities = TestCards.Legalities() };
        var support = TestSupportManifests.Support([stored]);

        var decisions = support.Decide([stored, withheld]);

        Assert.All(decisions, static decision =>
        {
            Assert.Equal(SupportAssessmentState.Current, decision.Assessment.State);
            Assert.True(decision.Granted);
        });
        Assert.Equal(support.Build([stored], DateTimeOffset.UnixEpoch).Version, support.Build([withheld], DateTimeOffset.UnixEpoch).Version);
    }

    /// <summary>A change to a card's legalities alone leaves its assessment, grant, and bundle version unchanged.</summary>
    [Fact]
    public void ALegalityOnlyChangeLeavesSupportUnchanged()
    {
        var legal = ArcaneSignet with { Legalities = TestCards.CommanderLegal };
        var banned = ArcaneSignet with { Legalities = TestCards.Legalities(("commander", "banned"), ("vintage", "legal")) };
        var support = TestSupportManifests.Support([legal]);

        var decisions = support.Decide([legal, banned]);

        Assert.Equal(
            [(SupportAssessmentState.Current, true, (string?)null), (SupportAssessmentState.Current, true, null)],
            decisions.Select(static decision => (decision.Assessment.State, decision.Granted, decision.UnsupportedReason)));
        Assert.Equal(support.Build([legal], DateTimeOffset.UnixEpoch).Version, support.Build([banned], DateTimeOffset.UnixEpoch).Version);
    }

    /// <summary>
    /// The readiness fixtures' vanilla legendary commander is granted <c>covered</c> on the real
    /// contract, as the same facts without the Legendary supertype are: the library models the
    /// legend rule.
    /// </summary>
    [Fact]
    public void AVanillaLegendaryCreatureIsGrantedCovered()
    {
        var legendary = DeckCatalogCardFactsMapping.ToCatalogCardFacts(ReadinessInputsFixture.Bears);
        Assert.Equal("Legendary Creature — Bear", legendary.PayloadTypeLine);
        var nonlegendary = legendary with { PayloadTypeLine = "Creature — Bear" };

        foreach (var card in new[] { legendary, nonlegendary })
        {
            var decision = Assert.Single(TestSupportManifests.Support([card]).Decide([card]));

            Assert.Equal((SupportAssessmentState.Current, TestSupportManifests.Covered), (decision.Assessment.State, decision.Assessment.Tier));
            Assert.True(decision.Granted);
            Assert.Null(decision.UnsupportedReason);
        }
    }
}
