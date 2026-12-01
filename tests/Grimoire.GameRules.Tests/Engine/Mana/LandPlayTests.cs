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
/// Land plays and entry conditions: timing, entered-tapped lands, check, reveal, shock, basic-count,
/// slow, and turbulent lands.
/// </summary>
public sealed class LandPlayTests
{
    private static CatalogCardSnapshot HauntedMire =>
        Snapshot("Haunted Mire", "({T}: Add {B} or {G}.)\nThis land enters tapped.", "Land — Swamp Forest", subtypes: ["Swamp", "Forest"]);

    private static CatalogCardSnapshot SunlitMarsh =>
        Snapshot("Sunlit Marsh", "({T}: Add {W} or {B}.)\nThis land enters tapped.", "Land — Plains Swamp", subtypes: ["Plains", "Swamp"]);

    private static CatalogCardSnapshot TangledIslet =>
        Snapshot("Tangled Islet", "({T}: Add {G} or {U}.)\nThis land enters tapped.", "Land — Forest Island", subtypes: ["Forest", "Island"]);

    private static CatalogCardSnapshot GlacialFortress =>
        Snapshot("Glacial Fortress", "This land enters tapped unless you control a Plains or an Island.\n{T}: Add {W} or {U}.");

    private static CatalogCardSnapshot VineglimmerSnarl =>
        Snapshot("Vineglimmer Snarl", "As this land enters, you may reveal a Forest or Island card from your hand. If you don't, this land enters tapped.\n{T}: Add {G} or {U}.");

    private static CatalogCardSnapshot HallowedFountain =>
        Snapshot("Hallowed Fountain", "({T}: Add {W} or {U}.)\nAs this land enters, you may pay 2 life. If you don't, it enters tapped.", "Land — Plains Island", subtypes: ["Plains", "Island"]);

    [Fact]
    [Rule("603.6a")]
    [Rule("603.3d")]
    public void CapabilityDerivedBojukaBogCanTargetAnEmptyGraveyard()
    {
        var bundle = DerivedBundle(Snapshot("Bojuka Bog", "This land enters tapped.\nWhen this land enters, exile target player's graveyard.\n{T}: Add {B}."));
        var game = Place(MainPhase(bundle, "seed-bojuka-bog-empty"), bundle, "p1", Zone.Hand, TestCards.Card("bojuka-bog"));
        var play = LegalAction(game, "p1", "play_land:p1:hand:0");
        Assert.Equal(ActionTypes.PlayLand, play.Type);

        game = AssertSuccess(ApplyLegal(game, "p1", play.Id));
        game = AssertSuccess(ApplyLegal(game, "p1", "pass_priority", ("target_player_id", "p3")));
        foreach (var playerId in new[] { "p2", "p3", "p4" })
        {
            game = AssertSuccess(ApplyLegal(game, playerId, "pass_priority"));
        }

        Assert.Empty(game.Stack);
        Assert.Empty(game.Players["p3"].Zones.Graveyard);
        Assert.Empty(game.Players["p3"].Zones.Exile);
        Assert.Empty(EventsOfType(game, GameEventTypes.CapabilityEffectDeferred));
    }

    [Fact]
    [Rule("614.1d")]
    [Rule("107.5")]
    public void LandsWithEnteredTappedMetadataEnterTappedAndCannotActivateImmediately()
    {
        var game = TestGames.WithZone(MainPhase(seed: "seed-etb-tapped"), "p1", Zone.Hand,
            TestCards.Card("test-tapped-land", "Test Tapped Land", new ObjectCharacteristics { IsLand = true, EntersTapped = true, Abilities = [TapFor(Produce("U"))] }));

        game = AssertSuccess(ApplyLegal(game, "p1", "play_land:p1:hand:0"));

        var land = Assert.Single(game.Players["p1"].Zones.Battlefield);
        Assert.Equal(("p1:hand:0", true), (land.Id, land.Tapped));
        var played = Assert.Single(EventsOfType(game, GameEventTypes.LandPlayed));
        Assert.Equal(("p1", "p1:hand:0", Zone.Battlefield), (played.PlayerId, played.ObjectId, played.Zone));
        Assert.Equal(["pass_priority"], LegalActionIds(game, "p1"));
        AssertFails(RulesErrorCodes.ObjectTapped, ActivateMana(game, "p1", "p1:hand:0", 0));
    }

