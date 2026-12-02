using System.Collections.Immutable;
using Grimoire.GameRules.Canonical;
using Grimoire.GameRules.Capabilities;
using Grimoire.GameRules.Engine;
using Grimoire.GameRules.Tests.Capabilities;
using Grimoire.GameRules.Tests.Support;
using static Grimoire.GameRules.Tests.Engine.Resolution.ResolutionTestGames;
using static Grimoire.GameRules.Tests.Engine.Turn.TurnTestGames;

namespace Grimoire.GameRules.Tests.Engine.Resolution;

/// <summary>Capability-driven spells, enters-the-battlefield triggers, and the resolution choices a pass carries.</summary>
public sealed class TriggerTests
{
    private static ObjectCharacteristics TriggerPermanent(params ImmutableArray<CapabilityEffect> effects) =>
        Typed("Artifact") with { Abilities = [.. effects.Select(static effect => (CapabilityAbility)new TriggeredAbility("enters_battlefield", "self", effect))] };

    /// <summary>A precombat-main game whose first player controls a permanent and whose triggers are on the stack.</summary>
    private static GameState WithTriggers(string seed, ObjectCharacteristics permanent, ImmutableArray<SeatCard> p1Library = default)
    {
        var game = MainPhase(seed, Seats(p1Library.IsDefault ? Copies("blank", 10) : p1Library));
        game = WithBattlefield(game, "p1", Card("trigger-permanent", permanent));
        return game.PutEntersBattlefieldTriggersOnStack(game.Players["p1"].Zones.Battlefield[0], EventCause.PlayerAction("p1", null));
    }

    private static GameState Pass(GameState game, string playerId, params ImmutableArray<(string Key, RulesValue Value)> args) =>
        AssertSuccess(RulesEngine.ApplyAction(game, TestGames.Action("pass_priority", playerId, "pass_priority", RulesValue.Map(args))));

    private static GameState PassOthers(GameState game) => TestGames.ApplyAll(game, ImmutableArray.Create("p2", "p3", "p4").Select(static playerId => Turn.TurnTestGames.Pass(playerId)));

    [Fact]
    [Rule("608.2n")]
    [Rule("121.1")]
    public void CapabilitiesDriveNoTargetSpellEffects()
    {
        var bundle = CapabilityBundle(Spell("divination", "Divination", "Sorcery", "{2}{U}", "Draw two cards."));
        var game = MainPhase("seed-capabilities", Seats(Copies("divination", 10)), bundle);
        Assert.Contains(game.Players["p1"].Zones.Hand[0].Characteristics.Effects, static effect => effect is DrawCardsEffect { Amount: 2 });

        game = Cast(game, "p1", game.Players["p1"].Zones.Hand[0].Id);
        Assert.Single(game.Stack);
        game = TestGames.PassPriorityRound(game);

        Assert.Empty(game.Stack);
        Assert.Equal(9, game.Players["p1"].Zones.Hand.Length);
        Assert.Equal(["divination"], CardIds(game.Players["p1"].Zones.Graveyard));
        Assert.Single(Applied(game, "draw_cards"));
    }

    [Fact]
    [Rule("603.6a")]
    [Rule("603.3")]
    [Rule("121.1")]
    public void EntersTheBattlefieldDrawTriggersResolveWithoutMovingTheirSource()
    {
        var bundle = CapabilityBundle(CapabilityTestSupport.Card(
            "enter-draw-artifact", "Enter Draw Artifact", "Artifact", ["Artifact"], "When this artifact enters, draw a card.", ["{0}"]));
        var game = MainPhase("seed-etb-draw", Seats(Copies("enter-draw-artifact", 10)), bundle);
        var handBefore = game.Players["p1"].Zones.Hand.Length;
        var libraryBefore = game.Players["p1"].Zones.Library.Length;
        var artifactId = game.Players["p1"].Zones.Hand[0].Id;
        Assert.IsType<TriggeredAbility>(Assert.Single(game.Players["p1"].Zones.Hand[0].Characteristics.Abilities));

        game = TestGames.PassPriorityRound(Cast(game, "p1", artifactId));

        var trigger = Assert.Single(game.Stack);
        Assert.Equal(StackItemType.TriggeredAbility, trigger.Type);
        Assert.Equal(artifactId, trigger.SourceObjectId);
        Assert.Equal([new DrawCardsEffect(1, false, "controller", null)], trigger.Payload.Effects);
        var source = Assert.Single(game.Players["p1"].Zones.Battlefield);
        Assert.Equal((artifactId, Zone.Battlefield), (source.Id, source.Zone));
        Assert.Equal(handBefore - 1, game.Players["p1"].Zones.Hand.Length);
        Assert.Single(Events(game, GameEventTypes.TriggeredAbilityPutOnStack));

        game = TestGames.PassPriorityRound(game);

        Assert.Empty(game.Stack);
        Assert.Equal(artifactId, Assert.Single(game.Players["p1"].Zones.Battlefield).Id);
        Assert.Empty(game.Players["p1"].Zones.Graveyard);
        Assert.Equal(handBefore, game.Players["p1"].Zones.Hand.Length);
        Assert.Equal(libraryBefore - 1, game.Players["p1"].Zones.Library.Length);
        Assert.True(HasEvent(game, GameEventTypes.StackItemResolved, ("resolution", "triggered_ability")));
    }

