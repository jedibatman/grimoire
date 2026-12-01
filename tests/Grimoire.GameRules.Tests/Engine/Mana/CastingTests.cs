using System.Collections.Immutable;
using Grimoire.GameRules.Canonical;
using Grimoire.GameRules.Capabilities;
using Grimoire.GameRules.Engine;
using Grimoire.GameRules.Tests.Support;
using static Grimoire.GameRules.Tests.Engine.Mana.ManaTestGames;
using static Grimoire.GameRules.Tests.Engine.Turn.TurnTestGames;

namespace Grimoire.GameRules.Tests.Engine.Mana;

/// <summary>
/// Casting from the hand and the command zone: library-card inputs, commander tax, and command-zone
/// guards, X costs, and the spell resolving.
/// </summary>
public sealed class CastingTests
{
    private const string Designation = "p1:commander:0";

    [Fact]
    [Rule("608.3a")]
    [Rule("614.1d")]
    public void APermanentSpellMarkedEntersTappedResolvesTapped()
    {
        var rock = new ObjectCharacteristics
        {
            IsCastable = true,
            CardTypes = ["Artifact"],
            EntersTapped = true,
            Effects = [new EntersTappedEffect()],
            Abilities = [TapFor(Produce("C"))],
        };
        var game = TestGames.WithZone(MainPhase(seed: "seed-tapped-permanent"), "p1", Zone.Hand, TestCards.Card("test-rock", "Test Rock", rock));

        game = PassRoundLegal(AssertSuccess(ApplyLegal(game, "p1", "cast:p1:hand:0")));

        var placed = Assert.Single(game.Players["p1"].Zones.Battlefield);
        Assert.Equal(("p1:hand:0", Zone.Battlefield, true), (placed.Id, placed.Zone, placed.Tapped));
        Assert.Empty(EventsOfType(game, GameEventTypes.CapabilityEffectDeferred));
    }

    [Fact]
    [Rule("608.3a")]
    [Rule("604.1")]
    public void CapabilityDerivedUnwindingClockResolvesWithItsStaticUntap()
    {
        var bundle = DerivedBundle(Snapshot("Unwinding Clock", "Untap all artifacts you control during each other player's untap step.", "Artifact", ["Artifact"], manaCost: "{4}"));
        var game = WithPool(Place(MainPhase(bundle, "seed-unwinding-clock"), bundle, "p1", Zone.Hand, TestCards.Card("unwinding-clock")), "p1", new ManaPool { Colorless = 4 });
        var cast = RulesEngine.LegalActions(game, "p1", Viewer.Seat("p1")).First(static action => action.Type == ActionTypes.CastSpell);

        game = PassRoundLegal(AssertSuccess(ApplyLegal(game, "p1", cast.Id)));

        // The untap-step behavior is covered by TurnTests.StaticArtifactUntapEffectsUntapControllerArtifactsOnOtherPlayersTurns.
        Assert.Empty(EventsOfType(game, GameEventTypes.CapabilityEffectDeferred));
        var clock = Assert.Single(game.Players["p1"].Zones.Battlefield);
        Assert.Equal(("unwinding-clock", "Unwinding Clock"), (clock.CardId, clock.Characteristics.Capability?.Name));
        Assert.Equal([new StaticUntapEffect("controller_artifacts", "each_other_player_untap_step")], clock.Characteristics.Effects);
    }

