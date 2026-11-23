using System.Collections.Immutable;
using Grimoire.GameRules.Engine;
using static Grimoire.GameRules.Capabilities.Providers.ProviderSupport;

namespace Grimoire.GameRules.Capabilities.Providers;

/// <summary>
/// Exact mana sources for selected Commander coverage: lands, mana rocks, and mana creatures whose
/// whole text the mana, enters-tapped, trigger, and activated primitives represent.
/// </summary>
internal sealed class SelectedManaSources : ExactCardProvider
{
    /// <summary>"{3}, {T}, Pay life equal to the number of colors in your commanders' color identity: Draw a card."</summary>
    private static readonly ActivatedAbility WarRoomDraw = new(
        new ActivationCost(true, false, false, new Cost { Generic = 3 }, null, true),
        [new DrawCardsEffect(1, false, "controller", null)],
        Zone.Battlefield);

    /// <summary>"{4}, {T}: Scry 1."</summary>
    private static readonly ActivatedAbility CampusScry = new(
        new ActivationCost(true, false, false, new Cost { Generic = 4 }, null, false),
        [new ScryEffect(1)],
        Zone.Battlefield);

    private static readonly ImmutableSortedDictionary<string, ExactCard> Table = TableOf(
    [
        // Fixed tap sources.
        new("Ancient Den", NameOnly(TapFor(Mana("W")))),
        new("Great Furnace", NameOnly(TapFor(Mana("R")))),
        new("Seat of the Synod", NameOnly(TapFor(Mana("U")))),
        new("Tree of Tales", NameOnly(TapFor(Mana("G")))),
        new("Vault of Whispers", NameOnly(TapFor(Mana("B")))),
        // Commander identity sources.
        new("Command Tower", NameOnly(TapFor(Mana("commander_identity_choice")))),
        // Opponent land choice sources.
        new("Exotic Orchard", Card(Plain("Land", null, "{T}: Add one mana of any color that a land an opponent controls could produce."), abilities: [TapFor(Mana("opponent_land_choice"))])),
        new("Fellwar Stone", Card(Plain("Artifact", "{2}", "{T}: Add one mana of any color that a land an opponent controls could produce."), abilities: [TapFor(Mana("opponent_land_choice"))])),
        // Generic cost tap sources.
        new("Azorius Signet", NameOnly(new ManaAbility(new ManaAbilityCost(true, new Cost { Generic = 1 }, null), [Mana("W"), Mana("U")], null, []))),
        new("Boros Signet", NameOnly(new ManaAbility(new ManaAbilityCost(true, new Cost { Generic = 1 }, null), [Mana("R"), Mana("W")], null, []))),
        new("Desolate Mire", NameOnly(new ManaAbility(new ManaAbilityCost(true, new Cost { Generic = 1 }, null), [Mana("W"), Mana("B")], null, []))),
        new("Dimir Signet", NameOnly(new ManaAbility(new ManaAbilityCost(true, new Cost { Generic = 1 }, null), [Mana("U"), Mana("B")], null, []))),
        new("Golgari Signet", NameOnly(new ManaAbility(new ManaAbilityCost(true, new Cost { Generic = 1 }, null), [Mana("B"), Mana("G")], null, []))),
        new("Gruul Signet", NameOnly(new ManaAbility(new ManaAbilityCost(true, new Cost { Generic = 1 }, null), [Mana("R"), Mana("G")], null, []))),
        new("Izzet Signet", NameOnly(new ManaAbility(new ManaAbilityCost(true, new Cost { Generic = 1 }, null), [Mana("U"), Mana("R")], null, []))),
        new("Orzhov Signet", NameOnly(new ManaAbility(new ManaAbilityCost(true, new Cost { Generic = 1 }, null), [Mana("W"), Mana("B")], null, []))),
        new("Overflowing Basin", NameOnly(new ManaAbility(new ManaAbilityCost(true, new Cost { Generic = 1 }, null), [Mana("G"), Mana("U")], null, []))),
        new("Rakdos Signet", NameOnly(new ManaAbility(new ManaAbilityCost(true, new Cost { Generic = 1 }, null), [Mana("B"), Mana("R")], null, []))),
        new("Selesnya Signet", NameOnly(new ManaAbility(new ManaAbilityCost(true, new Cost { Generic = 1 }, null), [Mana("G"), Mana("W")], null, []))),
        new("Simic Signet", NameOnly(new ManaAbility(new ManaAbilityCost(true, new Cost { Generic = 1 }, null), [Mana("G"), Mana("U")], null, []))),
        new("Viridescent Bog", NameOnly(new ManaAbility(new ManaAbilityCost(true, new Cost { Generic = 1 }, null), [Mana("B"), Mana("G")], null, []))),
        // Creature tap sources.
        new("Elvish Mystic", Card(new CardShape { AllowMissingLayout = true, CardTypes = ["Creature"], Subtypes = ["Elf", "Druid"], ManaCosts = ["{G}"], Power = "1", Toughness = "1", OracleText = "{T}: Add {G}." }, abilities: [TapFor(Mana("G"))], effects: [new CreatureCharacteristicsEffect("1", "1")])),
        // Static mana sources.
        new("Thought Vessel", Card(Plain("Artifact", "{2}", "You have no maximum hand size.\n{T}: Add {C}."), abilities: [TapFor(Mana("C"))], effects: [new NoMaximumHandSizeEffect()])),
        // Damage choice artifacts.
        new("Talisman of Hierarchy", Card(Plain("Artifact", "{2}", "{T}: Add {C}.\n{T}: Add {W} or {B}. This artifact deals 1 damage to you."), abilities: DamageChoice("W", "B"))),
        // Static land mana sources.
        new("Reliquary Tower", Card(Plain("Land", null, "You have no maximum hand size.\n{T}: Add {C}."), abilities: [TapFor(Mana("C"))], effects: [new NoMaximumHandSizeEffect()])),
        // War room sources.
        new("War Room", Card(Plain("Land", null, "{T}: Add {C}.\n{3}, {T}, Pay life equal to the number of colors in your commanders' color identity: Draw a card."), abilities: [TapFor(Mana("C")), WarRoomDraw])),
        // Conditional mana lands.
        new("Temple of the False God", Card(Plain("Land", null, "{T}: Add {C}{C}. Activate only if you control five or more lands."), abilities: [new ManaAbility(new ManaAbilityCost(true, null, null), [Mana("C", 2)], new LandCountCondition(5), [])])),
        // Tapped choice lands.
        new("Haunted Mire", Card(Land("Land — Swamp Forest", ["Swamp", "Forest"], [], "({T}: Add {B} or {G}.)\nThis land enters tapped."), abilities: [TapFor(ChoiceOf("B", "G"))], effects: [new EntersTappedEffect()])),
        new("Sunlit Marsh", Card(Land("Land — Plains Swamp", ["Plains", "Swamp"], [], "({T}: Add {W} or {B}.)\nThis land enters tapped."), abilities: [TapFor(ChoiceOf("W", "B"))], effects: [new EntersTappedEffect()])),
        new("Tangled Islet", Card(Land("Land — Forest Island", ["Forest", "Island"], [], "({T}: Add {G} or {U}.)\nThis land enters tapped."), abilities: [TapFor(ChoiceOf("G", "U"))], effects: [new EntersTappedEffect()])),
        // Shock lands.
        new("Blood Crypt", Card(Land("Land — Swamp Mountain", ["Swamp", "Mountain"], [], "({T}: Add {B} or {R}.)\nAs this land enters, you may pay 2 life. If you don't, it enters tapped."), abilities: [TapFor(ChoiceOf("B", "R"))], effects: [new EntersTappedUnlessPaysLifeEffect(2)])),
        new("Breeding Pool", Card(Land("Land — Forest Island", ["Forest", "Island"], [], "({T}: Add {G} or {U}.)\nAs this land enters, you may pay 2 life. If you don't, it enters tapped."), abilities: [TapFor(ChoiceOf("G", "U"))], effects: [new EntersTappedUnlessPaysLifeEffect(2)])),
        new("Godless Shrine", Card(Land("Land — Plains Swamp", ["Plains", "Swamp"], [], "({T}: Add {W} or {B}.)\nAs this land enters, you may pay 2 life. If you don't, it enters tapped."), abilities: [TapFor(ChoiceOf("W", "B"))], effects: [new EntersTappedUnlessPaysLifeEffect(2)])),
        new("Hallowed Fountain", Card(Land("Land — Plains Island", ["Plains", "Island"], [], "({T}: Add {W} or {U}.)\nAs this land enters, you may pay 2 life. If you don't, it enters tapped."), abilities: [TapFor(ChoiceOf("W", "U"))], effects: [new EntersTappedUnlessPaysLifeEffect(2)])),
        new("Overgrown Tomb", Card(Land("Land — Swamp Forest", ["Swamp", "Forest"], [], "({T}: Add {B} or {G}.)\nAs this land enters, you may pay 2 life. If you don't, it enters tapped."), abilities: [TapFor(ChoiceOf("B", "G"))], effects: [new EntersTappedUnlessPaysLifeEffect(2)])),
        new("Sacred Foundry", Card(Land("Land — Mountain Plains", ["Mountain", "Plains"], [], "({T}: Add {R} or {W}.)\nAs this land enters, you may pay 2 life. If you don't, it enters tapped."), abilities: [TapFor(ChoiceOf("R", "W"))], effects: [new EntersTappedUnlessPaysLifeEffect(2)])),
        new("Steam Vents", Card(Land("Land — Island Mountain", ["Island", "Mountain"], [], "({T}: Add {U} or {R}.)\nAs this land enters, you may pay 2 life. If you don't, it enters tapped."), abilities: [TapFor(ChoiceOf("U", "R"))], effects: [new EntersTappedUnlessPaysLifeEffect(2)])),
        new("Stomping Ground", Card(Land("Land — Mountain Forest", ["Mountain", "Forest"], [], "({T}: Add {R} or {G}.)\nAs this land enters, you may pay 2 life. If you don't, it enters tapped."), abilities: [TapFor(ChoiceOf("R", "G"))], effects: [new EntersTappedUnlessPaysLifeEffect(2)])),
        new("Temple Garden", Card(Land("Land — Forest Plains", ["Forest", "Plains"], [], "({T}: Add {G} or {W}.)\nAs this land enters, you may pay 2 life. If you don't, it enters tapped."), abilities: [TapFor(ChoiceOf("G", "W"))], effects: [new EntersTappedUnlessPaysLifeEffect(2)])),
        new("Watery Grave", Card(Land("Land — Island Swamp", ["Island", "Swamp"], [], "({T}: Add {U} or {B}.)\nAs this land enters, you may pay 2 life. If you don't, it enters tapped."), abilities: [TapFor(ChoiceOf("U", "B"))], effects: [new EntersTappedUnlessPaysLifeEffect(2)])),
        // Cycling lands.
        new("Festering Thicket", Card(Land("Land — Swamp Forest", ["Swamp", "Forest"], ["Cycling"], "({T}: Add {B} or {G}.)\nThis land enters tapped.\nCycling {2} ({2}, Discard this card: Draw a card.)"), abilities: [TapFor(ChoiceOf("B", "G")), Cycling(2)], effects: [new EntersTappedEffect()])),
        new("Rain-Slicked Copse", Card(Land("Land — Forest Island", ["Forest", "Island"], ["Cycling"], "({T}: Add {G} or {U}.)\nThis land enters tapped.\nCycling {2} ({2}, Discard this card: Draw a card.)"), abilities: [TapFor(ChoiceOf("G", "U")), Cycling(2)], effects: [new EntersTappedEffect()])),
        new("Raugrin Triome", Card(Land("Land — Island Mountain Plains", ["Island", "Mountain", "Plains"], ["Cycling"], "({T}: Add {U}, {R}, or {W}.)\nThis land enters tapped.\nCycling {3} ({3}, Discard this card: Draw a card.)"), abilities: [TapFor(ChoiceOf("U", "R", "W")), Cycling(3)], effects: [new EntersTappedEffect()])),
        new("Umbral Expanse", Card(Land("Land — Plains Swamp", ["Plains", "Swamp"], ["Cycling"], "({T}: Add {W} or {B}.)\nThis land enters tapped.\nCycling {2} ({2}, Discard this card: Draw a card.)"), abilities: [TapFor(ChoiceOf("W", "B")), Cycling(2)], effects: [new EntersTappedEffect()])),
        // Artifact bridge lands.
        new("Razortide Bridge", Card(new CardShape { TypeLine = "Artifact Land", CardTypes = ["Artifact", "Land"], Keywords = ["Indestructible"], OracleText = "This land enters tapped.\nIndestructible\n{T}: Add {W} or {U}." }, abilities: [TapFor(ChoiceOf("W", "U"))], effects: [new EntersTappedEffect(), new IndestructibleEffect()])),
        new("Rustvale Bridge", Card(new CardShape { TypeLine = "Artifact Land", CardTypes = ["Artifact", "Land"], Keywords = ["Indestructible"], OracleText = "This land enters tapped.\nIndestructible\n{T}: Add {R} or {W}." }, abilities: [TapFor(ChoiceOf("R", "W"))], effects: [new EntersTappedEffect(), new IndestructibleEffect()])),
        new("Silverbluff Bridge", Card(new CardShape { TypeLine = "Artifact Land", CardTypes = ["Artifact", "Land"], Keywords = ["Indestructible"], OracleText = "This land enters tapped.\nIndestructible\n{T}: Add {U} or {R}." }, abilities: [TapFor(ChoiceOf("U", "R"))], effects: [new EntersTappedEffect(), new IndestructibleEffect()])),
        // Damage choice lands.
        new("Adarkar Wastes", Card(Plain("Land", null, "{T}: Add {C}.\n{T}: Add {W} or {U}. This land deals 1 damage to you."), abilities: DamageChoice("W", "U"))),
        new("Caves of Koilos", Card(Plain("Land", null, "{T}: Add {C}.\n{T}: Add {W} or {B}. This land deals 1 damage to you."), abilities: DamageChoice("W", "B"))),
        new("Llanowar Wastes", Card(Plain("Land", null, "{T}: Add {C}.\n{T}: Add {B} or {G}. This land deals 1 damage to you."), abilities: DamageChoice("B", "G"))),
        new("Yavimaya Coast", Card(Plain("Land", null, "{T}: Add {C}.\n{T}: Add {G} or {U}. This land deals 1 damage to you."), abilities: DamageChoice("G", "U"))),
        // Filter lands.
        new("Cascade Bluffs", Card(Plain("Land", null, "{T}: Add {C}.\n{U/R}, {T}: Add {U}{U}, {U}{R}, or {R}{R}."), abilities: Filter(["U", "R"], ["UU", "UR", "RR"]))),
        new("Fetid Heath", Card(Plain("Land", null, "{T}: Add {C}.\n{W/B}, {T}: Add {W}{W}, {W}{B}, or {B}{B}."), abilities: Filter(["W", "B"], ["WW", "WB", "BB"]))),
        new("Flooded Grove", Card(Plain("Land", null, "{T}: Add {C}.\n{G/U}, {T}: Add {G}{G}, {G}{U}, or {U}{U}."), abilities: Filter(["G", "U"], ["GG", "GU", "UU"]))),
        new("Rugged Prairie", Card(Plain("Land", null, "{T}: Add {C}.\n{R/W}, {T}: Add {R}{R}, {R}{W}, or {W}{W}."), abilities: Filter(["R", "W"], ["RR", "RW", "WW"]))),
        new("Twilight Mire", Card(Plain("Land", null, "{T}: Add {C}.\n{B/G}, {T}: Add {B}{B}, {B}{G}, or {G}{G}."), abilities: Filter(["B", "G"], ["BB", "BG", "GG"]))),
        // Check lands.
        new("Clifftop Retreat", Card(Plain("Land", null, "This land enters tapped unless you control a Mountain or a Plains.\n{T}: Add {R} or {W}."), abilities: [TapFor(ChoiceOf("R", "W"))], effects: [new EntersTappedUnlessControllerControlsLandSubtypeEffect(["Mountain", "Plains"])])),
        new("Glacial Fortress", Card(Plain("Land", null, "This land enters tapped unless you control a Plains or an Island.\n{T}: Add {W} or {U}."), abilities: [TapFor(ChoiceOf("W", "U"))], effects: [new EntersTappedUnlessControllerControlsLandSubtypeEffect(["Plains", "Island"])])),
        new("Hinterland Harbor", Card(Plain("Land", null, "This land enters tapped unless you control a Forest or an Island.\n{T}: Add {G} or {U}."), abilities: [TapFor(ChoiceOf("G", "U"))], effects: [new EntersTappedUnlessControllerControlsLandSubtypeEffect(["Forest", "Island"])])),
        new("Isolated Chapel", Card(Plain("Land", null, "This land enters tapped unless you control a Plains or a Swamp.\n{T}: Add {W} or {B}."), abilities: [TapFor(ChoiceOf("W", "B"))], effects: [new EntersTappedUnlessControllerControlsLandSubtypeEffect(["Plains", "Swamp"])])),
        new("Sulfur Falls", Card(Plain("Land", null, "This land enters tapped unless you control an Island or a Mountain.\n{T}: Add {U} or {R}."), abilities: [TapFor(ChoiceOf("U", "R"))], effects: [new EntersTappedUnlessControllerControlsLandSubtypeEffect(["Island", "Mountain"])])),
        new("Woodland Cemetery", Card(Plain("Land", null, "This land enters tapped unless you control a Swamp or a Forest.\n{T}: Add {B} or {G}."), abilities: [TapFor(ChoiceOf("B", "G"))], effects: [new EntersTappedUnlessControllerControlsLandSubtypeEffect(["Swamp", "Forest"])])),
        // Basic count dual lands.
        new("Eclipsed Steppe", Card(Land("Land — Plains Swamp", ["Plains", "Swamp"], [], "({T}: Add {W} or {B}.)\nThis land enters tapped unless you control two or more basic lands."), abilities: [TapFor(ChoiceOf("W", "B"))], effects: [new EntersTappedUnlessControllerControlsBasicLandsEffect(2)])),
        new("Radiant Summit", Card(Land("Land — Mountain Plains", ["Mountain", "Plains"], [], "({T}: Add {R} or {W}.)\nThis land enters tapped unless you control two or more basic lands."), abilities: [TapFor(ChoiceOf("R", "W"))], effects: [new EntersTappedUnlessControllerControlsBasicLandsEffect(2)])),
        new("Sodden Verdure", Card(Land("Land — Forest Island", ["Forest", "Island"], [], "({T}: Add {G} or {U}.)\nThis land enters tapped unless you control two or more basic lands."), abilities: [TapFor(ChoiceOf("G", "U"))], effects: [new EntersTappedUnlessControllerControlsBasicLandsEffect(2)])),
        new("Vernal Fen", Card(Land("Land — Swamp Forest", ["Swamp", "Forest"], [], "({T}: Add {B} or {G}.)\nThis land enters tapped unless you control two or more basic lands."), abilities: [TapFor(ChoiceOf("B", "G"))], effects: [new EntersTappedUnlessControllerControlsBasicLandsEffect(2)])),
        // Slow lands.
        new("Stormcarved Coast", Card(Plain("Land", null, "This land enters tapped unless you control two or more other lands.\n{T}: Add {U} or {R}."), abilities: [TapFor(ChoiceOf("U", "R"))], effects: [new EntersTappedUnlessControllerControlsOtherLandsEffect(2)])),
        new("Sundown Pass", Card(Plain("Land", null, "This land enters tapped unless you control two or more other lands.\n{T}: Add {R} or {W}."), abilities: [TapFor(ChoiceOf("R", "W"))], effects: [new EntersTappedUnlessControllerControlsOtherLandsEffect(2)])),
        // Reveal lands.
        new("Necroblossom Snarl", Card(Plain("Land", null, "As this land enters, you may reveal a Swamp or Forest card from your hand. If you don't, this land enters tapped.\n{T}: Add {B} or {G}."), abilities: [TapFor(ChoiceOf("B", "G"))], effects: [new EntersTappedUnlessRevealsLandSubtypeEffect(["Swamp", "Forest"])])),
        new("Shineshadow Snarl", Card(Plain("Land", null, "As this land enters, you may reveal a Plains or Swamp card from your hand. If you don't, this land enters tapped.\n{T}: Add {W} or {B}."), abilities: [TapFor(ChoiceOf("W", "B"))], effects: [new EntersTappedUnlessRevealsLandSubtypeEffect(["Plains", "Swamp"])])),
        new("Vineglimmer Snarl", Card(Plain("Land", null, "As this land enters, you may reveal a Forest or Island card from your hand. If you don't, this land enters tapped.\n{T}: Add {G} or {U}."), abilities: [TapFor(ChoiceOf("G", "U"))], effects: [new EntersTappedUnlessRevealsLandSubtypeEffect(["Forest", "Island"])])),
        // Scry lands.
        new("Temple of Enlightenment", Card(Land("Land", [], ["Scry"], "This land enters tapped.\nWhen this land enters, scry 1. (Look at the top card of your library. You may put that card on the bottom.)\n{T}: Add {W} or {U}."), abilities: [TapFor(ChoiceOf("W", "U")), new TriggeredAbility("enters_battlefield", "self", new ScryEffect(1))], effects: [new EntersTappedEffect()])),
        new("Temple of Epiphany", Card(Land("Land", [], ["Scry"], "This land enters tapped.\nWhen this land enters, scry 1. (Look at the top card of your library. You may put that card on the bottom.)\n{T}: Add {U} or {R}."), abilities: [TapFor(ChoiceOf("U", "R")), new TriggeredAbility("enters_battlefield", "self", new ScryEffect(1))], effects: [new EntersTappedEffect()])),
        new("Temple of Malady", Card(Land("Land", [], ["Scry"], "This land enters tapped.\nWhen this land enters, scry 1. (Look at the top card of your library. You may put that card on the bottom.)\n{T}: Add {B} or {G}."), abilities: [TapFor(ChoiceOf("B", "G")), new TriggeredAbility("enters_battlefield", "self", new ScryEffect(1))], effects: [new EntersTappedEffect()])),
        new("Temple of Mystery", Card(Land("Land", [], ["Scry"], "This land enters tapped.\nWhen this land enters, scry 1. (Look at the top card of your library. You may put that card on the bottom.)\n{T}: Add {G} or {U}."), abilities: [TapFor(ChoiceOf("G", "U")), new TriggeredAbility("enters_battlefield", "self", new ScryEffect(1))], effects: [new EntersTappedEffect()])),
        new("Temple of Silence", Card(Land("Land", [], ["Scry"], "This land enters tapped.\nWhen this land enters, scry 1. (Look at the top card of your library. You may put that card on the bottom.)\n{T}: Add {W} or {B}."), abilities: [TapFor(ChoiceOf("W", "B")), new TriggeredAbility("enters_battlefield", "self", new ScryEffect(1))], effects: [new EntersTappedEffect()])),
        new("Temple of Triumph", Card(Land("Land", [], ["Scry"], "This land enters tapped.\nWhen this land enters, scry 1. (Look at the top card of your library. You may put that card on the bottom.)\n{T}: Add {R} or {W}."), abilities: [TapFor(ChoiceOf("R", "W")), new TriggeredAbility("enters_battlefield", "self", new ScryEffect(1))], effects: [new EntersTappedEffect()])),
        // Campus lands.
        new("Quandrix Campus", Card(Land("Land", [], ["Scry"], "This land enters tapped.\n{T}: Add {G} or {U}.\n{4}, {T}: Scry 1. (Look at the top card of your library. You may put that card on the bottom.)"), abilities: [TapFor(ChoiceOf("G", "U")), CampusScry], effects: [new EntersTappedEffect()])),
        new("Silverquill Campus", Card(Land("Land", [], ["Scry"], "This land enters tapped.\n{T}: Add {W} or {B}.\n{4}, {T}: Scry 1. (Look at the top card of your library. You may put that card on the bottom.)"), abilities: [TapFor(ChoiceOf("W", "B")), CampusScry], effects: [new EntersTappedEffect()])),
        new("Witherbloom Campus", Card(Land("Land", [], ["Scry"], "This land enters tapped.\n{T}: Add {B} or {G}.\n{4}, {T}: Scry 1. (Look at the top card of your library. You may put that card on the bottom.)"), abilities: [TapFor(ChoiceOf("B", "G")), CampusScry], effects: [new EntersTappedEffect()])),
        // Graveyard exile lands.
        new("Bojuka Bog", Card(Plain("Land", null, "This land enters tapped.\nWhen this land enters, exile target player's graveyard.\n{T}: Add {B}."), abilities: [TapFor(Mana("B")), new TriggeredAbility("enters_battlefield", "self", new ExileGraveyardEffect("player"))], effects: [new EntersTappedEffect()])),
        // Turbulent lands.
        new("Turbulent Fen", Card(Land("Land — Swamp Forest", ["Swamp", "Forest"], [], "({T}: Add {B} or {G}.)\nThis land enters tapped unless your opponents control eight or more lands."), abilities: [TapFor(ChoiceOf("B", "G"))], effects: [new EntersTappedUnlessOpponentsControlLandsEffect(8)])),
        new("Turbulent Moor", Card(Land("Land — Plains Swamp", ["Plains", "Swamp"], [], "({T}: Add {W} or {B}.)\nThis land enters tapped unless your opponents control eight or more lands."), abilities: [TapFor(ChoiceOf("W", "B"))], effects: [new EntersTappedUnlessOpponentsControlLandsEffect(8)])),
        new("Turbulent Steppe", Card(Land("Land — Mountain Plains", ["Mountain", "Plains"], [], "({T}: Add {R} or {W}.)\nThis land enters tapped unless your opponents control eight or more lands."), abilities: [TapFor(ChoiceOf("R", "W"))], effects: [new EntersTappedUnlessOpponentsControlLandsEffect(8)])),
        new("Turbulent Wilderness", Card(Land("Land — Forest Island", ["Forest", "Island"], [], "({T}: Add {G} or {U}.)\nThis land enters tapped unless your opponents control eight or more lands."), abilities: [TapFor(ChoiceOf("G", "U"))], effects: [new EntersTappedUnlessOpponentsControlLandsEffect(8)])),

    ]);

