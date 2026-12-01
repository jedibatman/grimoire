using System.Collections.Immutable;
using Grimoire.GameRules.Canonical;
using Grimoire.GameRules.Capabilities;
using Grimoire.GameRules.Engine;
using Grimoire.GameRules.Tests.Support;
using static Grimoire.GameRules.Tests.Engine.Resolution.ResolutionTestGames;
using static Grimoire.GameRules.Tests.Engine.Turn.TurnTestGames;

namespace Grimoire.GameRules.Tests.Engine.Resolution;

/// <summary>
/// Targets: legal target options, resolution-time rechecks, counterspells, Aura spells, and the
/// state-based actions targeted effects call for.
/// </summary>
public sealed class TargetTests
{
    private static readonly ObjectCharacteristics Bolt = SpellWith("Instant", new DamageEffect(3, "any_target", null));
    private static readonly ObjectCharacteristics Murder = SpellWith("Sorcery", new DestroyEffect("creature"));
    private static readonly ObjectCharacteristics Counterspell = SpellWith("Instant", new CounterSpellEffect("spell"));
    private static readonly ObjectCharacteristics Divination = SpellWith("Sorcery", new DrawCardsEffect(2, false, "controller", null));

    private static GameState TargetedSpellGame(string seed) =>
        MainPhase(seed, [Seat("p1", Copies("blank", 8)), Seat("p2", battlefield: [Card("bears", Creature(2, 2), name: "Grizzly Bears")]), Seat("p3"), Seat("p4")]);

    private static GameState CounterspellGame(string seed) =>
        WithHand(MainPhase(seed, Seats(Copies("blank", 8))), "p1", Card("counterspell", Counterspell, name: "Counterspell"), Card("divination", Divination, name: "Divination"));

    [Fact]
    [Rule("601.2c")]
    [Rule("701.8a")]
    [Rule("120.3a")]
    public void DestroyAndDamageSpellsOfferTheirLegalTargets()
    {
        var game = WithHand(TargetedSpellGame("seed-targets"), "p1", Card("bolt", Bolt, name: "Lightning Bolt"), Card("murder", Murder, name: "Murder"));

        Assert.Equal(["p1", "p2", "p3", "p4", "p2:battlefield:0"], TargetIds(game, "p1", "p1:hand:0"));
        Assert.Equal(["p2:battlefield:0"], TargetIds(game, "p1", "p1:hand:1"));
        var requirement = GameState.TargetRequirementOf(game.Players["p1"].Zones.Hand[1])!;
        Assert.Equal((TargetRequirementType.Creature, 1L, 1L), (requirement.Type, requirement.Min, requirement.Max));

        game = CastAndResolve(game, "p1:hand:1", ObjectTarget("p2:battlefield:0"));

        Assert.Empty(game.Players["p2"].Zones.Battlefield);
        Assert.Equal("p2:battlefield:0", Assert.Single(game.Players["p2"].Zones.Graveyard).Id);
        Assert.Equal(["murder"], CardIds(game.Players["p1"].Zones.Graveyard));

        game = CastAndResolve(game, "p1:hand:0", PlayerTarget("p2"));

        Assert.Equal(37, game.Players["p2"].Life);
        var applied = Assert.Single(Applied(game, "damage"));
        Assert.Equal(("p2", (RulesValue)"player"), (applied.PlayerId, Detail(applied, "target_type")));
    }

    [Fact]
    [LibraryContract]
    public void TargetRequirementsAreSingleTargetAndUnsupportedOtherwise()
    {
        var mixed = TestCards.Card("mixed", characteristics: SpellWith("Sorcery", new DestroyEffect("creature"), new DamageEffect(1, "any_target", null)));
        var unknown = TestCards.Card("unknown", characteristics: SpellWith("Sorcery", new DestroyEffect("land")));
        var game = WithHand(TargetedSpellGame("seed-target-shapes"), "p1", mixed, unknown, Card("divination", Divination));

        var multiple = GameState.TargetRequirementOf(game.Players["p1"].Zones.Hand[0])!;
        var unsupported = GameState.TargetRequirementOf(game.Players["p1"].Zones.Hand[1])!;

        Assert.Equal((TargetRequirementType.Unsupported, 0L, 0L), (multiple.Type, multiple.Min, multiple.Max));
        Assert.Equal((TargetRequirementType.Unsupported, 0L, 0L), (unsupported.Type, unsupported.Min, unsupported.Max));
        Assert.Empty(game.TargetOptions("p1", multiple));
        Assert.Null(GameState.TargetRequirementOf(game.Players["p1"].Zones.Hand[2]));
    }

