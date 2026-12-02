using System.Collections.Immutable;
using Grimoire.GameRules.Canonical;
using Grimoire.GameRules.Capabilities;
using Grimoire.GameRules.Compilation;
using Grimoire.GameRules.Snapshots;
using Grimoire.GameRules.Tests.Capabilities;

namespace Grimoire.GameRules.Tests.Compilation;

/// <summary>The card-level checks: gates, blockers, keyword facts, characteristic rules, record order, and schema validation.</summary>
public sealed class OracleCardChecksTests
{
    private const string OracleId = "22222222-2222-2222-2222-222222222222";

    [Fact]
    public void ALayoutOtherThanNormalFailsWithOneReasonPerFace()
    {
        var split = Card("Fire // Ice", "Instant // Instant", "") with
        {
            Layout = "split",
            CardFaces = [new CatalogCardFace { Name = "Fire", TypeLine = "Instant", OracleText = "Scry 1." }, new CatalogCardFace { Name = "Ice", TypeLine = "Instant", OracleText = "Scry 2." }],
        };
        var absentTwoFaces = split with { Layout = null };

        var card = OracleCompiler.Compile(split);

        Assert.Equal(CompilationOutcome.Failed, card.Outcome);
        Assert.Empty(card.Faces);
        Assert.Null(card.Capability);
        Assert.Equal(
            [
                new CompilationReason(CompilationReasons.UnsupportedLayout, 0, null, null, null),
                new CompilationReason(CompilationReasons.UnsupportedLayout, 1, null, null, null),
            ],
            card.Reasons);
        Assert.Equal(CompilationOutcome.Failed, OracleCompiler.Compile(absentTwoFaces).Outcome);
        Assert.Equal(CompilationOutcome.Complete, OracleCompiler.Compile(Card("Test Bear", "Creature — Bear", "") with { Layout = null }).Outcome);
    }

    [Fact]
    public void ANormalCardWithSeveralFacesFailsAsAnUnsupportedLayout()
    {
        var twoFaces = Card("Test Bear", "Creature — Bear", "") with
        {
            CardFaces = [new CatalogCardFace { Name = "Up", OracleText = "Flying" }, new CatalogCardFace { Name = "Down", OracleText = "" }],
        };
        var oneFace = Card("Test Bear", "Creature — Bear", "") with { CardFaces = [new CatalogCardFace { Name = "Test Bear", OracleText = "" }] };

        var card = OracleCompiler.Compile(twoFaces);

        Assert.Equal(CompilationOutcome.Failed, card.Outcome);
        Assert.Equal(
            [
                new CompilationReason(CompilationReasons.UnsupportedLayout, 0, null, null, null),
                new CompilationReason(CompilationReasons.UnsupportedLayout, 1, null, null, null),
            ],
            card.Reasons);
        Assert.Equal(CompilationOutcome.Complete, OracleCompiler.Compile(oneFace).Outcome);
    }

    [Fact]
    public void AFaceReadsItsOwnTextAndNeverTheCardText()
    {
        var facts = Card("Test Bird", "Creature — Bird", "Flying", "Flying") with { CardFaces = [new CatalogCardFace { Name = "Test Bird" }] };

        var card = OracleCompiler.Compile(facts);

        var face = Assert.Single(card.Faces);
        Assert.Equal(OracleCompiler.TextDigest(null), face.TextDigest);
        Assert.Empty(face.Nodes);
        Assert.Equal([(null as string, "Test Bird")], OracleCompiler.StoredFaces(facts).Select(static stored => (stored.Text, stored.Name)));
        Assert.Equal([new CompilationReason(CompilationReasons.KeywordFactsMismatch, 0, null, null, null)], card.Reasons);
    }

    [Fact]
    public void ASnapshotMissingFactsFailsAsCatalogFactsInsufficient()
    {
        var card = OracleCompiler.Compile(Card("Test Bear", "Creature — Bear", "Flying", "Flying") with { PayloadTypeLine = null });

        Assert.Equal(CompilationOutcome.Failed, card.Outcome);
        Assert.Equal([new CompilationReason(CompilationReasons.CatalogFactsInsufficient, 0, null, null, null)], card.Reasons);
    }

