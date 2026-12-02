using System.Collections.Immutable;
using Grimoire.GameRules.Canonical;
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
        new(nameof(ACompiledLegendaryPermanentKeepsOneOfTwoCopies), [OracleGrammar.LegendaryPermanent], ACompiledLegendaryPermanentKeepsOneOfTwoCopies),
        new(
            nameof(CompiledManaAbilitiesAddTheirManaWithoutTheStack),
            [OracleGrammar.ActivatedMana, OracleGrammar.ActivatedManaLandCount, OracleGrammar.ActivatedManaSelfDamage],
            CompiledManaAbilitiesAddTheirManaWithoutTheStack),
        new(nameof(ACompiledTypedLandTapsForEachOfItsTypes), [OracleGrammar.LandTypeMana], ACompiledTypedLandTapsForEachOfItsTypes),
        new(
            nameof(CompiledActivatedAbilitiesResolveFromTheStack),
            [OracleGrammar.ActivatedDraw, OracleGrammar.ActivatedScry, OracleGrammar.ActivatedUntapArtifact, OracleGrammar.KeywordCycling],
            CompiledActivatedAbilitiesResolveFromTheStack),
        new(
            nameof(CompiledLibrarySearchesPutALandOntoTheBattlefield),
            [OracleGrammar.ActivatedSearchBasicLand, OracleGrammar.ActivatedFetch],
            CompiledLibrarySearchesPutALandOntoTheBattlefield),
        new(
            nameof(CompiledEnterTriggersScryAndExileAGraveyard),
            [OracleGrammar.SelfEntersScry, OracleGrammar.SelfEntersExileGraveyard],
            CompiledEnterTriggersScryAndExileAGraveyard),
        new(
            nameof(CompiledLandsEnterTappedUnlessTheirConditionHolds),
            [
                OracleGrammar.EntersTapped,
                OracleGrammar.EntersTappedUnlessControlSubtype,
                OracleGrammar.EntersTappedUnlessBasicLands,
                OracleGrammar.EntersTappedUnlessOtherLands,
                OracleGrammar.EntersTappedUnlessOpponentsLands,
                OracleGrammar.EntersPayLifeOrTapped,
                OracleGrammar.EntersRevealOrTapped,
            ],
            CompiledLandsEnterTappedUnlessTheirConditionHolds),
        new(nameof(CompiledCostReductionsLowerArtifactAndAuraSpells), [OracleGrammar.CostReduction], CompiledCostReductionsLowerArtifactAndAuraSpells),
        new(nameof(ACompiledStaticUntapUntapsArtifactsDuringAnotherPlayersUntapStep), [OracleGrammar.UntapArtifactsEachUntap], ACompiledStaticUntapUntapsArtifactsDuringAnotherPlayersUntapStep),
        new(nameof(ACompiledNoMaximumHandSizeRecordChangesNoBehavior), [OracleGrammar.NoMaximumHandSize], ACompiledNoMaximumHandSizeRecordChangesNoBehavior),
        new(nameof(ACompiledInstantAndSorceryResolveIntoTheGraveyard), [OracleGrammar.SpellCard], ACompiledInstantAndSorceryResolveIntoTheGraveyard),
        new(
            nameof(CompiledTargetedRemovalDestroysOrExilesItsTarget),
            [
                OracleGrammar.DestroyTarget,
                OracleGrammar.ExileTarget,
                OracleGrammar.DestroyTargetLoseLife,
                OracleGrammar.ExileTargetLoseLife,
                OracleGrammar.ExileCreatureControllerGainsLife,
            ],
            CompiledTargetedRemovalDestroysOrExilesItsTarget),
        new(nameof(ACompiledCounterspellCountersAnotherSeatsSpell), [OracleGrammar.CounterTargetSpell], ACompiledCounterspellCountersAnotherSeatsSpell),
        new(nameof(ACompiledBurnSpellDealsDamageToAPlayerOrACreature), [OracleGrammar.DamageAnyTarget], ACompiledBurnSpellDealsDamageToAPlayerOrACreature),
        new(
            nameof(CompiledDrawSpellsDrawForTheirPlayers),
            [OracleGrammar.SpellDraw, OracleGrammar.SpellDrawLoseLife, OracleGrammar.YouAndTargetOpponentDraw, OracleGrammar.TargetPlayerDrawsX],
            CompiledDrawSpellsDrawForTheirPlayers),
        new(
            nameof(CompiledSweepersDestroyOrDamageEveryCreature),
            [OracleGrammar.DestroyAllCreatures, OracleGrammar.DestroyAllCreaturesGainLife, OracleGrammar.DestroyUnenchantedCreatures, OracleGrammar.DamageEachCreatureByCount],
            CompiledSweepersDestroyOrDamageEveryCreature),
        new(nameof(ACompiledForestSearchPutsAForestOntoTheBattlefield), [OracleGrammar.SearchLandSubtype], ACompiledForestSearchPutsAForestOntoTheBattlefield),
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

    /// <summary>
    /// A legendary creature resolves alone, and a player who controls two copies keeps one through
    /// its published action while the other goes to its owner's graveyard.
    /// </summary>
    public static void ACompiledLegendaryPermanentKeepsOneOfTwoCopies()
    {
        var hound = Compiled("Test Hound", "Legendary Creature — Dog", "{W}", "", "2", "2");
        Assert.Equal(["Legendary"], hound.Supertypes);
        Assert.Contains(Assert.Single(PassedScenario(hound).Final!.Players["p1"].Zones.Battlefield, card => card.CardId == hound.OracleCardId).Characteristics.Supertypes, static supertype => supertype == "Legendary");

        var bundle = TestCards.Bundle(hound);
        var game = ManaTestGames.Place(ManaTestGames.MainPhase(bundle, "engine-template-legend-rule"), bundle, "p1", Zone.Battlefield, TestCards.Card(hound.OracleCardId), TestCards.Card(hound.OracleCardId));
        Assert.Equal(
            ["keep_legendary_permanent:p1:battlefield:0", "keep_legendary_permanent:p1:battlefield:1"],
            LegalActionIds(game, "p1"));
        Assert.Empty(LegalActionIds(game, "p2"));

        var kept = AssertSuccess(GeneratedScenario.ApplyPublished(game, "p1", "keep_legendary_permanent:p1:battlefield:1"));

        Assert.Equal("p1:battlefield:1", Assert.Single(kept.Players["p1"].Zones.Battlefield).Id);
        Assert.Equal("p1:battlefield:0", Assert.Single(kept.Players["p1"].Zones.Graveyard).Id);
        var moved = Assert.Single(Events(kept, GameEventTypes.ObjectZoneChanged), static gameEvent => gameEvent.ObjectId == "p1:battlefield:0");
        Assert.Equal((RulesValue)"legend_rule", moved.Details.Entries["reason"]);
        Assert.Contains("pass_priority", LegalActionIds(kept, "p1"));
    }

    /// <summary>
    /// Mana rocks, creatures, and lands add their mana through their published actions, without the
    /// stack: a fixed group, a choice, a filter land's hybrid expansion, commander and opponent-land
    /// choices, a land-count condition that withholds the action until it holds, a pain land's damage,
    /// and a life cost.
    /// </summary>
    public static void CompiledManaAbilitiesAddTheirManaWithoutTheStack()
    {
        var signet = Compiled("Test Signet", "Artifact", "{2}", "{1}, {T}: Add {W}{U}.", null, null);
        var elf = Compiled("Test Elf", "Creature — Elf Druid", "{G}", "{T}: Add {G}.", "1", "1");
        var bluffs = Compiled("Test Bluffs", "Land", "", "{T}: Add {C}.\n{U/R}, {T}: Add {U}{U}, {U}{R}, or {R}{R}.", null, null);
        var tower = Compiled("Test Tower", "Land", "", "{T}: Add one mana of any color in your commander's color identity.", null, null);
        var orchard = Compiled("Test Orchard", "Land", "", "{T}: Add one mana of any color that a land an opponent controls could produce.", null, null);
        var wastes = Compiled("Test Wastes", "Land", "", "{T}: Add {C}.\n{T}: Add {W} or {U}. This land deals 1 damage to you.", null, null);
        var temple = Compiled("Test False Temple", "Land", "", "{T}: Add {C}{C}. Activate only if you control five or more lands.", null, null);
        var canopy = Compiled("Test Canopy", "Land", "", "{T}, Pay 1 life: Add {G} or {W}.", null, null);

        Assert.Equal(7, bluffs.Abilities.Length);
        Assert.Equal(1, Assert.IsType<ManaAbility>(Assert.Single(canopy.Abilities)).Cost.Life);
        foreach (var card in ImmutableArray.Create(signet, elf, bluffs, tower, orchard, wastes, temple, canopy))
        {
            PassedScenario(card);
        }

        var run = PassedScenario(temple);
        var played = Assert.Single(run.Final!.Players["p1"].Zones.Battlefield, card => card.CardId == temple.OracleCardId);
        Assert.DoesNotContain("activate_mana:" + played.Id + ":0", LegalActionIds(run.Final, "p1"));
    }

    /// <summary>A nonbasic land with basic land types and no mana line taps for a color of each of its types.</summary>
    public static void ACompiledTypedLandTapsForEachOfItsTypes()
    {
        var dual = Compiled("Test Tundra", "Land — Plains Island", "", "", null, null);
        var run = PassedScenario(dual);
        var played = Assert.Single(run.Final!.Players["p1"].Zones.Battlefield, card => card.CardId == dual.OracleCardId);

        var action = Assert.Single(RulesEngine.LegalActions(run.Final, "p1", Viewer.Seat("p1")), action => action.Id == "activate_mana:" + played.Id + ":0");
        Assert.Equal(["white", "blue"], Assert.Single(action.Inputs).Options.Select(static option => option.Id));
    }

    /// <summary>
    /// Activated abilities are paid and resolve from the stack: a draw with a commander-colors life
    /// cost, a paid scry, an artifact untap, and cycling from hand, which discards the card to draw.
    /// </summary>
    public static void CompiledActivatedAbilitiesResolveFromTheStack()
    {
        var warRoom = Compiled("Test War Room", "Land", "", "{T}: Add {C}.\n{3}, {T}, Pay life equal to the number of colors in your commanders' color identity: Draw a card.", null, null);
        var campus = Compiled("Test Campus", "Land", "", "This land enters tapped.\n{T}: Add {G} or {U}.\n{4}, {T}: Scry 1.", null, null, "Scry");
        var key = Compiled("Test Key", "Artifact", "{1}", "{1}, {T}: Untap target artifact.", null, null);
        var thicket = Compiled("Test Thicket", "Land — Swamp Forest", "", "This land enters tapped.\nCycling {2}", null, null, "Cycling");

        Assert.Empty(thicket.Abilities.OfType<KeywordAbility>());
        Assert.Equal(Zone.Hand, Assert.Single(thicket.Abilities.OfType<ActivatedAbility>()).Zone);
        foreach (var card in ImmutableArray.Create(warRoom, campus, key, thicket))
        {
            PassedScenario(card);
        }
    }

    /// <summary>
    /// A sacrificed land or creature searches for a basic land or a land of a basic type and puts it
    /// onto the battlefield; Fabled Passage's land enters tapped, and untapped once it is the fourth land.
    /// </summary>
    public static void CompiledLibrarySearchesPutALandOntoTheBattlefield()
    {
        var passage = Compiled("Test Passage", "Land", "", "{T}, Sacrifice this land: Search your library for a basic land card, put it onto the battlefield tapped, then shuffle. Then if you control four or more lands, untap that land.", null, null);
        var strand = Compiled("Test Strand", "Land", "", "{T}, Pay 1 life, Sacrifice this land: Search your library for a Plains or Island card, put it onto the battlefield, then shuffle.", null, null);
        var elder = Compiled("Test Elder", "Creature — Snake Shaman", "{1}{G}", "Sacrifice this creature: Search your library for a basic land card, put that card onto the battlefield tapped, then shuffle.", "1", "1");

        Assert.Equal(new LandCountCondition(4), Assert.IsType<SearchLibraryToBattlefieldEffect>(Assert.Single(Assert.IsType<ActivatedAbility>(Assert.Single(passage.Abilities)).Effects)).UntapIf);
        foreach (var card in ImmutableArray.Create(passage, strand, elder))
        {
            PassedScenario(card);
        }

        // With three other lands, the searched land is the fourth, so the probe expects it untapped.
        PassedScenario(passage, static game => ManaTestGames.Place(game, game.SnapshotBundle, "p1", Zone.Battlefield, Enumerable.Repeat(TestCards.Card("generated-scenario-basic-w"), 3)));
    }

    /// <summary>A permanent's enter trigger scries, or exiles the graveyard of a published target player.</summary>
    public static void CompiledEnterTriggersScryAndExileAGraveyard()
    {
        var temple = Compiled("Test Temple", "Land", "", "This land enters tapped.\nWhen this land enters, scry 1.\n{T}: Add {W} or {U}.", null, null, "Scry");
        var bog = Compiled("Test Bog", "Land", "", "This land enters tapped.\nWhen this land enters, exile target player's graveyard.\n{T}: Add {B}.", null, null);

        Assert.Single(Applied(PassedScenario(temple).Final!, "scry"));
        var exiled = PassedScenario(bog).Final!;
        Assert.Single(Applied(exiled, "exile_graveyard"));
        Assert.Single(Events(exiled, GameEventTypes.TriggeredAbilityPutOnStack));
    }

    /// <summary>
    /// Lands enter tapped when played with their condition unmet: always, a check land, a basic-count
    /// land, a slow land, a Turbulent land, a shock land with no life paid, and a reveal land with no
    /// matching card. With a Plains already in play the check land enters untapped.
    /// </summary>
    public static void CompiledLandsEnterTappedUnlessTheirConditionHolds()
    {
        ImmutableArray<(string TypeLine, string Text)> lands =
        [
            ("Land", "This land enters tapped.\n{T}: Add {B}."),
            ("Land", "This land enters tapped unless you control a Plains or an Island.\n{T}: Add {W} or {U}."),
            ("Land — Plains Island", "This land enters tapped unless you control two or more basic lands."),
            ("Land", "This land enters tapped unless you control two or more other lands.\n{T}: Add {U} or {R}."),
            ("Land — Swamp Forest", "This land enters tapped unless your opponents control eight or more lands."),
            ("Land — Forest Island", "As this land enters, you may pay 2 life. If you don't, it enters tapped."),
            ("Land", "As this land enters, you may reveal a Forest or Island card from your hand. If you don't, this land enters tapped.\n{T}: Add {G} or {U}."),
        ];
        foreach (var (index, (typeLine, text)) in lands.Index())
        {
            var land = Compiled("Test Tapland " + index.ToString(System.Globalization.CultureInfo.InvariantCulture), typeLine, "", text, null, null);
            var played = Assert.Single(PassedScenario(land).Final!.Players["p1"].Zones.Battlefield, card => card.CardId == land.OracleCardId);
            Assert.True(played.Tapped, text);
        }

        var check = Compiled("Test Fortress", "Land", "", lands[1].Text, null, null);
        var met = GeneratedScenario.RunOnce(check, static game => ManaTestGames.Place(game, game.SnapshotBundle, "p1", Zone.Battlefield, TestCards.Card("generated-scenario-basic-w")));
        Assert.Equal((GeneratedScenarioResult.ProbeUnobserved, "enters tapped"), (met.Result, met.Detail));
        Assert.False(Assert.Single(met.Final!.Players["p1"].Zones.Battlefield, card => card.CardId == check.OracleCardId).Tapped);
    }

    /// <summary>A permanent that reduces artifact or Aura spells lets one costing {2} be cast with one mana.</summary>
    public static void CompiledCostReductionsLowerArtifactAndAuraSpells()
    {
        var sculptor = Compiled("Test Sculptor", "Artifact Creature — Vedalken Artificer", "{2}{U}", "Artifact spells you cast cost {1} less to cast.", "1", "2");
        var envoy = Compiled("Test Envoy", "Enchantment Creature — Griffin", "{1}{W}", "Flying\nAura spells you cast cost {1} less to cast.", "1", "3", "Flying");

        PassedScenario(sculptor);
        PassedScenario(envoy);
    }

    /// <summary>A permanent that untaps its controller's artifacts during each other player's untap step does so when the next player's turn begins.</summary>
    public static void ACompiledStaticUntapUntapsArtifactsDuringAnotherPlayersUntapStep()
    {
        var clock = Compiled("Test Clock", "Artifact", "{4}", "Untap all artifacts you control during each other player's untap step.", null, null);

        PassedScenario(clock);
    }

    /// <summary>
    /// The no-maximum-hand-size record is metadata only (design Decision 6): the same game run with
    /// the card and with the card minus the record, once with the card on the battlefield and once
    /// cast, keeps the record on the object and otherwise publishes the same legal actions, emits
    /// the same events, and reaches the same state at every step.
    /// </summary>
    public static void ACompiledNoMaximumHandSizeRecordChangesNoBehavior()
    {
        var vessel = Compiled("Test Vessel", "Artifact", "{2}", "You have no maximum hand size.\n{T}: Add {C}.", null, null);
        var stripped = vessel with { Effects = [.. vessel.Effects.Where(static effect => !MetadataOnlyRecords.Contains(effect))] };
        Assert.Single(vessel.Effects.OfType<NoMaximumHandSizeEffect>());

        foreach (var cast in ImmutableArray.Create(false, true))
        {
            var with = HandSizeGame(vessel, cast);
            var without = HandSizeGame(stripped, cast);
            for (var step = 0; step < 48; step++)
            {
                AssertSameBehavior(with, without);
                var actor = with.PriorityPlayerId ?? with.ActivePlayerId!;
                var next = HandSizeScript(with, actor, vessel.OracleCardId);
                if (next is null)
                {
                    break;
                }

                with = AssertSuccess(GeneratedScenario.ApplyPublished(with, actor, next));
                without = AssertSuccess(GeneratedScenario.ApplyPublished(without, actor, next));
            }

            AssertSameBehavior(with, without);
            var played = Assert.Single(with.Players["p1"].Zones.Battlefield, card => card.CardId == vessel.OracleCardId);
            Assert.True(played.Tapped);
            Assert.Single(played.Characteristics.Effects.OfType<NoMaximumHandSizeEffect>());
            Assert.NotEqual("p1", with.ActivePlayerId);
        }
    }

    /// <summary>
    /// A four-seat game in p1's precombat main phase with the card on the battlefield, or in hand
    /// with two colorless sources, and 10 vanilla cards in p1's library.
    /// </summary>
    private static GameState HandSizeGame(CardCapability card, bool cast)
    {
        var bundle = TestCards.Bundle(
        [
            card,
            TestCards.CreatureCapability("hand-size-vanilla", "Hand Size Vanilla", "{1}", 1, 1),
            TestCards.Supported("hand-size-source", "Hand Size Source", ["Land"], abilities: [new ManaAbility(new ManaAbilityCost(true, null, null), [new ManaProduction("C", 1, null, null)], null, [])]),
        ]);
        ImmutableArray<SeatCard> battlefield = cast ? [TestCards.Card("hand-size-source"), TestCards.Card("hand-size-source")] : [TestCards.Card(card.OracleCardId)];
        var game = AtStep(
            TestGames.CompleteSetup(TestGames.New("engine-template:hand-size", [Seat("p1", battlefield: battlefield), Seat("p2"), Seat("p3"), Seat("p4")], bundle)),
            TurnPhase.Main,
            TurnStep.PrecombatMain);
        game = ManaTestGames.Place(game, bundle, "p1", Zone.Library, Enumerable.Repeat(TestCards.Card("hand-size-vanilla"), 10));
        return cast ? ManaTestGames.Place(game, bundle, "p1", Zone.Hand, TestCards.Card(card.OracleCardId)) : game;
    }

    /// <summary>
    /// The next action of the shared script: cast the card once its sources' mana is in the pool,
    /// tap the card or a source for mana, then pass priority and take each step's own action (draw, empty attacks and blocks)
    /// through the next turns. Null when no scripted action is published.
    /// </summary>
    private static string? HandSizeScript(GameState game, string actor, string cardId)
    {
        var ids = RulesEngine.LegalActions(game, actor, Viewer.Seat(actor)).Select(static action => action.Id).ToImmutableArray();
        var card = Objects(game).FirstOrDefault(candidate => candidate.CardId == cardId && candidate.Zone == Zone.Battlefield && !candidate.Tapped);
        return ids.FirstOrDefault(static id => id.StartsWith("cast:", StringComparison.Ordinal))
            ?? (card is null ? null : ids.FirstOrDefault(id => id == "activate_mana:" + card.Id + ":0"))
            ?? ids.FirstOrDefault(static id => id.StartsWith("activate_mana:", StringComparison.Ordinal))
            ?? ImmutableArray.Create("pass_priority", "draw", "declare_attackers", "declare_blockers", "assign_combat_damage").FirstOrDefault(ids.Contains);
    }

    /// <summary>
    /// Design Decision 6's comparison: equal legal actions for every seat; events equal by type and
    /// details, without <c>game_started</c>'s <c>snapshot_digest</c>; and equal state encodings
    /// without <c>snapshotDigest</c>, the event count and chain, each object's
    /// <c>characteristics.hasNoMaximumHandSize</c>, and every metadata-only record in any
    /// <c>effects</c> list, which reaches each <c>capability</c> on objects and stack items.
    /// </summary>
    private static void AssertSameBehavior(GameState with, GameState without)
    {
        foreach (var seat in with.TurnOrder)
        {
            Assert.Equal(
                RulesEngine.LegalActions(without, seat, Viewer.Seat(seat)).Select(static action => TestGames.Canonical(action)),
                RulesEngine.LegalActions(with, seat, Viewer.Seat(seat)).Select(static action => TestGames.Canonical(action)));
        }

        Assert.Equal(without.Events.Select(EventShape), with.Events.Select(EventShape));
        Assert.Equal(ComparableState(without), ComparableState(with));
    }

    private static (string Type, global::Grimoire.GameRules.Canonical.RulesMap Details) EventShape(GameEvent gameEvent) =>
        (gameEvent.Type, gameEvent.Type == GameEventTypes.GameStarted
            ? global::Grimoire.GameRules.Canonical.RulesValue.Map(gameEvent.Details.Entries.Remove("snapshot_digest"))
            : gameEvent.Details);

    private static string ComparableState(GameState game)
    {
        var state = System.Text.Json.Nodes.JsonNode.Parse(TestGames.Canonical(game))!.AsObject();
        state.Remove("snapshotDigest");
        state.Remove("eventCount");
        state.Remove("eventChain");
        Strip(state);
        return state.ToJsonString();
    }

    /// <summary>Removes <c>hasNoMaximumHandSize</c> and every metadata-only record of an <c>effects</c> list, recursively.</summary>
    private static void Strip(System.Text.Json.Nodes.JsonNode? node)
    {
        switch (node)
        {
            case System.Text.Json.Nodes.JsonObject entries:
                entries.Remove("hasNoMaximumHandSize");
                if (entries["effects"] is System.Text.Json.Nodes.JsonArray effects)
                {
                    foreach (var metadata in effects.Where(static effect => effect is System.Text.Json.Nodes.JsonObject record && MetadataOnlyRecords.All.Contains((string?)record["type"] ?? "")).ToList())
                    {
                        effects.Remove(metadata);
                    }
                }

                foreach (var (_, value) in entries.ToList())
                {
                    Strip(value);
                }

                break;
            case System.Text.Json.Nodes.JsonArray items:
                foreach (var item in items.ToList())
                {
                    Strip(item);
                }

                break;
        }
    }

    private static IEnumerable<GameObject> Objects(GameState game) =>
        game.Players.Values.SelectMany(static player => player.Zones.Battlefield.Concat(player.Zones.Hand).Concat(player.Zones.Graveyard))
            .Concat(game.Stack.Select(static item => item.Card).OfType<GameObject>());

    /// <summary>
    /// An instant and a sorcery are cast through their published actions and resolve into their
    /// owner's graveyard; only the instant is offered while another seat's spell is on the stack.
    /// </summary>
    public static void ACompiledInstantAndSorceryResolveIntoTheGraveyard()
    {
        var insight = Compiled("Test Insight", "Instant", "{1}{U}", "Draw two cards.", null, null);
        var study = Compiled("Test Study", "Sorcery", "{2}{U}", "Draw two cards.", null, null);
        foreach (var spell in ImmutableArray.Create(insight, study))
        {
            var run = PassedScenario(spell);
            Assert.Empty(run.Final!.Stack);
            Assert.Contains(run.Final.Players["p1"].Zones.Graveyard, card => card.CardId == spell.OracleCardId);
            Assert.DoesNotContain(run.Final.Players["p1"].Zones.Battlefield, card => card.CardId == spell.OracleCardId);
            Assert.Single(Events(run.Final, GameEventTypes.StackItemResolved));
        }

        var game = TestGames.CompleteSetup(TestGames.New(
            "engine-template:spell-timing",
            [Seat("p1"), Seat("p2"), Seat("p3"), Seat("p4")],
            TestCards.Bundle(insight, study, TestCards.Supported("engine-template-other-spell", "Other Spell", ["Sorcery"], manaCost: "{0}"))));
        game = AtStep(game, TurnPhase.Main, TurnStep.PrecombatMain, "p2");
        game = ManaTestGames.Place(game, game.SnapshotBundle, "p1", Zone.Hand, TestCards.Card(insight.OracleCardId), TestCards.Card(study.OracleCardId));
        game = ManaTestGames.Place(game, game.SnapshotBundle, "p2", Zone.Hand, TestCards.Card("engine-template-other-spell"));
        game = AssertSuccess(GeneratedScenario.ApplyPublished(game, "p2", "cast:p2:hand:0"));
        while (game.PriorityPlayerId != "p1")
        {
            game = AssertSuccess(GeneratedScenario.ApplyPublished(game, game.PriorityPlayerId!, "pass_priority"));
        }

        game = game with { ManaPools = game.ManaPools.SetItem("p1", Pool() with { Blue = 3 }) };
        Assert.Contains("cast:p1:hand:0", LegalActionIds(game, "p1"));
        Assert.DoesNotContain("cast:p1:hand:1", LegalActionIds(game, "p1"));
    }

    /// <summary>
    /// Each targeted removal spell moves the first published opponent target to its owner's graveyard
    /// or exile, its controller loses the printed life, and an exiled creature's controller gains
    /// life equal to its power.
    /// </summary>
    public static void CompiledTargetedRemovalDestroysOrExilesItsTarget()
    {
        var murder = Compiled("Test Murder", "Instant", "{1}{B}{B}", "Destroy target creature.", null, null);
        var fracture = Compiled("Test Fracture", "Instant", "{W}{B}", "Destroy target artifact, enchantment, or planeswalker.", null, null);
        var grasp = Compiled("Test Grasp", "Instant", "{1}{B}", "Destroy target creature. You lose 2 life.", null, null);
        var unmaking = Compiled("Test Unmaking", "Instant", "{1}{W}{B}", "Exile target nonland permanent. You lose 3 life.", null, null);
        var plowshares = Compiled("Test Plowshares", "Instant", "{W}", "Exile target creature. Its controller gains life equal to its power.", null, null);

        Assert.Equal(new DestroyEffect("artifact_enchantment_or_planeswalker"), Assert.Single(fracture.Effects.OfType<DestroyEffect>()));
        var destroyed = PassedScenario(murder).Final!;
        Assert.Single(destroyed.Players["p2"].Zones.Graveyard, static card => card.CardId == "generated-scenario-vanilla");
        var shattered = PassedScenario(fracture).Final!;
        Assert.Single(shattered.Players["p2"].Zones.Graveyard, static card => card.CardId == "generated-scenario-artifact");
        Assert.Equal(38, PassedScenario(grasp).Final!.Players["p1"].Life);
        var exiled = PassedScenario(unmaking).Final!;
        Assert.Single(exiled.Players["p2"].Zones.Exile);
        Assert.Equal(37, exiled.Players["p1"].Life);
        var plowed = PassedScenario(plowshares).Final!;
        Assert.Single(plowed.Players["p2"].Zones.Exile, static card => card.CardId == "generated-scenario-vanilla");
        Assert.Equal(41, plowed.Players["p2"].Life);
    }

    /// <summary>Another seat's spell on the stack is countered: it goes to its owner's graveyard without resolving.</summary>
    public static void ACompiledCounterspellCountersAnotherSeatsSpell()
    {
        var counterspell = Compiled("Test Counterspell", "Instant", "{U}{U}", "Counter target spell.", null, null);
        var final = PassedScenario(counterspell).Final!;

        Assert.Empty(final.Stack);
        Assert.Single(final.Players["p2"].Zones.Graveyard, static card => card.CardId == "generated-scenario-sorcery");
        Assert.Single(Events(final, GameEventTypes.StackItemResolved));
    }

    /// <summary>A burn spell deals its damage to an opponent, or to a creature, which then dies to lethal damage.</summary>
    public static void ACompiledBurnSpellDealsDamageToAPlayerOrACreature()
    {
        var bolt = Compiled("Test Bolt", "Instant", "{R}", "Test Bolt deals 3 damage to any target.", null, null);
        var run = PassedScenario(bolt);
        var target = run.Context!.Target!;

        if (run.Final!.Players.ContainsKey(target))
        {
            Assert.Equal(37, run.Final.Players[target].Life);
        }
        else
        {
            Assert.Single(run.Final.Players["p2"].Zones.Graveyard, static card => card.CardId == "generated-scenario-vanilla");
        }

        var atCreature = AssertSuccess(GeneratedScenario.ApplyPublished(
            run.Context.BeforeCast!,
            "p1",
            "cast:p1:hand:0:target:" + run.Context.BeforeCast!.Players["p2"].Zones.Battlefield[0].Id));
        var resolved = ManaTestGames.PassRoundLegal(atCreature);
        Assert.Single(resolved.Players["p2"].Zones.Graveyard, static card => card.CardId == "generated-scenario-vanilla");
        Assert.Equal(40, resolved.Players["p2"].Life);
    }

    /// <summary>
    /// Draw spells draw for their players: the caster's fixed draw, with or without a life loss; the
    /// caster and an opponent each drawing; and a targeted player drawing X.
    /// </summary>
    public static void CompiledDrawSpellsDrawForTheirPlayers()
    {
        var divination = Compiled("Test Divination", "Sorcery", "{2}{U}", "Draw two cards.", null, null);
        var whisper = Compiled("Test Whisper", "Sorcery", "{1}{B}", "You draw two cards and lose 2 life.", null, null);
        var rendezvous = Compiled("Test Rendezvous", "Sorcery", "{1}{W}{U}", "You and target opponent each draw three cards.", null, null);
        var genius = Compiled("Test Genius", "Instant", "{X}{2}{U}", "Target player draws X cards.", null, null);

        Assert.Equal(2, PassedScenario(divination).Final!.Players["p1"].Zones.Hand.Length);
        var whispered = PassedScenario(whisper).Final!;
        Assert.Equal((2, 38L), (whispered.Players["p1"].Zones.Hand.Length, whispered.Players["p1"].Life));
        var met = PassedScenario(rendezvous);
        Assert.Equal((3, 3), (met.Final!.Players["p1"].Zones.Hand.Length, met.Final.Players[met.Context!.Target!].Zones.Hand.Length));
        var drawn = PassedScenario(genius);
        Assert.Equal(GeneratedScenario.XUnits, drawn.Final!.Players[drawn.Context!.Target!].Zones.Hand.Length);
    }

    /// <summary>
    /// Sweepers destroy every creature, gaining life per creature destroyed; spare an enchanted
    /// creature when they destroy only unenchanted ones; or deal each creature damage equal to the
    /// number of creatures, which kills the scenario's 1/1s.
    /// </summary>
    public static void CompiledSweepersDestroyOrDamageEveryCreature()
    {
        var verdict = Compiled("Test Verdict", "Sorcery", "{1}{W}{W}{U}", "Destroy all creatures.", null, null);
        var fumigate = Compiled("Test Fumigate", "Sorcery", "{3}{W}{W}", "Destroy all creatures. You gain 1 life for each creature destroyed this way.", null, null);
        var winds = Compiled("Test Winds", "Sorcery", "{3}{W}{W}", "Destroy all creatures that aren't enchanted. They can't be regenerated.", null, null);
        var reaction = Compiled("Test Reaction", "Sorcery", "{2}{R}", "Test Reaction deals X damage to each creature, where X is the number of creatures on the battlefield.", null, null);

        Assert.Empty(GeneratedScenario.Creatures(PassedScenario(verdict).Final!));
        Assert.Equal(42, PassedScenario(fumigate).Final!.Players["p1"].Life);
        // Seat 2 has a 1/1 and a host enchanted by the synthetic Aura.
        var spared = PassedScenario(winds, static game => EditZone(
            ManaTestGames.Place(game, game.SnapshotBundle, "p2", Zone.Battlefield, TestCards.Cards("generated-scenario-vanilla", "generated-scenario-host", "generated-scenario-aura")),
            "p2",
            Zone.Battlefield,
            static card => card.CardId == "generated-scenario-aura" ? card with { AttachedToId = "p2:battlefield:1" } : card));
        Assert.Equal(["generated-scenario-host"], GeneratedScenario.Creatures(spared.Final!).Select(static creature => creature.CardId));
        var damaged = PassedScenario(reaction).Final!;
        Assert.Empty(GeneratedScenario.Creatures(damaged));
        Assert.Equal(2, Events(damaged, GameEventTypes.DamageDealt).Length);
    }

    /// <summary>A Forest search puts the Forest found in the library onto the battlefield untapped and shuffles.</summary>
    public static void ACompiledForestSearchPutsAForestOntoTheBattlefield()
    {
        var lore = Compiled("Test Lore", "Sorcery", "{2}{G}", "Search your library for a Forest card, put that card onto the battlefield, then shuffle.", null, null);
        var visits = Compiled("Test Visits", "Sorcery", "{1}{G}", "Search your library for a Forest card, put it onto the battlefield, then shuffle.", null, null);

        Assert.Equal(new SearchSelector("land_subtype", ["Forest"]).LandSubtypes, Assert.Single(lore.Effects.OfType<SearchLibraryToBattlefieldEffect>()).Selector.LandSubtypes);
        foreach (var spell in ImmutableArray.Create(lore, visits))
        {
            var final = PassedScenario(spell).Final!;
            var forest = Assert.Single(final.Players["p1"].Zones.Battlefield, static card => card.CardId == "generated-scenario-basic-g" && !card.Tapped);
            Assert.Contains("Forest", forest.Characteristics.Subtypes);
            Assert.DoesNotContain(final.Players["p1"].Zones.Library, static card => card.CardId == "generated-scenario-basic-g");
        }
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