    [Fact]
    [LibraryContract]
    public void TargetIdentityIsTypedAndAForgedTargetTypeNeverResolves()
    {
        // The cast-time rejection of a forged target (illegal_target) belongs to the cast family.
        var game = WithHand(TargetedSpellGame("seed-typed-targets"), "p1", Card("bolt", Bolt, name: "Lightning Bolt"));

        Assert.Contains(PlayerTarget("p2"), TargetOptions(game, "p1", "p1:hand:0"));
        Assert.DoesNotContain(ObjectTarget("p2"), TargetOptions(game, "p1", "p1:hand:0"));

        game = CastAndResolve(game, "p1:hand:0", ObjectTarget("p2"));

        Assert.Equal(40, game.Players["p2"].Life);
        Assert.Equal((RulesValue)"target_missing", Detail(Assert.Single(Deferred(game, "damage")), "reason"));
    }

    [Fact]
    [Rule("701.6a")]
    public void CounterspellTargetsAStackSpellAndMovesItToTheGraveyard()
    {
        var game = Cast(CounterspellGame("seed-counterspell"), "p1", "p1:hand:1");
        var targetId = Assert.Single(game.Stack).Id;
        Assert.Equal("p1:hand:1", game.Stack[0].SourceObjectId);
        Assert.Equal([StackTarget(targetId)], TargetOptions(game, "p1", "p1:hand:0"));

        game = Cast(game, "p1", "p1:hand:0", StackTarget(targetId));
        game = TestGames.PassPriorityRound(game);

        Assert.Empty(game.Stack);
        Assert.Equal(["counterspell", "divination"], CardIds(game.Players["p1"].Zones.Graveyard));
        Assert.Equal((RulesValue)targetId, Detail(Assert.Single(Applied(game, "counter_spell")), "target_id"));
        Assert.Empty(Events(game, GameEventTypes.CardDrawn).Where(static gameEvent => Detail(gameEvent, "source") == (RulesValue)"effect"));
    }

    [Fact]
    [Rule("601.2c")]
    [Rule("608.2b")]
    public void CounterspellOnlyTargetsSpells()
    {
        var game = CounterspellGame("seed-counterspell-ability");
        game = WithBattlefield(game, "p1", Card("scry-permanent", Typed("Artifact") with { Abilities = [new TriggeredAbility("enters_battlefield", "self", new ScryEffect(1))] }));
        game = game.PutEntersBattlefieldTriggersOnStack(game.Players["p1"].Zones.Battlefield[0], EventCause.PlayerAction("p1", null));
        var triggerId = Assert.Single(game.Stack).Id;

        Assert.Empty(TargetOptions(game, "p1", "p1:hand:0"));

        game = Cast(game, "p1", "p1:hand:0", StackTarget(triggerId));
        game = TestGames.PassPriorityRound(game);

        Assert.Equal(triggerId, Assert.Single(game.Stack).Id);
        Assert.Equal((RulesValue)"target_missing", Detail(Assert.Single(Deferred(game, "counter_spell")), "reason"));
    }

    [Fact]
    [Rule("400.7")]
    [Rule("701.8a")]
    public void ASecondRemovalEffectOnAGoneTargetDefers()
    {
        var game = WithHand(TargetedSpellGame("seed-double-removal"), "p1",
            Card("double-removal", SpellWith("Instant", new DestroyEffect("creature"), new ExileEffect("creature", null))));

        game = CastAndResolve(game, "p1:hand:0", ObjectTarget("p2:battlefield:0"));

        Assert.Equal("p2:battlefield:0", Assert.Single(game.Players["p2"].Zones.Graveyard).Id);
        Assert.Empty(game.Players["p2"].Zones.Exile);
        Assert.Single(Applied(game, "destroy"));
        Assert.Equal((RulesValue)"target_missing", Detail(Assert.Single(Deferred(game, "exile")), "reason"));
    }

