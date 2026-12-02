using System.Collections.Immutable;
using Grimoire.GameRules.Compilation;
using Grimoire.GameRules.Snapshots;
using Grimoire.Server.Features.Catalog.Internal.RulesSupport;
using Grimoire.Server.IntegrationTests.Catalog.Support;
using Grimoire.Server.IntegrationTests.Playtesting.Game;

namespace Grimoire.Server.IntegrationTests.Catalog.RulesSupport;

/// <summary>
/// The format snapshot's aggregation over fixture cards (report-engine-coverage design
/// Decisions 3 to 5): format membership, counts, the two ranked blocker groups, and the ordered
/// card lists. Rows come from <see cref="SupportManifestRows.FromCompilation"/> with tiers and
/// face reasons attached by <c>with</c>, which staleness does not compare. No database.
/// </summary>
public sealed class RulesSupportSnapshotBuilderTests
{
    private static readonly RulesSupportImport Import = new(
        Guid.Parse("10000000-0000-0000-0000-000000000002"),
        new DateTime(2026, 11, 20, 23, 0, 0, DateTimeKind.Unspecified),
        new DateTime(2026, 11, 20, 22, 0, 0, DateTimeKind.Unspecified));

    /// <summary>A walk card that compiles Complete.</summary>
    private static readonly CatalogCardFacts Signet = PlaytestGameFixtures.Facts(PlaytestGameFixtures.Card("arcane-signet"));

    private static readonly CatalogCardFacts VerifiedCard = Card("00000000-0000-4000-8000-0000000000c1", "Verified Relic", ("vintage", "legal"), ("commander", "legal"));

    /// <summary>Restricted in Vintage, banned in Modern, omitted elsewhere.</summary>
    private static readonly CatalogCardFacts CoveredCard = Card("00000000-0000-4000-8000-0000000000c2", "covered relic", ("vintage", "restricted"), ("modern", "banned"));

    /// <summary>A card whose catalog facts lack a type line: current, never granted.</summary>
    private static readonly CatalogCardFacts BlockedCard = Card("00000000-0000-4000-8000-0000000000c3", "Blocked Relic", ("brawl", "legal")) with { PayloadTypeLine = null };

    /// <summary>A card whose row was written for another text.</summary>
    private static readonly CatalogCardFacts StaleCard = Unreadable("00000000-0000-4000-8000-0000000000c4", "Stale Relic", ("vintage", "legal"));

    private static readonly CatalogCardFacts NotCommanderLegal = Card("00000000-0000-4000-8000-0000000000c5", "Unseeded Banned", ("vintage", "legal"), ("commander", "banned"));

    private static readonly CatalogCardFacts NotInSeed = Card("00000000-0000-4000-8000-0000000000c6", "Unseeded Legal", ("commander", "legal"));

    private static readonly CatalogCardFacts LegalNowhere = Card("00000000-0000-4000-8000-0000000000c7", "Nowhere Relic", ("vintage", "banned"), ("modern", "not_legal"));

    /// <summary>Two faces, each recording the same reason.</summary>
    private static readonly CatalogCardFacts TwoFaced = Signet with
    {
        OracleCardId = "00000000-0000-4000-8000-0000000000c8",
        Name = "Dawn Relic // Dusk Relic",
        PayloadName = "Dawn Relic // Dusk Relic",
        Layout = "modal_dfc",
        FaceNames = ["Dawn Relic", "Dusk Relic"],
        Legalities = Legal(("penny", "legal")),
        CardFaces =
        [
            new CatalogCardFace { Name = "Dawn Relic", ManaCost = "{2}", TypeLine = "Artifact", OracleText = "Whenever dawn breaks, sing." },
            new CatalogCardFace { Name = "Dusk Relic", ManaCost = "{2}", TypeLine = "Artifact", OracleText = "Whenever dusk falls, hum." },
        ],
    };

