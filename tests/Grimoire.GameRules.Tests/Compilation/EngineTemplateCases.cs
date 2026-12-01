using System.Collections.Immutable;
using Grimoire.GameRules.Capabilities;
using Grimoire.GameRules.Compilation;
using Grimoire.GameRules.Engine;
using Grimoire.GameRules.Snapshots;
using Grimoire.GameRules.Tests.Engine.Mana;
using Grimoire.GameRules.Tests.Support;
using static Grimoire.GameRules.Tests.Engine.Resolution.ResolutionTestGames;
using static Grimoire.GameRules.Tests.Engine.Turn.TurnTestGames;

namespace Grimoire.GameRules.Tests.Compilation;

/// <summary>One engine template case: its name (the test method that runs it), the productions and rules it covers, and its body.</summary>
internal sealed record EngineTemplateCase(string Name, ImmutableArray<string> Templates, Action Run);

/// <summary>
/// The engine template cases of design Decision 10. Each compiles synthetic card facts under the
/// starter grammar, puts the lowered records in a typed game state, applies engine actions, and
/// asserts the rule's effect. <see cref="EngineTemplateCaseTests"/> runs each as a rule-indexed test,
/// and the support-manifest builder runs the same bodies, so tiers come from the cases the tests run.
/// </summary>
internal static class EngineTemplateCases
{
    public static ImmutableArray<EngineTemplateCase> All { get; } =
    [
        new(nameof(CompiledCombatKeywordsGovernAttacksAndBlocks), [OracleGrammar.KeywordList], CompiledCombatKeywordsGovernAttacksAndBlocks),
        new(nameof(ACompiledAuraEntersAttachedAndModifiesItsCreature), [OracleGrammar.EnchantCreature, OracleGrammar.EnchantedCreatureModifier], ACompiledAuraEntersAttachedAndModifiesItsCreature),
        new(nameof(ACompiledEnterTriggerDrawsWhenThePermanentEnters), [OracleGrammar.SelfEntersDraw], ACompiledEnterTriggerDrawsWhenThePermanentEnters),
        new(nameof(CompiledCreatureStatsHoldOnTheBattlefield), [OracleGrammar.CreatureStats], CompiledCreatureStatsHoldOnTheBattlefield),
        new(nameof(ACompiledBasicLandTapsForItsColor), [OracleGrammar.BasicLandMana], ACompiledBasicLandTapsForItsColor),
        new(nameof(ACompiledTextlessPermanentResolvesOntoTheBattlefield), [OracleGrammar.PermanentCard], ACompiledTextlessPermanentResolvesOntoTheBattlefield),
        new(nameof(ACompiledIndestructibleCreatureSurvivesLethalDamage), [OracleGrammar.KeywordList], ACompiledIndestructibleCreatureSurvivesLethalDamage),
        new(nameof(ACompiledPartnerLineLowersToNoRecords), [OracleGrammar.KeywordList], ACompiledPartnerLineLowersToNoRecords),
        new(nameof(ACompiledLandIsPlayedAsTheTurnsLandPlay), [OracleGrammar.LandCard], ACompiledLandIsPlayedAsTheTurnsLandPlay),
    ];

    /// <summary>
    /// The productions and characteristic rules of <paramref name="grammar"/> that lack a passing
    /// golden or a passing engine template case: no case names it, or a case naming it throws.
    /// </summary>
    public static ImmutableArray<string> UntestedTemplates(Grammar grammar, Func<string, bool> goldensPass) => UntestedTemplates(grammar, goldensPass, All);