    protected override ImmutableSortedDictionary<string, ExactCard> Cards => Table;

    /// <summary>A card checked by name only.</summary>
    private static ExactCard NameOnly(CapabilityAbility ability) => Card(null, abilities: [ability]);

    /// <summary>A land with the given type line, subtypes, and keywords.</summary>
    private static CardShape Land(string typeLine, ImmutableArray<string> subtypes, ImmutableArray<string> keywords, string oracleText) => new()
    {
        TypeLine = typeLine,
        CardTypes = ["Land"],
        Subtypes = subtypes,
        Keywords = keywords,
        OracleText = oracleText,
    };

    /// <summary>"Cycling {N}": discard from hand and pay N generic to draw a card.</summary>
    private static ActivatedAbility Cycling(long generic) => new(
        new ActivationCost(false, false, true, new Cost { Generic = generic }, null, false),
        [new DrawCardsEffect(1, false, "controller", null)],
        Zone.Hand);

    /// <summary>"{T}: Add {C}." and "{T}: Add one of the choices. This deals 1 damage to you."</summary>
    private static ImmutableArray<CapabilityAbility> DamageChoice(string first, string second) =>
    [
        TapFor(Mana("C")),
        new ManaAbility(new ManaAbilityCost(true, null, null), [ChoiceOf(first, second)], null, [new DamageEffect(1, null, "controller")]),
    ];

