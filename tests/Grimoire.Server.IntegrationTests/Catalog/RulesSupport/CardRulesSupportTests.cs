using System.Collections.Immutable;
using Grimoire.GameRules.Capabilities;
using Grimoire.GameRules.Compilation;
using Grimoire.GameRules.Snapshots;
using Grimoire.Server.Features.Catalog.Internal.RulesSupport;
using Grimoire.Server.IntegrationTests.Catalog.Support;
using Grimoire.Server.IntegrationTests.Playtesting.Game;

namespace Grimoire.Server.IntegrationTests.Catalog.RulesSupport;

/// <summary>
/// One card's rules support for each decision of report-engine-coverage design Decision 2, and
/// its blockers under Decision 4. Rows come from <see cref="SupportManifestRows.FromCompilation"/>
/// with reasons attached by <c>with</c>, so every card assesses as the manifest builder would
/// write it. No database.
/// </summary>
public sealed class CardRulesSupportTests
{
    /// <summary>A walk card that compiles Complete and is <c>verified</c> in the walk manifest.</summary>
    private static readonly CatalogCardFacts ArcaneSignet = PlaytestGameFixtures.Facts(PlaytestGameFixtures.Card("arcane-signet"));

    /// <summary>A card the parser cannot fully read, so its row is <c>not_supported</c>.</summary>
    private static readonly CatalogCardFacts Unreadable = ArcaneSignet with
    {
        OracleCardId = "00000000-0000-4000-8000-0000000000a1",
        Name = "Unreadable Relic",
        PayloadName = "Unreadable Relic",
        OracleText = "Whenever the moon is full, ponder the void.",
    };

    private static CapabilityTaxonomy Taxonomy => CapabilityTaxonomy.Embedded;

    [Fact]
    public void AGrantedVerifiedCardShowsItsOutcomeAndNoBlockers()
    {
        var support = Read(ArcaneSignet, TestSupportManifests.WalkFixtureManifest);

        Assert.Equal(("verified", "current", "complete"), (support.Tier, support.Assessment, support.Outcome));
        Assert.Null(support.NotAssessedReason);
        Assert.Null(support.CatalogBlocker);
        Assert.Empty(support.Blockers);
        var face = Assert.Single(support.Faces);
        Assert.Equal((0, ArcaneSignet.Name), (face.Index, face.Name));
        Assert.Empty(face.Reasons);
    }

    [Fact]
    public void AGrantedCoveredCardShowsItsTierReasons()
    {
        var row = TestSupportManifests.RowOf(ArcaneSignet) with
        {
            TierReasons = [new SupportTierReason(SupportTierReasons.VerifiedPinMismatch, null)],
        };

        var support = Read(ArcaneSignet, SupportManifest.FromRows([row]));

        Assert.Equal(("covered", "current", "complete"), (support.Tier, support.Assessment, support.Outcome));
        var reason = Assert.Single(support.TierReasons);
        Assert.Equal(
            new RulesSupportTierReason("verified_pin_mismatch", "This card's hand-written check no longer matches its text", null),
            reason);
        Assert.Empty(support.Blockers);
    }

    /// <summary>
    /// A card with a catalog blocker compiles Failed, so a covered row of it can never be current
    /// (4a's <c>TheCatalogBlockerComesFirstWhateverTheManifestSays</c>). A current row shows the
    /// blocker and its key; a covered row of another text is stale and shows neither.
    /// </summary>
    [Fact]
    public void ACatalogBlockedCardIsNotSupportedAndShowsItsBlockerOnlyWhenCurrent()
    {
        var typeless = ArcaneSignet with { OracleCardId = "00000000-0000-4000-8000-0000000000a2", PayloadTypeLine = null };
        var current = SupportManifest.FromRows([SupportManifestRows.FromCompilation(typeless, TestSupportManifests.NotSupported)]);
        var coveredElsewhere = SupportManifest.FromRows([TestSupportManifests.RowOf(ArcaneSignet with { OracleCardId = typeless.OracleCardId })]);

        var blocked = Read(typeless, current);
        var stale = Read(typeless, coveredElsewhere);

        Assert.Equal(("not_supported", "current"), (blocked.Tier, blocked.Assessment));
        Assert.Equal(new RulesSupportCode("missing_type_line", "The catalog has no type line for this card"), blocked.CatalogBlocker);
        Assert.Contains("catalog:missing_type_line", blocked.Blockers.Select(static blocker => blocker.Key));
        Assert.Equal(("not_supported", "stale"), (stale.Tier, stale.Assessment));
        Assert.Null(stale.CatalogBlocker);
        Assert.Empty(stale.Blockers);
    }