    /// <summary><see cref="UntestedTemplates(Grammar, Func{string, bool})"/> over the given cases.</summary>
    public static ImmutableArray<string> UntestedTemplates(Grammar grammar, Func<string, bool> goldensPass, ImmutableArray<EngineTemplateCase> cases)
    {
        var failed = cases.Where(static testCase => !Passes(testCase)).SelectMany(static testCase => testCase.Templates).ToHashSet(StringComparer.Ordinal);
        var cased = cases.SelectMany(static testCase => testCase.Templates).ToHashSet(StringComparer.Ordinal);
        return
        [
            .. grammar.Productions.Concat(grammar.CharacteristicRules)
                .Select(static rule => rule.Id)
                .Where(id => !cased.Contains(id) || failed.Contains(id) || !goldensPass(id))
                .Order(StringComparer.Ordinal),
        ];
    }

    /// <summary>Whether a case runs without throwing; any exception, an assertion or otherwise, fails it.</summary>
    public static bool Passes(EngineTemplateCase testCase)
    {
        ArgumentNullException.ThrowIfNull(testCase);
        try
        {
            testCase.Run();
            return true;
        }
#pragma warning disable CA1031 // A case that throws for any reason leaves its templates untested.
        catch (Exception)
#pragma warning restore CA1031
        {
            return false;
        }
    }

    /// <summary>A flyer is blocked only by flying or reach, a defender cannot attack, and a vigilant attacker stays untapped.</summary>
    public static void CompiledCombatKeywordsGovernAttacksAndBlocks()
    {
        var skyguard = Compiled("Test Skyguard", "Creature — Bird Soldier", "{2}{W}", "Flying\nVigilance", "2", "2", "Flying", "Vigilance");
        var wall = Compiled("Test Wall", "Creature — Plant Wall", "{1}{G}", "Defender\nReach", "0", "4", "Defender", "Reach");
        var bear = Compiled("Test Bear", "Creature — Bear", "{1}{G}", "", "2", "2");
        var game = TestGames.CompleteSetup(TestGames.New(
            "engine-template:combat-keywords",
            [
                Seat("p1", battlefield: [TestCards.Card(skyguard.OracleCardId), TestCards.Card(wall.OracleCardId)]),
                Seat("p2", battlefield: [TestCards.Card(bear.OracleCardId), TestCards.Card(wall.OracleCardId)]),
                Seat("p3"),
                Seat("p4"),
            ],
            TestCards.Bundle(skyguard, wall, bear)));
        game = AssertSuccess(game.BeginCombat());

        AssertFails(RulesErrorCodes.DefenderCannotAttack, game.DeclareAttackers("p1", Attacks(("p1:battlefield:1", "p2"))));
        game = AssertSuccess(game.DeclareAttackers("p1", Attacks(("p1:battlefield:0", "p2"))));

        Assert.False(Battlefield(game, "p1", "p1:battlefield:0").Tapped);
        AssertFails(RulesErrorCodes.BlockerLacksFlyingOrReach, game.DeclareBlockers("p2", Blocks(("p2:battlefield:0", "p1:battlefield:0"))));
        AssertSuccess(game.DeclareBlockers("p2", Blocks(("p2:battlefield:1", "p1:battlefield:0"))));
    }

    /// <summary>An Aura cast at a creature enters attached to it and changes its power, toughness, and keywords.</summary>
    public static void ACompiledAuraEntersAttachedAndModifiesItsCreature()
    {
        var aura = Compiled("Test Blessing", "Enchantment — Aura", "{W}", "Enchant creature\nEnchanted creature gets +1/+2 and has flying.", null, null, "Enchant");
        var run = PassedScenario(aura, static game => TestGames.WithZone(game, "p2", Zone.Battlefield, TestCards.Card("decoy", "Decoy", TestCards.Creature(2, 2))));

        var decoy = Assert.Single(run.Final!.Players["p2"].Zones.Battlefield);
        Assert.Equal((2L, 2L, 0), (run.Final.CurrentPower(decoy), run.Final.CurrentToughness(decoy), run.Final.CurrentKeywords(decoy).Length));
        var battlefield = run.Final.Players["p1"].Zones.Battlefield;
        var host = Assert.Single(battlefield, static card => card.CardId == "generated-scenario-host");
        var attached = Assert.Single(battlefield, card => card.CardId == aura.OracleCardId);
        Assert.Equal(host.Id, attached.AttachedToId);
        Assert.Equal((3L, 4L), (run.Final.CurrentPower(host), run.Final.CurrentToughness(host)));
        Assert.Equal(["flying"], run.Final.CurrentKeywords(host));
        Assert.Single(Applied(run.Final, "attachment"));
    }