    [Fact]
    [Rule("601.2h")]
    [Rule("701.23a")]
    [Rule("701.23b")]
    [Rule("701.24a")]
    [Rule("608.2n")]
    public void CapabilityDerivedNaturesLoreCastsWithAnExplicitForestChoice()
    {
        var bundle = DerivedBundle(Snapshot("Nature's Lore", "Search your library for a Forest card, put that card onto the battlefield, then shuffle.",
            "Sorcery", ["Sorcery"], manaCost: "{1}{G}"));
        var game = Place(MainPhase(bundle, "seed-forest-search"), bundle, "p1", Zone.Hand, TestCards.Card("nature-s-lore"));
        game = TestGames.WithZone(game, "p1", Zone.Library,
            LandPlayTests.SubtypeLand("stomping-ground", "Mountain", "Forest"),
            TestCards.Card("basic-forest", "Forest", TestCards.BasicLand("Forest")),
            TestCards.Card("basic-island", "Island", TestCards.BasicLand("Island")));
        game = WithPool(game, "p1", new ManaPool { Green = 1, Colorless = 1 });

        var cast = LegalAction(game, "p1", "cast:p1:hand:0");
        Assert.Equal(["library_card_id"], cast.InputKeys);
        var input = Assert.Single(cast.Inputs);
        Assert.Equal(("library_card_id", "library_card", InputVisibility.Controller), (input.Key, input.Kind, input.Visibility));
        Assert.Equal(["p1:library:0", "p1:library:1"], input.Options.Select(static option => option.Id));
        Assert.False(input.Required);
        Assert.Null(Assert.Single(AssertSuccess(ApplyLegal(game, "p1", cast.Id)).Stack).Payload.SelectedLibraryCardId);
        AssertFails(RulesErrorCodes.InvalidLibraryCardChoice, ApplyLegal(game, "p1", cast.Id, ("library_card_id", 0L)));
        AssertFails(RulesErrorCodes.InvalidLibraryCardChoice, ApplyLegal(game, "p1", cast.Id, ("library_card_id", "p1:library:2")));

        game = AssertSuccess(ApplyLegal(game, "p1", cast.Id, ("library_card_id", "p1:library:0")));

        var item = Assert.Single(game.Stack);
        Assert.Equal((StackItemType.Spell, "nature-s-lore", "p1:library:0"), (item.Type, item.Card!.CardId, item.Payload.SelectedLibraryCardId));
        Assert.Equal(0, ManaPayment.Total(Pool(game, "p1")));

        game = ResolveSearch(game, "p1:library:0", "stomping-ground", tapped: false);
        Assert.Equal(["nature-s-lore"], game.Players["p1"].Zones.Graveyard.Select(static card => card.CardId));
    }

    [Fact]
    [Rule("601.2a")]
    [Rule("608.3")]
    public void APermanentSpellRecordsItsCastAndItsResolutionOntoTheBattlefield()
    {
        var bear = TestCards.Creature(2, 2) with { IsCastable = true };
        var game = TestGames.WithZone(MainPhase(seed: "seed-zone-cast"), "p1", Zone.Hand, TestCards.Card("bear", "Bear", bear));
        var before = game;

        game = AssertSuccess(ApplyLegal(game, "p1", "cast:p1:hand:0"));

        Assert.Equal([GameEventTypes.ObjectZoneChanged, GameEventTypes.SpellCast], EventAssert.TypesSince(game, before.Events.Count));
        var cast = EventAssert.ZoneChangeOf(game, "p1:hand:0", before.Events.Count);
        EventAssert.ZoneChanged(cast, "p1:hand:0", "bear", "p1", "p1", Zone.Hand, Zone.Stack, ZoneChangeReason.Cast);
        CauseAssert.Is(cast.Cause, EventCauseKind.PlayerAction, "p1", sourceObjectId: "p1:hand:0", sourceCardId: "bear");
        StateDifference.AssertCovered(before, game);
        var stackItemId = Assert.Single(game.Stack).Id;
        var onStack = game;

        game = PassRoundLegal(game);

        var resolved = EventAssert.ZoneChangeOf(game, "p1:hand:0", onStack.Events.Count);
        EventAssert.ZoneChanged(resolved, "p1:hand:0", "bear", "p1", "p1", Zone.Stack, Zone.Battlefield, ZoneChangeReason.Resolved);
        CauseAssert.Is(resolved.Cause, EventCauseKind.StackItem, "p1", stackItemId, "p1:hand:0", "bear");
        Assert.Equal(resolved.Index + 1, Assert.Single(EventAssert.Since(game, onStack.Events.Count, GameEventTypes.StackItemResolved)).Index);
        StateDifference.AssertCovered(onStack, game);
    }