    [Theory]
    [InlineData("haunted-mire", "black", "green", "G")]
    [InlineData("sunlit-marsh", "white", "black", "W")]
    [InlineData("tangled-islet", "green", "blue", "U")]
    [Rule("614.1d")]
    [Rule("605.3")]
    [Rule("305.6")]
    public void CapabilityDerivedTypedTappedDualsEnterTappedAndLaterProduceSelectedMana(string cardId, string first, string second, string chosen)
    {
        var bundle = DerivedBundle(HauntedMire, SunlitMarsh, TangledIslet);
        var game = InHand(bundle, "seed-typed-tapped-" + cardId, cardId);

        game = AssertSuccess(ApplyLegal(game, "p1", "play_land:p1:hand:0"));

        var land = Played(game, cardId);
        Assert.True(land.Tapped);
        Assert.True(land.Characteristics.IsLand);
        Assert.Equal([new EntersTappedEffect()], land.Characteristics.Effects);
        Assert.DoesNotContain(RulesEngine.LegalActions(game, "p1", Viewer.Seat("p1")), static action => action.Type == ActionTypes.ActivateManaAbility);
        Assert.Empty(EventsOfType(game, GameEventTypes.CapabilityEffectDeferred));
        AssertFails(RulesErrorCodes.ObjectTapped, ActivateMana(game, "p1", land.Id, 0));

        game = EditZone(game, "p1", Zone.Battlefield, static card => card with { Tapped = false });
        var activate = LegalAction(game, "p1", "activate_mana:" + land.Id + ":0");
        Assert.Equal(["color"], activate.InputKeys);
        var input = Assert.Single(activate.Inputs);
        Assert.Equal(("color", "mana_color", InputVisibility.Controller), (input.Key, input.Kind, input.Visibility));
        Assert.Equal([first, second], input.Options.Select(static option => option.Id));
        game = AssertSuccess(ApplyLegal(game, "p1", activate.Id, ("color", chosen)));

        Assert.Equal(1, ManaPayment.Total(Pool(game, "p1")));
        Assert.True(Played(game, cardId).Tapped);
    }

    [Fact]
    [Rule("117.1a")]
    [Rule("305.1")]
    [Rule("307.1")]
    public void SorcerySpeedSpellsAndLandPlaysRequireEmptyStackMainPhase()
    {
        var game = TestGames.WithZone(MainPhase(seed: "seed-timing"), "p1", Zone.Hand,
            TestCards.Card("test-land", "Test Land", new ObjectCharacteristics { IsLand = true }),
            TestCards.Card("test-sorcery", "Test Sorcery", new ObjectCharacteristics { IsCastable = true }),
            TestCards.Card("test-instant", "Test Instant", new ObjectCharacteristics { IsCastable = true, CardTypes = ["Instant"] }),
            TestCards.Card("test-second-sorcery", "Test Second Sorcery", new ObjectCharacteristics { IsCastable = true }));

        Assert.Equal(["play_land:p1:hand:0", "cast:p1:hand:1", "cast:p1:hand:2", "cast:p1:hand:3", "pass_priority"], LegalActionIds(game, "p1"));
        game = AssertSuccess(ApplyLegal(game, "p1", "cast:p1:hand:1"));

        Assert.Equal(["cast:p1:hand:2", "pass_priority"], LegalActionIds(game, "p1"));
        AssertFails(RulesErrorCodes.StackNotEmpty, PlayLand(game, "p1", "p1:hand:0"));
        AssertFails(RulesErrorCodes.StackNotEmpty, Cast(game, "p1", "p1:hand:3", "hand"));

        var combat = AtStep(game with { Stack = [] }, TurnPhase.Combat, TurnStep.BeginningOfCombat);
        Assert.Equal(["cast:p1:hand:2", "pass_priority"], LegalActionIds(combat, "p1"));
        AssertFails(RulesErrorCodes.NotMainPhase, Cast(combat, "p1", "p1:hand:3", "hand"));
    }

    [Fact]
    [Rule("305.1")]
    [Rule("305.2")]
    [Rule("305.3")]
    public void LandPlayWindowRequiresTheActivePlayersEmptyStackMainPhaseOncePerTurn()
    {
        var game = TestGames.WithZone(MainPhase(seed: "seed-timing"), "p1", Zone.Hand, TestCards.Card("test-land", "Test Land", new ObjectCharacteristics { IsLand = true }));

        Assert.Null(game.LandPlayWindowError("p1"));
        Assert.Equal(RulesErrorCodes.NotPriorityPlayer, game.LandPlayWindowError("p2"));
        Assert.Equal(RulesErrorCodes.NotActivePlayer, (game with { PriorityPlayerId = "p2" }).LandPlayWindowError("p2"));
        Assert.Equal(RulesErrorCodes.NotMainPhase, AtStep(game, TurnPhase.Combat, TurnStep.BeginningOfCombat).LandPlayWindowError("p1"));
        Assert.Equal(RulesErrorCodes.LandPlayLimitReached, (game with { LandPlays = game.LandPlays.SetItem("p1", 1) }).LandPlayWindowError("p1"));
        AssertFails(RulesErrorCodes.NotMainPhase, PlayLand(AtStep(game, TurnPhase.Combat, TurnStep.BeginningOfCombat), "p1", "p1:hand:0"));
        AssertFails(RulesErrorCodes.ObjectNotInHand, PlayLand(game, "p1", "p1:hand:9"));
        AssertFails(RulesErrorCodes.InvalidTrustedInput, RulesEngine.ApplyAction(game, TestGames.Action("play_land", "p1", ActionTypes.PlayLand)));
    }