    [Fact]
    [Rule("608.2b")]
    public void TargetedEffectsRecheckTargetLegalityAtResolution()
    {
        var game = WithHand(TargetedSpellGame("seed-missing-target"), "p1", Card("murder", Murder, name: "Murder"));
        game = Cast(game, "p1", "p1:hand:0", ObjectTarget("p2:battlefield:0"));
        game = WithBattlefield(game, "p2");

        game = TestGames.PassPriorityRound(game);

        Assert.Equal((RulesValue)"target_missing", Detail(Assert.Single(Deferred(game, "destroy")), "reason"));
        Assert.Empty(Applied(game, "destroy"));
        Assert.Equal(["murder"], CardIds(game.Players["p1"].Zones.Graveyard));
    }

    [Fact]
    [Rule("303.4a")]
    [Rule("608.3c")]
    [Rule("613.1f")]
    [Rule("613.4c")]
    public void AuraSpellsTargetCreaturesAndResolveAttachedWithStaticModifiers()
    {
        var aura = Card("simple-aura", AuraSpell(TestCards.HostPowerToughness(1, 1), TestCards.HostKeywords("flying")), name: "Simple Aura");
        var game = WithHand(TargetedSpellGame("seed-simple-aura"), "p1", aura);
        Assert.Equal(["p2:battlefield:0"], TargetIds(game, "p1", "p1:hand:0"));

        game = CastAndResolve(game, "p1:hand:0", ObjectTarget("p2:battlefield:0"));

        var resolved = Assert.Single(game.Players["p1"].Zones.Battlefield);
        Assert.Equal(("simple-aura", Zone.Battlefield, "p2:battlefield:0"), (resolved.CardId, resolved.Zone, resolved.AttachedToId));
        var host = Assert.Single(game.Players["p2"].Zones.Battlefield);
        Assert.Equal((2L, 2L), (host.Characteristics.Power, host.Characteristics.Toughness));
        var view = Assert.Single(RulesEngine.View(game, Viewer.Public).Players["p2"].Zones.Battlefield);
        Assert.Equal((3L, 3L), (view.Power, view.Toughness));
        Assert.Equal(["flying"], view.Keywords);
        Assert.Empty(Events(game, GameEventTypes.CapabilityEffectDeferred));
        Assert.Equal((RulesValue)"p2:battlefield:0", Detail(Assert.Single(Applied(game, "attachment")), "target_id"));
        var resolution = Assert.Single(Events(game, GameEventTypes.StackItemResolved));
        Assert.Equal((Zone?)Zone.Battlefield, resolution.Zone);
        Assert.Equal((RulesValue)"p2:battlefield:0", Detail(resolution, "attached_to_id"));
    }

    [Fact]
    [Rule("608.2b")]
    [Rule("608.3b")]
    public void AuraSpellsGoToTheGraveyardWhenTheirCreatureTargetIsGone()
    {
        var game = WithHand(TargetedSpellGame("seed-simple-aura-target-gone"), "p1", Card("simple-aura", AuraSpell(), name: "Simple Aura"));
        game = Cast(game, "p1", "p1:hand:0", ObjectTarget("p2:battlefield:0"));
        game = WithBattlefield(game, "p2");

        game = TestGames.PassPriorityRound(game);

        Assert.Empty(game.Players["p1"].Zones.Battlefield);
        var aura = Assert.Single(game.Players["p1"].Zones.Graveyard);
        Assert.Equal(("simple-aura", Zone.Graveyard), (aura.CardId, aura.Zone));
        Assert.Null(aura.AttachedToId);
        Assert.Equal((RulesValue)"target_missing", Detail(Assert.Single(Deferred(game, "attachment")), "reason"));
        Assert.Empty(Applied(game, "attachment"));
        Assert.Equal((RulesValue)"target_missing", Detail(Assert.Single(Events(game, GameEventTypes.StackItemResolved)), "resolution"));
    }