    /// <summary>"{T}: Add {C}." and, for each hybrid cost color, one ability per two-mana output.</summary>
    private static ImmutableArray<CapabilityAbility> Filter(ImmutableArray<string> costColors, ImmutableArray<string> outputs)
    {
        var abilities = ImmutableArray.CreateBuilder<CapabilityAbility>();
        abilities.Add(TapFor(Mana("C")));
        foreach (var costColor in costColors)
        {
            foreach (var output in outputs)
            {
                var produces = output
                    .Select(static color => color.ToString())
                    .GroupBy(static color => color, StringComparer.Ordinal)
                    .OrderBy(static group => group.Key, StringComparer.Ordinal)
                    .Select(static group => Mana(group.Key, group.Count()))
                    .ToImmutableArray();
                abilities.Add(new ManaAbility(new ManaAbilityCost(true, OneOf(costColor), null), produces, null, []));
            }
        }

        return abilities.ToImmutable();
    }

    private static Cost OneOf(string color) => color switch
    {
        "W" => new Cost { White = 1 },
        "U" => new Cost { Blue = 1 },
        "B" => new Cost { Black = 1 },
        "R" => new Cost { Red = 1 },
        "G" => new Cost { Green = 1 },
        _ => throw new ArgumentOutOfRangeException(nameof(color), color, "Not a colored mana symbol."),
    };
}
