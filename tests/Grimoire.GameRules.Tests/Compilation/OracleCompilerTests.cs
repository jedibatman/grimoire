using System.Collections.Immutable;
using Grimoire.GameRules.Canonical;
using Grimoire.GameRules.Capabilities;
using Grimoire.GameRules.Compilation;
using Grimoire.GameRules.Snapshots;

namespace Grimoire.GameRules.Tests.Compilation;

public sealed class OracleCompilerTests
{
    private const string OracleId = "11111111-1111-1111-1111-111111111111";

    [Fact]
    public void EachLineBecomesANodeInLineOrderAndACleanCardIsComplete()
    {
        var card = OracleCompiler.Compile(Card("Serra Angel", "Creature — Angel", "Flying, vigilance", "Flying", "Vigilance"));
        var aura = OracleCompiler.Compile(Card("Holy Strength", "Enchantment — Aura", "Enchant creature\nEnchanted creature gets +1/+2.", "Enchant"));

        Assert.Equal(CompilationOutcome.Complete, card.Outcome);
        Assert.Empty(card.Reasons);
        Assert.Equal((OracleGrammar.ParserVersion, OracleGrammar.Starter.Digest), (card.ParserVersion, card.GrammarDigest));
        Assert.Equal([new KeywordAbility("flying"), new KeywordAbility("vigilance")], Assert.Single(Assert.Single(card.Faces).Nodes).Abilities);
        Assert.Equal(
            [OracleGrammar.EnchantCreature, OracleGrammar.EnchantedCreatureModifier],
            Assert.Single(aura.Faces).Nodes.Select(static node => node.Rule));
        Assert.Equal(new OracleSpan(17, 47), aura.Faces[0].Nodes[1].Span);
    }

    [Fact]
    public void ALineNoProductionMatchesIsAnUnmappedSpan()
    {
        var card = OracleCompiler.Compile(Card("Test Bear", "Creature — Bear", "Flying\nWhenever this creature attacks, draw a card.", "Flying"));

        Assert.Equal(CompilationOutcome.Partial, card.Outcome);
        Assert.Equal([new CompilationReason(CompilationReasons.UnmappedSpan, 0, new OracleSpan(7, 51), null, null)], card.Reasons);
        Assert.Equal([OracleGrammar.KeywordList], card.Faces[0].Nodes.Select(static node => node.Rule));
    }

    [Fact]
    public void ALineTwoProductionsMatchIsAmbiguousAndNeitherIsChosen()
    {
        var grammar = OracleGrammar.Starter with
        {
            Productions = [TestProduction("test.first", "{keyword_list}"), TestProduction("test.second", "{keyword_list}")],
        };

        var card = OracleCompiler.Compile(Card("Test Bird", "Creature — Bird", "Flying"), grammar);

        Assert.Equal([new CompilationReason(CompilationReasons.AmbiguousProduction, 0, new OracleSpan(0, 6), null, "test.first,test.second")], card.Reasons);
        Assert.Empty(card.Faces[0].Nodes);
        Assert.Equal(CompilationOutcome.Partial, card.Outcome);
    }

    [Fact]
    public void RecognizedKeywordsTheEngineDoesNotExecuteAreNotLowerableAndNameTheirCapabilities()
    {
        var aura = OracleCompiler.Compile(Card("Test Aura", "Enchantment — Aura", "Enchant creature\nEnchanted creature gets +X/+0 and has haste.", "Enchant"));
        var creature = OracleCompiler.Compile(Card("Test Bear", "Creature — Bear", "Trample, flying, haste, trample"));

        var modifier = aura.Faces[0].Nodes[1];
        Assert.False(modifier.Lowerable);
        Assert.Empty(modifier.Effects);
        Assert.Equal([OracleGrammar.ComputedAmounts, "cap.haste"], modifier.NotLowerableCapabilities);
        Assert.Equal(
            [
                new CompilationReason(CompilationReasons.NotLowerable, 0, modifier.Span, OracleGrammar.ComputedAmounts, null),
                new CompilationReason(CompilationReasons.NotLowerable, 0, modifier.Span, "cap.haste", null),
            ],
            aura.Reasons);
        Assert.Equal(["cap.trample", "cap.haste"], Assert.Single(creature.Faces[0].Nodes).NotLowerableCapabilities);
        Assert.Equal(CompilationOutcome.Partial, creature.Outcome);
    }

    [Fact]
    public void AnAuraThatGrantsHasteIsRecognizedButNotLowerable()
    {
        var card = OracleCompiler.Compile(Card("Test Aura", "Enchantment — Aura", "Enchant creature\nEnchanted creature has haste.", "Enchant"));

        Assert.Equal(
            [new CompilationReason(CompilationReasons.NotLowerable, 0, new OracleSpan(17, 46), "cap.haste", null)],
            card.Reasons);
    }