    [Fact]
    [Rule("614.1d")]
    public void CapabilityDerivedCheckLandEntersTappedWithoutAControllerSubtypeLand()
    {
        var game = InHand(BasicsAnd(GlacialFortress), "seed-check-land-tapped", "glacial-fortress");

        game = AssertSuccess(ApplyLegal(game, "p1", "play_land:p1:hand:0"));

        var land = Played(game, "glacial-fortress");
        Assert.True(land.Tapped);
        Assert.Equal(["Plains", "Island"], Assert.IsType<EntersTappedUnlessControllerControlsLandSubtypeEffect>(Assert.Single(land.Characteristics.Effects)).LandSubtypes);
        Assert.Empty(EventsOfType(game, GameEventTypes.CapabilityEffectDeferred));
        Assert.DoesNotContain("activate_mana:" + land.Id + ":0", LegalActionIds(game, "p1"));
        AssertFails(RulesErrorCodes.ObjectTapped, ActivateMana(game, "p1", land.Id, 0));
    }

    [Fact]
    [Rule("614.1d")]
    [Rule("605.3")]
    public void CapabilityDerivedCheckLandEntersUntappedWithOwnBasicSubtypeLand()
    {
        var game = InHand(BasicsAnd(GlacialFortress), "seed-check-land-basic", "glacial-fortress");
        game = TestGames.WithZone(game, "p1", Zone.Battlefield, SubtypeLand("support-plains", "Plains"));

        game = AssertSuccess(ApplyLegal(game, "p1", "play_land:p1:hand:0"));

        var land = Played(game, "glacial-fortress");
        Assert.False(land.Tapped);
        var activate = LegalAction(game, "p1", "activate_mana:" + land.Id + ":0");
        Assert.Equal(["white", "blue"], Assert.Single(activate.Inputs).Options.Select(static option => option.Id));
        AssertFails(RulesErrorCodes.InvalidManaColor, ApplyLegal(game, "p1", activate.Id, ("color", "R")));
        game = AssertSuccess(ApplyLegal(game, "p1", activate.Id, ("color", "U")));
        Assert.Equal(1, Pool(game, "p1").Blue);
        Assert.True(Played(game, "glacial-fortress").Tapped);
        Assert.Empty(EventsOfType(game, GameEventTypes.CapabilityEffectDeferred));
    }

    [Theory]
    [InlineData("p1", false)]
    [InlineData("p2", true)]
    [Rule("614.1d")]
    public void CapabilityDerivedCheckLandCountsOnlyOwnSubtypeLands(string supportController, bool tapped)
    {
        var game = InHand(BasicsAnd(GlacialFortress), "seed-check-land-" + supportController, "glacial-fortress");
        game = TestGames.WithZone(game, supportController, Zone.Battlefield, SubtypeLand("hallowed-fountain", "Plains", "Island"));

        game = AssertSuccess(ApplyLegal(game, "p1", "play_land:p1:hand:0"));

        Assert.Equal(tapped, Played(game, "glacial-fortress").Tapped);
    }

    [Fact]
    [Rule("614.1c")]
    [Rule("614.12a")]
    [Rule("701.20a")]
    [Rule("701.20b")]
    [Rule("605.3")]
    public void CapabilityDerivedRevealLandExposesRevealInputAndEntersUntappedWhenRevealed()
    {
        var game = InHand(BasicsAnd(VineglimmerSnarl), "seed-reveal-land-untapped", "vineglimmer-snarl", "island", "plains", "forest");

        var play = LegalAction(game, "p1", "play_land:p1:hand:0");
        Assert.Equal(["reveal_card_id"], play.InputKeys);
        var input = Assert.Single(play.Inputs);
        Assert.Equal(("reveal_card_id", "object_id", false, InputVisibility.Controller), (input.Key, input.Kind, input.Required, input.Visibility));
        Assert.Equal(["p1:hand:1", "p1:hand:3"], input.Options.Select(static option => option.Id));
        var island = input.Options[0].Details.Entries;
        Assert.Equal(((RulesValue)"island", RulesValue.List(["Island"])), (island["card_id"], island["subtypes"]));
        Assert.Equal((RulesValue)"forest", input.Options[1].Details.Entries["card_id"]);

        game = AssertSuccess(ApplyLegal(game, "p1", play.Id, ("reveal_card_id", "p1:hand:1")));

        var snarl = Played(game, "vineglimmer-snarl");
        Assert.False(snarl.Tapped);
        Assert.Equal(["Forest", "Island"], Assert.IsType<EntersTappedUnlessRevealsLandSubtypeEffect>(Assert.Single(snarl.Characteristics.Effects)).LandSubtypes);
        var revealed = Assert.Single(EventsOfType(game, GameEventTypes.CardRevealed));
        Assert.Equal(("p1:hand:1", (Zone?)Zone.Hand), (revealed.ObjectId, revealed.Zone));
        Assert.Equal(RulesValue.Map([("reason", "land_entry"), ("source_object_id", snarl.Id)]), revealed.Details);
        var activate = LegalAction(game, "p1", "activate_mana:" + snarl.Id + ":0");
        Assert.Equal(["green", "blue"], Assert.Single(activate.Inputs).Options.Select(static option => option.Id));
        game = AssertSuccess(ApplyLegal(game, "p1", activate.Id, ("color", "U")));
        Assert.Equal(1, Pool(game, "p1").Blue);
    }