    [Theory]
    [InlineData("Legendary Sorcery", "{1}{R}", null, null, "supertype:Legendary", null)]
    [InlineData("Legendary Instant", "{U}", null, null, "supertype:Legendary", null)]
    [InlineData("Artifact — Equipment", "{1}", null, null, "subtype:Equipment", "cap.equipment")]
    [InlineData("Artifact — Vehicle", "{1}", null, null, "subtype:Vehicle", null)]
    [InlineData("Artifact — Fortification", "{1}", null, null, "subtype:Fortification", null)]
    [InlineData("Planeswalker — Jace", "{1}{U}", null, null, "card_type:Planeswalker", "cap.planeswalkers")]
    [InlineData("Battle — Siege", "{1}{R}", null, null, "card_type:Battle", null)]
    [InlineData("Land Creature — Forest Dryad", "", "1", "1", "card_type:Land", null)]
    [InlineData("Kindred Enchantment — Elf", "{G}", null, null, "card_type:Kindred", null)]
    [InlineData("Creature — Bear", "", "2", "2", "mana_cost", null)]
    [InlineData("Creature — Lhurgoyf", "{1}{G}", "*", "1+*", "power_toughness", "cap.computed-amounts")]
    public void ACharacteristicNoRuleModelsBlocksLoweringAndNamesItself(string typeLine, string manaCost, string? power, string? toughness, string detail, string? capability)
    {
        var card = OracleCompiler.Compile(Card("Test Card", typeLine, "") with { PayloadManaCost = manaCost, Power = power, Toughness = toughness });

        Assert.Equal(CompilationOutcome.Partial, card.Outcome);
        Assert.Equal(
            [new CompilationReason(CompilationReasons.CharacteristicNotModeled, 0, null, capability, detail)],
            card.Reasons.Where(static reason => reason.Code == CompilationReasons.CharacteristicNotModeled && reason.Detail != OracleGrammar.CardShapeDetail));
        Assert.Null(card.Capability);
    }

    [Theory]
    [InlineData("Planeswalker — Jace", "{1}{U}", null, null)]
    [InlineData("Instant", "{R}", null, null)]
    [InlineData("Land Creature — Forest Dryad", "", "1", "1")]
    [InlineData("Creature — Bear", "", "2", "2")]
    public void ACardNoShapeRuleClaimsIsNotModeledAsCardShape(string typeLine, string manaCost, string? power, string? toughness)
    {
        var card = OracleCompiler.Compile(Card("Test Card", typeLine, "") with { PayloadManaCost = manaCost, Power = power, Toughness = toughness });

        Assert.Equal(CompilationOutcome.Partial, card.Outcome);
        Assert.Contains(new CompilationReason(CompilationReasons.CharacteristicNotModeled, 0, null, null, OracleGrammar.CardShapeDetail), card.Reasons);
        Assert.DoesNotContain(card.Rules, static rule => rule.Rule is OracleGrammar.PermanentCard or OracleGrammar.BasicLandMana or OracleGrammar.LandCard);
    }

    [Theory]
    [InlineData("Land")]
    [InlineData("Land — Gate")]
    [InlineData("Artifact Land")]
    [InlineData("Snow Land")]
    public void ANonbasicLandWithNoManaCostIsClaimedByTheLandCardRule(string typeLine)
    {
        var card = OracleCompiler.Compile(Card("Test Land", typeLine, "") with { PayloadManaCost = "" });

        Assert.Equal(CompilationOutcome.Complete, card.Outcome);
        Assert.Equal([OracleGrammar.LandCard], card.Rules.Select(static rule => rule.Rule));
        Assert.Empty(card.Capability!.Abilities);
        Assert.Empty(card.Capability.Effects);
    }

    [Theory]
    [InlineData("Basic Land", "")]
    [InlineData("Land Creature — Forest Dryad", "")]
    [InlineData("Enchantment Land — Urza's Saga", "")]
    [InlineData("Land", "{1}")]
    public void TheLandCardRuleDoesNotClaimABasicAnotherCardTypeOrAManaCost(string typeLine, string manaCost)
    {
        var card = OracleCompiler.Compile(Card("Test Land", typeLine, "") with { PayloadManaCost = manaCost, Power = null, Toughness = null });

        Assert.DoesNotContain(card.Rules, static rule => rule.Rule == OracleGrammar.LandCard);
    }

