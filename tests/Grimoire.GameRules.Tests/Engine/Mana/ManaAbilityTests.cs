using System.Collections.Immutable;
using Grimoire.GameRules.Canonical;
using Grimoire.GameRules.Capabilities;
using Grimoire.GameRules.Engine;
using Grimoire.GameRules.Snapshots;
using Grimoire.GameRules.Tests.Support;
using static Grimoire.GameRules.Tests.Engine.Mana.ManaTestGames;
using static Grimoire.GameRules.Tests.Engine.Turn.TurnTestGames;

namespace Grimoire.GameRules.Tests.Engine.Mana;

/// <summary>
/// Mana abilities: activation costs, life costs, produced colors and choices, damage riders, and
/// summoning sickness.
/// </summary>
public sealed class ManaAbilityTests
{
    private static CatalogCardSnapshot LlanowarWastes =>
        Snapshot("Llanowar Wastes", "{T}: Add {C}.\n{T}: Add {B} or {G}. This land deals 1 damage to you.");

    private static CatalogCardSnapshot AdarkarWastes =>
        Snapshot("Adarkar Wastes", "{T}: Add {C}.\n{T}: Add {W} or {U}. This land deals 1 damage to you.");

    [Fact]
    [Rule("605.3")]
    [Rule("602.2")]
    public void ManaAbilityActivationCostsGateLegalActionsAndSpendBeforeProduction()
    {
        var filterRock = new ManaAbility(new ManaAbilityCost(true, new Cost { Generic = 1 }, null), [ChoiceOf("W", "U")], null, []);
        var game = TestGames.WithZone(MainPhase(seed: "seed-activation-cost"), "p1", Zone.Battlefield,
            TestCards.Card("test-filter-rock", "Test Filter Rock", Permanent([filterRock])));

        Assert.False(game.ManaAbilityActivatable("p1", Object(game, "p1", Zone.Battlefield, 0), filterRock));
        Assert.Equal((RulesValue)"generic", FailureDetail(RulesErrorCodes.InsufficientMana, ActivateMana(game, "p1", "p1:battlefield:0", 0, ("color", "U"))));
        Assert.False(Object(game, "p1", Zone.Battlefield, 0).Tapped);
        Assert.Equal(0, ManaPayment.Total(Pool(game, "p1")));

        game = WithPool(game, "p1", new ManaPool { Colorless = 1 });
        Assert.True(game.ManaAbilityActivatable("p1", Object(game, "p1", Zone.Battlefield, 0), filterRock));
        Assert.DoesNotContain("activate_mana:p1:battlefield:0:0", LegalActionIds(WithPool(game, "p1", new ManaPool()), "p1"));
        var action = LegalAction(game, "p1", "activate_mana:p1:battlefield:0:0");
        Assert.Equal(["color"], action.InputKeys);
        var request = Assert.IsType<ActivationCostRequest>(Assert.Single(action.Costs));
        Assert.Equal(("p1:battlefield:0", 0L, true, 0L, true), (request.ObjectId, request.AbilityIndex, request.Tap, request.Life, request.Payable));
        Assert.Equal(new Cost { Generic = 1 }, request.Mana);

        game = AssertSuccess(ApplyLegal(game, "p1", "activate_mana:p1:battlefield:0:0", ("color", "U")));
        Assert.True(Object(game, "p1", Zone.Battlefield, 0).Tapped);
        Assert.Equal((0L, 1L), (Pool(game, "p1").Colorless, Pool(game, "p1").Blue));
    }

    [Fact]
    [Rule("605.3")]
    [Rule("119.4")]
    [Rule("704.5a")]
    public void LifeCostManaAbilitiesApplyLifePaymentAndStateBasedLoss()
    {
        var painSource = Permanent([
            TapFor(Produce("C")),
            new ManaAbility(new ManaAbilityCost(true, null, 1), [ChoiceOf("W", "B")], null, []),
        ]);
        var game = TestGames.WithZone(MainPhase(seed: "seed-pain-source"), "p1", Zone.Battlefield, TestCards.Card("test-pain-source", "Test Pain Source", painSource));

        var colorless = AssertSuccess(ApplyLegal(game, "p1", "activate_mana:p1:battlefield:0:0"));
        Assert.Equal(40, colorless.Players["p1"].Life);
        Assert.Equal(1, Pool(colorless, "p1").Colorless);
        Assert.Empty(EventsOfType(colorless, GameEventTypes.LifePaid));

        var colored = AssertSuccess(ApplyLegal(game, "p1", "activate_mana:p1:battlefield:0:1", ("color", "W")));
        Assert.Equal(39, colored.Players["p1"].Life);
        Assert.Equal(1, Pool(colored, "p1").White);
        Assert.Equal((RulesValue)1L, Assert.Single(EventsOfType(colored, GameEventTypes.LifePaid)).Details.Entries["amount"]);

        var lethal = AssertSuccess(ApplyLegal(WithLife(game, "p1", 1), "p1", "activate_mana:p1:battlefield:0:1", ("color", "B")));
        Assert.True(lethal.Players["p1"].HasLost);
        Assert.Contains(lethal.Events, static e => e.Type == GameEventTypes.StateBasedActionApplied && e.PlayerId == "p1" && e.Details.Entries["action"] == (RulesValue)"player_lost");
        Assert.Empty(LegalActionIds(lethal, "p1"));
    }