    [Fact]
    [Rule("603.2")]
    [Rule("603.6a")]
    public void AnEntersTriggerCarriesTheCauseOfThePermanentsEntry()
    {
        var bundle = CapabilityBundle(CapabilityTestSupport.Card(
            "enter-draw-artifact", "Enter Draw Artifact", "Artifact", ["Artifact"], "When this artifact enters, draw a card.", ["{0}"]));
        var game = MainPhase("seed-cause-etb", Seats(Copies("enter-draw-artifact", 10)), bundle);
        var artifactId = game.Players["p1"].Zones.Hand[0].Id;

        game = TestGames.PassPriorityRound(Cast(game, "p1", artifactId));

        var spellId = Assert.IsType<RulesText>(Detail(Assert.Single(Events(game, GameEventTypes.SpellCast)), "stack_item_id")).Value;
        var put = Assert.Single(Events(game, GameEventTypes.TriggeredAbilityPutOnStack));
        CauseAssert.Is(put.Cause, EventCauseKind.StackItem, "p1", spellId, artifactId, "enter-draw-artifact");
        Assert.Equal(Assert.Single(Events(game, GameEventTypes.StackItemResolved)).Cause, put.Cause);
        var entered = Assert.Single(Events(game, GameEventTypes.ObjectZoneChanged), gameEvent => Detail(gameEvent, "reason") == (RulesValue)"resolved");
        EventAssert.ZoneChanged(entered, artifactId, "enter-draw-artifact", "p1", "p1", Zone.Stack, Zone.Battlefield, ZoneChangeReason.Resolved);
        Assert.Equal(put.Cause, entered.Cause);

        game = TestGames.PassPriorityRound(game);

        var triggerId = Assert.IsType<RulesText>(Detail(put, "stack_item_id")).Value;
        var drawn = Assert.Single(Events(game, GameEventTypes.CardDrawn), static gameEvent => Detail(gameEvent, "source") == (RulesValue)"effect");
        CauseAssert.Is(drawn.Cause, EventCauseKind.StackItem, "p1", triggerId, artifactId, "enter-draw-artifact", "draw_cards", 0);
    }

    [Fact]
    [Rule("608.3a")]
    public void UnmodeledEntersTriggersDoNotCreateStackItems()
    {
        // A trigger with a missing effect key is unrepresentable; the typed stand-ins are triggers the
        // engine cannot resolve: an X draw, a draw for another player, and a scry of two.
        var permanent = Typed("Artifact") with
        {
            IsCastable = true,
            Abilities =
            [
                new TriggeredAbility("enters_battlefield", "self", new DrawCardsEffect(1, true, "controller", null)),
                new TriggeredAbility("enters_battlefield", "self", new DrawCardsEffect(1, false, "target_player", "player")),
                new TriggeredAbility("enters_battlefield", "self", new ScryEffect(2)),
                new TriggeredAbility("dies", "self", new DrawCardsEffect(1, false, "controller", null)),
            ],
        };
        var game = WithHand(MainPhase("seed-bad-etb", Seats(Copies("blank", 10))), "p1", Card("malformed-trigger", permanent));
        var libraryBefore = game.Players["p1"].Zones.Library.Length;

        game = CastAndResolve(game, "p1:hand:0");

        Assert.Empty(game.Stack);
        Assert.Equal("malformed-trigger", Assert.Single(game.Players["p1"].Zones.Battlefield).CardId);
        Assert.Empty(game.Players["p1"].Zones.Hand);
        Assert.Equal(libraryBefore, game.Players["p1"].Zones.Library.Length);
        Assert.Empty(Events(game, GameEventTypes.TriggeredAbilityPutOnStack));
    }