    [Fact]
    [Rule("601.2a")]
    [Rule("903.8")]
    public void ACommanderCastFromTheCommandZoneIsRecordedBeforeTheCommanderCast()
    {
        var game = TestGames.WithZone(CommanderGame("seed-zone-cast-commander"), "p1", Zone.Battlefield,
            TestCards.Card("test-rock", "Test Rock", Permanent([TapFor(Produce("C", 2))])));
        game = AssertSuccess(ApplyLegal(game, "p1", "activate_mana:p1:battlefield:0:0"));
        var before = game;

        game = AssertSuccess(ApplyLegal(game, "p1", "cast_commander:p1:command:0"));

        Assert.Equal(
            [GameEventTypes.ObjectZoneChanged, GameEventTypes.CommanderCastRecorded, GameEventTypes.SpellCast],
            EventAssert.TypesSince(game, before.Events.Count));
        var cast = EventAssert.ZoneChangeOf(game, "p1:command:0", before.Events.Count);
        EventAssert.ZoneChanged(cast, "p1:command:0", "test-commander", "p1", "p1", Zone.Command, Zone.Stack, ZoneChangeReason.Cast);
        CauseAssert.Is(cast.Cause, EventCauseKind.PlayerAction, "p1", sourceObjectId: "p1:command:0", sourceCardId: "test-commander");
        StateDifference.AssertCovered(before, game);
    }

    [Fact]
    [Rule("903.8")]
    [Rule("608.3a")]
    public void CommanderCastsFromCommandZoneUseLegalActionsAndIncreaseTax()
    {
        var game = TestGames.WithZone(CommanderGame("seed-cast-commander"), "p1", Zone.Battlefield,
            TestCards.Card("test-rock", "Test Rock", Permanent([TapFor(Produce("C", 2))])));

        Assert.Equal(["activate_mana:p1:battlefield:0:0", "pass_priority"], LegalActionIds(game, "p1"));
        game = AssertSuccess(ApplyLegal(game, "p1", "activate_mana:p1:battlefield:0:0"));
        Assert.Equal(["cast_commander:p1:command:0", "pass_priority"], LegalActionIds(game, "p1"));

        var cast = LegalAction(game, "p1", "cast_commander:p1:command:0");
        Assert.Equal(RulesValue.Map([("object_id", "p1:command:0"), ("source_zone", "command")]), cast.Args);
        var request = Assert.IsType<CostRequest>(Assert.Single(cast.Costs));
        Assert.Equal((Zone.Command, new Cost { Generic = 2 }, new Cost { Generic = 2 }, true), (request.SourceZone, request.Base, request.Total, request.Payable));
        Assert.Empty(request.Additions);
        Assert.Empty(request.Reductions);

        game = AssertSuccess(ApplyLegal(game, "p1", cast.Id));

        Assert.Empty(game.Players["p1"].Zones.Command);
        Assert.Equal((2L, 1L), (game.Commander.Tax[Designation], game.Commander.Casts[Designation]));
        Assert.Equal(0, ManaPayment.Total(Pool(game, "p1")));
        var item = Assert.Single(game.Stack);
        Assert.Equal(("p1:command:0", (Zone?)Zone.Command, Designation), (item.SourceObjectId, item.Payload.SourceZone, item.Payload.CommanderDesignationId));
        Assert.Single(EventsOfType(game, GameEventTypes.CommanderCastRecorded));

        game = PassRoundLegal(game);

        Assert.Empty(game.Stack);
        var commander = Assert.Single(game.Players["p1"].Zones.Battlefield, static card => card.Id == "p1:command:0");
        Assert.Equal((Zone.Battlefield, Designation), (commander.Zone, commander.CommanderDesignationId));
    }