    [Fact]
    [Rule("614.1c")]
    [Rule("614.1d")]
    public void CapabilityDerivedRevealLandEntersTappedWithoutARevealAndRejectsInvalidReveals()
    {
        var game = InHand(BasicsAnd(VineglimmerSnarl), "seed-reveal-land-tapped", "vineglimmer-snarl", "plains");

        AssertFails(RulesErrorCodes.InvalidRevealCardChoice, ApplyLegal(game, "p1", "play_land:p1:hand:0", ("reveal_card_id", "p1:hand:1")));
        AssertFails(RulesErrorCodes.InvalidRevealCardChoice, ApplyLegal(game, "p1", "play_land:p1:hand:0", ("reveal_card_id", "p1:hand:0")));
        AssertFails(RulesErrorCodes.InvalidRevealCardChoice, PlayLand(game, "p1", "p1:hand:0", ("reveal_card_id", 1L)));
        game = AssertSuccess(ApplyLegal(game, "p1", "play_land:p1:hand:0"));

        var snarl = Played(game, "vineglimmer-snarl");
        Assert.True(snarl.Tapped);
        Assert.Empty(EventsOfType(game, GameEventTypes.CardRevealed));
        Assert.DoesNotContain("activate_mana:" + snarl.Id + ":0", LegalActionIds(game, "p1"));
    }

    [Fact]
    [Rule("614.1c")]
    [Rule("614.1d")]
    [Rule("614.12a")]
    public void CapabilityDerivedShockLandEntersTappedByDefaultAndRejectsInvalidPayLifeInput()
    {
        var game = InHand(DerivedBundle(HallowedFountain), "seed-shock-land-tapped", "hallowed-fountain");

        var play = LegalAction(game, "p1", "play_land:p1:hand:0");
        Assert.Equal(["pay_life"], play.InputKeys);
        var input = Assert.Single(play.Inputs);
        Assert.Equal(("pay_life", "boolean", false, InputVisibility.Controller), (input.Key, input.Kind, input.Required, input.Visibility));
        Assert.Equal([(RulesValue)false, (RulesValue)true], input.Options.Select(static option => option.Value));
        AssertFails(RulesErrorCodes.InvalidPayLifeChoice, ApplyLegal(game, "p1", play.Id, ("pay_life", "yes")));

        game = AssertSuccess(ApplyLegal(game, "p1", play.Id));

        Assert.Equal(40, game.Players["p1"].Life);
        var fountain = Played(game, "hallowed-fountain");
        Assert.True(fountain.Tapped);
        Assert.Empty(EventsOfType(game, GameEventTypes.LifePaid));
        Assert.DoesNotContain("activate_mana:" + fountain.Id + ":0", LegalActionIds(game, "p1"));
    }

    [Fact]
    [Rule("305.1")]
    [Rule("119.4")]
    public void PlayingALandRecordsItsMoveBeforeItsLifePaymentAndThePlay()
    {
        var game = InHand(DerivedBundle(HallowedFountain), "seed-zone-played", "hallowed-fountain");
        var before = game;

        game = AssertSuccess(ApplyLegal(game, "p1", "play_land:p1:hand:0", ("pay_life", true)));

        Assert.Equal(
            [GameEventTypes.ObjectZoneChanged, GameEventTypes.LifePaid, GameEventTypes.LandPlayed],
            EventAssert.TypesSince(game, before.Events.Count));
        var played = EventAssert.ZoneChangeOf(game, "p1:hand:0", before.Events.Count);
        EventAssert.ZoneChanged(played, "p1:hand:0", "hallowed-fountain", "p1", "p1", Zone.Hand, Zone.Battlefield, ZoneChangeReason.Played);
        CauseAssert.Is(played.Cause, EventCauseKind.PlayerAction, "p1", sourceObjectId: "p1:hand:0", sourceCardId: "hallowed-fountain");
        StateDifference.AssertCovered(before, game);
    }