    // Three current, not-supported Pauper cards with chosen reasons. Zeta has four keys; Alpha
    // (lower case) and Alpha (title case) share a sort name, so their Oracle IDs order them.
    private static readonly CatalogCardFacts Zeta = Unreadable("00000000-0000-4000-8000-0000000000d3", "Zeta Wisp", ("pauper", "legal"));
    private static readonly CatalogCardFacts AlphaLower = Unreadable("00000000-0000-4000-8000-0000000000d2", "alpha Wisp", ("pauper", "legal"));
    private static readonly CatalogCardFacts AlphaTitle = Unreadable("00000000-0000-4000-8000-0000000000d1", "Alpha Wisp", ("pauper", "legal"));

    [Fact]
    public void ACardLegalNowhereIsNotKeptAndAMultiFaceCardCountsOnce()
    {
        var snapshot = Build();

        Assert.DoesNotContain(LegalNowhere.OracleCardId, snapshot.Cards.Keys);
        Assert.All(snapshot.Cards.Values, static card => Assert.NotEmpty(card.LegalFormats));

        var twoFaced = snapshot.Cards[TwoFaced.OracleCardId];
        Assert.Equal(["penny"], twoFaced.LegalFormats);
        Assert.Equal(["reason:unsupported_layout"], twoFaced.BlockerKeys);
        var penny = snapshot.Format("penny")!;
        Assert.Equal(1, penny.Counts.LegalCards);
        Assert.Equal(1, Assert.Single(penny.OtherBlockers).Cards);
        Assert.Equal(13, snapshot.Formats.Length);
        Assert.Equal(10, snapshot.CardCount);
    }

    [Fact]
    public void RestrictedIsLegalAndBannedOrOmittedIsNot()
    {
        var snapshot = Build();

        Assert.Equal(["vintage"], snapshot.Cards[CoveredCard.OracleCardId].LegalFormats);
        Assert.Equal(["vintage", "commander"], snapshot.Cards[VerifiedCard.OracleCardId].LegalFormats);
        Assert.DoesNotContain(snapshot.Format("modern")!.List(RulesSupportListStatuses.Covered), card => card.OracleCardId == CoveredCard.OracleCardId);
        Assert.Equal(0, snapshot.Format("modern")!.Counts.LegalCards);
    }

    [Fact]
    public void VerifiedCountsAsCoveredAndAsVerifiedAndEveryStatusSumsToLegal()
    {
        var snapshot = Build();
        var vintage = snapshot.Format("vintage")!.Counts;

        Assert.Equal(new RulesSupportFormatCounts("vintage", "Vintage", 4, 2, 1, 0, 1, 1), vintage);
        Assert.Equal(
            [VerifiedCard.OracleCardId],
            snapshot.Format("vintage")!.List(RulesSupportListStatuses.Verified).Select(static card => card.OracleCardId));
        Assert.All(snapshot.Formats, static format => Assert.Equal(
            format.Counts.LegalCards,
            format.Counts.CoveredCards + format.Counts.NotSupportedCards + format.Counts.StaleCards + format.Counts.NotAssessedCards));
        Assert.All(snapshot.Formats, static format => Assert.True(format.Counts.VerifiedCards <= format.Counts.CoveredCards));

        var verified = snapshot.Cards[VerifiedCard.OracleCardId];
        Assert.Equal(("verified", "current", true), (verified.Tier, verified.Assessment, verified.Granted));
        var covered = snapshot.Cards[CoveredCard.OracleCardId];
        Assert.Equal(("covered", "current"), (covered.Tier, covered.Assessment));
        var stale = snapshot.Cards[StaleCard.OracleCardId];
        Assert.Equal(("not_supported", "stale"), (stale.Tier, stale.Assessment));
        Assert.Empty(stale.BlockerKeys);
    }