    [Fact]
    [Rule("903.8")]
    [Rule("601.2f")]
    public void CommanderTaxIsPayableOnSubsequentCommandZoneCasts()
    {
        var game = WithPool(Taxed(CommanderGame("seed-taxed-commander")), "p1", new ManaPool { Colorless = 2 });

        Assert.Equal(["pass_priority"], LegalActionIds(game, "p1"));
        var unpayable = game.CastingCostRequest("p1", Object(game, "p1", Zone.Command, 0), Zone.Command)!;
        Assert.Equal((Zone.Command, new Cost { Generic = 2 }, new Cost { Generic = 4 }, false), (unpayable.SourceZone, unpayable.Base, unpayable.Total, unpayable.Payable));
        var tax = Assert.Single(unpayable.Additions);
        Assert.Equal(("commander_tax", 2L), (tax.Type, tax.Generic));

        game = WithPool(game, "p1", new ManaPool { Colorless = 4 });
        Assert.Equal(["cast_commander:p1:command:0", "pass_priority"], LegalActionIds(game, "p1"));
        var request = Assert.IsType<CostRequest>(Assert.Single(LegalAction(game, "p1", "cast_commander:p1:command:0").Costs));
        Assert.Equal((new Cost { Generic = 4 }, true), (request.Total, request.Payable));
        game = AssertSuccess(ApplyLegal(game, "p1", "cast_commander:p1:command:0"));

        Assert.Equal((4L, 2L), (game.Commander.Tax[Designation], game.Commander.Casts[Designation]));
        Assert.Equal(0, ManaPayment.Total(Pool(game, "p1")));
    }

    [Fact]
    [Rule("903.8")]
    [Rule("601.2f")]
    public void ArtifactCommanderCastsApplyCommanderTaxBeforeArtifactCostReducers()
    {
        var game = EditZone(Taxed(CommanderGame("seed-reduced-taxed-commander")), "p1", Zone.Command,
            static card => card with { Characteristics = card.Characteristics with { CardTypes = ["Artifact", "Creature"] } });
        game = TestGames.WithZone(game, "p1", Zone.Battlefield,
            TestCards.Card("etherium-sculptor", "Etherium Sculptor", Permanent([], [new CostReductionEffect("controller_artifact_spells", 1)])));
        game = WithPool(game, "p1", new ManaPool { Colorless = 3 });

        var request = game.CastingCostRequest("p1", Object(game, "p1", Zone.Command, 0), Zone.Command)!;
        Assert.Equal(new Cost { Generic = 2 }, request.Base);
        Assert.Equal(("commander_tax", 2L), (Assert.Single(request.Additions).Type, Assert.Single(request.Additions).Generic));
        var reduction = Assert.Single(request.Reductions);
        Assert.Equal(("cost_reduction", "controller_artifact_spells", "p1:battlefield:0", "etherium-sculptor", 1L),
            (reduction.Type, reduction.Scope, reduction.SourceObjectId, reduction.SourceCardId, reduction.Generic));
        Assert.Equal((new Cost { Generic = 3 }, true), (request.Total, request.Payable));

        Assert.Equal(["cast_commander:p1:command:0", "pass_priority"], LegalActionIds(game, "p1"));
        game = AssertSuccess(ApplyLegal(game, "p1", "cast_commander:p1:command:0"));
        Assert.Equal((4L, 2L), (game.Commander.Tax[Designation], game.Commander.Casts[Designation]));
        Assert.Equal(0, ManaPayment.Total(Pool(game, "p1")));
    }

    [Fact]
    [Rule("903.8")]
    public void CommandZoneCastsAreLimitedToOwnSupportedCommanderPermanents()
    {
        var game = WithPool(CommanderGame("seed-command-guards"), "p1", new ManaPool { Colorless = 2 });

        Assert.False(game.CastLegal("p1", Object(game, "p2", Zone.Command, 0), Zone.Command));
        AssertFails(RulesErrorCodes.ObjectNotInHand, Cast(game, "p1", "p2:command:0", "command"));

        var sorcery = TestGames.WithZone(game, "p1", Zone.Command, new SeatCard
        {
            CardId = "test-sorcery-commander",
            Name = "Test Sorcery Commander",
            CommanderDesignationId = Designation,
            Characteristics = Spell("{2}", "Sorcery"),
        });
        Assert.False(sorcery.CastLegal("p1", Object(sorcery, "p1", Zone.Command, 0), Zone.Command));
        AssertFails(RulesErrorCodes.UnsupportedCommanderCardType, Cast(sorcery, "p1", "p1:command:0", "command"));
        Assert.Equal(["pass_priority"], LegalActionIds(sorcery, "p1"));
    }