    [Fact]
    [Rule("119.4")]
    [Rule("704.5a")]
    public void AShockLandsLifePaymentCarriesACostCauseIntoALoss()
    {
        var game = InHand(DerivedBundle(HallowedFountain), "seed-cause-shock-land", "hallowed-fountain");

        var paid = AssertSuccess(ApplyLegal(game, "p1", "play_land:p1:hand:0", ("pay_life", true)));

        CauseAssert.Is(
            Assert.Single(EventsOfType(paid, GameEventTypes.LifePaid)).Cause,
            EventCauseKind.Cost,
            "p1",
            sourceObjectId: "p1:hand:0",
            sourceCardId: "hallowed-fountain",
            effect: "enters_tapped_unless_pays_life");
        Assert.Equal(Assert.Single(EventsOfType(paid, GameEventTypes.LifePaid)).Cause, paid.Players["p1"].LifeLossCause);
        CauseAssert.Is(Assert.Single(EventsOfType(paid, GameEventTypes.LandPlayed)).Cause, EventCauseKind.PlayerAction, "p1", sourceObjectId: "p1:hand:0", sourceCardId: "hallowed-fountain");

        var losing = AssertSuccess(ApplyLegal(WithLife(game, "p1", 2), "p1", "play_land:p1:hand:0", ("pay_life", true)));

        var loss = Assert.Single(EventsOfType(losing, GameEventTypes.StateBasedActionApplied), static gameEvent => gameEvent.PlayerId == "p1");
        CauseAssert.Is(
            CauseAssert.StateBased(loss.Cause),
            EventCauseKind.Cost,
            "p1",
            sourceObjectId: "p1:hand:0",
            sourceCardId: "hallowed-fountain",
            effect: "enters_tapped_unless_pays_life");
    }

    [Fact]
    [Rule("614.1c")]
    [Rule("119.4")]
    [Rule("704.5a")]
    public void CapabilityDerivedShockLandCanPayLifeToEnterUntapped()
    {
        var game = InHand(DerivedBundle(HallowedFountain), "seed-shock-land-untapped", "hallowed-fountain");

        AssertFails(RulesErrorCodes.InsufficientLife, ApplyLegal(WithLife(game, "p1", 1), "p1", "play_land:p1:hand:0", ("pay_life", true)));
        var losing = AssertSuccess(ApplyLegal(WithLife(game, "p1", 2), "p1", "play_land:p1:hand:0", ("pay_life", true)));
        Assert.Equal(0, losing.Players["p1"].Life);
        Assert.True(losing.Players["p1"].HasLost);
        Assert.Contains(losing.Events, static e => e.Type == GameEventTypes.StateBasedActionApplied && e.PlayerId == "p1" && e.Details.Entries["action"] == (RulesValue)"player_lost");

        game = AssertSuccess(ApplyLegal(game, "p1", "play_land:p1:hand:0", ("pay_life", true)));

        Assert.Equal(38, game.Players["p1"].Life);
        var fountain = Played(game, "hallowed-fountain");
        Assert.False(fountain.Tapped);
        var paid = Assert.Single(EventsOfType(game, GameEventTypes.LifePaid));
        Assert.Equal(fountain.Id, paid.ObjectId);
        Assert.Equal(RulesValue.Map([("amount", 2L), ("reason", "land_entry")]), paid.Details);
        var activate = LegalAction(game, "p1", "activate_mana:" + fountain.Id + ":0");
        Assert.Equal(["white", "blue"], Assert.Single(activate.Inputs).Options.Select(static option => option.Id));
        game = AssertSuccess(ApplyLegal(game, "p1", activate.Id, ("color", "U")));
        Assert.Equal(1, Pool(game, "p1").Blue);
    }

    [Fact]
    [Rule("614.1c")]
    [Rule("614.1d")]
    public void ALandWithSeveralEntryConditionsEntersTappedUnlessEveryConditionHolds()
    {
        var land = TestCards.Card("double-condition", "Double Condition", TestCards.Land("Plains", "Island") with
        {
            EntersTappedUnless = [new EntersTappedUnlessControllerControlsBasicLandsEffect(2), new EntersTappedUnlessPaysLifeEffect(2)],
            Abilities = [TapFor(Produce("U"))],
        });

        bool EntersTapped(int basics, bool payLife)
        {
            var game = TestGames.WithZone(
                MainPhase(seed: "seed-double-condition"),
                "p1",
                Zone.Battlefield,
                [.. Enumerable.Range(0, basics).Select(static index => BasicLandCard("support-" + index.ToString(System.Globalization.CultureInfo.InvariantCulture), "Plains"))]);
            game = TestGames.WithZone(game, "p1", Zone.Hand, land);
            Assert.Equal(["pay_life"], LegalAction(game, "p1", "play_land:p1:hand:0").InputKeys);
            game = AssertSuccess(ApplyLegal(game, "p1", "play_land:p1:hand:0", ("pay_life", payLife)));
            return Played(game, "double-condition").Tapped;
        }

        Assert.True(EntersTapped(basics: 2, payLife: false));
        Assert.True(EntersTapped(basics: 1, payLife: true));
        Assert.False(EntersTapped(basics: 2, payLife: true));
    }

    [Fact]
    [LibraryContract]
    public void OrdinaryLandPlayRejectsUnexpectedRevealArgs()
    {
        var game = InHand(BasicsAnd(GlacialFortress), "seed-ordinary-land-reveal-arg", "glacial-fortress");

        AssertFails(RulesErrorCodes.UnexpectedActionArgs, PlayLand(game, "p1", "p1:hand:0", ("reveal_card_id", "p1:hand:999")));
    }