    [Fact]
    [Rule("305.6")]
    [Rule("107.5")]
    public void CapabilityDerivedBasicLandsTapForManaOnceInTheCurrentTurn()
    {
        var bundle = TestCards.Bundle(Basics);
        var game = Place(MainPhase(bundle, "seed-island"), bundle, "p1", Zone.Battlefield, TestCards.Card("island"));

        Assert.Equal(["activate_mana:p1:battlefield:0:0", "pass_priority"], LegalActionIds(game, "p1"));
        game = AssertSuccess(ApplyLegal(game, "p1", "activate_mana:p1:battlefield:0:0"));

        Assert.Equal(1, Pool(game, "p1").Blue);
        Assert.True(Object(game, "p1", Zone.Battlefield, 0).Tapped);
        Assert.Equal(["pass_priority"], LegalActionIds(game, "p1"));
        AssertFails(RulesErrorCodes.ObjectTapped, ActivateMana(game, "p1", "p1:battlefield:0", 0));
    }

    [Fact]
    [Rule("107.5")]
    [Rule("605.3a")]
    public void TappedManaSourcesFailBeforeAnythingIsPaid()
    {
        var bundle = TestCards.Bundle(Basics);
        var game = Place(MainPhase(bundle, "seed-island"), bundle, "p1", Zone.Battlefield, TestCards.Card("island"));
        game = EditZone(game, "p1", Zone.Battlefield, static card => card with { Tapped = true });

        Assert.False(game.ManaAbilityActivatable("p1", Object(game, "p1", Zone.Battlefield, 0), ManaAbilitiesOf(game, 0)[0]));
        AssertFails(RulesErrorCodes.ObjectTapped, ActivateMana(game, "p1", "p1:battlefield:0", 0));
        AssertFails(RulesErrorCodes.UnknownManaAbility, ActivateMana(game, "p1", "p1:battlefield:0", 1));
        AssertFails(RulesErrorCodes.ObjectNotOnBattlefield, ActivateMana(game, "p1", "p1:battlefield:9", 0));
        AssertFails(RulesErrorCodes.NotPriorityPlayer, ActivateMana(game, "p2", "p1:battlefield:0", 0));
    }

    [Fact]
    [Rule("605.3")]
    public void CapabilityDerivedLlanowarWastesProducesColorlessWithoutDamage()
    {
        var game = PlayedPainLand(LlanowarWastes, "seed-llanowar-wastes-colorless");

        var action = LegalAction(game, "p1", "activate_mana:p1:hand:0:0");
        Assert.Empty(action.InputKeys);
        Assert.Empty(action.Inputs);
        game = AssertSuccess(ApplyLegal(game, "p1", action.Id));

        Assert.Equal(1, Pool(game, "p1").Colorless);
        Assert.Equal(40, game.Players["p1"].Life);
        Assert.False(game.Players["p1"].HasLost);
        Assert.True(Object(game, "p1", Zone.Battlefield, 0).Tapped);
        Assert.Empty(EventsOfType(game, GameEventTypes.ManaAbilityEffectApplied));
        var activated = Assert.Single(EventsOfType(game, GameEventTypes.ManaAbilityActivated));
        Assert.Equal(("p1", "p1:hand:0"), (activated.PlayerId, activated.ObjectId));
    }

