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
/// Activated abilities: targets, library searches, sacrifice, discard, and life costs, and the
/// ability resolving.
/// </summary>
public sealed class ActivationTests
{
    private static CatalogCardSnapshot WarRoom => Snapshot("War Room",
        "{T}: Add {C}.\n{3}, {T}, Pay life equal to the number of colors in your commanders' color identity: Draw a card.");

    private static CatalogCardSnapshot TerramorphicExpanse => Snapshot("Terramorphic Expanse",
        "{T}, Sacrifice this land: Search your library for a basic land card, put it onto the battlefield tapped, then shuffle.");

    private static CatalogCardSnapshot FabledPassage => Snapshot("Fabled Passage",
        "{T}, Sacrifice this land: Search your library for a basic land card, put it onto the battlefield tapped, then shuffle. Then if you control four or more lands, untap that land.");

    private static CatalogCardSnapshot FloodedStrand => Snapshot("Flooded Strand",
        "{T}, Pay 1 life, Sacrifice this land: Search your library for a Plains or Island card, put it onto the battlefield, then shuffle.");

    [Fact]
    [Rule("602.2")]
    [Rule("601.2c")]
    [Rule("608.2c")]
    [Rule("701.26b")]
    public void CapabilityDerivedVoltaicKeyTargetsAnArtifact()
    {
        var bundle = DerivedBundle(Snapshot("Voltaic Key", "{1}, {T}: Untap target artifact.", "Artifact", ["Artifact"], manaCost: "{1}"));
        var game = Place(MainPhase(bundle, "seed-voltaic-key"), bundle, "p1", Zone.Battlefield,
            TestCards.Card("voltaic-key"),
            TestCards.Card("target-artifact", "Target Artifact", TestCards.Artifact()),
            TestCards.Card("target-creature", "Target Creature", TestCards.Creature(1, 1)));
        game = WithPool(EditZone(game, "p1", Zone.Battlefield, static card => card with { Tapped = card.CardId != "voltaic-key" }), "p1", new ManaPool { Colorless = 1 });

        var action = LegalAction(game, "p1", "activate:p1:battlefield:0:0");
        Assert.Equal(["target_object_id"], action.InputKeys);
        var input = Assert.Single(action.Inputs);
        Assert.Equal(("target_object_id", "object_id", InputVisibility.Controller), (input.Key, input.Kind, input.Visibility));
        var optionIds = input.Options.Select(static option => option.Id).ToImmutableArray();
        Assert.Contains("p1:battlefield:1", optionIds);
        Assert.Contains("p1:battlefield:0", optionIds);
        Assert.DoesNotContain("p1:battlefield:2", optionIds);
        Assert.Equal((RulesValue)true, input.Options.Single(static option => option.Id == "p1:battlefield:1").Details.Entries["tapped"]);
        var request = Assert.IsType<ActivationCostRequest>(Assert.Single(action.Costs));
        Assert.Equal((new Cost { Generic = 1 }, true), (request.Mana, request.Tap));
        AssertFails(RulesErrorCodes.TargetRequired, ApplyLegal(game, "p1", action.Id));
        AssertFails(RulesErrorCodes.IllegalTarget, ApplyLegal(game, "p1", action.Id, ("target_object_id", "p1:battlefield:2")));

        game = AssertSuccess(ApplyLegal(game, "p1", action.Id, ("target_object_id", "p1:battlefield:1")));

        Assert.True(OnBattlefield(game, "p1:battlefield:0").Tapped);
        Assert.Equal(0, ManaPayment.Total(Pool(game, "p1")));
        var item = Assert.Single(game.Stack);
        Assert.Equal((StackItemType.ActivatedAbility, "p1", "p1:battlefield:0"), (item.Type, item.ControllerId, item.SourceObjectId));
        Assert.Equal([new UntapEffect("artifact")], item.Payload.Effects);
        Assert.Equal("p1:battlefield:1", Assert.Single(item.Payload.Targets).Id);
        var activated = Assert.Single(EventsOfType(game, GameEventTypes.ActivatedAbilityActivated));
        Assert.Equal(RulesValue.Map([("ability_index", 0L), ("card_id", "voltaic-key"), ("stack_item_id", item.Id)]), activated.Details);

        game = PassRoundLegal(game);

        Assert.False(OnBattlefield(game, "p1:battlefield:1").Tapped);
        Assert.True(OnBattlefield(game, "p1:battlefield:0").Tapped);
        Assert.Equal(0, ManaPayment.Total(Pool(game, "p1")));
        Assert.Empty(EventsOfType(game, GameEventTypes.CapabilityEffectDeferred));
        Assert.True(UntapApplied(game, "p1:battlefield:1", untapped: true));
    }