    /// <summary>A main-phase game with the given capability cards in p1's hand, in order.</summary>
    internal static GameState InHand(SnapshotBundle bundle, string seed, params ImmutableArray<string> cardIds) =>
        Place(MainPhase(bundle, seed), bundle, "p1", Zone.Hand, cardIds.Select(static id => TestCards.Card(id)));

    internal static GameObject Played(GameState game, string cardId) =>
        game.Players["p1"].Zones.Battlefield.Single(card => card.CardId == cardId);

    /// <summary>A nonbasic land with the given subtypes.</summary>
    internal static SeatCard SubtypeLand(string cardId, params ImmutableArray<string> subtypes) =>
        TestCards.Card(cardId, cardId.Replace('-', ' '), TestCards.Land(subtypes));

    [Fact]
    [Rule("614.1d")]
    public void CapabilityDerivedBasicCountDualLandEntersTappedWithFewerThanTwoOwnBasicLands()
    {
        var game = PlayWith(BasicCountDuals, "seed-basic-count-tapped", "radiant-summit", static game =>
            TestGames.WithZone(game, "p1", Zone.Battlefield, BasicLandCard("support-plains", "Plains")));

        var land = Played(game, "radiant-summit");
        Assert.True(land.Tapped);
        Assert.Equal(2, Assert.IsType<EntersTappedUnlessControllerControlsBasicLandsEffect>(Assert.Single(land.Characteristics.Effects)).MinLands);
        Assert.Empty(EventsOfType(game, GameEventTypes.CapabilityEffectDeferred));
        Assert.DoesNotContain("activate_mana:" + land.Id + ":0", LegalActionIds(game, "p1"));
        AssertFails(RulesErrorCodes.ObjectTapped, ActivateMana(game, "p1", land.Id, 0));
    }

    [Theory]
    [InlineData("radiant-summit", "Plains", "Mountain", "red", "white", "U", "R")]
    [InlineData("vernal-fen", "Swamp", "Forest", "black", "green", "W", "B")]
    [Rule("614.1d")]
    [Rule("605.3")]
    public void CapabilityDerivedBasicCountDualLandEntersUntappedWithTwoOwnBasicLands(
        string cardId, string firstBasic, string secondBasic, string first, string second, string offColor, string chosen)
    {
        var game = PlayWith(BasicCountDuals, "seed-basic-count-untapped-" + cardId, cardId, game =>
            TestGames.WithZone(game, "p1", Zone.Battlefield, BasicLandCard("support-a", firstBasic), BasicLandCard("support-b", secondBasic)));

        AssertUntappedChoiceLand(game, cardId, first, second, offColor, chosen);
    }

    [Theory]
    [InlineData("opponent-basics")]
    [InlineData("own-nonbasics")]
    [Rule("614.1d")]
    [Rule("205.4c")]
    public void CapabilityDerivedBasicCountDualLandIgnoresOpponentBasicsAndOwnNonbasics(string support)
    {
        var game = PlayWith(BasicCountDuals, "seed-basic-count-" + support, "radiant-summit", game => support == "opponent-basics"
            ? TestGames.WithZone(game, "p2", Zone.Battlefield, BasicLandCard("opponent-plains", "Plains"), BasicLandCard("opponent-mountain", "Mountain"))
            : TestGames.WithZone(game, "p1", Zone.Battlefield, SubtypeLand("hallowed-fountain", "Plains", "Island"), SubtypeLand("clifftop-retreat", "Mountain", "Plains")));

        Assert.True(Played(game, "radiant-summit").Tapped);
    }

    [Fact]
    [Rule("614.1d")]
    public void CapabilityDerivedSlowLandEntersTappedWithFewerThanTwoOtherOwnLands()
    {
        var game = PlayWith(SlowLands, "seed-slow-land-tapped", "stormcarved-coast", static game =>
            TestGames.WithZone(game, "p1", Zone.Battlefield, SubtypeLand("support-land")));

        var land = Played(game, "stormcarved-coast");
        Assert.True(land.Tapped);
        Assert.Equal(2, Assert.IsType<EntersTappedUnlessControllerControlsOtherLandsEffect>(Assert.Single(land.Characteristics.Effects)).MinLands);
        Assert.Empty(EventsOfType(game, GameEventTypes.CapabilityEffectDeferred));
        Assert.DoesNotContain("activate_mana:" + land.Id + ":0", LegalActionIds(game, "p1"));
        AssertFails(RulesErrorCodes.ObjectTapped, ActivateMana(game, "p1", land.Id, 0));
    }