    [Fact]
    public void ANotSupportedCardShowsItsFaceReasonsWithExcerptsAndBlockers()
    {
        var row = RowWithReasons(
            Unreadable,
            [
                new SupportManifestFaceReason { Code = CompilationReasons.UnmappedSpan, Start = 0, End = 8 },
                new SupportManifestFaceReason { Code = CompilationReasons.NotLowerable, Capability = "cap.trample", Start = 9, End = 12 },
                new SupportManifestFaceReason { Code = CompilationReasons.NotLowerable, Detail = "keyword:devoid", Start = 13, End = 16 },
                new SupportManifestFaceReason { Code = CompilationReasons.NotLowerable, Start = 17, End = 20 },
                new SupportManifestFaceReason { Code = CompilationReasons.CharacteristicNotModeled, Detail = "card_shape" },
                new SupportManifestFaceReason { Code = CompilationReasons.CharacteristicNotModeled, Detail = "subtype:Vehicle" },
                new SupportManifestFaceReason { Code = CompilationReasons.CharacteristicNotModeled, Capability = "cap.computed-amounts", Detail = "power_toughness" },
                new SupportManifestFaceReason { Code = CompilationReasons.UnmappedSpan, Start = 30, End = 999 },
            ]) with
        {
            TierReasons =
            [
                new SupportTierReason(SupportTierReasons.NotComplete, null),
                new SupportTierReason(SupportTierReasons.TemplateUntested, "prod.example"),
            ],
        };

        var support = Read(Unreadable, SupportManifest.FromRows([row]));

        Assert.Equal(("not_supported", "current"), (support.Tier, support.Assessment));
        Assert.NotNull(support.Outcome);
        Assert.Null(support.CatalogBlocker);
        Assert.Equal(["not_complete", "template_untested"], support.TierReasons.Select(static reason => reason.Code));
        var reasons = Assert.Single(support.Faces).Reasons;
        Assert.Equal(8, reasons.Length);
        Assert.Equal(new RulesSupportFaceReason("unmapped_span", "Text the parser does not understand yet", null, null, null, 0, 8, "Whenever"), reasons[0]);
        Assert.Equal(("cap.trample", "Trample", "the"), (reasons[1].Capability, reasons[1].CapabilityLabel, reasons[1].Excerpt));
        Assert.Null(reasons[4].Excerpt);
        Assert.Null(reasons[7].Excerpt);
        Assert.Equal(
            [
                "capability:cap.computed-amounts",
                "capability:cap.trample",
                "characteristic:card_shape",
                "characteristic:subtype:Vehicle",
                "keyword:devoid",
                "production:prod.example",
                "reason:not_lowerable",
                "reason:unmapped_span",
            ],
            support.Blockers.Select(static blocker => blocker.Key));
        Assert.Equal(
            [
                "Computed amounts",
                "Trample",
                "Not modeled yet: Card shape",
                "Not modeled yet: Subtype Vehicle",
                "Keyword the engine cannot run yet: Devoid",
                "Pattern without engine tests: prod.example",
                "Recognized, but the engine cannot run it yet",
                "Text the parser does not understand yet",
            ],
            support.Blockers.Select(static blocker => blocker.Label));
        Assert.Equal(Taxonomy.Find("cap.trample")!.Rules, support.Blockers[1].Rules);
        Assert.All(support.Blockers.Skip(2), static blocker => Assert.Empty(blocker.Rules));
        Assert.Equal([true, true, false, false, false, false, false, false], support.Blockers.Select(static blocker => blocker.IsCapability));
    }