    [Theory]
    [InlineData("llanowar-wastes", "black", "green", "B")]
    [InlineData("adarkar-wastes", "white", "blue", "U")]
    [Rule("605.3")]
    [Rule("120.3a")]
    public void CapabilityDerivedPainLandsDealControllerDamageForColoredMana(string cardId, string first, string second, string chosen)
    {
        var game = PlayedPainLand(cardId == "llanowar-wastes" ? LlanowarWastes : AdarkarWastes, "seed-" + cardId + "-colored");

        var action = LegalAction(game, "p1", "activate_mana:p1:hand:0:1");
        Assert.Equal(["color"], action.InputKeys);
        var input = Assert.Single(action.Inputs);
        Assert.Equal(("color", "mana_color", InputVisibility.Controller), (input.Key, input.Kind, input.Visibility));
        Assert.Equal([first, second], input.Options.Select(static option => option.Id));
        game = AssertSuccess(ApplyLegal(game, "p1", action.Id, ("color", chosen)));

        Assert.Equal(1, ManaPayment.Total(Pool(game, "p1")));
        Assert.Equal(39, game.Players["p1"].Life);
        Assert.False(game.Players["p1"].HasLost);
        var damage = Assert.Single(EventsOfType(game, GameEventTypes.ManaAbilityEffectApplied)).Details.Entries;
        Assert.Equal(((RulesValue)"damage", (RulesValue)1L, (RulesValue)"controller"), (damage["effect"], damage["amount"], damage["recipient"]));
    }

    [Fact]
    [Rule("605.1a")]
    [Rule("120.3a")]
    public void APainLandsDamageCarriesItsManaAbilityCause()
    {
        var game = PlayedPainLand(LlanowarWastes, "seed-cause-pain-land");
        var land = Assert.Single(game.Players["p1"].Zones.Battlefield);
        var before = game;

        game = AssertSuccess(ApplyLegal(game, "p1", "activate_mana:p1:hand:0:1", ("color", "G")));

        CauseAssert.Is(
            Assert.Single(EventsOfType(game, GameEventTypes.ManaAbilityActivated)).Cause,
            EventCauseKind.ManaAbility,
            "p1",
            sourceObjectId: land.Id,
            sourceCardId: land.CardId,
            abilityIndex: 1);
        var damage = Assert.Single(EventsOfType(game, GameEventTypes.ManaAbilityEffectApplied)).Cause;
        CauseAssert.Is(damage, EventCauseKind.ManaAbility, "p1", sourceObjectId: land.Id, sourceCardId: land.CardId, effect: "damage", abilityIndex: 1);
        Assert.Equal(damage, game.Players["p1"].LifeLossCause);

        // The ability is recorded, then its damage and the life loss, then its effect summary.
        Assert.Equal(
            [GameEventTypes.ManaAbilityActivated, GameEventTypes.DamageDealt, GameEventTypes.LifeLost, GameEventTypes.ManaAbilityEffectApplied],
            EventAssert.TypesSince(game, before.Events.Count));
        var dealt = Assert.Single(EventsOfType(game, GameEventTypes.DamageDealt));
        EventAssert.DamagedPlayer(dealt, "p1", 1, combat: false);
        var lost = Assert.Single(EventsOfType(game, GameEventTypes.LifeLost));
        EventAssert.LifeChanged(lost, GameEventTypes.LifeLost, "p1", 1);
        Assert.All([dealt.Cause, lost.Cause], cause => Assert.Equal(damage, cause));
        StateDifference.AssertCovered(before, game);
    }

    [Fact]
    [Rule("120.3a")]
    [Rule("704.5a")]
    public void CapabilityDerivedLlanowarWastesDamageCanCausePlayerLoss()
    {
        var game = WithLife(PlayedPainLand(LlanowarWastes, "seed-llanowar-wastes-loss"), "p1", 1);

        game = AssertSuccess(ApplyLegal(game, "p1", "activate_mana:p1:hand:0:1", ("color", "G")));

        Assert.Equal(1, Pool(game, "p1").Green);
        Assert.Equal(0, game.Players["p1"].Life);
        Assert.True(game.Players["p1"].HasLost);
        Assert.Contains(game.Events, static e => e.Type == GameEventTypes.StateBasedActionApplied && e.PlayerId == "p1" && e.Details.Entries["action"] == (RulesValue)"player_lost");
    }