    [Fact]
    public void ATypedLandTapsForEachBasicLandTypeInTypeLineOrder()
    {
        var dual = OracleCompiler.Compile(Card("Test Dual", "Land — Plains Island", "") with { PayloadManaCost = "", Power = null, Toughness = null });
        var forest = OracleCompiler.Compile(Card("Test Grove", "Land — Forest", "") with { PayloadManaCost = "", Power = null, Toughness = null });
        var printed = OracleCompiler.Compile(Card("Test Pool", "Land — Plains Island", "{T}: Add {C}.") with { PayloadManaCost = "", Power = null, Toughness = null });

        Assert.Equal(CompilationOutcome.Complete, dual.Outcome);
        Assert.Equal([OracleGrammar.LandCard, OracleGrammar.LandTypeMana], dual.Rules.Select(static rule => rule.Rule));
        Assert.Equal(Encoded<CapabilityAbility>([CapabilityTestSupport.TapFor(CapabilityTestSupport.ChoiceOf("W", "U"))]), Encoded(dual.Capability!.Abilities));
        Assert.Equal(Encoded<CapabilityAbility>([CapabilityTestSupport.TapFor(CapabilityTestSupport.Mana("G"))]), Encoded(forest.Capability!.Abilities));
        Assert.Equal(
            Encoded<CapabilityAbility>([CapabilityTestSupport.TapFor(CapabilityTestSupport.ChoiceOf("W", "U")), CapabilityTestSupport.TapFor(CapabilityTestSupport.Mana("C"))]),
            Encoded(printed.Capability!.Abilities));
    }

    [Fact]
    public void ACombatKeywordOnANoncreatureCardWaitsForTypeChanging()
    {
        var card = OracleCompiler.Compile(Card("Test Kite", "Artifact", "Flying", "Flying"));
        var aura = OracleCompiler.Compile(Card("Test Wings", "Enchantment — Aura", "Enchant creature\nEnchanted creature has flying.", "Enchant"));

        var node = Assert.Single(Assert.Single(card.Faces).Nodes);
        Assert.False(node.Lowerable);
        Assert.Equal([OracleGrammar.TypeChanging], node.NotLowerableCapabilities);
        Assert.Equal([new CompilationReason(CompilationReasons.NotLowerable, 0, new OracleSpan(0, 6), OracleGrammar.TypeChanging, null)], card.Reasons);
        Assert.Equal(CompilationOutcome.Complete, aura.Outcome);
    }

    [Fact]
    public void AnArtifactAuraThatEnchantsACreatureCompilesAsAnAura()
    {
        var card = OracleCompiler.Compile(Card("Test Plating", "Artifact Enchantment — Aura", "Enchant creature\nEnchanted creature gets +1/+1.", "Enchant"));

        Assert.Equal(CompilationOutcome.Complete, card.Outcome);
        Assert.Equal(
            Encoded<CapabilityEffect>([new AttachmentEffect("creature"), new PowerToughnessModifierEffect("attached_host", "static", 1, 1)]),
            Encoded(card.Capability!.Effects));
    }

    [Fact]
    public void ATextlessInstantWaitsForACardShape()
    {
        var card = OracleCompiler.Compile(Card("Test Nothing", "Instant", ""));

        Assert.Equal(CompilationOutcome.Partial, card.Outcome);
        Assert.Equal([new CompilationReason(CompilationReasons.CharacteristicNotModeled, 0, null, null, OracleGrammar.CardShapeDetail)], card.Reasons);
    }

    [Fact]
    public void IndestructibleLowersToItsEffectAndPartnerToNoRecords()
    {
        var bridge = OracleCompiler.Compile(Card("Test Bridge", "Artifact Land", "Indestructible", "Indestructible") with { PayloadManaCost = "" });
        var golem = OracleCompiler.Compile(Card("Test Golem", "Artifact Creature — Golem", "Flying, indestructible\nPartner", "Partner", "Indestructible", "Flying"));

        Assert.Equal(CompilationOutcome.Complete, bridge.Outcome);
        Assert.Empty(bridge.Capability!.Abilities);
        Assert.Equal(Encoded<CapabilityEffect>([new IndestructibleEffect()]), Encoded(bridge.Capability.Effects));
        Assert.Equal(CompilationOutcome.Complete, golem.Outcome);
        Assert.Equal(Encoded<CapabilityAbility>([new KeywordAbility("flying")]), Encoded(golem.Capability!.Abilities));
        Assert.Equal(Encoded<CapabilityEffect>([new CreatureCharacteristicsEffect("2", "2"), new IndestructibleEffect()]), Encoded(golem.Capability.Effects));
        Assert.Empty(golem.Faces[0].Nodes[1].Abilities);
        Assert.Empty(golem.Faces[0].Nodes[1].Effects);
        Assert.True(golem.Faces[0].Nodes[1].Lowerable);
    }