    [Fact]
    [Rule("704.5f")]
    [Rule("704.5m")]
    [Rule("117.5")]
    public void AuraResolutionAppliesStateBasedActionsBeforePriorityResumes()
    {
        var shrinking = Card("shrinking-aura", AuraSpell(TestCards.HostPowerToughness(-2, -2)), name: "Shrinking Aura");
        var game = WithHand(TargetedSpellGame("seed-shrinking-aura-sba"), "p1", shrinking);

        game = CastAndResolve(game, "p1:hand:0", ObjectTarget("p2:battlefield:0"));

        Assert.Empty(game.Players["p1"].Zones.Battlefield);
        var aura = Assert.Single(game.Players["p1"].Zones.Graveyard);
        Assert.Equal(("shrinking-aura", Zone.Graveyard), (aura.CardId, aura.Zone));
        Assert.Null(aura.AttachedToId);
        Assert.Equal(["bears"], CardIds(game.Players["p2"].Zones.Graveyard));
        Assert.Empty(game.Players["p2"].Zones.Battlefield);
        Assert.Contains(
            Events(game, GameEventTypes.StateBasedActionApplied),
            static gameEvent => gameEvent.ObjectId == "p2:battlefield:0" && Detail(gameEvent, "action") == (RulesValue)"creature_zero_toughness");
        var action = Assert.Single(AttachmentActions(game));
        Assert.Equal("p1:hand:0", action.ObjectId);
        Assert.Equal((RulesValue)"attachment_put_into_graveyard", Detail(action, "action"));
        Assert.Equal((RulesValue)"missing_attachment_host", Detail(action, "reason"));
    }

    [Fact]
    [Rule("608.2b")]
    public void CounterspellRechecksItsStackTargetAtResolution()
    {
        var game = Cast(CounterspellGame("seed-counterspell-missing-target"), "p1", "p1:hand:1");
        var targetId = game.Stack[0].Id;
        game = Cast(game, "p1", "p1:hand:0", StackTarget(targetId));
        game = game with { Stack = [.. game.Stack.Where(item => item.Id != targetId)] };

        game = TestGames.PassPriorityRound(game);

        Assert.Equal((RulesValue)"target_missing", Detail(Assert.Single(Deferred(game, "counter_spell")), "reason"));
        Assert.Empty(Applied(game, "counter_spell"));
        Assert.Equal(["counterspell"], CardIds(game.Players["p1"].Zones.Graveyard));
    }

    [Fact]
    [Rule("903.9a")]
    public void CounterspellCannotBypassTheCommanderReplacementForACommanderSpell()
    {
        var commander = Card("test-commander", Typed("Creature") with { IsCastable = true }, commanderDesignationId: "p1:commander:0", name: "Test Commander");
        var seats = ImmutableArray.Create(Seat("p1", Copies("blank", 8), commanders: [commander]), Seat("p2"), Seat("p3"), Seat("p4"));
        var game = WithHand(MainPhase("seed-counter-commander", seats), "p1", Card("counterspell", Counterspell, name: "Counterspell"));
        game = Cast(game, "p1", "p1:command:0", sourceZone: Zone.Command);
        var commanderItemId = game.Stack[0].Id;
        Assert.Equal([StackTarget(commanderItemId)], TargetOptions(game, "p1", "p1:hand:0"));

        game = CastAndResolve(game, "p1:hand:0", StackTarget(commanderItemId));

        var remaining = Assert.Single(game.Stack);
        Assert.Equal((commanderItemId, "p1:command:0"), (remaining.Id, remaining.SourceObjectId));
        Assert.Equal(["counterspell"], CardIds(game.Players["p1"].Zones.Graveyard));
        var deferred = Assert.Single(Deferred(game, "counter_spell"));
        Assert.Equal((RulesValue)DeferredEffectReasons.CommanderReplacementRequired, Detail(deferred, "reason"));
        Assert.Equal((RulesValue)"p1:commander:0", Detail(deferred, "commander_designation_id"));
        Assert.Equal((RulesValue)commanderItemId, Detail(deferred, "target_id"));
    }