    [Fact]
    [Rule("608.2b")]
    [Rule("701.26b")]
    public void CapabilityDerivedVoltaicKeyHandlesAlreadyUntappedAndIllegalResolutionTargets()
    {
        const string ActivateId = "activate:p1:battlefield:0:0";
        var bundle = DerivedBundle(Snapshot("Voltaic Key", "{1}, {T}: Untap target artifact.", "Artifact", ["Artifact"], manaCost: "{1}"));
        var game = Place(MainPhase(bundle, "seed-voltaic-key-resolution"), bundle, "p1", Zone.Battlefield,
            TestCards.Card("voltaic-key"),
            TestCards.Card("target-artifact", "Target Artifact", TestCards.Artifact()));
        game = WithPool(game, "p1", new ManaPool { Colorless = 2 });

        game = PassRoundLegal(AssertSuccess(ApplyLegal(game, "p1", ActivateId, ("target_object_id", "p1:battlefield:1"))));

        Assert.True(UntapApplied(game, "p1:battlefield:1", untapped: false));

        game = WithPool(EditZone(game, "p1", Zone.Battlefield, static card => card.CardId == "voltaic-key" ? card with { Tapped = false } : card), "p1", new ManaPool { Colorless = 1 });
        game = AssertSuccess(ApplyLegal(game, "p1", ActivateId, ("target_object_id", "p1:battlefield:1")));
        game = EditZone(game, "p1", Zone.Battlefield, static card => card.CardId == "target-artifact"
            ? card with { Characteristics = new ObjectCharacteristics { CardTypes = ["Creature"], TypeLine = "Creature" } }
            : card);

        game = PassRoundLegal(game);

        Assert.Contains(EventsOfType(game, GameEventTypes.CapabilityEffectDeferred), static e =>
            e.Details.Entries["effect"] == (RulesValue)"untap" && e.Details.Entries["reason"] == (RulesValue)DeferredEffectReasons.TargetMissing);
    }

    private static bool UntapApplied(GameState game, string targetId, bool untapped) =>
        EventsOfType(game, GameEventTypes.CapabilityEffectApplied).Any(e =>
            e.Details.Entries["effect"] == (RulesValue)"untap" &&
            e.Details.Entries["target_id"] == (RulesValue)targetId &&
            e.Details.Entries["untapped"] == (RulesValue)untapped);

    [Fact]
    [Rule("614.1d")]
    [Rule("605.3")]
    [Rule("602.2")]
    [Rule("701.22a")]
    public void CapabilityDerivedCampusLandEntersTappedAndCanActivatePaidScry()
    {
        var bundle = DerivedBundle(Snapshot("Quandrix Campus",
            "This land enters tapped.\n{T}: Add {G} or {U}.\n{4}, {T}: Scry 1. (Look at the top card of your library. You may put that card on the bottom.)",
            keywords: ["Scry"]));
        var game = AssertSuccess(ApplyLegal(Place(MainPhase(bundle, "seed-campus"), bundle, "p1", Zone.Hand, TestCards.Card("quandrix-campus")), "p1", "play_land:p1:hand:0"));
        Assert.True(OnBattlefield(game, "p1:hand:0").Tapped);
        Assert.DoesNotContain(RulesEngine.LegalActions(game, "p1", Viewer.Seat("p1")), static action => action.Type == ActionTypes.ActivateAbility);

        game = EditZone(game, "p1", Zone.Battlefield, static card => card with { Tapped = false });
        var mana = LegalAction(game, "p1", "activate_mana:p1:hand:0:0");
        Assert.Equal(["green", "blue"], Assert.Single(mana.Inputs).Options.Select(static option => option.Id));
        Assert.Equal(1, Pool(AssertSuccess(ApplyLegal(game, "p1", mana.Id, ("color", "G"))), "p1").Green);

        Assert.DoesNotContain(RulesEngine.LegalActions(game, "p1", Viewer.Seat("p1")), static action => action.Type == ActionTypes.ActivateAbility);
        AssertFails(RulesErrorCodes.InsufficientMana, Activate(game, "p1", "p1:hand:0", 0, "battlefield"));

        game = TestGames.WithZone(WithPool(game, "p1", new ManaPool { Colorless = 4 }), "p1", Zone.Library,
            TestCards.Card("top-card", "Top Card", TestCards.Artifact()), TestCards.Card("second-card", "Second Card", TestCards.Artifact()));
        var scry = LegalAction(game, "p1", "activate:p1:hand:0:0");
        var request = Assert.IsType<ActivationCostRequest>(Assert.Single(scry.Costs));
        Assert.Equal((new Cost { Generic = 4 }, true), (request.Mana, request.Tap));
        game = AssertSuccess(ApplyLegal(game, "p1", scry.Id));

        Assert.Equal(new ManaPool(), Pool(game, "p1"));
        Assert.True(OnBattlefield(game, "p1:hand:0").Tapped);
        var item = Assert.Single(game.Stack);
        Assert.Equal(StackItemType.ActivatedAbility, item.Type);
        Assert.Equal([new ScryEffect(1)], item.Payload.Effects);

        game = AssertSuccess(ApplyLegal(game, "p1", "pass_priority", ("scry_bottom", true)));
        game = TestGames.ApplyAll(game, Pass("p2"), Pass("p3"), Pass("p4"));

        Assert.Empty(game.Stack);
        Assert.Equal(["second-card", "top-card"], game.Players["p1"].Zones.Library.Select(static card => card.CardId));
        Assert.Empty(EventsOfType(game, GameEventTypes.CapabilityEffectDeferred));
        Assert.Contains(EventsOfType(game, GameEventTypes.CapabilityEffectApplied), static e =>
            e.Details.Entries["effect"] == (RulesValue)"scry" && e.Details.Entries["moved_to_bottom"] == (RulesValue)true);
    }