    /// <summary>The trigger goes on the stack when the permanent enters, and its controller draws when it resolves.</summary>
    public static void ACompiledEnterTriggerDrawsWhenThePermanentEnters()
    {
        var visionary = Compiled("Test Visionary", "Creature — Elf Shaman", "{1}{G}", "When this creature enters, draw a card.", "1", "1");
        var run = PassedScenario(visionary);

        var zones = run.Final!.Players["p1"].Zones;
        Assert.Single(Events(run.Final, GameEventTypes.TriggeredAbilityPutOnStack));
        Assert.Equal(["generated-scenario-vanilla"], CardIds(zones.Hand));
        Assert.Equal(9, zones.Library.Length);
        Assert.Contains(zones.Battlefield, card => card.CardId == visionary.OracleCardId);
    }

    /// <summary>A creature spell paid for from the pool resolves with its printed power and toughness.</summary>
    public static void CompiledCreatureStatsHoldOnTheBattlefield()
    {
        var bear = Compiled("Test Grizzly", "Creature — Bear", "{1}{G}", "", "3", "2");
        var run = PassedScenario(bear);

        var resolved = Assert.Single(run.Final!.Players["p1"].Zones.Battlefield, card => card.CardId == bear.OracleCardId);
        Assert.Equal((3L, 2L), (run.Final.CurrentPower(resolved), run.Final.CurrentToughness(resolved)));
        Assert.Equal(Pool(), run.Final!.ManaPoolOf("p1"));
    }

    /// <summary>A basic land is played and its mana ability adds its one color without using the stack.</summary>
    public static void ACompiledBasicLandTapsForItsColor()
    {
        foreach (var (name, text, color) in ImmutableArray.Create(("Wastes", "{T}: Add {C}.", "C"), ("Forest", "({T}: Add {G}.)", "G")))
        {
            var land = Compiled(name, "Basic Land" + (name == "Forest" ? " — Forest" : ""), "", text, null, null);
            var run = PassedScenario(land);
            var played = Assert.Single(run.Final!.Players["p1"].Zones.Battlefield, card => card.CardId == land.OracleCardId);

            var tapped = AssertSuccess(GeneratedScenario.ApplyPublished(run.Final, "p1", "activate_mana:" + played.Id + ":0"));

            Assert.Empty(tapped.Stack);
            Assert.True(Battlefield(tapped, "p1", played.Id).Tapped);
            Assert.Equal(color == "C" ? Pool() with { Colorless = 1 } : Pool() with { Green = 1 }, tapped.ManaPoolOf("p1"));
        }
    }

    /// <summary>A permanent spell with no text resolves onto the battlefield once its cost is paid.</summary>
    public static void ACompiledTextlessPermanentResolvesOntoTheBattlefield()
    {
        var ornament = Compiled("Test Ornament", "Artifact", "{2}", "", null, null);
        var run = PassedScenario(ornament);

        Assert.Empty(run.Final!.Stack);
        Assert.Contains(run.Final.Players["p1"].Zones.Battlefield, card => card.CardId == ornament.OracleCardId);
        Assert.Single(Events(run.Final, GameEventTypes.StackItemResolved));
    }

