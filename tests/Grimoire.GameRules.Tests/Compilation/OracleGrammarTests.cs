using System.Collections.Immutable;
using System.Text.Json;
using Grimoire.GameRules.Canonical;
using Grimoire.GameRules.Compilation;
using Grimoire.GameRules.Tests.Architecture;

namespace Grimoire.GameRules.Tests.Compilation;

public sealed class OracleGrammarTests
{
    private static Grammar Starter => OracleGrammar.Starter;

    [Fact]
    public void EveryCapabilityTheGrammarNamesIsInTheCommittedTaxonomy()
    {
        using var taxonomy = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(RepositoryPaths.Root, "scripts", "rules-coverage", "data", "capability-taxonomy.json")));
        var known = new SortedSet<string>(
            taxonomy.RootElement.GetProperty("capabilities").EnumerateArray().Select(static capability => capability.GetProperty("id").GetString()!),
            StringComparer.Ordinal);

        var named = new SortedSet<string>(
            Starter.Productions.Concat(Starter.CharacteristicRules).SelectMany(static rule => rule.Capabilities)
                .Concat(Starter.Keywords.SelectMany(static keyword => keyword.Capabilities))
                .Concat(Starter.Blockers.Select(static blocker => blocker.Capability).OfType<string>())
                .Append(OracleGrammar.ComputedAmounts),
            StringComparer.Ordinal);

        Assert.NotEmpty(named);
        Assert.Empty(named.Except(known));
    }

    [Fact]
    public void TheGrammarHasItsProductionsRulesAndADistinctKeywordTable()
    {
        Assert.Equal(
            [
                OracleGrammar.KeywordList,
                OracleGrammar.EnchantCreature,
                OracleGrammar.EnchantedCreatureModifier,
                OracleGrammar.SelfEntersDraw,
                OracleGrammar.ActivatedMana,
                OracleGrammar.ActivatedManaLandCount,
                OracleGrammar.ActivatedManaSelfDamage,
                OracleGrammar.ActivatedDraw,
                OracleGrammar.ActivatedScry,
                OracleGrammar.ActivatedSearchBasicLand,
                OracleGrammar.ActivatedFetch,
                OracleGrammar.ActivatedUntapArtifact,
                OracleGrammar.KeywordCycling,
                OracleGrammar.SelfEntersScry,
                OracleGrammar.SelfEntersExileGraveyard,
                OracleGrammar.EntersTapped,
                OracleGrammar.EntersTappedUnlessControlSubtype,
                OracleGrammar.EntersTappedUnlessBasicLands,
                OracleGrammar.EntersTappedUnlessOtherLands,
                OracleGrammar.EntersTappedUnlessOpponentsLands,
                OracleGrammar.EntersPayLifeOrTapped,
                OracleGrammar.EntersRevealOrTapped,
                OracleGrammar.NoMaximumHandSize,
                OracleGrammar.CostReduction,
                OracleGrammar.UntapArtifactsEachUntap,
                OracleGrammar.DestroyTarget,
                OracleGrammar.ExileTarget,
                OracleGrammar.DestroyTargetLoseLife,
                OracleGrammar.ExileTargetLoseLife,
                OracleGrammar.ExileCreatureControllerGainsLife,
                OracleGrammar.CounterTargetSpell,
                OracleGrammar.DamageAnyTarget,
                OracleGrammar.SpellDraw,
                OracleGrammar.SpellDrawLoseLife,
                OracleGrammar.YouAndTargetOpponentDraw,
                OracleGrammar.TargetPlayerDrawsX,
                OracleGrammar.DestroyAllCreatures,
                OracleGrammar.DestroyAllCreaturesGainLife,
                OracleGrammar.DestroyUnenchantedCreatures,
                OracleGrammar.DamageEachCreatureByCount,
                OracleGrammar.SearchLandSubtype,
            ],
            Starter.Productions.Select(static rule => rule.Id));
        Assert.All(Starter.Productions, static rule => Assert.True(rule.IsProduction));
        Assert.Equal(
            [OracleGrammar.CreatureStats, OracleGrammar.BasicLandMana, OracleGrammar.PermanentCard, OracleGrammar.LandCard, OracleGrammar.LandTypeMana, OracleGrammar.SpellCard, OracleGrammar.LegendaryPermanent],
            Starter.CharacteristicRules.Select(static rule => rule.Id));
        Assert.All(Starter.CharacteristicRules, static rule => Assert.False(rule.IsProduction));
        Assert.Equal(Starter.Keywords.Length, Starter.Keywords.Select(static keyword => keyword.Name).Distinct(StringComparer.Ordinal).Count());
        Assert.All(Starter.Keywords, static keyword => Assert.Equal(keyword.Name.ToLowerInvariant(), keyword.Name));
        Assert.Equal(
            ["defender", "flying", "reach", "vigilance"],
            Starter.Keywords.Where(static keyword => keyword.Lowering == OracleKeywordLowering.KeywordAbility).Select(static keyword => keyword.Name).Order(StringComparer.Ordinal));
        Assert.Equal(
            [("indestructible", OracleKeywordLowering.IndestructibleEffect), ("partner", OracleKeywordLowering.NoRecords)],
            Starter.Keywords.Where(static keyword => keyword.Lowerable && keyword.Lowering != OracleKeywordLowering.KeywordAbility).Select(static keyword => (keyword.Name, keyword.Lowering)));
        Assert.All(Starter.Keywords.Where(static keyword => keyword.Name != "partner"), static keyword => Assert.NotEmpty(keyword.Capabilities));
        Assert.Empty(Starter.Keywords.Single(static keyword => keyword.Name == "partner").Capabilities);
        Assert.Equal(
            [(OracleGrammar.EnchantCreature, "Enchant"), (OracleGrammar.ActivatedScry, "Scry"), (OracleGrammar.KeywordCycling, "Cycling"), (OracleGrammar.SelfEntersScry, "Scry")],
            Starter.Productions.SelectMany(static rule => rule.KeywordFacts.Select(fact => (rule.Id, fact))));
        Assert.Null(Starter.Blockers.Single(static blocker => blocker.Detail == OracleGrammar.LegendaryDetail).Capability);
        var legendary = Starter.Rule(OracleGrammar.LegendaryPermanent)!;
        Assert.Equal([OracleGrammar.LegendRule], legendary.Capabilities);
        Assert.Equal(("legendary_permanent", OracleNodeKind.Characteristic), (OracleGrammar.NameOf(legendary.Lowering), legendary.NodeKind));
        Assert.Contains(Starter.Blockers, static blocker => blocker.Detail == OracleGrammar.CardShapeDetail && blocker.Capability is null);
        Assert.Equal("oracle-parser-2", OracleGrammar.ParserVersion);
    }

    [Fact]
    public void TemplatesParseLiteralsInPrintedCaseAndTypedSlots()
    {
        Assert.Equal(
            [
                new TemplateElement(OracleTokenClass.Symbol, "{T}", null),
                new TemplateElement(OracleTokenClass.Punctuation, ":", null),
                new TemplateElement(OracleTokenClass.Word, "Add", null),
                new TemplateElement(null, null, OracleSlotKind.ManaSymbol),
                new TemplateElement(OracleTokenClass.Punctuation, ".", null),
            ],
            OracleGrammar.Template("{T} : Add {mana_symbol} ."));
        Assert.Equal(new TemplateElement(OracleTokenClass.Number, "2", null), Assert.Single(OracleGrammar.Template("2")));
        Assert.Throws<ArgumentException>(() => OracleGrammar.Template("enchanted creature has {keywrd} ."));
        Assert.Throws<ArgumentException>(() => OracleGrammar.Template("gets +1/+1"));
        Assert.Throws<ArgumentException>(() => OracleGrammar.Template("{T}{T} : draw"));
    }

    [Fact]
    public void TheGrammarDigestIsStableAndChangesWithAnyRuleOrKeyword()
    {
        var digest = Starter.Digest;
        var modifier = Starter.Productions[2];

        Assert.Equal(CanonicalHash.OfRecord("oracle-grammar", Starter), digest);
        Assert.Equal(digest, (Starter with { }).Digest);
        Assert.NotEqual(digest, (Starter with { Productions = Starter.Productions.Reverse().ToImmutableArray() }).Digest);
        Assert.NotEqual(digest, (Starter with { Productions = Starter.Productions.SetItem(2, modifier with { Variants = modifier.Variants.RemoveAt(2) }) }).Digest);
        Assert.NotEqual(digest, (Starter with { CharacteristicRules = Starter.CharacteristicRules.RemoveAt(0) }).Digest);
        Assert.NotEqual(digest, (Starter with { Keywords = Starter.Keywords.SetItem(4, Starter.Keywords[4] with { Lowering = OracleKeywordLowering.KeywordAbility }) }).Digest);
        Assert.NotEqual(digest, (Starter with { Keywords = Starter.Keywords.SetItem(4, Starter.Keywords[4] with { Capabilities = ["cap.haste"] }) }).Digest);
        Assert.NotEqual(digest, (Starter with { Productions = Starter.Productions.SetItem(2, modifier with { Capabilities = [] }) }).Digest);
        Assert.NotEqual(digest, (Starter with { Productions = Starter.Productions.SetItem(2, modifier with { KeywordFacts = ["Scry"] }) }).Digest);
        Assert.NotEqual(digest, (Starter with { Productions = Starter.Productions.SetItem(2, modifier with { Lowering = OracleLoweringKind.EnchantCreature }) }).Digest);
        Assert.NotEqual(digest, (Starter with { Productions = Starter.Productions.SetItem(2, modifier with { NodeKind = OracleNodeKind.Keyword }) }).Digest);
        Assert.NotEqual(digest, (Starter with { Productions = Starter.Productions.SetItem(2, modifier with { IsProduction = false }) }).Digest);
        Assert.NotEqual(digest, (Starter with { Productions = Starter.Productions.SetItem(2, modifier with { Id = "static.other" }) }).Digest);
        Assert.NotEqual(digest, (Starter with { Blockers = Starter.Blockers.RemoveAt(0) }).Digest);
        Assert.NotEqual(digest, (Starter with { Blockers = Starter.Blockers.SetItem(0, Starter.Blockers[0] with { Capability = "cap.equipment" }) }).Digest);
        Assert.DoesNotContain("oracle-grammar", CanonicalHash.ReservedTags);
    }
}