    [Fact]
    public void SignedZeroChangesRoundTripAsPrintedAndLowerToZero()
    {
        var card = OracleCompiler.Compile(Card("Test Aura", "Enchantment — Aura", "Enchanted creature gets -6/-0.\nEnchanted creature gets +2/+0 and has flying."));

        Assert.Empty(card.Reasons);
        Assert.Equal(
            Encoded(
            [
                new PowerToughnessModifierEffect("attached_host", "static", -6, 0),
                new PowerToughnessModifierEffect("attached_host", "static", 2, 0),
                new KeywordModifierEffect("attached_host", "static", ["flying"]),
            ]),
            Encoded(card.Faces[0].Nodes.SelectMany(static node => node.Effects)));
        Assert.Equal(["-6/-0", "+2/+0"], card.Faces[0].Nodes.Select(static node => node.Slots[0].Printed[0].Text));
    }

    [Fact]
    public void ARendererThatDoesNotReproduceTheTextIsARoundTripMismatch()
    {
        var faulty = new GrammarRule(
            "test.faulty",
            true,
            OracleNodeKind.Triggered,
            [OracleGrammar.Template("WHEN {self} enters , draw {card_count} .")],
            OracleLoweringKind.SelfEntersDraw,
            [OracleGrammar.SelfEntryTriggers]);

        var card = OracleCompiler.Compile(Card("Test Bear", "Creature — Bear", "When this creature enters, draw a card."), OracleGrammar.Starter with { Productions = [faulty] });

        Assert.Equal("WHEN this creature enters, draw a card.", OracleMatcher.Render(faulty, 0, card.Faces[0].Nodes[0].Slots));
        Assert.Equal([new CompilationReason(CompilationReasons.RoundTripMismatch, 0, new OracleSpan(0, 39), null, null)], card.Reasons);
    }

    [Fact]
    public void RenderingWritesLiteralsAsWrittenSlotsAsPrintedAndCapitalizesTheFirstLetter()
    {
        var face = OracleNormalizer.Normalize("When Jace enters, draw two cards.", ["Jace"]);
        var match = OracleMatcher.Match(OracleGrammar.Starter.Rule(OracleGrammar.SelfEntersDraw)!, face.Lines[0], new OracleMatchContext(OracleGrammar.Starter.Keywords))!;
        var land = OracleNormalizer.Normalize("{T}: Add {C}.", []);
        var mana = OracleGrammar.Starter.Rule(OracleGrammar.BasicLandMana)!;
        var landMatch = OracleMatcher.Match(mana, land.Lines[0], new OracleMatchContext(OracleGrammar.Starter.Keywords))!;

        Assert.Equal("When Jace enters, draw two cards.", OracleMatcher.Render(match.Rule, match.Variant, match.Slots));
        Assert.Equal("{T}: Add {C}.", OracleMatcher.Render(mana, landMatch.Variant, landMatch.Slots));
        var lowercase = new GrammarRule("test.symbol-first", true, OracleNodeKind.Static, [OracleGrammar.Template("{G} : draw a card .")], OracleLoweringKind.SelfEntersDraw, []);
        Assert.Equal("{G}: Draw a card.", OracleMatcher.Render(lowercase, 0, []));
        Assert.True(OracleMatcher.RoundTrips(face.Lines[0], "When Jace enters, draw two cards.", ["Jace"]));
        Assert.False(OracleMatcher.RoundTrips(face.Lines[0], "When jace enters, draw two cards.", ["Jace"]));
    }

    [Theory]
    [InlineData("Enchantment — Aura", "When this Aura enters, draw a card.")]
    [InlineData("Artifact — Vehicle", "When this Vehicle enters, draw a card.")]
    [InlineData("Artifact — Spacecraft", "When this Spacecraft enters, draw a card.")]
    [InlineData("Land", "When this land enters, draw a card.")]
    [InlineData("Artifact Creature — Golem", "When this artifact enters, draw a card.")]
    [InlineData("Artifact Creature — Golem", "When this creature enters, draw a card.")]
    [InlineData("Instant", "When this spell enters, draw a card.")]
    public void TheSelfSlotAcceptsThisAndAnyTypeOrSubtypeOnTheCardsOwnTypeLine(string typeLine, string text)
    {
        var node = Assert.Single(Assert.Single(OracleCompiler.Compile(Card("Test Card", typeLine, text)).Faces).Nodes);

        Assert.Equal(OracleGrammar.SelfEntersDraw, node.Rule);
        Assert.Equal("this", Assert.Single(node.Slots, static slot => slot.Slot == OracleSlotKind.Self).Values[0]);
    }