    [Fact]
    [Rule("903.9a")]
    [Rule("121.1")]
    public void CounteringACommanderSpellDefersOnlyTheCounterAndTheItemsOtherEffectsStillResolve()
    {
        var denial = SpellWith("Instant", new CounterSpellEffect("spell"), new DrawCardsEffect(1, false, "controller", null));
        var commander = Card("test-commander", Typed("Creature") with { IsCastable = true }, commanderDesignationId: "p1:commander:0", name: "Test Commander");
        var seats = ImmutableArray.Create(Seat("p1", Copies("blank", 12), commanders: [commander]), Seat("p2"), Seat("p3"), Seat("p4"));
        var game = WithHand(MainPhase("seed-counter-draw-commander", seats), "p1", Card("denial", denial, name: "Counter And Draw"));
        game = Cast(game, "p1", "p1:command:0", sourceZone: Zone.Command);
        var commanderItemId = game.Stack[0].Id;
        var handBefore = game.Players["p1"].Zones.Hand.Length;

        game = CastAndResolve(game, "p1:hand:0", StackTarget(commanderItemId));

        Assert.Equal(commanderItemId, Assert.Single(game.Stack).Id);
        Assert.Equal(["denial"], CardIds(game.Players["p1"].Zones.Graveyard));
        var deferred = Assert.Single(Deferred(game, "counter_spell"));
        Assert.Equal((RulesValue)DeferredEffectReasons.CommanderReplacementRequired, Detail(deferred, "reason"));
        Assert.Equal((RulesValue)commanderItemId, Detail(deferred, "target_id"));
        Assert.Empty(Applied(game, "counter_spell"));
        Assert.Equal((RulesValue)1L, Detail(Assert.Single(Applied(game, "draw_cards")), "amount"));
        Assert.Equal(handBefore, game.Players["p1"].Zones.Hand.Length);
    }

    [Fact]
    [Rule("608.2")]
    [Rule("120.3a")]
    [Rule("119.3")]
    public void ASpellsEffectEventsCarryItsStackItemCause()
    {
        var game = WithHand(TargetedSpellGame("seed-cause-spell"), "p1", Card("bolt", Bolt));

        game = CastAndResolve(game, "p1:hand:0", PlayerTarget("p2"));

        var stackItemId = SpellStackItemId(game);
        CauseAssert.Is(Assert.Single(Events(game, GameEventTypes.SpellCast)).Cause, EventCauseKind.PlayerAction, "p1", sourceObjectId: "p1:hand:0", sourceCardId: "bolt");
        CauseAssert.Is(Assert.Single(Applied(game, "damage")).Cause, EventCauseKind.StackItem, "p1", stackItemId, "p1:hand:0", "bolt", "damage");
        CauseAssert.Is(game.Players["p2"].LifeLossCause, EventCauseKind.StackItem, "p1", stackItemId, "p1:hand:0", "bolt", "damage");
        CauseAssert.Is(Assert.Single(Events(game, GameEventTypes.StackItemResolved)).Cause, EventCauseKind.StackItem, "p1", stackItemId, "p1:hand:0", "bolt");
    }

    [Fact]
    [Rule("120.3e")]
    [Rule("704.5g")]
    public void ACreatureKilledByASpellsDamageCarriesTheSpellAsItsOrigin()
    {
        var game = WithHand(TargetedSpellGame("seed-cause-creature-death"), "p1", Card("bolt", Bolt));

        game = CastAndResolve(game, "p1:hand:0", ObjectTarget("p2:battlefield:0"));

        var death = Assert.Single(Events(game, GameEventTypes.StateBasedActionApplied), static gameEvent => gameEvent.ObjectId == "p2:battlefield:0");
        CauseAssert.Is(CauseAssert.StateBased(death.Cause), EventCauseKind.StackItem, "p1", SpellStackItemId(game), "p1:hand:0", "bolt", "damage");
        Assert.Null(Assert.Single(game.Players["p2"].Zones.Graveyard).DamageCause);
    }