    [Fact]
    public void AKeywordOnlyTheCatalogListNamesIsRecognizedNotLowerable()
    {
        var listed = OracleCompiler.Compile(Card("Test Eldrazi", "Creature — Eldrazi", "Devoid\nFlying, devoid", "Devoid", "Flying"));
        var unlisted = OracleCompiler.Compile(Card("Test Eldrazi", "Creature — Eldrazi", "Devoid"));

        Assert.All(listed.Faces[0].Nodes, static node => Assert.Equal((OracleGrammar.KeywordList, false), (node.Rule, node.Lowerable)));
        Assert.Equal(["devoid"], listed.Faces[0].Nodes[0].Slots[0].Values);
        Assert.Equal(
            [
                new CompilationReason(CompilationReasons.NotLowerable, 0, new OracleSpan(0, 6), null, "keyword:devoid"),
                new CompilationReason(CompilationReasons.NotLowerable, 0, new OracleSpan(7, 21), null, "keyword:devoid"),
            ],
            listed.Reasons);
        Assert.Equal([CompilationReasons.UnmappedSpan], unlisted.Reasons.Select(static reason => reason.Code));
    }

    [Fact]
    public void AProductionsDeclaredKeywordFactsCountInTheKeywordFactsCheck()
    {
        var scry = new GrammarRule("test.scry", true, OracleNodeKind.Triggered, [OracleGrammar.Template("{T} : scry {card_count} .")], OracleLoweringKind.SelfEntersDraw, [OracleGrammar.SelfEntryTriggers]);
        var declared = OracleGrammar.Starter with { Productions = [scry with { KeywordFacts = ["Scry"] }] };
        var undeclared = OracleGrammar.Starter with { Productions = [scry] };
        var facts = Card("Test Seer", "Artifact", "{T}: Scry a card.", "Scry");

        Assert.DoesNotContain(OracleCompiler.Compile(facts, declared).Reasons, static reason => reason.Code == CompilationReasons.KeywordFactsMismatch);
        Assert.Contains(OracleCompiler.Compile(facts, undeclared).Reasons, static reason => reason.Code == CompilationReasons.KeywordFactsMismatch);
        Assert.Contains(OracleCompiler.Compile(facts with { OracleText = "" }, declared).Reasons, static reason => reason.Code == CompilationReasons.KeywordFactsMismatch);
    }