    [Fact]
    public void AReasonEveryFaceRecordsGivesOneBlocker()
    {
        var split = new CatalogCardFacts
        {
            OracleCardId = "00000000-0000-4000-8000-0000000000a3",
            Name = "Left // Right",
            FaceNames = ["Left", "Right"],
            Layout = "split",
            PayloadName = "Left // Right",
            PayloadTypeLine = "Instant // Sorcery",
            CardFaces =
            [
                new CatalogCardFace { Name = "Left", TypeLine = "Instant", ManaCost = "{R}", OracleText = "Left deals 2 damage to any target." },
                new CatalogCardFace { Name = "Right", TypeLine = "Sorcery", ManaCost = "{U}", OracleText = "Draw a card." },
            ],
        };
        var row = SupportManifestRows.FromCompilation(split, TestSupportManifests.NotSupported);
        var layout = new SupportManifestFaceReason { Code = CompilationReasons.UnsupportedLayout };
        row = row with { Faces = [.. row.Faces.Select(face => face with { Reasons = [layout] })] };

        var support = Read(split, SupportManifest.FromRows([row]));

        Assert.Equal(2, row.Faces.Length);
        Assert.Equal(["Left", "Right"], support.Faces.Select(static face => face.Name));
        Assert.All(support.Faces, static face => Assert.Equal(CompilationReasons.UnsupportedLayout, Assert.Single(face.Reasons).Code));
        Assert.Equal(["reason:unsupported_layout"], support.Blockers.Select(static blocker => blocker.Key));
    }

    [Fact]
    public void ATableKeywordGivesOneKeyPerCapabilityAndACapabilityOnTwoFacesCountsOnce()
    {
        var split = new CatalogCardFacts
        {
            OracleCardId = "00000000-0000-4000-8000-0000000000a4",
            Name = "Up // Down",
            FaceNames = ["Up", "Down"],
            Layout = "split",
            PayloadName = "Up // Down",
            PayloadTypeLine = "Instant // Instant",
            CardFaces =
            [
                new CatalogCardFace { Name = "Up", TypeLine = "Instant", ManaCost = "{G}", OracleText = "Target creature gains prowess." },
                new CatalogCardFace { Name = "Down", TypeLine = "Instant", ManaCost = "{G}", OracleText = "Target creature gains trample." },
            ],
        };
        var row = SupportManifestRows.FromCompilation(split, TestSupportManifests.NotSupported);
        ImmutableArray<SupportManifestFaceReason>[] reasons =
        [
            [
                new() { Code = CompilationReasons.NotLowerable, Capability = "cap.trample", Start = 0, End = 6 },
                new() { Code = CompilationReasons.NotLowerable, Capability = "cap.trigger-system", Start = 0, End = 6 },
            ],
            [new() { Code = CompilationReasons.NotLowerable, Capability = "cap.trample", Start = 0, End = 6 }],
        ];
        row = row with { Faces = [.. row.Faces.Select((face, index) => face with { Reasons = reasons[index] })] };

        var support = Read(split, SupportManifest.FromRows([row]));

        Assert.Equal(["capability:cap.trample", "capability:cap.trigger-system"], support.Blockers.Select(static blocker => blocker.Key));
    }

    [Fact]
    public void ANotSupportedCardWithNoOtherKeyIsBlockedByItsUnsupportedReason()
    {
        var row = TestSupportManifests.RowOf(ArcaneSignet) with { Tier = TestSupportManifests.NotSupported };

        var decision = CapabilityBundle.Decide(ArcaneSignet, SupportManifest.FromRows([row]));
        var support = CardRulesSupport.From(ArcaneSignet, decision, "legal", Taxonomy);

        Assert.Equal(CapabilityUnsupportedReasons.CapabilityNotCovered, decision.UnsupportedReason);
        var blocker = Assert.Single(support.Blockers);
        Assert.Equal(("reason:capability_not_covered", "reason", "capability_not_covered"), (blocker.Key, blocker.Kind, blocker.Code));
        Assert.Equal("The engine does not cover this card yet", blocker.Label);
    }

    [Fact]
    public void AStaleCardShowsNoReasons()
    {
        var row = RowWithReasons(Unreadable, [new SupportManifestFaceReason { Code = CompilationReasons.UnmappedSpan, Start = 0, End = 8 }]);
        var changed = Unreadable with { OracleText = Unreadable.OracleText + "\nDraw a card." };

        var support = Read(changed, SupportManifest.FromRows([row]));

        Assert.Equal(("not_supported", "stale"), (support.Tier, support.Assessment));
        Assert.Null(support.Outcome);
        Assert.Null(support.NotAssessedReason);
        Assert.Null(support.CatalogBlocker);
        Assert.Empty(support.TierReasons);
        Assert.Empty(support.Blockers);
        Assert.Empty(support.Faces);
    }