    [Fact]
    [Rule("120.3a")]
    [Rule("704.5a")]
    public void APlayerBurnedToZeroLifeCarriesTheSpellAsTheLossOrigin()
    {
        var game = WithHand(TargetedSpellGame("seed-cause-burn"), "p1", Card("bolt", Bolt));
        game = WithPlayer(game, "p2", static player => player with { Life = 3 });

        game = CastAndResolve(game, "p1:hand:0", PlayerTarget("p2"));

        var loss = Assert.Single(
            Events(game, GameEventTypes.StateBasedActionApplied),
            static gameEvent => gameEvent.PlayerId == "p2" && Detail(gameEvent, "action") == (RulesValue)"player_lost");
        CauseAssert.Is(CauseAssert.StateBased(loss.Cause), EventCauseKind.StackItem, "p1", SpellStackItemId(game), "p1:hand:0", "bolt", "damage");
    }

    [Fact]
    [Rule("120.3e")]
    [Rule("514.2")]
    public void DamageWearingOffClearsItsRecordedCause()
    {
        var seats = ImmutableArray.Create(Seat("p1", Copies("blank", 8)), Seat("p2", battlefield: [Card("ox", Creature(1, 5), name: "Ox")]), Seat("p3"), Seat("p4"));
        var game = WithHand(MainPhase("seed-cause-damage-wears-off", seats), "p1", Card("bolt", Bolt));

        game = CastAndResolve(game, "p1:hand:0", ObjectTarget("p2:battlefield:0"));

        var ox = Battlefield(game, "p2", "p2:battlefield:0");
        Assert.Equal(3, ox.Damage);
        CauseAssert.Is(ox.DamageCause, EventCauseKind.StackItem, "p1", SpellStackItemId(game), "p1:hand:0", "bolt", "damage");

        game = TestGames.PassPriorityRound(AtStep(game, TurnPhase.Ending, TurnStep.EndStep));

        ox = Battlefield(game, "p2", "p2:battlefield:0");
        Assert.Equal((0L, (EventCause?)null), (ox.Damage, ox.DamageCause));
    }

    [Fact]
    [Rule("701.8a")]
    public void ADestroyEffectRecordsTheDestroyedCreatureBeforeItsSummary()
    {
        var game = Cast(WithHand(TargetedSpellGame("seed-zone-destroy"), "p1", Card("murder", Murder)), "p1", "p1:hand:0", ObjectTarget("p2:battlefield:0"));
        var before = game;

        game = TestGames.PassPriorityRound(game);

        var destroyed = EventAssert.ZoneChangeOf(game, "p2:battlefield:0", before.Events.Count);
        EventAssert.ZoneChanged(destroyed, "p2:battlefield:0", "bears", "p2", "p2", Zone.Battlefield, Zone.Graveyard, ZoneChangeReason.Destroyed);
        var applied = Assert.Single(Applied(game, "destroy"));
        Assert.Equal((applied.Cause, destroyed.Index + 1), (destroyed.Cause, applied.Index));
        CauseAssert.Is(destroyed.Cause, EventCauseKind.StackItem, "p1", before.Stack[0].Id, "p1:hand:0", "murder", "destroy");
        StateDifference.AssertCovered(before, game);
    }

    [Fact]
    [Rule("701.6a")]
    public void ACounteredSpellIsRecordedMovingFromTheStackToTheGraveyard()
    {
        var game = Cast(CounterspellGame("seed-zone-counter"), "p1", "p1:hand:1");
        var targetId = Assert.Single(game.Stack).Id;
        game = Cast(game, "p1", "p1:hand:0", StackTarget(targetId));
        var before = game;

        game = TestGames.PassPriorityRound(game);

        var countered = EventAssert.ZoneChangeOf(game, "p1:hand:1", before.Events.Count);
        EventAssert.ZoneChanged(countered, "p1:hand:1", "divination", "p1", "p1", Zone.Stack, Zone.Graveyard, ZoneChangeReason.Countered);
        var applied = Assert.Single(Applied(game, "counter_spell"));
        Assert.Equal((applied.Cause, countered.Index + 1), (countered.Cause, applied.Index));
        var resolved = EventAssert.ZoneChangeOf(game, "p1:hand:0", before.Events.Count);
        EventAssert.ZoneChanged(resolved, "p1:hand:0", "counterspell", "p1", "p1", Zone.Stack, Zone.Graveyard, ZoneChangeReason.Resolved);
        StateDifference.AssertCovered(before, game);
    }