    [Fact]
    [Rule("603.3b")]
    [Rule("603.6a")]
    public void EntersTriggersStackWithTheFirstTriggerOnTop()
    {
        var game = WithTriggers("seed-trigger-order", TriggerPermanent(new ScryEffect(1), new DrawCardsEffect(2, false, "controller", null)));

        Assert.Equal([0L, 1L], game.Stack.Select(static item => item.Payload.AbilityIndex ?? -1));
        Assert.All(game.Stack, static item => Assert.Equal(("enters_battlefield", "self"), (item.Payload.Trigger!.Event, item.Payload.Trigger.Source)));
        Assert.Equal(2, Events(game, GameEventTypes.TriggeredAbilityPutOnStack).Length);
        Assert.StartsWith("trigger:", game.Stack[0].Id, StringComparison.Ordinal);
        Assert.EndsWith(":p1:battlefield:0:0", game.Stack[0].Id, StringComparison.Ordinal);
    }

    [Fact]
    [Rule("701.22a")]
    public void ScryTriggersOfferAKeepOrBottomChoiceToTheirController()
    {
        var game = WithTriggers("seed-scry-choice", TriggerPermanent(new ScryEffect(1)));
        var top = game.Players["p1"].Zones.Library[0];

        var input = Assert.Single(RulesEngine.PassPriorityInputs(game, "p1"));
        Assert.Equal(("scry_bottom", "boolean", false, InputVisibility.Controller), (input.Key, input.Kind, input.Required, input.Visibility));
        Assert.Equal([(RulesValue)false, (RulesValue)true], input.Options.Select(static option => option.Value));
        Assert.Equal(["Keep on top", "Put on bottom"], input.Options.Select(static option => option.Label));
        var shown = Assert.IsType<RulesMap>(input.Options[0].Details.Entries["card"]);
        Assert.Equal((RulesValue)top.Id, shown.Entries["id"]);
        Assert.Empty(RulesEngine.PassPriorityInputs(game, "p2"));

        AssertFails(RulesErrorCodes.InvalidScryChoice, RulesEngine.ApplyAction(game, TestGames.Action("pass", "p1", "pass_priority", GameState.OneEntryMap("scry_bottom", "yes"))));
        AssertFails(RulesErrorCodes.UnexpectedActionArgs, RulesEngine.ApplyAction(game, TestGames.Action("pass", "p1", "pass_priority", GameState.OneEntryMap("target_player_id", "p2"))));

        var bottomed = PassOthers(Pass(game, "p1", ("scry_bottom", true)));

        Assert.Equal(top.Id, bottomed.Players["p1"].Zones.Library[^1].Id);
        var applied = Assert.Single(Applied(bottomed, "scry"));
        Assert.Equal((RulesValue)true, Detail(applied, "moved_to_bottom"));
        Assert.Equal((RulesValue)top.Id, Detail(applied, "top_card_id"));

        var kept = PassOthers(Pass(game, "p1"));

        Assert.Equal(top.Id, kept.Players["p1"].Zones.Library[0].Id);
        Assert.Equal((RulesValue)false, Detail(Assert.Single(Applied(kept, "scry")), "moved_to_bottom"));
    }

    [Fact]
    [Rule("701.22a")]
    public void ScryWithAnEmptyLibraryAsksForNoChoice()
    {
        var game = WithTriggers("seed-scry-empty", TriggerPermanent(new ScryEffect(1)), p1Library: Copies("blank", 8));
        Assert.Empty(game.Players["p1"].Zones.Library);

        Assert.Empty(RulesEngine.PassPriorityInputs(game, "p1"));
        AssertFails(RulesErrorCodes.UnexpectedActionArgs, RulesEngine.ApplyAction(game, TestGames.Action("pass", "p1", "pass_priority", GameState.OneEntryMap("scry_bottom", true))));

        game = TestGames.PassPriorityRound(game);

        var applied = Assert.Single(Applied(game, "scry"));
        Assert.Equal((RulesValue)false, Detail(applied, "moved_to_bottom"));
        Assert.Equal(RulesValue.Null, Detail(applied, "top_card_id"));
    }