    [Fact]
    public void NotAssessedCardsTakeTheirReasonFromTheStoredCommanderLegality()
    {
        var snapshot = Build();

        Assert.Equal(
            ("not_supported", "not_assessed", "not_commander_legal"),
            (snapshot.Cards[NotCommanderLegal.OracleCardId].Tier, snapshot.Cards[NotCommanderLegal.OracleCardId].Assessment, snapshot.Cards[NotCommanderLegal.OracleCardId].NotAssessedReason));
        Assert.Equal("not_in_seed", snapshot.Cards[NotInSeed.OracleCardId].NotAssessedReason);
        Assert.Null(snapshot.Cards[VerifiedCard.OracleCardId].NotAssessedReason);
        Assert.Equal(1, snapshot.Format("commander")!.Counts.NotAssessedCards);
    }

    [Fact]
    public void ACatalogBlockedCardIsNotCovered()
    {
        var snapshot = Build();
        var blocked = snapshot.Cards[BlockedCard.OracleCardId];

        Assert.Equal(("not_supported", "current", false), (blocked.Tier, blocked.Assessment, blocked.Granted));
        Assert.Contains(blocked.BlockerKeys, static key => key.StartsWith("catalog:", StringComparison.Ordinal));
        var brawl = snapshot.Format("brawl")!;
        Assert.Equal((1, 0, 1), (brawl.Counts.LegalCards, brawl.Counts.CoveredCards, brawl.Counts.NotSupportedCards));
        Assert.Contains(brawl.OtherBlockers, static entry => entry.Blocker.Kind == "catalog" && entry.Cards == 1);
    }

    /// <summary>
    /// Pauper's not-supported cards: Deathtouch and Lifelink tie at two cards and rank by key;
    /// among the other blockers <c>reason:unmapped_span</c> leads on two cards, then the
    /// one-card keys by key.
    /// </summary>
    [Fact]
    public void EachGroupRanksByCardCountThenKey()
    {
        var pauper = Build().Format("pauper")!;

        Assert.Equal(
            [("capability:cap.deathtouch", "Deathtouch", 2), ("capability:cap.lifelink", "Lifelink", 2)],
            pauper.CapabilityBlockers.Select(static entry => (entry.Blocker.Key, entry.Blocker.Label, entry.Cards)));
        Assert.Equal(
            [("reason:unmapped_span", 2), ("characteristic:card_shape", 1), ("keyword:devoid", 1)],
            pauper.OtherBlockers.Select(static entry => (entry.Blocker.Key, entry.Cards)));
        Assert.Equal(3, pauper.Counts.NotSupportedCards);
    }

    [Fact]
    public void ListsOrderByInvariantLowercasedNameThenOracleIdAndCarryTheFirstThreeBlockersInKeyOrder()
    {
        var pauper = Build().Format("pauper")!;
        var list = pauper.List(RulesSupportListStatuses.NotSupported);

        Assert.Equal(
            [AlphaTitle.OracleCardId, AlphaLower.OracleCardId, Zeta.OracleCardId],
            list.Select(static card => card.OracleCardId));
        var zeta = list[2];
        Assert.Equal(
            ["capability:cap.deathtouch", "capability:cap.lifelink", "keyword:devoid", "reason:unmapped_span"],
            zeta.BlockerKeys);
        Assert.Equal(
            ["capability:cap.deathtouch", "capability:cap.lifelink", "keyword:devoid"],
            zeta.FirstBlockers.Select(static blocker => blocker.Key));
        Assert.Equal("Keyword the engine cannot run yet: Devoid", zeta.FirstBlockers[2].Label);
        Assert.Empty(pauper.List(RulesSupportListStatuses.Covered));
        Assert.Empty(pauper.List("unknown"));
    }

    [Fact]
    public void TheSnapshotKeepsItsImportAndPerCardData()
    {
        var snapshot = Build();

        Assert.Same(Import, snapshot.Import);
        Assert.Equal(new DateTimeOffset(2026, 11, 20, 0, 0, 0, TimeSpan.Zero), snapshot.CatalogDataAsOf);
        var verified = snapshot.Cards[VerifiedCard.OracleCardId];
        Assert.Equal(VerifiedCard.Keywords ?? ImmutableArray<string>.Empty, verified.Keywords);
        Assert.True(verified.Decision.Granted);
    }