    [Fact]
    [Rule("120.3a")]
    [Rule("119.3")]
    public void ADamageEffectOnAPlayerRecordsTheDamageThenTheLifeLossBeforeItsSummary()
    {
        var game = Cast(WithHand(TargetedSpellGame("seed-damage-player"), "p1", Card("bolt", Bolt)), "p1", "p1:hand:0", PlayerTarget("p2"));
        var before = game;

        game = TestGames.PassPriorityRound(game);

        var damage = Assert.Single(EventAssert.Since(game, before.Events.Count, GameEventTypes.DamageDealt));
        EventAssert.DamagedPlayer(damage, "p2", 3, combat: false);
        var lost = Assert.Single(EventAssert.Since(game, before.Events.Count, GameEventTypes.LifeLost));
        EventAssert.LifeChanged(lost, GameEventTypes.LifeLost, "p2", 3);
        var applied = Assert.Single(Applied(game, "damage"));
        Assert.Equal((damage.Index + 1, damage.Index + 2), (lost.Index, applied.Index));
        Assert.All([damage.Cause, lost.Cause], cause => Assert.Equal(applied.Cause, cause));
        StateDifference.AssertCovered(before, game);
    }

    [Fact]
    [Rule("120.3e")]
    [Rule("704.5g")]
    public void ASpellDamageDeathRecordsTheDamageAndTheMoveWithTheirCauses()
    {
        var game = Cast(WithHand(TargetedSpellGame("seed-zone-spell-damage-death"), "p1", Card("bolt", Bolt)), "p1", "p1:hand:0", ObjectTarget("p2:battlefield:0"));
        var before = game;

        game = TestGames.PassPriorityRound(game);

        var damage = Assert.Single(EventAssert.Since(game, before.Events.Count, GameEventTypes.DamageDealt));
        EventAssert.DamagedObject(damage, "p2:battlefield:0", "bears", "p2", 3, combat: false);
        CauseAssert.Is(damage.Cause, EventCauseKind.StackItem, "p1", before.Stack[0].Id, "p1:hand:0", "bolt", "damage");
        var died = EventAssert.ZoneChangeOf(game, "p2:battlefield:0", before.Events.Count);
        EventAssert.ZoneChanged(died, "p2:battlefield:0", "bears", "p2", "p2", Zone.Battlefield, Zone.Graveyard, ZoneChangeReason.LethalDamage);
        Assert.Equal(damage.Cause, CauseAssert.StateBased(died.Cause));
        StateDifference.AssertCovered(before, game);
    }

    /// <summary>The stack item identifier of the game's one cast spell.</summary>
    private static string SpellStackItemId(GameState game) =>
        Assert.IsType<RulesText>(Detail(Assert.Single(Events(game, GameEventTypes.SpellCast)), "stack_item_id")).Value;