    [Fact]
    [Rule("614.1d")]
    [Rule("605.3")]
    public void CapabilityDerivedSlowLandEntersUntappedWithTwoOwnOtherLands()
    {
        var game = PlayWith(SlowLands, "seed-slow-land-untapped", "stormcarved-coast", static game =>
            TestGames.WithZone(game, "p1", Zone.Battlefield, SubtypeLand("support-land-a"), SubtypeLand("support-land-b")));

        AssertUntappedChoiceLand(game, "stormcarved-coast", "blue", "red", "W", "U");
    }

    [Fact]
    [Rule("614.1d")]
    public void CapabilityDerivedSlowLandIgnoresOpponentLands()
    {
        var game = PlayWith(SlowLands, "seed-slow-land-opponent", "sundown-pass", static game =>
            TestGames.WithZone(game, "p2", Zone.Battlefield, SubtypeLand("opponent-land-a"), SubtypeLand("opponent-land-b")));

        Assert.True(Played(game, "sundown-pass").Tapped);
    }

    [Fact]
    [Rule("614.1d")]
    public void CapabilityDerivedTurbulentLandEntersTappedBelowEightOpponentLands()
    {
        var game = PlayWith(TurbulentLands, "seed-turbulent-land-tapped", "turbulent-steppe", static game =>
            TestGames.WithZone(game, "p2", Zone.Battlefield, SupportLands(7)));

        var land = Played(game, "turbulent-steppe");
        Assert.True(land.Tapped);
        Assert.Equal(8, Assert.IsType<EntersTappedUnlessOpponentsControlLandsEffect>(Assert.Single(land.Characteristics.Effects)).MinLands);
        Assert.Empty(EventsOfType(game, GameEventTypes.CapabilityEffectDeferred));
        Assert.DoesNotContain("activate_mana:" + land.Id + ":0", LegalActionIds(game, "p1"));
        AssertFails(RulesErrorCodes.ObjectTapped, ActivateMana(game, "p1", land.Id, 0));
    }

    [Fact]
    [Rule("614.1d")]
    [Rule("605.3")]
    public void CapabilityDerivedTurbulentLandEntersUntappedAtEightOpponentLands()
    {
        var game = PlayWith(TurbulentLands, "seed-turbulent-land-untapped", "turbulent-wilderness", static game =>
            TestGames.WithZone(game, "p2", Zone.Battlefield, SupportLands(8)));

        AssertUntappedChoiceLand(game, "turbulent-wilderness", "green", "blue", "B", "G");
    }

    [Fact]
    [Rule("614.1d")]
    public void CapabilityDerivedTurbulentLandIgnoresControllerLands()
    {
        var game = PlayWith(TurbulentLands, "seed-turbulent-land-controller", "turbulent-moor", static game =>
            TestGames.WithZone(game, "p1", Zone.Battlefield, SupportLands(8)));

        Assert.True(Played(game, "turbulent-moor").Tapped);
    }

    [Fact]
    [Rule("614.1d")]
    public void CapabilityDerivedTurbulentLandCountsOpponentLandsCollectively()
    {
        var game = PlayWith(TurbulentLands, "seed-turbulent-land-collective", "turbulent-fen", static game =>
            TestGames.WithZone(TestGames.WithZone(game, "p2", Zone.Battlefield, SupportLands(4)), "p3", Zone.Battlefield, SupportLands(4)));

        Assert.False(Played(game, "turbulent-fen").Tapped);
    }

    [Fact]
    [Rule("614.1d")]
    [Rule("702.12")]
    [Rule("605.3")]
    public void CapabilityDerivedArtifactBridgeEntersTappedAndProducesMana()
    {
        var bridge = Snapshot("Razortide Bridge", "This land enters tapped.\nIndestructible\n{T}: Add {W} or {U}.", "Artifact Land", ["Artifact", "Land"], keywords: ["Indestructible"]);
        var game = PlayWith(DerivedBundle(bridge), "seed-artifact-bridge", "razortide-bridge", static game => game);

        var land = Played(game, "razortide-bridge");
        Assert.True(land.Tapped);
        Assert.Equal(["Artifact", "Land"], land.Characteristics.CardTypes);
        Assert.Equal([new EntersTappedEffect(), new IndestructibleEffect()], land.Characteristics.Effects);
        Assert.True(land.Characteristics.IsIndestructible);
        Assert.True(land.Characteristics.IsLand);

        game = EditZone(game, "p1", Zone.Battlefield, static card => card with { Tapped = false });
        var activate = LegalAction(game, "p1", "activate_mana:" + land.Id + ":0");
        Assert.Equal(["white", "blue"], Assert.Single(activate.Inputs).Options.Select(static option => option.Id));
        game = AssertSuccess(ApplyLegal(game, "p1", activate.Id, ("color", "U")));
        Assert.Equal(1, Pool(game, "p1").Blue);
    }