    [Fact]
    [Rule("903.8")]
    [Rule("117.1a")]
    public void CommandZoneCastabilityNeedsAnOwnedDesignatedPermanentCommander()
    {
        var game = WithPool(CommanderGame("seed-command-castability"), "p1", new ManaPool { Colorless = 2 });

        Assert.True(game.CastLegal("p1", Object(game, "p1", Zone.Command, 0), Zone.Command));
        Assert.False(game.CastLegal("p1", Object(game, "p2", Zone.Command, 0), Zone.Command));
        var undesignated = EditZone(game, "p1", Zone.Command, static card => card with { CommanderDesignationId = null });
        Assert.False(undesignated.CastLegal("p1", Object(undesignated, "p1", Zone.Command, 0), Zone.Command));
        Assert.False(AtStep(game, TurnPhase.Combat, TurnStep.BeginningOfCombat).CastLegal("p1", Object(game, "p1", Zone.Command, 0), Zone.Command));
        AssertFails(RulesErrorCodes.UnsupportedCastSourceZone, Cast(game, "p1", "p1:command:0", "graveyard"));
    }

    [Fact]
    [Rule("903.8")]
    public void CommanderTaxIncrementsByTwoForKnownDesignations()
    {
        var game = CommanderGame("seed-commander-tax");

        var tax = EventCause.Cost("p1", game.Players["p1"].Zones.Command[0], null);
        var taxed = AssertSuccess(game.IncrementCommanderTax(Designation, tax));

        Assert.Equal((2L, 1L), (taxed.Commander.Tax[Designation], taxed.Commander.Casts[Designation]));
        var increased = Assert.Single(EventsOfType(taxed, GameEventTypes.CommanderTaxIncreased));
        Assert.Equal(RulesValue.Map([("casts", 1L), ("commander_designation_id", Designation), ("tax", 2L)]), increased.Details);
        AssertFails(RulesErrorCodes.UnknownCommanderDesignation, game.IncrementCommanderTax("p9:commander:0", tax));
    }

    [Fact]
    [Rule("107.3a")]
    [Rule("601.2b")]
    public void XSpellsOfferEveryPayableXValue()
    {
        var spell = Spell("{X}{U}", "Sorcery") with { Effects = [new DrawCardsEffect(0, true, "target_player", "player")] };
        var game = WithPool(TestGames.WithZone(MainPhase(seed: "seed-x-spell"), "p1", Zone.Hand, TestCards.Card("test-x-spell", "Test X Spell", spell)),
            "p1", new ManaPool { Blue = 1, Colorless = 2 });
        var card = Object(game, "p1", Zone.Hand, 0);

        Assert.Equal([0L, 1L, 2L], game.PayableXValues("p1", card, Zone.Hand));
        var input = Assert.Single(game.CastInputs("p1", card, Zone.Hand));
        Assert.Equal(("x_value", "integer", 0L, 2L), (input.Key, input.Kind, input.Min!.Value, input.Max!.Value));
        Assert.Equal(["X = 0", "X = 1", "X = 2"], input.Options.Select(static option => option.Label));
        Assert.Equal(new Cost { Blue = 1, Generic = 2 }, AssertSuccess(game.CastingCost("p1", card, Zone.Hand, 2)));
    }