    [Fact]
    [Rule("117.5")]
    [Rule("120.3a")]
    [Rule("704.5a")]
    [Rule("704.5g")]
    [Rule("800.4a")]
    public void DamageEffectsApplyStateBasedActionsBeforePriorityResumes()
    {
        var opponent = WithHand(TargetedSpellGame("seed-damage-sba"), "p1", Card("bolt", Bolt));
        opponent = WithPlayer(opponent, "p2", static player => player with { Life = 3 });

        opponent = CastAndResolve(opponent, "p1:hand:0", PlayerTarget("p2"));

        Assert.True(opponent.Players["p2"].HasLost);
        Assert.Equal("p1", opponent.PriorityPlayerId);
        Assert.Contains(
            Events(opponent, GameEventTypes.StateBasedActionApplied),
            static gameEvent => gameEvent.PlayerId == "p2" && Detail(gameEvent, "action") == (RulesValue)"player_lost");

        var self = WithHand(TargetedSpellGame("seed-self-damage-sba"), "p1", Card("bolt", Bolt));
        self = WithPlayer(self, "p1", static player => player with { Life = 3 });

        self = CastAndResolve(self, "p1:hand:0", PlayerTarget("p1"));

        Assert.True(self.Players["p1"].HasLost);
        Assert.Empty(self.Players["p1"].Zones.Graveyard);
        Assert.Equal("p2", self.PriorityPlayerId);

        var creature = WithHand(TargetedSpellGame("seed-creature-damage-sba"), "p1", Card("bolt", Bolt));

        creature = CastAndResolve(creature, "p1:hand:0", ObjectTarget("p2:battlefield:0"));

        Assert.Empty(creature.Players["p2"].Zones.Battlefield);
        Assert.Equal("p2:battlefield:0", Assert.Single(creature.Players["p2"].Zones.Graveyard).Id);
    }

    [Fact]
    [Rule("702.12b")]
    [Rule("704.5f")]
    [Rule("704.5g")]
    public void IndestructibleCreaturesSurviveLethalDamageButNotZeroToughness()
    {
        var game = WithHand(TargetedSpellGame("seed-indestructible-sba"), "p1", Card("bolt", Bolt));
        game = WithBattlefield(game, "p2", Card("indestructible-creature", TestCards.Creature(2, 2) with { Effects = [new IndestructibleEffect()] }));

        game = CastAndResolve(game, "p1:hand:0", ObjectTarget("p2:battlefield:0"));

        var survivor = Assert.Single(game.Players["p2"].Zones.Battlefield);
        Assert.Equal(("indestructible-creature", 3L), (survivor.CardId, survivor.Damage));
        Assert.Empty(game.Players["p2"].Zones.Graveyard);

        game = EditBattlefield(game, "p2", "p2:battlefield:0", static card => card with { Characteristics = card.Characteristics with { Toughness = 0 } });
        game = game.CheckStateBasedActions();

        Assert.Empty(game.Players["p2"].Zones.Battlefield);
        Assert.Equal(["indestructible-creature"], CardIds(game.Players["p2"].Zones.Graveyard));
    }

    [Fact]
    [Rule("702.12b")]
    public void DestroyingAnIndestructiblePermanentIsPreventedAndRecorded()
    {
        var game = WithHand(TargetedSpellGame("seed-destroy-indestructible"), "p1", Card("murder", Murder));
        game = WithBattlefield(game, "p2", Card("indestructible-creature", Indestructible(2, 2)));

        game = CastAndResolve(game, "p1:hand:0", ObjectTarget("p2:battlefield:0"));

        Assert.Equal(["indestructible-creature"], CardIds(game.Players["p2"].Zones.Battlefield));
        Assert.Equal((RulesValue)"indestructible", Detail(Assert.Single(Applied(game, "destroy")), "prevented_by"));
    }

    [Fact]
    [Rule("119.3")]
    public void UnmodeledEffectsAreDeferredWithTheirReason()
    {
        var game = WithHand(
            TargetedSpellGame("seed-unmodeled"),
            "p1",
            Card("odd-spell", SpellWith("Sorcery", new LoseLifeEffect(1, "controller"), new ScryEffect(2), new CostReductionEffect("everything", 1), new DynamicDamageEffect("x", "all_creatures"))));

        game = CastAndResolve(game, "p1:hand:0");

        Assert.Equal(39, game.Players["p1"].Life);
        Assert.Equal(
            ["scry", "cost_reduction", "dynamic_damage"],
            Events(game, GameEventTypes.CapabilityEffectDeferred).Select(static gameEvent => ((RulesText)Detail(gameEvent, "effect")).Value));
        Assert.All(
            Events(game, GameEventTypes.CapabilityEffectDeferred),
            static gameEvent => Assert.Equal((RulesValue)DeferredEffectReasons.TargetOrEffectNotModeled, Detail(gameEvent, "reason")));
    }
}