    [Fact]
    [Rule("603.3d")]
    [Rule("115.1d")]
    [Rule("701.13a")]
    public void ExileGraveyardTriggersRequireATargetPlayerChoice()
    {
        var game = WithTriggers("seed-target-player-choice", TriggerPermanent(new ExileGraveyardEffect("player")));
        game = TestGames.WithZone(game, "p2", Zone.Graveyard, TestCards.Cards("dead-1", "dead-2"));
        game = WithPlayer(game, "p4", static player => player with { HasLost = true });

        var input = Assert.Single(RulesEngine.PassPriorityInputs(game, "p1"));
        Assert.Equal(("target_player_id", "player", true, InputVisibility.Controller), (input.Key, input.Kind, input.Required, input.Visibility));
        Assert.Equal(["p1", "p2", "p3"], input.Options.Select(static option => option.Id));
        Assert.Equal((RulesValue)2L, input.Options[1].Details.Entries["graveyard_count"]);

        AssertFails(RulesErrorCodes.TargetPlayerRequired, RulesEngine.ApplyAction(game, Turn.TurnTestGames.Pass("p1")));
        AssertFails(RulesErrorCodes.InvalidTargetPlayer, RulesEngine.ApplyAction(game, TestGames.Action("pass", "p1", "pass_priority", GameState.OneEntryMap("target_player_id", "p4"))));
        AssertFails(RulesErrorCodes.InvalidTargetPlayer, RulesEngine.ApplyAction(game, TestGames.Action("pass", "p1", "pass_priority", GameState.OneEntryMap("target_player_id", 2L))));

        game = TestGames.ApplyAll(Pass(game, "p1", ("target_player_id", "p2")), Turn.TurnTestGames.Pass("p2"), Turn.TurnTestGames.Pass("p3"));

        Assert.Empty(game.Players["p2"].Zones.Graveyard);
        Assert.Equal(["dead-1", "dead-2"], CardIds(game.Players["p2"].Zones.Exile));
        Assert.All(game.Players["p2"].Zones.Exile, static card => Assert.Equal(Zone.Exile, card.Zone));
        var applied = Assert.Single(Applied(game, "exile_graveyard"));
        Assert.Equal((RulesValue)"p2", Detail(applied, "target_player_id"));
        Assert.Equal((RulesValue)2L, Detail(applied, "exiled_count"));
    }

    [Fact]
    [Rule("701.13a")]
    public void AGraveyardExileRecordsEachExiledCardConsecutivelyBeforeItsSummary()
    {
        var game = WithTriggers("seed-zone-graveyard-exile", TriggerPermanent(new ExileGraveyardEffect("player")));
        game = TestGames.WithZone(game, "p2", Zone.Graveyard, TestCards.Cards("dead-1", "dead-2"));
        var before = game;

        game = PassOthers(Pass(game, "p1", ("target_player_id", "p2")));

        var exiled = EventAssert.Since(game, before.Events.Count, GameEventTypes.ObjectZoneChanged);
        Assert.Equal(2, exiled.Length);
        EventAssert.ZoneChanged(exiled[0], "p2:graveyard:0", "dead-1", "p2", "p2", Zone.Graveyard, Zone.Exile, ZoneChangeReason.Exiled);
        EventAssert.ZoneChanged(exiled[1], "p2:graveyard:1", "dead-2", "p2", "p2", Zone.Graveyard, Zone.Exile, ZoneChangeReason.Exiled);
        var applied = Assert.Single(Applied(game, "exile_graveyard"));
        Assert.Equal([exiled[0].Index + 1, exiled[0].Index + 2], [exiled[1].Index, applied.Index]);
        Assert.All(exiled, gameEvent => Assert.Equal(applied.Cause, gameEvent.Cause));
        StateDifference.AssertCovered(before, game);
    }

    [Fact]
    [LibraryContract]
    public void ExileGraveyardWithoutAChosenPlayerDefers()
    {
        var game = WithTriggers("seed-target-player-missing", TriggerPermanent(new ExileGraveyardEffect("player")));
        var item = game.Stack[0];

        game = (game with { Stack = [] }).ResolveStackItem(item);

        Assert.Equal((RulesValue)DeferredEffectReasons.TargetPlayerMissing, Detail(Assert.Single(Deferred(game, "exile_graveyard")), "reason"));
    }
}