    /// <summary>A main-phase game where p1 and p2 each command a two-mana creature commander.</summary>
    [Fact]
    [Rule("107.3a")]
    [Rule("601.2b")]
    [Rule("601.2h")]
    [Rule("121.1")]
    public void XSpellsRequireAPayableIntegerXAndPayIt()
    {
        var game = WithPool(TestGames.WithZone(MainPhase(seed: "seed-x-checks"), "p1", Zone.Hand,
            TestCards.Card("stroke", "Stroke", DrawX("{X}{2}{U}", "Instant")),
            TestCards.Card("divination", "Divination", Spell("{2}{U}", "Sorcery") with { Effects = [new DrawCardsEffect(2, false, "controller", null)] })),
            "p1", new ManaPool { Blue = 1, Colorless = 5 });
        game = TestGames.WithZone(game, "p1", Zone.Library, TestCards.Cards("library-0", "library-1", "library-2", "library-3"));

        var cast = LegalAction(game, "p1", "cast:p1:hand:0:target:p1");
        var x = Assert.Single(cast.Inputs);
        Assert.Equal(("x_value", "integer", 0L, (long?)3L), (x.Key, x.Kind, x.Min.GetValueOrDefault(), x.Max));
        Assert.Equal([0L, 1L, 2L, 3L], x.Options.Select(static option => ((RulesInteger)option.Value).Value));

        AssertFails(RulesErrorCodes.XValueRequired, ApplyLegal(game, "p1", cast.Id));
        AssertFails(RulesErrorCodes.InvalidXValue, ApplyLegal(game, "p1", cast.Id, ("x_value", 4L)));
        AssertFails(RulesErrorCodes.InvalidXValue, ApplyLegal(game, "p1", cast.Id, ("x_value", -1L)));
        AssertFails(RulesErrorCodes.InvalidXValue, ApplyLegal(game, "p1", cast.Id, ("x_value", "3")));
        AssertFails(RulesErrorCodes.UnexpectedActionArgs, ApplyLegal(game, "p1", "cast:p1:hand:1", ("x_value", 1L)));
        AssertFails(RulesErrorCodes.UnexpectedActionArgs, Cast(game, "p1", "p1:hand:1", "hand", ("x_value", 1L)));

        var zero = AssertSuccess(ApplyLegal(game, "p1", cast.Id, ("x_value", 0L)));
        Assert.Equal(new ManaPool { Colorless = 3 }, Pool(zero, "p1"));
        Assert.Equal(0L, Assert.Single(zero.Stack).Payload.XValue);

        var three = AssertSuccess(ApplyLegal(game, "p1", cast.Id, ("x_value", 3L)));
        Assert.Equal(new ManaPool(), Pool(three, "p1"));
        var handSize = three.Players["p1"].Zones.Hand.Length;
        three = PassRoundLegal(three);
        Assert.Equal((handSize + 3, 1), (three.Players["p1"].Zones.Hand.Length, three.Players["p1"].Zones.Library.Length));
    }

    [Fact]
    [Rule("107.3a")]
    [Rule("601.2f")]
    public void XUpperBoundCountsCostReducers()
    {
        var game = WithPool(TestGames.WithZone(MainPhase(seed: "seed-x-reducer"), "p1", Zone.Hand, TestCards.Card("x-artifact", "X Artifact", DrawX("{X}", "Artifact"))),
            "p1", new ManaPool { Colorless = 2 });
        game = TestGames.WithZone(game, "p1", Zone.Battlefield,
            TestCards.Card("etherium-sculptor", "Etherium Sculptor", Permanent([], [new CostReductionEffect("controller_artifact_spells", 1)])));

        var x = Assert.Single(LegalAction(game, "p1", "cast:p1:hand:0:target:p1").Inputs);

        Assert.Equal([0L, 1L, 2L, 3L], x.Options.Select(static option => ((RulesInteger)option.Value).Value));
        Assert.Equal(new ManaPool(), Pool(AssertSuccess(ApplyLegal(game, "p1", "cast:p1:hand:0:target:p1", ("x_value", 3L))), "p1"));
    }

    [Fact]
    [Rule("107.3a")]
    [Rule("601.2f")]
    [Rule("903.8")]
    public void XOptionsUseTheSourceZonesCost()
    {
        var game = WithPool(Taxed(CommanderGame("seed-x-command")), "p1", new ManaPool { Colorless = 5 });
        game = TestGames.WithZone(game, "p1", Zone.Command,
            new SeatCard { CardId = "test-commander", Name = "Test Commander", CommanderDesignationId = Designation, Characteristics = DrawX("{X}{1}", "Creature") });
        var commander = Object(game, "p1", Zone.Command, 0);

        // Commander tax raises the command-zone cost, so fewer X values are payable from there.
        Assert.Equal([0L, 1L, 2L, 3L, 4L], game.PayableXValues("p1", commander, Zone.Hand));
        Assert.Equal([0L, 1L, 2L], game.PayableXValues("p1", commander, Zone.Command));
        Assert.Equal(2L, Assert.Single(LegalAction(game, "p1", "cast_commander:p1:command:0:target:p1").Inputs).Max);
    }