    [Fact]
    [Rule("903.4")]
    [Rule("605.3")]
    public void CommanderIdentityManaChoicesAreValidated()
    {
        var game = TestGames.WithZone(MainPhase(seed: "seed-color-choice"), "p1", Zone.Command,
            new SeatCard { CardId = "test-commander", Name = "Test Commander", CommanderDesignationId = "p1:commander:0", Characteristics = new() { ColorIdentity = ["U", "R"] } });
        game = TestGames.WithZone(game, "p1", Zone.Battlefield,
            TestCards.Card("test-signet", "Test Signet", Permanent([TapFor(Produce("commander_identity_choice"))])));

        var action = LegalAction(game, "p1", "activate_mana:p1:battlefield:0:0");
        Assert.Equal(["color"], action.InputKeys);
        var input = Assert.Single(action.Inputs);
        Assert.Equal(("color", "mana_color", true, InputVisibility.Controller), (input.Key, input.Kind, input.Required, input.Visibility));
        Assert.Equal(["blue", "red"], input.Options.Select(static option => option.Id));
        AssertFails(RulesErrorCodes.ManaColorChoiceRequired, ApplyLegal(game, "p1", action.Id));
        AssertFails(RulesErrorCodes.InvalidManaColor, ApplyLegal(game, "p1", action.Id, ("color", "G")));
        AssertFails(RulesErrorCodes.InvalidManaColor, ApplyLegal(game, "p1", action.Id, ("color", "purple")));

        game = AssertSuccess(ApplyLegal(game, "p1", action.Id, ("color", "U")));

        Assert.Equal(1, Pool(game, "p1").Blue);
        Assert.True(Object(game, "p1", Zone.Battlefield, 0).Tapped);
    }

    [Theory]
    [InlineData(Zone.Hand)]
    [InlineData(Zone.Library)]
    [Rule("903.4")]
    public void CommanderIdentityCountsCommandersInEveryZone(Zone zone)
    {
        var game = TestGames.WithZone(MainPhase(seed: "seed-color-choice-anywhere"), "p1", Zone.Command);
        game = TestGames.WithZone(game, "p1", zone,
            new SeatCard { CardId = "test-commander", Name = "Test Commander", CommanderDesignationId = "p1:commander:0", Characteristics = new() { ColorIdentity = ["U", "R"] } });
        game = TestGames.WithZone(game, "p1", Zone.Battlefield,
            TestCards.Card("test-signet", "Test Signet", Permanent([TapFor(Produce("commander_identity_choice"))])));

        Assert.Equal(["blue", "red"], Assert.Single(LegalAction(game, "p1", "activate_mana:p1:battlefield:0:0").Inputs).Options.Select(static option => option.Id));
    }

    [Fact]
    [Rule("602.5")]
    public void TheMinimumLandConditionCountsAnyLand()
    {
        var conditional = TapFor(Produce("G")) with { Condition = new LandCountCondition(2) };
        var alone = WithBattlefield(MainPhase(seed: "seed-min-lands"), "p1", [ManaLand("conditional-land", conditional)]);
        Assert.DoesNotContain("activate_mana:p1:battlefield:0:0", LegalActionIds(alone, "p1"));

        // A nonbasic artifact land counts toward the minimum as much as a basic.
        var withNonbasic = WithBattlefield(MainPhase(seed: "seed-min-lands"), "p1",
            [ManaLand("conditional-land", conditional), TestCards.Card("artifact-land", "Artifact Land", TestCards.Land() with { CardTypes = ["Artifact", "Land"] })]);
        withNonbasic = AssertSuccess(ApplyLegal(withNonbasic, "p1", "activate_mana:p1:battlefield:0:0"));
        Assert.Equal(1, Pool(withNonbasic, "p1").Green);
    }

    [Fact]
    [Rule("605.3")]
    public void FiniteManaColorChoicesProduceExactlyOneSelectedColor()
    {
        var game = TestGames.WithZone(MainPhase(seed: "seed-finite-color-choice"), "p1", Zone.Battlefield,
            TestCards.Card("test-dual", "Test Dual", Permanent([TapFor(ChoiceOf("W", "U"))])));

        var action = LegalAction(game, "p1", "activate_mana:p1:battlefield:0:0");
        Assert.Equal(["white", "blue"], Assert.Single(action.Inputs).Options.Select(static option => option.Id));
        AssertFails(RulesErrorCodes.ManaColorChoiceRequired, ApplyLegal(game, "p1", action.Id));
        AssertFails(RulesErrorCodes.InvalidManaColor, ApplyLegal(game, "p1", action.Id, ("color", "G")));

        game = AssertSuccess(ApplyLegal(game, "p1", action.Id, ("color", "blue")));

        Assert.Equal((0L, 1L), (Pool(game, "p1").White, Pool(game, "p1").Blue));
        Assert.True(Object(game, "p1", Zone.Battlefield, 0).Tapped);
    }

