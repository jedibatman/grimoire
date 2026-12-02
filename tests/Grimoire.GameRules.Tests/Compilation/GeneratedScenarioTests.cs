using Grimoire.GameRules.Capabilities;
using Grimoire.GameRules.Compilation;
using Grimoire.GameRules.Engine;
using Grimoire.GameRules.Snapshots;
using Grimoire.GameRules.Tests.Compilation.Seed;
using Grimoire.GameRules.Tests.Support;

namespace Grimoire.GameRules.Tests.Compilation;

/// <summary>The generated smoke scenario reaches each of its results.</summary>
public sealed class GeneratedScenarioTests
{
    private static CardCapability Bear => EngineTemplateCases.Compiled("Test Bear", "Creature — Bear", "{1}{G}", "", "2", "2");

    private static CardCapability Visionary => EngineTemplateCases.Compiled("Test Visionary", "Creature — Elf", "{1}{G}", "When this creature enters, draw a card.", "1", "1");

    [Theory]
    [InlineData("86e3c86c-d50e-4aa9-b080-f68b6afee87c")] // Alpine Grizzly
    [InlineData("db85ba13-f00d-4cdd-99e1-22a4d39c8837")] // Giant Strength
    [InlineData("c6a3a882-a127-4590-93d7-679ef4313efe")] // Elvish Visionary
    [InlineData("6eb74f6e-1c9d-4caf-a0d8-fa472d435346")] // Abbey Griffin
    [InlineData("b34bb2dc-c1af-4d77-b0b3-a0fb342a5fc6")] // Forest
    [InlineData("05d24b0c-904a-46b6-b42a-96a4d91a0dd4")] // Wastes
    [InlineData("b1804304-fac1-4b19-a48d-6ade9407972a")] // Dead Weight, whose host needs toughness 3 to survive
    public void SeedCardsOfEachTemplatePassTwice(string oracleId)
    {
        var compiled = OracleCompiler.Compile(CatalogSeedReader.CommittedCommanderLegalCards.Single(card => card.OracleCardId == oracleId));

        Assert.Equal(CompilationOutcome.Complete, compiled.Outcome);
        Assert.Equal(GeneratedScenarioResult.Passed, GeneratedScenario.Evaluate(compiled.Capability!));
    }

    [Theory]
    [InlineData("{G/W}")]
    [InlineData("{S}{G}")]
    [InlineData("{G/P}")]
    public void ACostTheHarnessCannotPayIsCostUnpayable(string manaCost)
    {
        var card = EngineTemplateCases.Compiled("Test Odd Cost", "Creature — Bear", manaCost, "", "2", "2");

        Assert.Equal(GeneratedScenarioResult.CostUnpayable, GeneratedScenario.Evaluate(card));
    }

    [Fact]
    public void AnXCostIsPaidWithTheLargestPublishedX()
    {
        var hydra = GeneratedScenario.RunOnce(EngineTemplateCases.Compiled("Test Hydra", "Creature — Hydra", "{X}{G}", "", "2", "2"));
        var genius = PassedRun(EngineTemplateCases.Compiled("Test Genius", "Instant", "{X}{U}", "Target player draws X cards.", null, null));

        Assert.Equal(GeneratedScenarioResult.Passed, hydra.Result);
        Assert.Equal(GeneratedScenario.XUnits, genius.Run.Context!.XValue);
        Assert.Equal(GeneratedScenario.XUnits, genius.Run.Final!.Players["p2"].Zones.Hand.Length);
    }