    [Fact]
    [Rule("701.23b")]
    [Rule("701.24a")]
    public void ASearchSpellWithNoMatchingCardFindsNothingAndStillShuffles()
    {
        var bundle = DerivedBundle(Snapshot("Nature's Lore", "Search your library for a Forest card, put that card onto the battlefield, then shuffle.",
            "Sorcery", ["Sorcery"], manaCost: "{1}{G}"));
        var game = Place(MainPhase(bundle, "seed-forest-search-none"), bundle, "p1", Zone.Hand, TestCards.Card("nature-s-lore"));
        game = TestGames.WithZone(game, "p1", Zone.Library,
            TestCards.Card("basic-island", "Island", TestCards.BasicLand("Island")),
            TestCards.Card("basic-swamp", "Swamp", TestCards.BasicLand("Swamp")),
            TestCards.Card("basic-plains", "Plains", TestCards.BasicLand("Plains")));
        game = WithPool(game, "p1", new ManaPool { Green = 1, Colorless = 1 });

        var input = Assert.Single(LegalAction(game, "p1", "cast:p1:hand:0").Inputs);
        Assert.False(input.Required);
        Assert.Empty(input.Options);
        AssertFails(RulesErrorCodes.InvalidLibraryCardChoice, ApplyLegal(game, "p1", "cast:p1:hand:0", ("library_card_id", "p1:library:0")));

        game = AssertSuccess(ApplyLegal(game, "p1", "cast:p1:hand:0"));
        var item = Assert.Single(game.Stack);
        Assert.Null(item.Payload.SelectedLibraryCardId);
        var expectedLibrary = game.ShuffleLibrary(game.Players["p1"].Zones.Library, "search:" + item.Id, "p1").Select(static card => card.CardId);

        game = PassRoundLegal(game);

        Assert.Empty(game.Players["p1"].Zones.Battlefield);
        Assert.Equal(expectedLibrary, game.Players["p1"].Zones.Library.Select(static card => card.CardId));
        var applied = Assert.Single(EventsOfType(game, GameEventTypes.CapabilityEffectApplied));
        Assert.Equal(RulesValue.Null, applied.Details.Entries["selected_object_id"]);
        Assert.Empty(EventsOfType(game, GameEventTypes.CapabilityEffectDeferred));
    }

    /// <summary>A spell whose target player draws X cards.</summary>
    private static ObjectCharacteristics DrawX(string manaCost, string cardType) =>
        Spell(manaCost, cardType) with { Effects = [new DrawCardsEffect(0, true, "target_player", "player")] };

    private static GameState CommanderGame(string seed)
    {
        var seats = TestGames.SeatsWithLibraries();
        seats = seats
            .SetItem(0, seats[0] with { Commanders = [Commander("test-commander", "Test Commander", Designation)] })
            .SetItem(1, seats[1] with { Commanders = [Commander("other-commander", "Other Commander", "p2:commander:0")] });
        return AtStep(TestGames.CompleteSetup(TestGames.New(seed, seats)), TurnPhase.Main, TurnStep.PrecombatMain);
    }

    private static SeatCard Commander(string cardId, string name, string designation) => new()
    {
        CardId = cardId,
        Name = name,
        CommanderDesignationId = designation,
        Characteristics = Spell("{2}", "Creature"),
    };

    /// <summary>Records one earlier cast of p1's commander: tax 2 and one cast.</summary>
    private static GameState Taxed(GameState game) => game with
    {
        Commander = game.Commander with
        {
            Tax = game.Commander.Tax.SetItem(Designation, 2),
            Casts = game.Commander.Casts.SetItem(Designation, 1),
        },
    };
}