    [Fact]
    [Rule("106.7")]
    public void OpponentLandManaChoicesDeriveColorsFromSupportedOpponentLands()
    {
        var orchardText = "{T}: Add one mana of any color that a land an opponent controls could produce.";
        var bundle = DerivedBundle(Snapshot("Exotic Orchard", orchardText), Snapshot("Fellwar Stone", orchardText, "Artifact", ["Artifact"], manaCost: "{2}"));
        var game = Place(MainPhase(bundle, "seed-opponent-land-choice"), bundle, "p1", Zone.Hand, TestCards.Card("exotic-orchard"), TestCards.Card("fellwar-stone"));
        game = TestGames.WithZone(game, "p1", Zone.Battlefield, ManaLand("controller-forest", TapFor(Produce("G"))));
        game = TestGames.WithZone(game, "p2", Zone.Battlefield,
            ManaLand("opponent-island", TapFor(Produce("U"))),
            ManaLand("opponent-dual", TapFor(ChoiceOf("W", "B"))),
            ManaLand("opponent-orchard", TapFor(Produce("opponent_land_choice"))),
            ManaLand("opponent-colorless", TapFor(Produce("C"))));
        game = TestGames.WithZone(game, "p3", Zone.Battlefield,
            TestCards.Card("opponent-artifact", "Opponent Artifact", Permanent([TapFor(Produce("G"))]) with { CardTypes = ["Artifact"] }));

        game = AssertSuccess(ApplyLegal(game, "p1", "play_land:p1:hand:0"));
        var activate = LegalAction(game, "p1", "activate_mana:p1:hand:0:0");
        Assert.Equal(["white", "blue", "black", "green"], Assert.Single(activate.Inputs).Options.Select(static option => option.Id));
        AssertFails(RulesErrorCodes.ManaColorChoiceRequired, ApplyLegal(game, "p1", activate.Id));
        AssertFails(RulesErrorCodes.InvalidManaColor, ApplyLegal(game, "p1", activate.Id, ("color", "R")));
        game = AssertSuccess(ApplyLegal(game, "p1", activate.Id, ("color", "B")));
        Assert.Equal(1, Pool(game, "p1").Black);
        Assert.True(OnBattlefield(game, "p1:hand:0").Tapped);

        // The cast puts Fellwar Stone on the stack; the stone is then placed as resolved.
        game = WithPool(game, "p1", new ManaPool { Colorless = 2 });
        game = AssertSuccess(ApplyLegal(game, "p1", "cast:p1:hand:1"));
        Assert.Equal("fellwar-stone", Assert.Single(game.Stack).Card!.CardId);
        var stone = Object(Place(game, bundle, "p1", Zone.Battlefield, TestCards.Card("fellwar-stone")), "p1", Zone.Battlefield, 0);
        game = game with { Stack = [] };
        game = WithPlayer(game, "p1", player => player with { Zones = player.Zones with { Battlefield = player.Zones.Battlefield.Insert(0, stone with { Id = "p1:stone" }) } });
        var activateStone = LegalAction(game, "p1", "activate_mana:p1:stone:0");
        Assert.Equal(["white", "blue", "black", "green"], Assert.Single(activateStone.Inputs).Options.Select(static option => option.Id));
        game = AssertSuccess(ApplyLegal(game, "p1", activateStone.Id, ("color", "W")));
        Assert.Equal(1, Pool(game, "p1").White);
        Assert.True(OnBattlefield(game, "p1:stone").Tapped);
    }

    [Fact]
    [Rule("106.7")]
    public void OpponentLandManaChoicesAreUnavailableWithoutColoredOpponentLandProduction()
    {
        var orchard = new ManaAbility(new ManaAbilityCost(true, null, null), [Produce("opponent_land_choice")], null, []);
        var game = TestGames.WithZone(MainPhase(seed: "seed-no-opponent-land-colors"), "p1", Zone.Battlefield, ManaLand("test-orchard", orchard));
        game = TestGames.WithZone(game, "p2", Zone.Battlefield,
            ManaLand("opponent-colorless", TapFor(Produce("C"))),
            TestCards.Card("opponent-artifact", "Opponent Artifact", Permanent([TapFor(Produce("G"))]) with { CardTypes = ["Artifact"] }));

        Assert.False(game.ManaAbilityActivatable("p1", Object(game, "p1", Zone.Battlefield, 0), orchard));
        AssertFails(RulesErrorCodes.InvalidManaColor, game.ActivateManaAbility("p1", RulesValue.Map([("object_id", "p1:battlefield:0"), ("ability_index", 0L), ("color", "U")])));
    }