    [Fact]
    [Rule("702.29a")]
    [Rule("121.1")]
    public void CapabilityDerivedCyclingLandCanBeCycledFromHand()
    {
        var game = WithPool(Place(MainPhase(CyclingLands, "seed-cycling-land-hand"), CyclingLands, "p1", Zone.Hand, TestCards.Card("rain-slicked-copse")),
            "p1", new ManaPool { Colorless = 2 });
        game = TestGames.WithZone(game, "p1", Zone.Library, TestCards.Card("drawn-card", "Drawn Card", TestCards.Artifact()));

        var action = LegalAction(game, "p1", "activate:p1:hand:0:0");
        Assert.Equal(RulesValue.Map([("object_id", "p1:hand:0"), ("ability_index", 0L), ("source_zone", "hand")]), action.Args);
        var request = Assert.IsType<ActivationCostRequest>(Assert.Single(action.Costs));
        Assert.Equal((new Cost { Generic = 2 }, false, false, true), (request.Mana, request.Tap, request.SacrificeSelf, request.DiscardSelf));

        game = AssertSuccess(ApplyLegal(game, "p1", action.Id));

        Assert.Equal(new ManaPool(), Pool(game, "p1"));
        Assert.Empty(game.Players["p1"].Zones.Hand);
        var discarded = Assert.Single(game.Players["p1"].Zones.Graveyard);
        Assert.Equal(("rain-slicked-copse", "p1:hand:0", Zone.Graveyard), (discarded.CardId, discarded.Id, discarded.Zone));
        var item = Assert.Single(game.Stack);
        Assert.Equal((StackItemType.ActivatedAbility, "p1", "p1:hand:0", (Zone?)Zone.Hand), (item.Type, item.ControllerId, item.SourceObjectId, item.Payload.SourceZone));
        Assert.Equal([new DrawCardsEffect(1, false, "controller", null)], item.Payload.Effects);
        Assert.Equal((Zone?)Zone.Graveyard, Assert.Single(EventsOfType(game, GameEventTypes.ActivatedAbilityActivated)).Zone);

        game = PassRoundLegal(game);

        Assert.Empty(game.Stack);
        Assert.Equal("drawn-card", Assert.Single(game.Players["p1"].Zones.Hand).CardId);
        Assert.Empty(game.Players["p1"].Zones.Library);
        AssertDrewOne(game);
    }

    [Fact]
    [Rule("702.29a")]
    public void CapabilityDerivedCyclingLandDoesNotExposeHandCyclingFromBattlefield()
    {
        var game = AssertSuccess(ApplyLegal(Place(MainPhase(CyclingLands, "seed-cycling-land-battlefield"), CyclingLands, "p1", Zone.Hand, TestCards.Card("raugrin-triome")),
            "p1", "play_land:p1:hand:0"));
        game = WithPool(EditZone(game, "p1", Zone.Battlefield, static card => card with { Tapped = false }), "p1", new ManaPool { Colorless = 3 });

        Assert.DoesNotContain("activate:p1:hand:0:0", LegalActionIds(game, "p1"));
        AssertFails(RulesErrorCodes.InvalidActivatedSourceZone, Activate(game, "p1", "p1:hand:0", 0, "battlefield"));
    }