    [Theory]
    [InlineData("Creature — Bear", "When this land enters, draw a card.")]
    [InlineData("Artifact — Equipment", "When this Vehicle enters, draw a card.")]
    [InlineData("Sorcery", "When this creature enters, draw a card.")]
    [InlineData("Creature — Bear", "When this spell enters, draw a card.")]
    [InlineData("Legendary Creature — Bear", "When this legendary enters, draw a card.")]
    public void TheSelfSlotRefusesATypeTheCardLacks(string typeLine, string text)
    {
        var card = OracleCompiler.Compile(Card("Test Card", typeLine, text));

        Assert.Empty(Assert.Single(card.Faces).Nodes);
        Assert.Contains(card.Reasons, static reason => reason.Code == CompilationReasons.UnmappedSpan);
    }

    [Fact]
    public void MalformedTextFailsWithNoTree()
    {
        var card = OracleCompiler.Compile(Card("Test Bear", "Creature — Bear", "Flying (unbalanced"));
        var lone = OracleCompiler.Compile(Card("Test Bear", "Creature — Bear", "Flying \uD800"));
        var oneFace = OracleCompiler.Compile(Card("Test Bear", "Creature — Bear", "") with
        {
            CardFaces = [new CatalogCardFace { Name = "Test Bear", OracleText = "Flying (unbalanced" }],
        });

        Assert.Equal(CompilationOutcome.Failed, lone.Outcome);
        Assert.Equal([new CompilationReason(CompilationReasons.MalformedText, 0, null, null, null)], oneFace.Reasons);
        Assert.Equal(CompilationOutcome.Failed, card.Outcome);
        Assert.Empty(card.Faces);
        Assert.Equal([new CompilationReason(CompilationReasons.MalformedText, 0, null, null, null)], card.Reasons);
    }

    [Fact]
    public void RecompilingGivesTheSameCanonicalResult()
    {
        var facts = Card("Test Aura", "Enchantment — Aura", "Enchant creature\nEnchanted creature gets +1/+1 and has haste.\nWhen this enchantment enters, draw a card.\nScry 2.");

        var first = OracleCompiler.Compile(facts);
        var second = OracleCompiler.Compile(facts);

        Assert.Equal(CanonicalWriter.BytesOf(first), CanonicalWriter.BytesOf(second));
        Assert.Equal(first.Faces[0].TreeDigest, second.Faces[0].TreeDigest);
    }

    [Fact]
    public void DigestsUseTheirCallerTagsAndFollowTheirInputs()
    {
        var facts = Card("Serra Angel", "Creature — Angel", "Flying, vigilance", "Flying", "Vigilance");
        var card = OracleCompiler.Compile(facts);
        var face = card.Faces[0];

        Assert.Equal(CanonicalHash.Compute("oracle-text", "Flying, vigilance"), face.TextDigest);
        Assert.Equal(CanonicalHash.Compute("oracle-text", ""), OracleCompiler.TextDigest(null));
        Assert.Equal(CanonicalHash.OfRecord("oracle-tree", face), face.TreeDigest);
        Assert.NotEqual(face.TreeDigest, OracleCompiler.Compile(facts with { OracleText = "Flying,  vigilance" }).Faces[0].TreeDigest);

        var input = OracleCompilationInput.Of(facts);
        Assert.Equal(CanonicalHash.OfRecord("oracle-input", input), input.Digest);
        Assert.Equal(input.Digest, OracleCompilationInput.Of(facts).Digest);
        Assert.NotEqual(input.Digest, OracleCompilationInput.Of(facts with { Keywords = ["Flying"] }).Digest);
        Assert.NotEqual(input.Digest, OracleCompilationInput.Of(facts with { OracleText = "Flying" }).Digest);
        Assert.DoesNotContain("oracle-tree", CanonicalHash.ReservedTags);
    }

    /// <summary>Canonical encodings, since records holding immutable arrays compare those by reference.</summary>
    private static ImmutableArray<string> Encoded(IEnumerable<CapabilityEffect> effects) =>
        [.. effects.Select(static effect => Convert.ToHexString(CanonicalWriter.BytesOf(effect)))];

    private static GrammarRule TestProduction(string id, string template) =>
        new(id, true, OracleNodeKind.Keyword, [OracleGrammar.Template(template)], OracleLoweringKind.KeywordAbilities, [OracleGrammar.BasicCombatKeywords]);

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