    [Fact]
    public void ASnapshotNeedsTheImportItsStreamRead()
    {
        var builder = new RulesSupportSnapshotBuilder(SupportManifest.FromRows([]), CapabilityTaxonomy.Embedded);

        Assert.Throws<InvalidOperationException>(builder.Build);
        builder.Begin(null, null);
        Assert.Throws<InvalidOperationException>(() => builder.Begin(null, null));
        var empty = builder.Build();
        Assert.Null(empty.Import);
        Assert.Equal(0, empty.CardCount);
        Assert.All(empty.Formats, static format => Assert.Equal(0, format.Counts.LegalCards));
    }

    private static RulesSupportSnapshot Build()
    {
        var rows = new List<SupportManifestRow>
        {
            TestSupportManifests.RowOf(VerifiedCard) with { Tier = TestSupportManifests.Verified },
            TestSupportManifests.RowOf(CoveredCard),
            SupportManifestRows.FromCompilation(BlockedCard, TestSupportManifests.NotSupported),
            TestSupportManifests.RowOf(Signet with { OracleCardId = StaleCard.OracleCardId }),
            WithFaceReasons(TestSupportManifests.RowOf(TwoFaced), [Reason("unsupported_layout")], [Reason("unsupported_layout")]),
            WithFaceReasons(
                TestSupportManifests.RowOf(Zeta),
                [Capability("cap.lifelink"), Capability("cap.deathtouch"), Reason("unmapped_span"), Reason("not_lowerable") with { Detail = "keyword:devoid" }]),
            WithFaceReasons(
                TestSupportManifests.RowOf(AlphaLower),
                [Capability("cap.lifelink"), Reason("characteristic_not_modeled") with { Detail = "card_shape" }]),
            WithFaceReasons(TestSupportManifests.RowOf(AlphaTitle), [Capability("cap.deathtouch"), Reason("unmapped_span")]),
        };
        Assert.All(rows.Skip(4), static row => Assert.Equal(TestSupportManifests.NotSupported, row.Tier));

        var builder = new RulesSupportSnapshotBuilder(SupportManifest.FromRows(rows), CapabilityTaxonomy.Embedded);
        builder.Begin(Import, new DateTimeOffset(2026, 11, 20, 0, 0, 0, TimeSpan.Zero));
        foreach (var card in new[] { Zeta, VerifiedCard, CoveredCard, BlockedCard, StaleCard, NotCommanderLegal, NotInSeed, LegalNowhere, TwoFaced, AlphaLower, AlphaTitle })
        {
            builder.Add(card);
        }

        return builder.Build();
    }

    private static CatalogCardFacts Card(string id, string name, params (string Format, string Status)[] legalities) =>
        Signet with { OracleCardId = id, Name = name, PayloadName = name, Legalities = Legal(legalities) };

    private static CatalogCardFacts Unreadable(string id, string name, params (string Format, string Status)[] legalities) =>
        Card(id, name, legalities) with { OracleText = "Whenever the moon is full, ponder the void." };

    private static ImmutableSortedDictionary<string, string> Legal(params (string Format, string Status)[] legalities) =>
        legalities.ToImmutableSortedDictionary(static entry => entry.Format, static entry => entry.Status, StringComparer.Ordinal);

    private static SupportManifestFaceReason Reason(string code) => new() { Code = code };

    private static SupportManifestFaceReason Capability(string capability) => new() { Code = "not_lowerable", Capability = capability };

    private static SupportManifestRow WithFaceReasons(SupportManifestRow row, params ImmutableArray<SupportManifestFaceReason>[] reasons)
    {
        Assert.Equal(reasons.Length, row.Faces.Length);
        return row with { Faces = [.. row.Faces.Select((face, index) => face with { Reasons = reasons[index] })] };
    }
}