    [Fact]
    public void ARecordAssemblyDoesNotPlaceThrows()
    {
        var misplaced = new GrammarRule("test.static-draw", true, OracleNodeKind.Static, [OracleGrammar.Template("when {self} enters , draw {card_count} .")], OracleLoweringKind.SelfEntersDraw, [OracleGrammar.SelfEntryTriggers]);

        var thrown = Assert.Throws<InvalidOperationException>(() => OracleCompiler.Compile(Card("Test Bear", "Creature — Bear", "When this creature enters, draw a card."), OracleGrammar.Starter with { Productions = [misplaced] }));

        Assert.Contains("TriggeredAbility from a static node of test.static-draw", thrown.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AKeywordAProductionAccountsForAddsNoKeywordAbility()
    {
        var scry = new GrammarRule("test.scry", true, OracleNodeKind.Triggered, [OracleGrammar.Template("when {self} enters , scry {card_count} .")], OracleLoweringKind.SelfEntersDraw, [OracleGrammar.SelfEntryTriggers]) { KeywordFacts = ["Scry"] };
        var cycling = new GrammarRule("test.cycling", true, OracleNodeKind.Triggered, [OracleGrammar.Template("when {self} dies , draw {card_count} .")], OracleLoweringKind.SelfEntersDraw, [OracleGrammar.SelfEntryTriggers]) { KeywordFacts = ["Cycling"] };
        var grammar = OracleGrammar.Starter with { Productions = [.. OracleGrammar.Starter.Productions, scry, cycling] };

        var card = OracleCompiler.Compile(Card("Test Seer", "Creature — Human", "Flying\nWhen this creature enters, scry a card.\nWhen this creature dies, draw a card.", "Flying", "Scry", "Cycling"), grammar);

        Assert.Equal(CompilationOutcome.Complete, card.Outcome);
        Assert.Equal("flying", Assert.Single(card.Capability!.Abilities.OfType<KeywordAbility>()).Keyword);
    }

    [Fact]
    public void ADefaultFacesArrayIsTreatedAsNoFaces()
    {
        var card = OracleCompiler.Compile(Card("Test Bear", "Creature — Bear", "") with { Layout = null, CardFaces = default(ImmutableArray<CatalogCardFace>) });

        Assert.Equal(CompilationOutcome.Complete, card.Outcome);
    }

    [Fact]
    public void ALegendaryAuraAndABasicLandAreNotBlocked()
    {
        var aura = OracleCompiler.Compile(Card("Test Aura", "Legendary Enchantment — Aura", "Enchant creature\nEnchanted creature gets +1/+1.", "Enchant"));
        var forest = OracleCompiler.Compile(Card("Forest", "Basic Land — Forest", "({T}: Add {G}.)") with { PayloadManaCost = "" });

        Assert.Equal(CompilationOutcome.Complete, aura.Outcome);
        Assert.Contains(aura.Rules, static rule => rule.Rule == OracleGrammar.LegendaryPermanent);
        Assert.Equal(CompilationOutcome.Complete, forest.Outcome);
    }

    [Theory]
    [InlineData("Legendary Creature — Dog", "{W}", "2", "2")]
    [InlineData("Legendary Artifact", "{5}", null, null)]
    [InlineData("Legendary Enchantment Creature — God", "{3}{B}", "4", "5")]
    [InlineData("Legendary Land", "", null, null)]
    public void ALegendaryPermanentWithNoOtherTextCompilesCompleteThroughTheLegendaryPermanentRule(string typeLine, string manaCost, string? power, string? toughness)
    {
        var card = OracleCompiler.Compile(Card("Test Legend", typeLine, "") with { PayloadManaCost = manaCost, Power = power, Toughness = toughness });

        Assert.Equal(CompilationOutcome.Complete, card.Outcome);
        var applied = Assert.Single(card.Rules, static rule => rule.Rule == OracleGrammar.LegendaryPermanent);
        Assert.Empty(applied.Abilities);
        Assert.Empty(applied.Effects);
        Assert.DoesNotContain(card.Reasons, static reason => reason.Detail == OracleGrammar.LegendaryDetail);
        Assert.Equal(["Legendary"], card.Capability!.Supertypes);
    }

    [Theory]
    [InlineData("Legendary Planeswalker — Jace", "{1}{U}", "card_type:Planeswalker")]
    [InlineData("Legendary Battle — Siege", "{1}{R}", "card_type:Battle")]
    public void TheLegendaryPermanentRuleClaimsTheSupertypeOfAPermanentAnotherBlockerHolds(string typeLine, string manaCost, string blocker)
    {
        var card = OracleCompiler.Compile(Card("Test Legend", typeLine, "") with { PayloadManaCost = manaCost });

        Assert.Equal(CompilationOutcome.Partial, card.Outcome);
        Assert.Contains(card.Rules, static rule => rule.Rule == OracleGrammar.LegendaryPermanent);
        Assert.Contains(card.Reasons, reason => reason.Detail == blocker);
        Assert.DoesNotContain(card.Reasons, static reason => reason.Detail == OracleGrammar.LegendaryDetail);
    }

    [Fact]
    public void ALegendarySorceryStaysBlockedAndANonlegendaryCreatureIsNotClaimed()
    {
        var sorcery = OracleCompiler.Compile(Card("Test Sorcery", "Legendary Sorcery", "Draw a card.") with { PayloadManaCost = "{1}{U}" });
        var bear = OracleCompiler.Compile(Card("Test Bear", "Creature — Bear", "") with { PayloadManaCost = "{1}{G}", Power = "2", Toughness = "2" });

        Assert.NotEqual(CompilationOutcome.Complete, sorcery.Outcome);
        Assert.Contains(new CompilationReason(CompilationReasons.CharacteristicNotModeled, 0, null, null, OracleGrammar.LegendaryDetail), sorcery.Reasons);
        Assert.DoesNotContain(sorcery.Rules, static rule => rule.Rule == OracleGrammar.LegendaryPermanent);
        Assert.Equal(CompilationOutcome.Complete, bear.Outcome);
        Assert.DoesNotContain(bear.Rules, static rule => rule.Rule == OracleGrammar.LegendaryPermanent);
    }

    [Fact]
    public void CatalogKeywordsMustEqualTheKeywordNodesIgnoringCaseAndOrder()
    {
        var missing = OracleCompiler.Compile(Card("Test Bird", "Creature — Bird", "Flying"));
        var extra = OracleCompiler.Compile(Card("Test Bird", "Creature — Bird", "Flying", "Flying", "Haste"));
        var reordered = OracleCompiler.Compile(Card("Test Bird", "Creature — Bird", "Vigilance\nFlying", "flying", "VIGILANCE"));

        Assert.Equal([new CompilationReason(CompilationReasons.KeywordFactsMismatch, 0, null, null, null)], missing.Reasons);
        Assert.Equal([new CompilationReason(CompilationReasons.KeywordFactsMismatch, 0, null, null, null)], extra.Reasons);
        Assert.Equal(CompilationOutcome.Complete, reordered.Outcome);
    }

    [Fact]
    public void ACapabilityTheSchemaRejectsIsLoweringRejected()
    {
        var grammar = OracleGrammar.Starter with
        {
            Keywords = OracleGrammar.Starter.Keywords.Select(static keyword => keyword.Name == "haste" ? keyword with { Lowering = OracleKeywordLowering.KeywordAbility } : keyword).ToImmutableArray(),
        };

        var card = OracleCompiler.Compile(Card("Test Bear", "Creature — Bear", "Haste", "Haste"), grammar);

        Assert.Equal(CompilationOutcome.Partial, card.Outcome);
        Assert.Equal([new CompilationReason(CompilationReasons.LoweringRejected, 0, null, null, null)], card.Reasons);
        Assert.Null(card.Capability);
    }

    [Fact]
    public void RecordsListKeywordsFirstAndMergeKeywordModifiers()
    {
        var wall = OracleCompiler.Compile(Card("Test Wall", "Creature — Wall", "Defender\nReach\nWhen this creature enters, draw a card.", "Reach", "Defender"));
        var aura = OracleCompiler.Compile(Card(
            "Test Aura",
            "Enchantment — Aura",
            "Enchant creature\nEnchanted creature gets +1/+1 and has flying.\nEnchanted creature has reach.\nEnchanted creature has flying.\nEnchanted creature gets -1/-0.",
            "Enchant"));

        Assert.Equal(
            Encoded<CapabilityAbility>(
            [
                new KeywordAbility("reach"),
                new KeywordAbility("defender"),
                new TriggeredAbility("enters_battlefield", "self", new DrawCardsEffect(1, false, "controller", null)),
            ]),
            Encoded(wall.Capability!.Abilities));
        Assert.Equal(Encoded<CapabilityEffect>([new CreatureCharacteristicsEffect("2", "2")]), Encoded(wall.Capability.Effects));
        Assert.Equal(
            Encoded<CapabilityEffect>(
            [
                new AttachmentEffect("creature"),
                new PowerToughnessModifierEffect("attached_host", "static", 1, 1),
                new PowerToughnessModifierEffect("attached_host", "static", -1, 0),
                new KeywordModifierEffect("attached_host", "static", ["flying", "reach"]),
            ]),
            Encoded(aura.Capability!.Effects));
        Assert.Empty(aura.Capability.Abilities);
        Assert.Equal([OracleGrammar.PermanentCard], aura.Rules.Select(static rule => rule.Rule));
    }

    [Fact]
    public void ABasicLandsOneManaLineIsClaimedAndLowersToOneManaAbility()
    {
        var wastes = OracleCompiler.Compile(Card("Wastes", "Basic Land", "{T}: Add {C}.") with { PayloadManaCost = "" });
        var wrongColor = OracleCompiler.Compile(Card("Wastes", "Basic Land", "{T}: Add {G}.") with { PayloadManaCost = "" });

        var node = Assert.Single(Assert.Single(wastes.Faces).Nodes);
        Assert.Equal((OracleGrammar.BasicLandMana, OracleNodeKind.Characteristic, new OracleSpan(0, 13)), (node.Rule, node.Kind, node.Span));
        Assert.Empty(node.Abilities);
        Assert.Equal(CompilationOutcome.Complete, wastes.Outcome);
        Assert.Equal(
            Encoded<CapabilityAbility>([CapabilityTestSupport.TapFor(CapabilityTestSupport.Mana("C"))]),
            Encoded(wastes.Capability!.Abilities));
        Assert.Equal(
            [
                new CompilationReason(CompilationReasons.CharacteristicNotModeled, 0, null, null, OracleGrammar.CardShapeDetail),
                new CompilationReason(CompilationReasons.CharacteristicNotModeled, 0, null, null, "card_type:Land"),
            ],
            wrongColor.Reasons);
        Assert.Empty(wrongColor.Rules);
        Assert.Equal(OracleGrammar.ActivatedMana, Assert.Single(Assert.Single(wrongColor.Faces).Nodes).Rule);
    }

    [Fact]
    public void CharacteristicRulesApplyInTheGrammarsOrder()
    {
        var bear = OracleCompiler.Compile(Card("Test Bear", "Artifact Creature — Bear", ""));
        var bolt = OracleCompiler.Compile(Card("Test Bolt", "Instant", "Test Bolt deals 3 damage to any target."));
        var ritual = OracleCompiler.Compile(Card("Test Ritual", "Sorcery", "Add {R}{R}{R}."));

        Assert.Equal([OracleGrammar.CreatureStats, OracleGrammar.PermanentCard], bear.Rules.Select(static rule => rule.Rule));
        var bearSnapshot = CardSnapshotNormalizer.Normalize(Card("Test Bear", "Artifact Creature — Bear", ""));
        var expectedBear = new CardCapability
        {
            OracleCardId = bearSnapshot.OracleCardId,
            Name = bearSnapshot.Name,
            SupportStatus = SupportStatus.Supported,
            TypeLine = bearSnapshot.TypeLine,
            Supertypes = bearSnapshot.Supertypes,
            CardTypes = bearSnapshot.CardTypes,
            Subtypes = bearSnapshot.Subtypes,
            ManaCosts = bearSnapshot.ManaCosts,
            ColorIdentity = bearSnapshot.ColorIdentity,
            Effects = [new CreatureCharacteristicsEffect("2", "2")],
        };
        Assert.Equal(Encoded<CardCapability>([expectedBear]), Encoded<CardCapability>([bear.Capability!]));
        Assert.Equal([OracleGrammar.SpellCard], bolt.Rules.Select(static rule => rule.Rule));
        Assert.Equal(CompilationOutcome.Complete, bolt.Outcome);
        Assert.Empty(ritual.Rules);
        Assert.Equal([CompilationReasons.CharacteristicNotModeled, CompilationReasons.UnmappedSpan], ritual.Reasons.Select(static reason => reason.Code));
        Assert.Equal(OracleGrammar.CardShapeDetail, ritual.Reasons[0].Detail);
    }

    /// <summary>Canonical encodings, since records holding immutable arrays compare those by reference.</summary>
    private static ImmutableArray<string> Encoded<T>(IEnumerable<T> records)
        where T : ICanonicalRecord => [.. records.Select(static record => Convert.ToHexString(CanonicalWriter.BytesOf(record)))];

    /// <summary>A normal card with a mana cost, and power and toughness 2/2 when it is a creature.</summary>
    private static CatalogCardFacts Card(string name, string typeLine, string text, params ImmutableArray<string> keywords) => new()
    {
        OracleCardId = OracleId,
        Name = name,
        Layout = "normal",
        PayloadTypeLine = typeLine,
        PayloadManaCost = "{1}{W}",
        OracleText = text,
        Keywords = keywords,
        Power = typeLine.Contains("Creature", StringComparison.Ordinal) ? "2" : null,
        Toughness = typeLine.Contains("Creature", StringComparison.Ordinal) ? "2" : null,
    };
}
