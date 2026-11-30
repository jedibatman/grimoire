using System.Collections.Immutable;
using Grimoire.GameRules.Canonical;
using Grimoire.GameRules.Capabilities;
using Grimoire.GameRules.Capabilities.Providers;
using Grimoire.GameRules.Compilation;
using Grimoire.GameRules.Snapshots;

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
    public void ASnapshotMissingFactsFailsAsCatalogFactsInsufficient()
    {
        var card = OracleCompiler.Compile(Card("Test Bear", "Creature — Bear", "Flying", "Flying") with { PayloadTypeLine = null });

        Assert.Equal(CompilationOutcome.Failed, card.Outcome);
        Assert.Equal([new CompilationReason(CompilationReasons.CatalogFactsInsufficient, 0, null, null, null)], card.Reasons);
    }

    [Theory]
    [InlineData("Legendary Creature — Bear", "{1}{G}", "2", "2", "supertype:Legendary", null)]
    [InlineData("Artifact — Equipment", "{1}", null, null, "subtype:Equipment", "cap.equipment")]
    [InlineData("Artifact — Vehicle", "{1}", null, null, "subtype:Vehicle", null)]
    [InlineData("Artifact — Fortification", "{1}", null, null, "subtype:Fortification", null)]
    [InlineData("Planeswalker — Jace", "{1}{U}", null, null, "card_type:Planeswalker", "cap.planeswalkers")]
    [InlineData("Battle — Siege", "{1}{R}", null, null, "card_type:Battle", null)]
    [InlineData("Land", "", null, null, "card_type:Land", null)]
    [InlineData("Kindred Enchantment — Elf", "{G}", null, null, "card_type:Kindred", null)]
    [InlineData("Creature — Bear", "", "2", "2", "mana_cost", null)]
    [InlineData("Creature — Lhurgoyf", "{1}{G}", "*", "1+*", "power_toughness", "cap.computed-amounts")]
    public void ACharacteristicNoRuleModelsBlocksLoweringAndNamesItself(string typeLine, string manaCost, string? power, string? toughness, string detail, string? capability)
    {
        var card = OracleCompiler.Compile(Card("Test Card", typeLine, "") with { PayloadManaCost = manaCost, Power = power, Toughness = toughness });

        Assert.Equal(CompilationOutcome.Partial, card.Outcome);
        Assert.Equal(
            [new CompilationReason(CompilationReasons.CharacteristicNotModeled, 0, null, capability, detail)],
            card.Reasons.Where(static reason => reason.Code == CompilationReasons.CharacteristicNotModeled));
        Assert.Null(card.Capability);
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
        Assert.Equal(CompilationOutcome.Complete, forest.Outcome);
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
            Keywords = OracleGrammar.Starter.Keywords.Select(static keyword => keyword.Name == "haste" ? keyword with { Lowerable = true } : keyword).ToImmutableArray(),
        };

        var card = OracleCompiler.Compile(Card("Test Bear", "Creature — Bear", "Haste", "Haste"), grammar);

        Assert.Equal(CompilationOutcome.Partial, card.Outcome);
        Assert.Equal([new CompilationReason(CompilationReasons.LoweringRejected, 0, null, null, null)], card.Reasons);
        Assert.Null(card.Capability);
    }

    [Fact]
    public void RecordsFollowTheProvidersOrder()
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
            Encoded<CapabilityAbility>([ProviderSupport.TapFor(ProviderSupport.Mana("C"))]),
            Encoded(wastes.Capability!.Abilities));
        Assert.Equal([new CompilationReason(CompilationReasons.UnmappedSpan, 0, new OracleSpan(0, 13), null, null)], wrongColor.Reasons);
        Assert.Empty(wrongColor.Rules);
    }

    [Fact]
    public void CharacteristicRulesApplyInTheGrammarsOrder()
    {
        var bear = OracleCompiler.Compile(Card("Test Bear", "Artifact Creature — Bear", ""));
        var bolt = OracleCompiler.Compile(Card("Test Bolt", "Instant", "Test Bolt deals 3 damage to any target."));

        Assert.Equal([OracleGrammar.CreatureStats, OracleGrammar.PermanentCard], bear.Rules.Select(static rule => rule.Rule));
        Assert.Equal(Encoded<CardCapability>([ProviderSupport.Supported(CardSnapshotNormalizer.Normalize(Card("Test Bear", "Artifact Creature — Bear", "")), [], [new CreatureCharacteristicsEffect("2", "2")])]), Encoded<CardCapability>([bear.Capability!]));
        Assert.Empty(bolt.Rules);
        Assert.Equal([CompilationReasons.UnmappedSpan], bolt.Reasons.Select(static reason => reason.Code));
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