    /// <summary>An indestructible creature keeps lethal damage without being destroyed, and its line adds no keyword ability.</summary>
    public static void ACompiledIndestructibleCreatureSurvivesLethalDamage()
    {
        var golem = Compiled("Test Golem", "Artifact Creature — Golem", "{3}", "Indestructible", "2", "2", "Indestructible");
        Assert.Empty(golem.Abilities);
        Assert.Single(golem.Effects.OfType<IndestructibleEffect>());
        var run = PassedScenario(golem);

        var damaged = EditZone(run.Final!, "p1", Zone.Battlefield, card => card.CardId == golem.OracleCardId ? card with { Damage = 3 } : card)
            .DestroyLethallyDamagedCreatures();

        var survivor = Assert.Single(damaged.Players["p1"].Zones.Battlefield, card => card.CardId == golem.OracleCardId);
        Assert.True(survivor.Characteristics.IsIndestructible);
        Assert.Equal(3, survivor.Damage);
        Assert.DoesNotContain(damaged.Players["p1"].Zones.Graveyard, card => card.CardId == golem.OracleCardId);
    }

    /// <summary>A Partner line lowers to no records: the creature resolves with its printed stats and no keyword.</summary>
    public static void ACompiledPartnerLineLowersToNoRecords()
    {
        var scout = Compiled("Test Scout", "Creature — Human Scout", "{1}{W}", "Partner", "2", "1", "Partner");
        Assert.Empty(scout.Abilities);
        Assert.IsType<CreatureCharacteristicsEffect>(Assert.Single(scout.Effects));
        var run = PassedScenario(scout);

        var resolved = Assert.Single(run.Final!.Players["p1"].Zones.Battlefield, card => card.CardId == scout.OracleCardId);
        Assert.Empty(run.Final.CurrentKeywords(resolved));
        Assert.Equal((2L, 1L), (run.Final.CurrentPower(resolved), run.Final.CurrentToughness(resolved)));
    }

    /// <summary>A nonbasic land is played from hand as the turn's one land play, without the stack.</summary>
    public static void ACompiledLandIsPlayedAsTheTurnsLandPlay()
    {
        var ruins = Compiled("Test Ruins", "Land", "", "", null, null);
        var run = PassedScenario(ruins);

        var final = run.Final!;
        Assert.Contains(final.Players["p1"].Zones.Battlefield, card => card.CardId == ruins.OracleCardId);
        Assert.Empty(final.Stack);
        Assert.Empty(Events(final, GameEventTypes.StackItemResolved));
        Assert.Equal(1, final.LandPlays["p1"]);
        var another = ManaTestGames.Place(final, final.SnapshotBundle, "p1", Zone.Hand, TestCards.Card(ruins.OracleCardId));
        Assert.DoesNotContain("play_land:p1:hand:0", LegalActionIds(another, "p1"));
        Assert.Contains("play_land:p1:hand:0", LegalActionIds(another with { LandPlays = another.LandPlays.Remove("p1") }, "p1"));
    }

    /// <summary>Compiles synthetic card facts under the starter grammar and returns the Complete card's capability.</summary>
    public static CardCapability Compiled(string name, string typeLine, string manaCost, string text, string? power, string? toughness, params ImmutableArray<string> keywords)
    {
        var card = OracleCompiler.Compile(new CatalogCardFacts
        {
            OracleCardId = "engine-template-" + ManaSlug(name),
            Name = name,
            Layout = "normal",
            PayloadTypeLine = typeLine,
            PayloadManaCost = manaCost,
            OracleText = text,
            Power = power,
            Toughness = toughness,
            Keywords = keywords,
        });
        Assert.True(card.Outcome == CompilationOutcome.Complete, name + ": " + string.Join(", ", card.Reasons.Select(static reason => reason.Code)));
        return card.Capability!;
    }

    private static GeneratedScenario.Run PassedScenario(CardCapability capability, Func<GameState, GameState>? arrange = null)
    {
        var run = GeneratedScenario.RunOnce(capability, arrange);
        Assert.True(run.Result == GeneratedScenarioResult.Passed, capability.Name + ": " + run.Result + " " + run.Detail);
        return run;
    }

    private static ManaPool Pool() => new();

    private static string ManaSlug(string name) => new([.. name.ToLowerInvariant().Select(static c => char.IsLetterOrDigit(c) ? c : '-')]);
}