    // The resolved creature is placed directly.
    [Fact]
    [Rule("302.6")]
    public void CreatureTapManaAbilitiesRespectSummoningSickness()
    {
        var creature = TestCards.Creature(1, 1) with { IsCastable = true, ManaCost = "{0}", Abilities = [TapFor(Produce("G"))] };
        var game = TestGames.WithZone(MainPhase(seed: "seed-creature-mana-sick"), "p1", Zone.Hand, TestCards.Card("test-mana-creature", "Test Mana Creature", creature));
        Assert.Equal("p1:hand:0", Assert.Single(AssertSuccess(ApplyLegal(game, "p1", "cast:p1:hand:0")).Stack).SourceObjectId);

        var resolved = TestGames.WithZone(game, "p1", Zone.Hand);
        resolved = WithBattlefield(resolved, "p1", [TestCards.Card("test-mana-creature", "Test Mana Creature", creature)], static card => card with { SummoningSick = true });
        Assert.DoesNotContain(RulesEngine.LegalActions(resolved, "p1", Viewer.Seat("p1")), static action => action.Type == ActionTypes.ActivateManaAbility);
        AssertFails(RulesErrorCodes.SummoningSick, ActivateMana(resolved, "p1", "p1:battlefield:0", 0));

        var nextTurn = EditZone(resolved, "p1", Zone.Battlefield, static card => card with { SummoningSick = false });
        nextTurn = AssertSuccess(ApplyLegal(nextTurn, "p1", "activate_mana:p1:battlefield:0:0"));
        Assert.Equal(1, Pool(nextTurn, "p1").Green);
        Assert.True(Object(nextTurn, "p1", Zone.Battlefield, 0).Tapped);
    }

    [Fact]
    [Rule("302.6")]
    public void CapabilityDerivedElvishMysticCannotTapOnTheTurnItResolves()
    {
        var bundle = DerivedBundle(Snapshot("Elvish Mystic", "{T}: Add {G}.", "Creature — Elf Druid", ["Creature"], ["Elf", "Druid"], "{G}", power: "1", toughness: "1"));
        var inHand = WithPool(Place(MainPhase(bundle, "seed-elvish-mystic"), bundle, "p1", Zone.Hand, TestCards.Card("elvish-mystic")), "p1", new ManaPool { Green = 1 });
        Assert.True(inHand.CastLegal("p1", Object(inHand, "p1", Zone.Hand, 0), Zone.Hand));

        var game = EditZone(Place(MainPhase(bundle, "seed-elvish-mystic"), bundle, "p1", Zone.Battlefield, TestCards.Card("elvish-mystic")),
            "p1", Zone.Battlefield, static card => card with { SummoningSick = true });

        var mystic = Object(game, "p1", Zone.Battlefield, 0);
        Assert.Equal("Elvish Mystic", mystic.Characteristics.Capability!.Name);
        Assert.True(mystic.Characteristics.IsCreature);
        var ability = Assert.IsType<ManaAbility>(Assert.Single(mystic.Characteristics.Abilities));
        Assert.Equal([Produce("G")], ability.Produces);
        Assert.False(game.ManaAbilityActivatable("p1", mystic, ability));
        AssertFails(RulesErrorCodes.SummoningSick, ActivateMana(game, "p1", mystic.Id, 0));
    }

    [Theory]
    [InlineData("Thought Vessel")]
    [InlineData("Reliquary Tower")]
    [Rule("402.2")]
    [Rule("605.3")]
    public void CapabilityDerivedNoMaximumHandSizeSourcesTapForColorless(string name)
    {
        var snapshot = name == "Thought Vessel"
            ? Snapshot(name, "You have no maximum hand size.\n{T}: Add {C}.", "Artifact", ["Artifact"], manaCost: "{2}")
            : Snapshot(name, "You have no maximum hand size.\n{T}: Add {C}.");
        var bundle = DerivedBundle(snapshot);
        var game = Place(MainPhase(bundle, "seed-" + snapshot.OracleCardId), bundle, "p1", Zone.Hand, TestCards.Card(snapshot.OracleCardId));
        if (name == "Thought Vessel")
        {
            Assert.True(WithPool(game, "p1", new ManaPool { Colorless = 2 }).CastLegal("p1", Object(game, "p1", Zone.Hand, 0), Zone.Hand));
            game = Place(game, bundle, "p1", Zone.Battlefield, TestCards.Card(snapshot.OracleCardId));
        }
        else
        {
            game = AssertSuccess(ApplyLegal(game, "p1", "play_land:p1:hand:0"));
        }

        var source = Assert.Single(game.Players["p1"].Zones.Battlefield);
        Assert.Equal(name, source.Characteristics.Capability!.Name);
        Assert.Equal([new NoMaximumHandSizeEffect()], source.Characteristics.Effects);
        Assert.True(source.Characteristics.HasNoMaximumHandSize);
        Assert.False(source.Tapped);
        Assert.Empty(EventsOfType(game, GameEventTypes.CapabilityEffectDeferred));

        game = AssertSuccess(ApplyLegal(game, "p1", "activate_mana:" + source.Id + ":0"));

        Assert.Equal(1, Pool(game, "p1").Colorless);
        Assert.True(Assert.Single(game.Players["p1"].Zones.Battlefield).Tapped);
    }