    [Fact]
    [Rule("614.1c")]
    [Rule("614.1d")]
    public void EntryConditionsDecideWhetherALandEntersTapped()
    {
        var bundle = TestCards.Bundle(
            new[] { BasicCountDuals, SlowLands, TurbulentLands, BasicsAnd(GlacialFortress, HallowedFountain, VineglimmerSnarl) }
                .SelectMany(static bundle => bundle.Capabilities!.CardsByOracleId.Values));
        var game = Place(MainPhase(bundle, "seed-entry-conditions"), bundle, "p1", Zone.Hand,
            TestCards.Card("radiant-summit"), TestCards.Card("stormcarved-coast"), TestCards.Card("turbulent-fen"), TestCards.Card("glacial-fortress"),
            TestCards.Card("hallowed-fountain"), TestCards.Card("vineglimmer-snarl"));
        static bool EntersTapped(GameState state, int index) => state.ApplyEntersTapped(Object(state, "p1", Zone.Hand, index), state.Players["p1"]).Tapped;

        Assert.All(Enumerable.Range(0, 6), index => Assert.True(EntersTapped(game, index)));

        var supported = TestGames.WithZone(game, "p1", Zone.Battlefield, BasicLandCard("support-plains", "Plains"), BasicLandCard("support-mountain", "Mountain"));
        supported = TestGames.WithZone(TestGames.WithZone(supported, "p2", Zone.Battlefield, SupportLands(5)), "p3", Zone.Battlefield, SupportLands(3));
        Assert.Equal([false, false, false, false, true, true], Enumerable.Range(0, 6).Select(index => EntersTapped(supported, index)));
    }

    private static SnapshotBundle BasicCountDuals => DerivedBundle(
        Snapshot("Radiant Summit", "({T}: Add {R} or {W}.)\nThis land enters tapped unless you control two or more basic lands.", "Land — Mountain Plains", subtypes: ["Mountain", "Plains"]),
        Snapshot("Vernal Fen", "({T}: Add {B} or {G}.)\nThis land enters tapped unless you control two or more basic lands.", "Land — Swamp Forest", subtypes: ["Swamp", "Forest"]));

    private static SnapshotBundle SlowLands => DerivedBundle(
        Snapshot("Stormcarved Coast", "This land enters tapped unless you control two or more other lands.\n{T}: Add {U} or {R}."),
        Snapshot("Sundown Pass", "This land enters tapped unless you control two or more other lands.\n{T}: Add {R} or {W}."));

    private static SnapshotBundle TurbulentLands => DerivedBundle(
        Snapshot("Turbulent Fen", "({T}: Add {B} or {G}.)\nThis land enters tapped unless your opponents control eight or more lands.", "Land — Swamp Forest", subtypes: ["Swamp", "Forest"]),
        Snapshot("Turbulent Moor", "({T}: Add {W} or {B}.)\nThis land enters tapped unless your opponents control eight or more lands.", "Land — Plains Swamp", subtypes: ["Plains", "Swamp"]),
        Snapshot("Turbulent Steppe", "({T}: Add {R} or {W}.)\nThis land enters tapped unless your opponents control eight or more lands.", "Land — Mountain Plains", subtypes: ["Mountain", "Plains"]),
        Snapshot("Turbulent Wilderness", "({T}: Add {G} or {U}.)\nThis land enters tapped unless your opponents control eight or more lands.", "Land — Forest Island", subtypes: ["Forest", "Island"]));

    /// <summary>Plays <paramref name="cardId"/> from p1's hand after <paramref name="setup"/> and returns the game.</summary>
    private static GameState PlayWith(SnapshotBundle bundle, string seed, string cardId, Func<GameState, GameState> setup) =>
        AssertSuccess(ApplyLegal(setup(InHand(bundle, seed, cardId)), "p1", "play_land:p1:hand:0"));

    /// <summary>Asserts the played land is untapped, offers its two colors, rejects another, and taps for the chosen one.</summary>
    private static void AssertUntappedChoiceLand(GameState game, string cardId, string first, string second, string offColor, string chosen)
    {
        var land = Played(game, cardId);
        Assert.False(land.Tapped);
        var activate = LegalAction(game, "p1", "activate_mana:" + land.Id + ":0");
        Assert.Equal(["color"], activate.InputKeys);
        Assert.Equal([first, second], Assert.Single(activate.Inputs).Options.Select(static option => option.Id));
        AssertFails(RulesErrorCodes.InvalidManaColor, ApplyLegal(game, "p1", activate.Id, ("color", offColor)));
        game = AssertSuccess(ApplyLegal(game, "p1", activate.Id, ("color", chosen)));
        Assert.Equal(1, ManaPayment.Total(Pool(game, "p1")));
        Assert.True(Played(game, cardId).Tapped);
        Assert.Empty(EventsOfType(game, GameEventTypes.CapabilityEffectDeferred));
    }

    private static SeatCard BasicLandCard(string cardId, string subtype) => TestCards.Card(cardId, subtype, TestCards.BasicLand(subtype));

    private static ImmutableArray<SeatCard> SupportLands(int count) =>
        [.. Enumerable.Range(0, count).Select(static index => SubtypeLand("support-land-" + index.ToString(System.Globalization.CultureInfo.InvariantCulture)))];
}