    [Fact]
    [Rule("702.29a")]
    [Rule("602.2")]
    public void HandActivationsCheckTheSourceZoneAndItsCosts()
    {
        var game = WithPool(Place(MainPhase(CyclingLands, "seed-cycling-guards"), CyclingLands, "p1", Zone.Hand, TestCards.Card("rain-slicked-copse")),
            "p1", new ManaPool { Colorless = 1 });
        var copse = Object(game, "p1", Zone.Hand, 0);
        var cycling = Assert.Single(GameState.ActivatedAbilitiesOf(copse));

        Assert.False(game.AbilityActivatable("p1", copse, cycling, Zone.Hand));
        AssertFails(RulesErrorCodes.InsufficientMana, Activate(game, "p1", "p1:hand:0", 0, "hand"));
        AssertFails(RulesErrorCodes.UnsupportedActivatedSourceZone, Activate(game, "p1", "p1:hand:0", 0, "graveyard"));
        AssertFails(RulesErrorCodes.ObjectNotOnBattlefield, Activate(game, "p1", "p1:hand:0", 0, "battlefield"));
        AssertFails(RulesErrorCodes.UnknownActivatedAbility, Activate(game, "p1", "p1:hand:0", 1, "hand"));
        AssertFails(RulesErrorCodes.UnexpectedActionArgs, Activate(game, "p1", "p1:hand:0", 0, "hand", ("library_card_id", "p1:library:0")));
        Assert.True(WithPool(game, "p1", new ManaPool { Colorless = 2 }).AbilityActivatable("p1", copse, cycling, Zone.Hand));
    }

    [Fact]
    [Rule("602.2")]
    public void AnActivationWithoutATapCostLeavesItsTappedSourceTapped()
    {
        var ability = new ActivatedAbility(new ActivationCost(false, false, false, new Cost { Generic = 1 }, null, false), [new ScryEffect(1)], Zone.Battlefield);
        var game = WithPool(WithBattlefield(MainPhase(seed: "seed-untapped-cost"), "p1", [TestCards.Card("tapped-relic", "Tapped Relic", Permanent([ability]))],
            static card => card with { Tapped = true }), "p1", new ManaPool { Colorless = 1 });

        game = AssertSuccess(ApplyLegal(game, "p1", "activate:p1:battlefield:0:0"));

        Assert.True(OnBattlefield(game, "p1:battlefield:0").Tapped);
        Assert.Equal(StackItemType.ActivatedAbility, Assert.Single(game.Stack).Type);
    }

    [Fact]
    [Rule("113.6")]
    [Rule("113.6j")]
    public void AHandAbilityWithoutADiscardCostIsNotOffered()
    {
        var ability = new ActivatedAbility(new ActivationCost(false, false, false, new Cost { Generic = 1 }, null, false), [new DrawCardsEffect(1, false, "controller", null)], Zone.Hand);
        var game = WithPool(TestGames.WithZone(MainPhase(seed: "seed-hand-no-discard"), "p1", Zone.Hand, TestCards.Card("hand-relic", "Hand Relic", Permanent([ability]))),
            "p1", new ManaPool { Colorless = 1 });

        Assert.DoesNotContain("activate:p1:hand:0:0", LegalActionIds(game, "p1"));
        AssertFails(RulesErrorCodes.UnsupportedActivatedSourceCost, Activate(game, "p1", "p1:hand:0", 0, "hand"));
    }

    [Fact]
    [Rule("701.23b")]
    public void ASearchAbilityWithNoMatchingCardFindsNothing()
    {
        var game = PlayedFetch(TerramorphicExpanse, "seed-fetch-none", TestCards.Card("nonland-artifact", "Nonland Artifact", TestCards.Artifact()));

        var input = Assert.Single(LegalAction(game, "p1", "activate:p1:hand:0:0").Inputs);
        Assert.Equal((false, 0), (input.Required, input.Options.Length));
        game = PassRoundLegal(AssertSuccess(ApplyLegal(game, "p1", "activate:p1:hand:0:0")));

        Assert.Empty(game.Players["p1"].Zones.Battlefield);
        Assert.Equal("nonland-artifact", Assert.Single(game.Players["p1"].Zones.Library).CardId);
        Assert.Empty(EventsOfType(game, GameEventTypes.CapabilityEffectDeferred));
    }