    [Fact]
    public void EachSpellProbeFailsWhenItsEffectIsMissing()
    {
        var murder = PassedRun(EngineTemplateCases.Compiled("Test Murder", "Instant", "{1}{B}{B}", "Destroy target creature. You lose 2 life.", null, null));
        var plowshares = PassedRun(EngineTemplateCases.Compiled("Test Plowshares", "Instant", "{W}", "Exile target creature. Its controller gains life equal to its power.", null, null));
        var counter = PassedRun(EngineTemplateCases.Compiled("Test Counter", "Instant", "{U}{U}", "Counter target spell.", null, null));
        var bolt = PassedRun(EngineTemplateCases.Compiled("Test Bolt", "Instant", "{R}", "Test Bolt deals 3 damage to any target.", null, null));
        var genius = PassedRun(EngineTemplateCases.Compiled("Test Genius", "Instant", "{X}{U}", "Target player draws X cards.", null, null));
        var wrath = PassedRun(EngineTemplateCases.Compiled("Test Wrath", "Sorcery", "{2}{W}{W}", "Destroy all creatures. You gain 1 life for each creature destroyed this way.", null, null));
        var exile = PassedRun(EngineTemplateCases.Compiled("Test Exile", "Instant", "{1}{W}", "Exile target creature.", null, null));
        var reaction = PassedRun(EngineTemplateCases.Compiled("Test Reaction", "Instant", "{2}{R}", "Test Reaction deals X damage to each creature, where X is the number of creatures on the battlefield.", null, null));
        var lore = PassedRun(EngineTemplateCases.Compiled("Test Lore", "Sorcery", "{2}{G}", "Search your library for a Forest card, put that card onto the battlefield, then shuffle.", null, null));

        Assert.Equal("card not in the graveyard", Probe(murder, static game => TestGames.WithZone(game, "p1", Zone.Graveyard)));
        Assert.Equal("destroy", Probe(murder, static game => TestGames.WithZone(game, "p2", Zone.Graveyard)));
        Assert.Equal("life", Probe(murder, static game => game.WithPlayer(game.Players["p1"] with { Life = game.Players["p1"].Life + 2 })));
        Assert.Equal("exile", Probe(exile, static game => TestGames.WithZone(game, "p2", Zone.Exile)));
        Assert.Equal("damage each creature", Probe(reaction, static game => TestGames.WithZone(game, "p2", Zone.Battlefield, TestCards.Card("decoy", "Decoy", TestCards.Creature(1, 1)))));
        Assert.Equal("exile life gain", Probe(plowshares, static game => game.WithPlayer(game.Players["p2"] with { Life = 1 })));
        Assert.Equal("counter", Probe(counter, static game => TestGames.WithZone(game, "p2", Zone.Graveyard)));
        Assert.Equal("damage", GeneratedScenario.UnobservedProbe(bolt.Run.Final!, bolt.Capability, bolt.Run.Context! with { Target = "p3" }));
        Assert.Equal("target player draw", Probe(genius, static game => TestGames.WithZone(game, "p2", Zone.Hand)));
        Assert.Equal("destroy all creatures", Probe(wrath, static game => TestGames.WithZone(game, "p2", Zone.Battlefield, TestCards.Card("decoy", "Decoy", TestCards.Creature(1, 1)))));
        Assert.Equal(
            "search",
            Probe(lore, static game => Engine.Turn.TurnTestGames.EditZone(game, "p1", Zone.Battlefield, static card => card.CardId == "generated-scenario-basic-g" ? card with { Tapped = !card.Tapped } : card)));
    }

    [Fact]
    public void AnEventOrRecordOutsideItsSignatureIsASignatureMismatch()
    {
        var bolt = PassedRun(EngineTemplateCases.Compiled("Test Bolt", "Instant", "{R}", "Test Bolt deals 3 damage to any target.", null, null));
        var states = new[] { bolt.Run.Final! };

        Assert.Null(GeneratedScenario.SignatureMismatch(states, bolt.Capability));
        Assert.EndsWith(" caused by damage", GeneratedScenario.SignatureMismatch(states, bolt.Capability with { Effects = [new DestroyEffect("creature")] }), StringComparison.Ordinal);
        Assert.Equal(
            "draw_cards caused none of card_drawn, draw_effect_failed",
            GeneratedScenario.SignatureMismatch(states, bolt.Capability with { Effects = [.. bolt.Capability.Effects, new DrawCardsEffect(1, false, "controller", null)] }));
    }

    [Fact]
    public void NoPublishedCastIsActionUnavailable()
    {
        var run = GeneratedScenario.RunOnce(Bear, static game => Engine.Turn.TurnTestGames.AtStep(game, TurnPhase.Beginning, TurnStep.Upkeep));

        Assert.Equal(GeneratedScenarioResult.ActionUnavailable, run.Result);
    }