    [Theory]
    [InlineData(0, null, 40L)]
    [InlineData(1, "B", 39L)]
    [Rule("605.3")]
    [Rule("120.3a")]
    public void CapabilityDerivedTalismanOfHierarchyDamagesOnlyForColoredMana(int index, string? color, long life)
    {
        var bundle = DerivedBundle(Snapshot("Talisman of Hierarchy", "{T}: Add {C}.\n{T}: Add {W} or {B}. This artifact deals 1 damage to you.", "Artifact", ["Artifact"], manaCost: "{2}"));
        var inHand = WithPool(Place(MainPhase(bundle, "seed-talisman"), bundle, "p1", Zone.Hand, TestCards.Card("talisman-of-hierarchy")), "p1", new ManaPool { Colorless = 2 });
        Assert.True(inHand.CastLegal("p1", Object(inHand, "p1", Zone.Hand, 0), Zone.Hand));
        var game = Place(MainPhase(bundle, "seed-talisman"), bundle, "p1", Zone.Battlefield, TestCards.Card("talisman-of-hierarchy"));
        var abilities = GameState.ManaAbilitiesOf(Object(game, "p1", Zone.Battlefield, 0));
        Assert.Equal([Produce("C")], abilities[0].Produces);
        Assert.Equal([new DamageEffect(1, null, "controller")], abilities[1].Effects);

        var action = LegalAction(game, "p1", "activate_mana:p1:battlefield:0:" + index.ToString(System.Globalization.CultureInfo.InvariantCulture));
        if (color is null)
        {
            Assert.Empty(action.Inputs);
            game = AssertSuccess(ApplyLegal(game, "p1", action.Id));
            Assert.Equal(1, Pool(game, "p1").Colorless);
            Assert.Empty(EventsOfType(game, GameEventTypes.ManaAbilityEffectApplied));
        }
        else
        {
            Assert.Equal(["white", "black"], Assert.Single(action.Inputs).Options.Select(static option => option.Id));
            game = AssertSuccess(ApplyLegal(game, "p1", action.Id, ("color", color)));
            Assert.Equal(1, Pool(game, "p1").Black);
            Assert.Single(EventsOfType(game, GameEventTypes.ManaAbilityEffectApplied));
        }

        Assert.Equal(life, game.Players["p1"].Life);
        Assert.True(Object(game, "p1", Zone.Battlefield, 0).Tapped);
    }

    [Fact]
    [Rule("605.3")]
    [Rule("107.4e")]
    public void CapabilityDerivedFilterLandPaysColoredActivationCostAndProducesSelectedPair()
    {
        var bundle = DerivedBundle(Snapshot("Cascade Bluffs", "{T}: Add {C}.\n{U/R}, {T}: Add {U}{U}, {U}{R}, or {R}{R}."));
        var game = AssertSuccess(ApplyLegal(Place(MainPhase(bundle, "seed-filter-land"), bundle, "p1", Zone.Hand, TestCards.Card("cascade-bluffs")), "p1", "play_land:p1:hand:0"));

        var bluffs = Assert.Single(game.Players["p1"].Zones.Battlefield);
        Assert.False(bluffs.Tapped);
        Assert.Equal(7, GameState.ManaAbilitiesOf(bluffs).Length);
        Assert.Empty(EventsOfType(game, GameEventTypes.CapabilityEffectDeferred));
        var ids = LegalActionIds(game, "p1");
        Assert.Contains("activate_mana:p1:hand:0:0", ids);
        Assert.DoesNotContain("activate_mana:p1:hand:0:5", ids);

        game = WithPool(game, "p1", new ManaPool { Red = 1 });
        var action = LegalAction(game, "p1", "activate_mana:p1:hand:0:5");
        Assert.Empty(action.InputKeys);
        var request = Assert.IsType<ActivationCostRequest>(Assert.Single(action.Costs));
        Assert.Equal((true, new Cost { Red = 1 }, true), (request.Tap, request.Mana, request.Payable));
        game = AssertSuccess(ApplyLegal(game, "p1", action.Id));

        Assert.Equal((1L, 1L), (Pool(game, "p1").Blue, Pool(game, "p1").Red));
        Assert.True(Assert.Single(game.Players["p1"].Zones.Battlefield).Tapped);
    }