    [Fact]
    [Rule("602.2")]
    [Rule("701.21a")]
    [Rule("701.23a")]
    [Rule("701.24a")]
    public void CapabilityDerivedTerramorphicExpanseSacrificesToSearchABasicLand()
    {
        var game = PlayedFetch(TerramorphicExpanse, "seed-fetch",
            BasicLandCard("basic-island", "Island"), BasicLandCard("basic-plains", "Plains"), TestCards.Card("nonland-artifact", "Nonland Artifact", TestCards.Artifact()));

        var action = LegalAction(game, "p1", "activate:p1:hand:0:0");
        Assert.Equal(["library_card_id"], action.InputKeys);
        var input = Assert.Single(action.Inputs);
        Assert.Equal(("library_card_id", "library_card", InputVisibility.Controller), (input.Key, input.Kind, input.Visibility));
        Assert.Equal(["p1:library:0", "p1:library:1"], input.Options.Select(static option => option.Id));
        var request = Assert.IsType<ActivationCostRequest>(Assert.Single(action.Costs));
        Assert.Equal((true, true, 0L), (request.Tap, request.SacrificeSelf, request.Life));
        AssertFails(RulesErrorCodes.InvalidLibraryCardChoice, ApplyLegal(game, "p1", action.Id, ("library_card_id", "p1:library:2")));

        game = AssertSuccess(ApplyLegal(game, "p1", action.Id, ("library_card_id", "p1:library:0")));

        AssertSacrificed(game, "terramorphic-expanse", "p1:hand:0");
        ResolveSearch(game, "p1:library:0", "basic-island", tapped: true);
    }