    [Fact]
    public void AFailedPublishedActionIsARulesError()
    {
        var run = GeneratedScenario.RunOnce(Bear, static game => game with { PriorityPlayerId = "p2" });

        Assert.Equal(GeneratedScenarioResult.RulesError, run.Result);
        Assert.StartsWith("mana source 0: ", run.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public void ADeferredEffectIsEffectDeferred()
    {
        var scry = TestCards.Supported("deferred-scry", "Deferred Scry", ["Sorcery"], effects: [new ScryEffect(2)], manaCost: "{U}");

        Assert.Equal(GeneratedScenarioResult.EffectDeferred, GeneratedScenario.Evaluate(scry));
    }

    [Fact]
    public void AnUnobservedRecordIsProbeUnobserved()
    {
        // Drawing from an empty library loses the game, so the controller's permanent leaves with them.
        var emptyLibrary = GeneratedScenario.RunOnce(Visionary, static game => TestGames.WithZone(game, "p1", Zone.Library));
        var noProbe = GeneratedScenario.RunOnce(Bear with { Effects = [.. Bear.Effects, new PowerToughnessModifierEffect("controller_creatures", "static", 1, 1)] });

        Assert.Equal((GeneratedScenarioResult.ProbeUnobserved, "card not on the battlefield"), (emptyLibrary.Result, emptyLibrary.Detail));
        Assert.Equal((GeneratedScenarioResult.ProbeUnobserved, "no probe for continuous_modifier"), (noProbe.Result, noProbe.Detail));
    }

    [Fact]
    public void EachProbeFailsWhenItsEffectIsMissing()
    {
        var visionary = PassedRun(Visionary);
        var bird = PassedRun(EngineTemplateCases.Compiled("Test Bird", "Creature — Bird", "{1}{W}", "Flying", "1", "1", "Flying"));
        var aura = PassedRun(EngineTemplateCases.Compiled("Test Blessing", "Enchantment — Aura", "{W}", "Enchant creature\nEnchanted creature gets +1/+1 and has flying.", null, null, "Enchant"));
        var wastes = PassedRun(EngineTemplateCases.Compiled("Wastes", "Basic Land", "", "{T}: Add {C}.", null, null));

        Assert.Equal("draw 1", Probe(visionary, static game => MoveHandToLibrary(game)));
        Assert.Equal("draw 1", Probe(visionary, static game => game.WithPlayer(game.Players["p1"] with { Zones = game.Players["p1"].Zones with { Hand = [] } })));
        Assert.Equal("characteristics", Probe(visionary, Edit(visionary, static card => card with { Characteristics = card.Characteristics with { Power = 9 } })));
        Assert.Equal("keyword flying", Probe(bird, Edit(bird, static card => card with { Characteristics = card.Characteristics with { Keywords = [] } })));
        Assert.Equal("attachment", Probe(aura, Edit(aura, static card => card with { AttachedToId = null })));
        Assert.Equal(
            "host keywords",
            Probe(aura, Edit(aura, static card => card with { Characteristics = card.Characteristics with { Effects = [.. card.Characteristics.Effects.Where(static effect => effect is not KeywordModifierEffect)] } })));
        Assert.Equal(
            "host power and toughness",
            Probe(aura, game => EditZone(game, aura.Run.Context!.HostObject!, static card => card with { Characteristics = card.Characteristics with { Power = card.Characteristics.Power + 1 } })));
        Assert.Equal(
            "mana ability",
            Probe(wastes, Edit(wastes, static card => card with
            {
                Characteristics = card.Characteristics with { Abilities = [new ManaAbility(new ManaAbilityCost(true, null, null), [new ManaProduction("W", 1, null, null)], null, [])] },
            })));
    }

    [Fact]
    public void RunsReachingDifferentStatesAreNondeterministic()
    {
        var bear = GeneratedScenario.RunOnce(Bear);
        var visionary = GeneratedScenario.RunOnce(Visionary);

        Assert.Equal(GeneratedScenarioResult.Passed, GeneratedScenario.Combine(bear, bear));
        Assert.Equal(GeneratedScenarioResult.Nondeterministic, GeneratedScenario.Combine(bear, visionary));
        Assert.Equal(GeneratedScenarioResult.CostUnpayable, GeneratedScenario.Combine(bear, bear with { Result = GeneratedScenarioResult.CostUnpayable }));
    }

    private static (CardCapability Capability, GeneratedScenario.Run Run) PassedRun(CardCapability capability)
    {
        var run = GeneratedScenario.RunOnce(capability);
        Assert.Equal(GeneratedScenarioResult.Passed, run.Result);
        Assert.Null(GeneratedScenario.UnobservedProbe(run.Final!, capability, run.Context!));
        return (capability, run);
    }

    private static string? Probe((CardCapability Capability, GeneratedScenario.Run Run) passed, Func<GameState, GameState> tamper) =>
        GeneratedScenario.UnobservedProbe(tamper(passed.Run.Final!), passed.Capability, passed.Run.Context!);

    /// <summary>Edits the card's own object on seat 1's battlefield.</summary>
    private static Func<GameState, GameState> Edit((CardCapability Capability, GeneratedScenario.Run Run) passed, Func<GameObject, GameObject> edit) =>
        game => EditZone(game, game.Players["p1"].Zones.Battlefield.Single(card => card.CardId == passed.Capability.OracleCardId).Id, edit);

    private static GameState EditZone(GameState game, string objectId, Func<GameObject, GameObject> edit) =>
        Engine.Turn.TurnTestGames.EditZone(game, "p1", Zone.Battlefield, card => card.Id == objectId ? edit(card) : card);

    private static GameState MoveHandToLibrary(GameState game)
    {
        var zones = game.Players["p1"].Zones;
        return game.WithPlayer(game.Players["p1"] with { Zones = zones with { Hand = [], Library = [.. zones.Hand, .. zones.Library] } });
    }

    [Fact]
    public void TheScenarioUsesOnlyTheCompiledCapabilityAndSyntheticCards()
    {
        var run = GeneratedScenario.RunOnce(Visionary);

        Assert.Equal(GeneratedScenarioResult.Passed, run.Result);
        Assert.Equal(
            ["engine-template-test-visionary", "generated-scenario-basic-g", "generated-scenario-colorless"],
            run.Final!.Players["p1"].Zones.Battlefield.Select(static card => card.CardId).Order(StringComparer.Ordinal));
        Assert.All(run.Final.Players["p1"].Zones.Battlefield.Where(static card => card.CardId.StartsWith("generated-scenario-", StringComparison.Ordinal)), static source => Assert.True(source.Tapped));
        Assert.Equal(GeneratedScenario.SeedPrefix + "engine-template-test-visionary", run.Final.Seed);
    }
}