    [Theory]
    [InlineData("legal", "not_in_seed")]
    [InlineData("not_legal", "not_commander_legal")]
    [InlineData("banned", "not_commander_legal")]
    [InlineData(null, "not_commander_legal")]
    public void ACardWithNoRowGetsItsNotAssessedReasonFromItsStoredCommanderLegality(string? stored, string reason)
    {
        // The facts' legalities are withheld, as for a card whose release is unsettled; only the
        // stored value decides the reason.
        var withheld = Unreadable with { Legalities = ImmutableSortedDictionary<string, string>.Empty };

        var decision = CapabilityBundle.Decide(withheld, TestSupportManifests.WalkFixtureManifest);
        var support = CardRulesSupport.From(withheld, decision, stored, Taxonomy);

        Assert.Equal(("not_supported", "not_assessed", reason), (support.Tier, support.Assessment, support.NotAssessedReason));
        Assert.Null(support.Outcome);
        Assert.Empty(support.Faces);
        Assert.Empty(support.Blockers);
    }

    [Fact]
    public void AnUnavailableManifestIsNotReadAsACard()
    {
        var decision = CapabilityBundle.Decide(ArcaneSignet, SupportManifest.Unavailable);

        Assert.Throws<InvalidOperationException>(() => CardRulesSupport.From(ArcaneSignet, decision, "legal", Taxonomy));
    }

    [Fact]
    public void ACapabilityMissingFromTheTaxonomyIsLabelledWithItsId()
    {
        var blocker = RulesSupportBlockers.Describe(RulesSupportBlockerKinds.Capability, "cap.not-in-taxonomy", Taxonomy);

        Assert.Equal(("cap.not-in-taxonomy", "capability:cap.not-in-taxonomy"), (blocker.Label, blocker.Key));
        Assert.Empty(blocker.Rules);
    }

    [Theory]
    [InlineData("not_lowerable", "cap.trample", null, "capability", "cap.trample")]
    [InlineData("characteristic_not_modeled", "cap.equipment", "subtype:Equipment", "capability", "cap.equipment")]
    [InlineData("not_lowerable", null, "keyword:convoke", "keyword", "convoke")]
    [InlineData("not_lowerable", null, null, "reason", "not_lowerable")]
    [InlineData("characteristic_not_modeled", null, "card_shape", "characteristic", "card_shape")]
    [InlineData("characteristic_not_modeled", null, "subtype:Vehicle", "characteristic", "subtype:Vehicle")]
    [InlineData("keyword_facts_mismatch", null, "Flying", "reason", "keyword_facts_mismatch")]
    [InlineData("unsupported_layout", null, null, "reason", "unsupported_layout")]
    public void EachFaceReasonGivesItsKey(string code, string? capability, string? detail, string kind, string key)
    {
        var reason = new SupportManifestFaceReason { Code = code, Capability = capability, Detail = detail };

        Assert.Equal((kind, key), RulesSupportBlockers.KeyOf(reason));
    }

    [Fact]
    public void EachTierReasonGivesItsKeyExceptNotComplete()
    {
        Assert.Null(RulesSupportBlockers.KeyOf(new SupportTierReason(SupportTierReasons.NotComplete, null)));
        Assert.Equal(("production", "prod.x"), RulesSupportBlockers.KeyOf(new SupportTierReason(SupportTierReasons.TemplateUntested, "prod.x")));
        Assert.Equal(("reason", "template_untested"), RulesSupportBlockers.KeyOf(new SupportTierReason(SupportTierReasons.TemplateUntested, null)));
        Assert.Equal(("reason", "scenario_rules_error"), RulesSupportBlockers.KeyOf(new SupportTierReason(SupportTierReasons.ScenarioRulesError, null)));
    }

    private static CardRulesSupport Read(CatalogCardFacts facts, SupportManifest manifest) =>
        CardRulesSupport.From(facts, CapabilityBundle.Decide(facts, manifest), "legal", Taxonomy);

    private static SupportManifestRow RowWithReasons(CatalogCardFacts facts, ImmutableArray<SupportManifestFaceReason> reasons)
    {
        var row = SupportManifestRows.FromCompilation(facts, TestSupportManifests.NotSupported);
        return row with { Faces = [row.Faces[0] with { Reasons = reasons }] };
    }
}