    [Fact]
    [Rule("602.2")]
    [Rule("701.21a")]
    [Rule("701.23a")]
    [Rule("701.23b")]
    [Rule("302.6")]
    public void CapabilityDerivedSakuraTribeElderSacrificesToSearchABasicLand()
    {
        var bundle = DerivedBundle(Snapshot("Sakura-Tribe Elder",
            "Sacrifice this creature: Search your library for a basic land card, put that card onto the battlefield tapped, then shuffle.",
            "Creature — Snake Shaman", ["Creature"], ["Snake", "Shaman"], "{1}{G}", power: "1", toughness: "1"));
        var game = EditZone(Place(MainPhase(bundle, "seed-sakura-search"), bundle, "p1", Zone.Battlefield, TestCards.Card("sakura-tribe-elder")),
            "p1", Zone.Battlefield, static card => card with { SummoningSick = true });
        game = TestGames.WithZone(game, "p1", Zone.Library,
            BasicLandCard("basic-forest", "Forest"), BasicLandCard("basic-swamp", "Swamp"), TestCards.Card("nonland-artifact", "Nonland Artifact", TestCards.Artifact()));

        var action = LegalAction(game, "p1", "activate:p1:battlefield:0:0");
        Assert.Equal(["p1:library:0", "p1:library:1"], Assert.Single(action.Inputs).Options.Select(static option => option.Id));
        var request = Assert.IsType<ActivationCostRequest>(Assert.Single(action.Costs));
        Assert.Equal((false, true, 0L), (request.Tap, request.SacrificeSelf, request.Life));
        Assert.False(Assert.Single(action.Inputs).Required);
        Assert.Null(Assert.Single(AssertSuccess(ApplyLegal(game, "p1", action.Id)).Stack).Payload.SelectedLibraryCardId);
        AssertFails(RulesErrorCodes.InvalidLibraryCardChoice, ApplyLegal(game, "p1", action.Id, ("library_card_id", 0L)));
        AssertFails(RulesErrorCodes.InvalidLibraryCardChoice, ApplyLegal(game, "p1", action.Id, ("library_card_id", "p1:library:2")));

        game = AssertSuccess(ApplyLegal(game, "p1", action.Id, ("library_card_id", "p1:library:0")));

        AssertSacrificed(game, "sakura-tribe-elder", "p1:battlefield:0");
        game = ResolveSearch(game, "p1:library:0", "basic-forest", tapped: true);
        Assert.DoesNotContain(game.Players["p1"].Zones.Battlefield, static card => card.CardId == "sakura-tribe-elder");
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [Rule("701.23a")]
    [Rule("701.24a")]
    [Rule("608.2c")]
    public void CapabilityDerivedFabledPassageUntapsTheFetchedLandOnlyAtFourLands(int supportLands)
    {
        var bundle = DerivedBundle(FabledPassage);
        var game = Place(MainPhase(bundle, "seed-fabled-" + supportLands.ToString(System.Globalization.CultureInfo.InvariantCulture)), bundle, "p1", Zone.Battlefield,
            [TestCards.Card("fabled-passage"), .. Enumerable.Range(0, supportLands).Select(static index => LandPlayTests.SubtypeLand("support-land-" + index.ToString(System.Globalization.CultureInfo.InvariantCulture)))]);
        game = TestGames.WithZone(game, "p1", Zone.Library, BasicLandCard("basic-island", "Island"));

        game = AssertSuccess(ApplyLegal(game, "p1", "activate:p1:battlefield:0:0", ("library_card_id", "p1:library:0")));

        AssertSacrificed(game, "fabled-passage", "p1:battlefield:0");
        var search = Assert.IsType<SearchLibraryToBattlefieldEffect>(Assert.Single(Assert.Single(game.Stack).Payload.Effects));
        Assert.Equal(4, search.UntapIf!.MinLands);
        Assert.Equal(supportLands, game.Players["p1"].Zones.Battlefield.Length);

        // The condition counts the fetched land: three other lands make four, two make three.
        game = ResolveSearch(game, "p1:library:0", "basic-island", tapped: supportLands < 3);
        Assert.Equal(supportLands + 1, game.Players["p1"].Zones.Battlefield.Count(static card => card.Characteristics.IsLand));
    }

    [Fact]
    [Rule("119.4")]
    [Rule("602.2")]
    [Rule("701.21a")]
    [Rule("701.23a")]
    [Rule("701.24a")]
    public void CapabilityDerivedFloodedStrandPaysLifeAndSearchesPlainsOrIslandLands()
    {
        var game = PlayedFetch(FloodedStrand, "seed-flooded-strand",
            LandPlayTests.SubtypeLand("hallowed-fountain", "Plains", "Island"), BasicLandCard("basic-swamp", "Swamp"), BasicLandCard("basic-island", "Island"));

        var action = LegalAction(game, "p1", "activate:p1:hand:0:0");
        Assert.Equal(["p1:library:0", "p1:library:2"], Assert.Single(action.Inputs).Options.Select(static option => option.Id));
        var request = Assert.IsType<ActivationCostRequest>(Assert.Single(action.Costs));
        Assert.Equal((1L, true), (request.Life, request.SacrificeSelf));

        game = AssertSuccess(ApplyLegal(game, "p1", action.Id, ("library_card_id", "p1:library:0")));

        Assert.Equal(39, game.Players["p1"].Life);
        Assert.Equal((RulesValue)1L, Assert.Single(EventsOfType(game, GameEventTypes.LifePaid)).Details.Entries["amount"]);
        AssertSacrificed(game, "flooded-strand", "p1:hand:0");
        ResolveSearch(game, "p1:library:0", "hallowed-fountain", tapped: false);
    }

    [Fact]
    [Rule("119.4")]
    [Rule("903.4")]
    [Rule("121.1")]
    public void CapabilityDerivedWarRoomPaysCommanderColorIdentityLifeCost()
    {
        var game = TestGames.WithZone(WarRoomGame("seed-war-room", 5, "W", "B"), "p1", Zone.Library, TestCards.Card("drawn-card", "Drawn Card", TestCards.Artifact()));
        var handSize = game.Players["p1"].Zones.Hand.Length;

        var action = LegalAction(game, "p1", "activate:p1:battlefield:0:0");
        var request = Assert.IsType<ActivationCostRequest>(Assert.Single(action.Costs));
        Assert.Equal(("p1:battlefield:0", new Cost { Generic = 3 }, 2L, true), (request.ObjectId, request.Mana, request.Life, request.Tap));
        game = AssertSuccess(ApplyLegal(game, "p1", action.Id));

        Assert.Equal(3, game.Players["p1"].Life);
        Assert.Equal(new ManaPool(), Pool(game, "p1"));
        Assert.True(Object(game, "p1", Zone.Battlefield, 0).Tapped);
        var paid = Assert.Single(EventsOfType(game, GameEventTypes.LifePaid));
        Assert.Equal(("p1", (RulesValue)2L), (paid.PlayerId, paid.Details.Entries["amount"]));
        Assert.Equal([new DrawCardsEffect(1, false, "controller", null)], Assert.Single(game.Stack).Payload.Effects);

        game = PassRoundLegal(game);

        Assert.Empty(game.Stack);
        Assert.Equal(handSize + 1, game.Players["p1"].Zones.Hand.Length);
        Assert.Equal("drawn-card", game.Players["p1"].Zones.Hand[0].CardId);
        Assert.Empty(game.Players["p1"].Zones.Library);
        AssertDrewOne(game);
    }

    [Fact]
    [Rule("119.4")]
    public void CapabilityDerivedWarRoomRejectsDynamicLifeCostWhenLifeIsInsufficient()
    {
        var game = WarRoomGame("seed-war-room-insufficient", 1, "W", "B");
        var warRoom = Object(game, "p1", Zone.Battlefield, 0);

        Assert.False(game.AbilityActivatable("p1", warRoom, Assert.Single(GameState.ActivatedAbilitiesOf(warRoom)), Zone.Battlefield));
        AssertFails(RulesErrorCodes.InsufficientLife, game.ActivateAbility("p1", RulesValue.Map([("object_id", "p1:battlefield:0"), ("ability_index", 0L)])));
    }

    [Fact]
    [Rule("119.4")]
    [Rule("903.4")]
    [Rule("704.5a")]
    public void CapabilityDerivedWarRoomSupportsZeroAndExactLethalDynamicLifeCosts()
    {
        var colorless = WarRoomGame("seed-war-room-colorless", 5);
        Assert.Equal(0, Assert.IsType<ActivationCostRequest>(Assert.Single(LegalAction(colorless, "p1", "activate:p1:battlefield:0:0").Costs)).Life);
        colorless = AssertSuccess(ApplyLegal(colorless, "p1", "activate:p1:battlefield:0:0"));
        Assert.Equal(5, colorless.Players["p1"].Life);
        Assert.Empty(EventsOfType(colorless, GameEventTypes.LifePaid));

        var lethal = AssertSuccess(ApplyLegal(WarRoomGame("seed-war-room-lethal", 2, "W", "B"), "p1", "activate:p1:battlefield:0:0"));
        Assert.Equal(0, lethal.Players["p1"].Life);
        Assert.True(lethal.Players["p1"].HasLost);
        Assert.Contains(lethal.Events, static e => e.Type == GameEventTypes.StateBasedActionApplied && e.PlayerId == "p1" && e.Details.Entries["action"] == (RulesValue)"player_lost");
    }

    [Fact]
    [Rule("701.21a")]
    [Rule("119.4")]
    public void ASacrificeCostIsRecordedWithACostCauseBeforeTheLifePayment()
    {
        var game = PlayedFetch(FloodedStrand, "seed-zone-sacrifice", BasicLandCard("basic-island", "Island"));
        var before = game;

        game = AssertSuccess(ApplyLegal(game, "p1", "activate:p1:hand:0:0", ("library_card_id", "p1:library:0")));

        Assert.Equal(
            [GameEventTypes.ObjectZoneChanged, GameEventTypes.LifePaid, GameEventTypes.ActivatedAbilityActivated],
            EventAssert.TypesSince(game, before.Events.Count));
        var sacrificed = EventAssert.ZoneChangeOf(game, "p1:hand:0", before.Events.Count);
        EventAssert.ZoneChanged(sacrificed, "p1:hand:0", "flooded-strand", "p1", "p1", Zone.Battlefield, Zone.Graveyard, ZoneChangeReason.Sacrificed);
        CauseAssert.Is(sacrificed.Cause, EventCauseKind.Cost, "p1", sourceObjectId: "p1:hand:0", sourceCardId: "flooded-strand");
        StateDifference.AssertCovered(before, game);
    }

    [Fact]
    [Rule("701.23a")]
    public void ASearchRecordsTheFoundCardMovingFromTheLibraryToTheBattlefield()
    {
        var game = PlayedFetch(TerramorphicExpanse, "seed-zone-search", BasicLandCard("basic-island", "Island"));
        game = AssertSuccess(ApplyLegal(game, "p1", "activate:p1:hand:0:0", ("library_card_id", "p1:library:0")));
        var before = game;

        game = PassRoundLegal(game);

        var found = EventAssert.ZoneChangeOf(game, "p1:library:0", before.Events.Count);
        EventAssert.ZoneChanged(found, "p1:library:0", "basic-island", "p1", "p1", Zone.Library, Zone.Battlefield, ZoneChangeReason.Searched);
        var applied = Assert.Single(EventAssert.Since(game, before.Events.Count, GameEventTypes.CapabilityEffectApplied));
        Assert.Equal(applied.Cause, found.Cause);
        CauseAssert.Is(found.Cause, EventCauseKind.StackItem, "p1", before.Stack[0].Id, "p1:hand:0", "terramorphic-expanse", "search_library_to_battlefield", 0);
        Assert.True(found.Index < applied.Index);
        StateDifference.AssertCovered(before, game);
    }

    [Fact]
    [Rule("701.9a")]
    [Rule("702.29a")]
    public void ADiscardCostIsRecordedWithACostCause()
    {
        var game = WithPool(Place(MainPhase(CyclingLands, "seed-zone-discard"), CyclingLands, "p1", Zone.Hand, TestCards.Card("rain-slicked-copse")),
            "p1", new ManaPool { Colorless = 2 });
        var before = game;

        game = AssertSuccess(ApplyLegal(game, "p1", "activate:p1:hand:0:0"));

        Assert.Equal([GameEventTypes.ObjectZoneChanged, GameEventTypes.ActivatedAbilityActivated], EventAssert.TypesSince(game, before.Events.Count));
        var discarded = EventAssert.ZoneChangeOf(game, "p1:hand:0", before.Events.Count);
        EventAssert.ZoneChanged(discarded, "p1:hand:0", "rain-slicked-copse", "p1", "p1", Zone.Hand, Zone.Graveyard, ZoneChangeReason.Discarded);
        CauseAssert.Is(discarded.Cause, EventCauseKind.Cost, "p1", sourceObjectId: "p1:hand:0", sourceCardId: "rain-slicked-copse");
        StateDifference.AssertCovered(before, game);
    }

    private static SnapshotBundle CyclingLands => DerivedBundle(
        Snapshot("Rain-Slicked Copse", "({T}: Add {G} or {U}.)\nThis land enters tapped.\nCycling {2} ({2}, Discard this card: Draw a card.)",
            "Land — Forest Island", subtypes: ["Forest", "Island"], keywords: ["Cycling"]),
        Snapshot("Raugrin Triome", "({T}: Add {U}, {R}, or {W}.)\nThis land enters tapped.\nCycling {3} ({3}, Discard this card: Draw a card.)",
            "Land — Island Mountain Plains", subtypes: ["Island", "Mountain", "Plains"], keywords: ["Cycling"]));

    /// <summary>A fetch land played from p1's hand onto an otherwise empty battlefield, with the given library.</summary>
    private static GameState PlayedFetch(CatalogCardSnapshot fetch, string seed, params ImmutableArray<SeatCard> library)
    {
        var bundle = DerivedBundle(fetch);
        var game = TestGames.WithZone(Place(MainPhase(bundle, seed), bundle, "p1", Zone.Hand, TestCards.Card(fetch.OracleCardId)), "p1", Zone.Library, library);
        return AssertSuccess(ApplyLegal(game, "p1", "play_land:p1:hand:0"));
    }

    /// <summary>A War Room on p1's battlefield, three colorless mana, and a commander with the given colors.</summary>
    private static GameState WarRoomGame(string seed, long life, params ImmutableArray<string> commanderColors)
    {
        var bundle = DerivedBundle(WarRoom);
        var game = Place(MainPhase(bundle, seed), bundle, "p1", Zone.Battlefield, TestCards.Card("war-room"));
        game = TestGames.WithZone(game, "p1", Zone.Command,
            new SeatCard { CardId = "test-commander", CommanderDesignationId = "p1:commander:0", Characteristics = new() { ColorIdentity = commanderColors } });
        return WithLife(WithPool(game, "p1", new ManaPool { Colorless = 3 }), "p1", life);
    }

    private static void AssertDrewOne(GameState game)
    {
        Assert.Contains(EventsOfType(game, GameEventTypes.CapabilityEffectApplied), static e =>
            e.PlayerId == "p1" && e.Details.Entries["effect"] == (RulesValue)"draw_cards" && e.Details.Entries["amount"] == (RulesValue)1L);
        Assert.Empty(EventsOfType(game, GameEventTypes.CapabilityEffectDeferred));
    }

    private static void AssertSacrificed(GameState game, string cardId, string objectId)
    {
        var sacrificed = Assert.Single(game.Players["p1"].Zones.Graveyard);
        Assert.Equal((cardId, objectId, Zone.Graveyard, false), (sacrificed.CardId, sacrificed.Id, sacrificed.Zone, sacrificed.Tapped));
        Assert.DoesNotContain(game.Players["p1"].Zones.Battlefield, card => card.Id == objectId);
        Assert.Equal(StackItemType.ActivatedAbility, Assert.Single(game.Stack).Type);
    }

    private static SeatCard BasicLandCard(string cardId, string subtype) => TestCards.Card(cardId, subtype, TestCards.BasicLand(subtype));
}