    [Theory]
    [InlineData(3, false)]
    [InlineData(4, true)]
    [Rule("602.5")]
    [Rule("605.3")]
    public void CapabilityDerivedTempleOfTheFalseGodNeedsFiveLands(int supportLands, bool enabled)
    {
        var bundle = DerivedBundle(Snapshot("Temple of the False God", "{T}: Add {C}{C}. Activate only if you control five or more lands."));
        var game = Place(MainPhase(bundle, "seed-temple-" + supportLands.ToString(System.Globalization.CultureInfo.InvariantCulture)), bundle, "p1", Zone.Hand, TestCards.Card("temple-of-the-false-god"));
        game = TestGames.WithZone(game, "p1", Zone.Battlefield, Enumerable.Range(0, supportLands).Select(static index => LandPlayTests.SubtypeLand("support-land-" + index.ToString(System.Globalization.CultureInfo.InvariantCulture))));
        game = AssertSuccess(ApplyLegal(game, "p1", "play_land:p1:hand:0"));
        var temple = OnBattlefield(game, "p1:hand:0");
        Assert.False(temple.Tapped);
        Assert.Equal(supportLands + 1, game.Players["p1"].Zones.Battlefield.Count(static card => card.Characteristics.IsLand));

        if (!enabled)
        {
            Assert.DoesNotContain("activate_mana:p1:hand:0:0", LegalActionIds(game, "p1"));
            Assert.Equal((RulesValue)"controller_controls_lands", FailureDetail(RulesErrorCodes.ConditionNotMet, ActivateMana(game, "p1", "p1:hand:0", 0)));
            Assert.False(OnBattlefield(game, "p1:hand:0").Tapped);
            Assert.Equal(0, ManaPayment.Total(Pool(game, "p1")));
            return;
        }

        game = AssertSuccess(ApplyLegal(game, "p1", "activate_mana:p1:hand:0:0"));
        Assert.Equal(2, Pool(game, "p1").Colorless);
        Assert.True(OnBattlefield(game, "p1:hand:0").Tapped);
    }

    [Fact]
    [Rule("302.6")]
    public void NoncreatureTapManaSourcesIgnoreSummoningSicknessMetadata()
    {
        var game = WithBattlefield(MainPhase(seed: "seed-rock-not-sick"), "p1",
            [TestCards.Card("test-rock", "Test Rock", Permanent([TapFor(Produce("C"))]))], static card => card with { SummoningSick = true });

        Assert.Contains("activate_mana:p1:battlefield:0:0", LegalActionIds(game, "p1"));
        game = AssertSuccess(ApplyLegal(game, "p1", "activate_mana:p1:battlefield:0:0"));

        Assert.Equal(1, Pool(game, "p1").Colorless);
    }

    private static SeatCard ManaLand(string cardId, ManaAbility ability) =>
        TestCards.Card(cardId, cardId.Replace('-', ' '), TestCards.Land() with { Abilities = [ability] });

    private static ImmutableArray<ManaAbility> ManaAbilitiesOf(GameState game, int index) =>
        GameState.ManaAbilitiesOf(Object(game, "p1", Zone.Battlefield, index));

    /// <summary>A pain land played from p1's hand, untapped on the battlefield as <c>p1:hand:0</c>.</summary>
    private static GameState PlayedPainLand(CatalogCardSnapshot land, string seed)
    {
        var bundle = DerivedBundle(land);
        var game = Place(MainPhase(bundle, seed), bundle, "p1", Zone.Hand, TestCards.Card(land.OracleCardId));
        game = AssertSuccess(ApplyLegal(game, "p1", "play_land:p1:hand:0"));
        var played = Assert.Single(game.Players["p1"].Zones.Battlefield);
        Assert.Equal((land.OracleCardId, false), (played.CardId, played.Tapped));
        return game;
    }
}
