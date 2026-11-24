using System.Collections.Immutable;
using Grimoire.GameRules.Capabilities;
using Grimoire.GameRules.Capabilities.Providers;
using Grimoire.GameRules.Engine;
using Grimoire.GameRules.Snapshots;
using static Grimoire.GameRules.Tests.Capabilities.CapabilityTestSupport;

namespace Grimoire.GameRules.Tests.Capabilities;

/// <summary>Bundle building through the capability providers and the provider registry.</summary>
public sealed class CapabilityProviderTests
{
    private const string Untap = "{1}: Untap this land.";
    private const string DrawLine = "Draw a card.";

    private static readonly ImmutableArray<CapabilityEffect> EntersTapped = [new EntersTappedEffect()];

    [Fact]
    public void BuildIncludesHandAuthoredInitialCapabilitiesWhenRequested()
    {
        var bundle = Build(
            Snapshot("sol-ring", "Sol Ring"),
            Snapshot("bears", "Grizzly Bears") with { Power = "2", Toughness = "2" },
            Snapshot("divination", "Divination"));

        Assert.Empty(bundle.UnsupportedCardIds);
        AssertCapability(bundle, "sol-ring", [TapFor(Mana("C", 2))], []);
        AssertCapability(bundle, "bears", [], [new CreatureCharacteristicsEffect("2", "2")]);
        AssertCapability(bundle, "divination", [], [new DrawCardsEffect(2, false, "controller", null)]);
    }

    [Fact]
    public void BuildIncludesSelectedManaSourceCapabilities()
    {
        var expected = ImmutableArray.CreateBuilder<(CatalogCardSnapshot Exact, ImmutableArray<CapabilityAbility> Abilities, ImmutableArray<CapabilityEffect> Effects)>();
        var rejected = ImmutableArray.CreateBuilder<CatalogCardSnapshot>();

        void Exact(CatalogCardSnapshot exact, ImmutableArray<CapabilityAbility> abilities, ImmutableArray<CapabilityEffect> effects, string? extraLine = Untap)
        {
            expected.Add((exact, abilities, effects));
            if (extraLine is not null)
            {
                rejected.Add(Extra(exact, extraLine));
            }
        }

        // Name-only sources.
        Exact(Snapshot("ancient-den", "Ancient Den"), [TapFor(Mana("W"))], [], null);
        Exact(Snapshot("command-tower", "Command Tower"), [TapFor(Mana("commander_identity_choice"))], [], null);
        Exact(Snapshot("desolate-mire", "Desolate Mire"), [GenericTap(Mana("W"), Mana("B"))], [], null);
        Exact(Snapshot("izzet-signet", "Izzet Signet"), [GenericTap(Mana("U"), Mana("R"))], [], null);

        // A mana creature, and a same-text creature no provider owns.
        var mystic = Card("elvish-mystic", "Elvish Mystic", "Creature - Elf Druid", ["Creature"], "{T}: Add {G}.", ["{G}"], ["Elf", "Druid"], power: "1", toughness: "1");
        Exact(mystic, [TapFor(Mana("G"))], [new CreatureCharacteristicsEffect("1", "1")], "Whenever this creature attacks, draw a card.");
        rejected.Add(Variant(mystic, "x") with { OracleCardId = "fyndhorn-elves", Name = "Fyndhorn Elves" });

        // Static hand-size sources.
        var vessel = Card("thought-vessel", "Thought Vessel", "Artifact", ["Artifact"], "You have no maximum hand size.\n{T}: Add {C}.", ["{2}"]);
        Exact(vessel, [TapFor(Mana("C"))], [new NoMaximumHandSizeEffect()], "Whenever you draw a card, gain 1 life.");
        rejected.Add(Variant(vessel, "missing-layout") with { Layout = null });
        Exact(
            Card("reliquary-tower", "Reliquary Tower", "Land", ["Land"], "You have no maximum hand size.\n{T}: Add {C}."),
            [TapFor(Mana("C"))],
            [new NoMaximumHandSizeEffect()],
            "{3}: Draw a card.");

        // Conditional and commander-dependent lands.
        Exact(
            Card("temple-of-the-false-god", "Temple of the False God", "Land", ["Land"], "{T}: Add {C}{C}. Activate only if you control five or more lands."),
            [new ManaAbility(new ManaAbilityCost(true, null, null), [Mana("C", 2)], new LandCountCondition(5), [])],
            [],
            "{4}: Draw a card.");
        Exact(
            Card("war-room", "War Room", "Land", ["Land"], "{T}: Add {C}.\n{3}, {T}, Pay life equal to the number of colors in your commanders' color identity: Draw a card."),
            [TapFor(Mana("C")), new ActivatedAbility(new ActivationCost(true, false, false, Generic(3), null, true), [DrawOne], Zone.Battlefield)],
            []);

        // Damage lands and the damage talisman.
        var llanowar = Card("llanowar-wastes", "Llanowar Wastes", "Land", ["Land"], "{T}: Add {C}.\n{T}: Add {B} or {G}. This land deals 1 damage to you.");
        Exact(llanowar, DamageChoice("B", "G"), [], null);
        rejected.Add(Variant(llanowar, "life-payment") with { OracleText = "{T}: Add {C}.\n{T}, Pay 1 life: Add {B} or {G}." });
        Exact(Card("adarkar-wastes", "Adarkar Wastes", "Land", ["Land"], "{T}: Add {C}.\n{T}: Add {W} or {U}. This land deals 1 damage to you."), DamageChoice("W", "U"), []);
        Exact(Card("caves-of-koilos", "Caves of Koilos", "Land", ["Land"], "{T}: Add {C}.\n{T}: Add {W} or {B}. This land deals 1 damage to you."), DamageChoice("W", "B"), [], null);
        Exact(Card("yavimaya-coast", "Yavimaya Coast", "Land", ["Land"], "{T}: Add {C}.\n{T}: Add {G} or {U}. This land deals 1 damage to you."), DamageChoice("G", "U"), [], null);
        Exact(
            Card("talisman-of-hierarchy", "Talisman of Hierarchy", "Artifact", ["Artifact"], "{T}: Add {C}.\n{T}: Add {W} or {B}. This artifact deals 1 damage to you.", ["{2}"]) with { FaceNames = [] },
            DamageChoice("W", "B"),
            [],
            "{1}: Untap this artifact.");

        // Filter lands: a colorless ability, then one ability per hybrid cost color and output.
        Exact(FilterLand("cascade-bluffs", "Cascade Bluffs", "U", "R"), Filter([new Cost { Blue = 1 }, new Cost { Red = 1 }], "U", "R"), []);
        Exact(FilterLand("rugged-prairie", "Rugged Prairie", "R", "W"), Filter([new Cost { Red = 1 }, new Cost { White = 1 }], "R", "W"), []);
        Exact(FilterLand("flooded-grove", "Flooded Grove", "G", "U"), Filter([new Cost { Green = 1 }, new Cost { Blue = 1 }], "G", "U"), []);
        Exact(FilterLand("fetid-heath", "Fetid Heath", "W", "B"), Filter([new Cost { White = 1 }, new Cost { Black = 1 }], "W", "B"), []);
        Exact(FilterLand("twilight-mire", "Twilight Mire", "B", "G"), Filter([new Cost { Black = 1 }, new Cost { Green = 1 }], "B", "G"), []);

        // Tapped duals with basic land types.
        foreach (var (id, name, first, second, subtypes) in new[]
                 {
                     ("haunted-mire", "Haunted Mire", "B", "G", "Swamp Forest"),
                     ("sunlit-marsh", "Sunlit Marsh", "W", "B", "Plains Swamp"),
                     ("tangled-islet", "Tangled Islet", "G", "U", "Forest Island"),
                 })
        {
            Exact(
                TypedLand(id, name, subtypes, $"({{T}}: Add {{{first}}} or {{{second}}}.)\nThis land enters tapped."),
                [TapFor(ChoiceOf(first, second))],
                EntersTapped,
                "Cycling {2} ({2}, Discard this card: Draw a card.)");
        }

        // Check lands.
        foreach (var (id, name, first, second, condition, landSubtypes) in new[]
                 {
                     ("clifftop-retreat", "Clifftop Retreat", "R", "W", "a Mountain or a Plains", "Mountain Plains"),
                     ("glacial-fortress", "Glacial Fortress", "W", "U", "a Plains or an Island", "Plains Island"),
                     ("hinterland-harbor", "Hinterland Harbor", "G", "U", "a Forest or an Island", "Forest Island"),
                     ("isolated-chapel", "Isolated Chapel", "W", "B", "a Plains or a Swamp", "Plains Swamp"),
                     ("sulfur-falls", "Sulfur Falls", "U", "R", "an Island or a Mountain", "Island Mountain"),
                     ("woodland-cemetery", "Woodland Cemetery", "B", "G", "a Swamp or a Forest", "Swamp Forest"),
                 })
        {
            Exact(
                Card(id, name, "Land", ["Land"], $"This land enters tapped unless you control {condition}.\n{{T}}: Add {{{first}}} or {{{second}}}."),
                [TapFor(ChoiceOf(first, second))],
                [new EntersTappedUnlessControllerControlsLandSubtypeEffect([.. landSubtypes.Split(' ')])]);
        }

        // Basic-count duals and turbulent duals.
        foreach (var (id, name, first, second, subtypes) in new[]
                 {
                     ("eclipsed-steppe", "Eclipsed Steppe", "W", "B", "Plains Swamp"),
                     ("radiant-summit", "Radiant Summit", "R", "W", "Mountain Plains"),
                     ("sodden-verdure", "Sodden Verdure", "G", "U", "Forest Island"),
                     ("vernal-fen", "Vernal Fen", "B", "G", "Swamp Forest"),
                 })
        {
            Exact(
                TypedLand(id, name, subtypes, $"({{T}}: Add {{{first}}} or {{{second}}}.)\nThis land enters tapped unless you control two or more basic lands."),
                [TapFor(ChoiceOf(first, second))],
                [new EntersTappedUnlessControllerControlsBasicLandsEffect(2)]);
        }

        foreach (var (id, name, first, second, subtypes) in new[]
                 {
                     ("turbulent-fen", "Turbulent Fen", "B", "G", "Swamp Forest"),
                     ("turbulent-moor", "Turbulent Moor", "W", "B", "Plains Swamp"),
                     ("turbulent-steppe", "Turbulent Steppe", "R", "W", "Mountain Plains"),
                     ("turbulent-wilderness", "Turbulent Wilderness", "G", "U", "Forest Island"),
                 })
        {
            Exact(
                TypedLand(id, name, subtypes, $"({{T}}: Add {{{first}}} or {{{second}}}.)\nThis land enters tapped unless your opponents control eight or more lands."),
                [TapFor(ChoiceOf(first, second))],
                [new EntersTappedUnlessOpponentsControlLandsEffect(8)]);
        }

        // Slow lands and reveal lands.
        foreach (var (id, name, first, second) in new[] { ("stormcarved-coast", "Stormcarved Coast", "U", "R"), ("sundown-pass", "Sundown Pass", "R", "W") })
        {
            Exact(
                Card(id, name, "Land", ["Land"], $"This land enters tapped unless you control two or more other lands.\n{{T}}: Add {{{first}}} or {{{second}}}."),
                [TapFor(ChoiceOf(first, second))],
                [new EntersTappedUnlessControllerControlsOtherLandsEffect(2)]);
        }

        foreach (var (id, name, first, second, reveal) in new[]
                 {
                     ("necroblossom-snarl", "Necroblossom Snarl", "B", "G", "Swamp Forest"),
                     ("shineshadow-snarl", "Shineshadow Snarl", "W", "B", "Plains Swamp"),
                     ("vineglimmer-snarl", "Vineglimmer Snarl", "G", "U", "Forest Island"),
                 })
        {
            var types = reveal.Split(' ');
            Exact(
                Card(id, name, "Land", ["Land"], $"As this land enters, you may reveal a {types[0]} or {types[1]} card from your hand. If you don't, this land enters tapped.\n{{T}}: Add {{{first}}} or {{{second}}}."),
                [TapFor(ChoiceOf(first, second))],
                [new EntersTappedUnlessRevealsLandSubtypeEffect([.. types])]);
        }

        // Scry temples and campuses.
        const string ScryReminder = "(Look at the top card of your library. You may put that card on the bottom.)";
        foreach (var (id, name, first, second) in new[]
                 {
                     ("temple-of-enlightenment", "Temple of Enlightenment", "W", "U"),
                     ("temple-of-epiphany", "Temple of Epiphany", "U", "R"),
                     ("temple-of-malady", "Temple of Malady", "B", "G"),
                     ("temple-of-mystery", "Temple of Mystery", "G", "U"),
                     ("temple-of-silence", "Temple of Silence", "W", "B"),
                     ("temple-of-triumph", "Temple of Triumph", "R", "W"),
                 })
        {
            Exact(
                Card(id, name, "Land", ["Land"], $"This land enters tapped.\nWhen this land enters, scry 1. {ScryReminder}\n{{T}}: Add {{{first}}} or {{{second}}}.", keywords: ["Scry"]),
                [TapFor(ChoiceOf(first, second)), new TriggeredAbility("enters_battlefield", "self", new ScryEffect(1))],
                EntersTapped);
        }

        foreach (var (id, name, first, second) in new[]
                 {
                     ("quandrix-campus", "Quandrix Campus", "G", "U"),
                     ("silverquill-campus", "Silverquill Campus", "W", "B"),
                     ("witherbloom-campus", "Witherbloom Campus", "B", "G"),
                 })
        {
            Exact(
                Card(id, name, "Land", ["Land"], $"This land enters tapped.\n{{T}}: Add {{{first}}} or {{{second}}}.\n{{4}}, {{T}}: Scry 1. {ScryReminder}", keywords: ["Scry"]),
                [
                    TapFor(ChoiceOf(first, second)),
                    new ActivatedAbility(new ActivationCost(true, false, false, Generic(4), null, false), [new ScryEffect(1)], Zone.Battlefield),
                ],
                EntersTapped);
        }

        // Graveyard exile.
        Exact(
            Card("bojuka-bog", "Bojuka Bog", "Land", ["Land"], "This land enters tapped.\nWhen this land enters, exile target player's graveyard.\n{T}: Add {B}."),
            [TapFor(Mana("B")), new TriggeredAbility("enters_battlefield", "self", new ExileGraveyardEffect("player"))],
            EntersTapped);

        // Cycling lands.
        foreach (var (id, name, choices, subtypes, cycling) in new[]
                 {
                     ("festering-thicket", "Festering Thicket", "B G", "Swamp Forest", 2L),
                     ("rain-slicked-copse", "Rain-Slicked Copse", "G U", "Forest Island", 2L),
                     ("raugrin-triome", "Raugrin Triome", "U R W", "Island Mountain Plains", 3L),
                     ("umbral-expanse", "Umbral Expanse", "W B", "Plains Swamp", 2L),
                 })
        {
            var colors = choices.Split(' ');
            var add = colors.Length == 2 ? $"{{{colors[0]}}} or {{{colors[1]}}}" : $"{{{colors[0]}}}, {{{colors[1]}}}, or {{{colors[2]}}}";
            Exact(
                TypedLand(id, name, subtypes, $"({{T}}: Add {add}.)\nThis land enters tapped.\nCycling {{{cycling}}} ({{{cycling}}}, Discard this card: Draw a card.)") with { Keywords = ["Cycling"] },
                [
                    TapFor(ChoiceOf([.. colors])),
                    new ActivatedAbility(new ActivationCost(false, false, true, Generic(cycling), null, false), [DrawOne], Zone.Hand),
                ],
                EntersTapped);
        }

        // Indestructible artifact lands.
        foreach (var (id, name, first, second) in new[]
                 {
                     ("razortide-bridge", "Razortide Bridge", "W", "U"),
                     ("rustvale-bridge", "Rustvale Bridge", "R", "W"),
                     ("silverbluff-bridge", "Silverbluff Bridge", "U", "R"),
                 })
        {
            Exact(
                Card(id, name, "Artifact Land", ["Artifact", "Land"], $"This land enters tapped.\nIndestructible\n{{T}}: Add {{{first}}} or {{{second}}}.", keywords: ["Indestructible"]),
                [TapFor(ChoiceOf(first, second))],
                [new EntersTappedEffect(), new IndestructibleEffect()]);
        }

        // Opponent-land choice sources.
        const string OpponentText = "{T}: Add one mana of any color that a land an opponent controls could produce.";
        Exact(Card("exotic-orchard", "Exotic Orchard", "Land", ["Land"], OpponentText), [TapFor(Mana("opponent_land_choice"))], [], "{1}: Untap this permanent.");
        Exact(Card("fellwar-stone", "Fellwar Stone", "Artifact", ["Artifact"], OpponentText, ["{2}"]), [TapFor(Mana("opponent_land_choice"))], [], "{1}: Untap this permanent.");

        var bundle = Build([.. expected.Select(static item => item.Exact), .. rejected]);

        Assert.Equal(Sorted(rejected.Select(static snapshot => snapshot.OracleCardId)), bundle.UnsupportedCardIds);
        foreach (var (exact, abilities, effects) in expected)
        {
            AssertCapability(bundle, exact.OracleCardId, abilities, effects);
        }
    }

    [Fact]
    public void BuildIncludesFetchLandCapabilities()
    {
        var terramorphic = Card("terramorphic-expanse", "Terramorphic Expanse", "Land", ["Land"],
            "{T}, Sacrifice this land: Search your library for a basic land card, put it onto the battlefield tapped, then shuffle.");
        var fabled = Card("fabled-passage", "Fabled Passage", "Land", ["Land"],
            "{T}, Sacrifice this land: Search your library for a basic land card, put it onto the battlefield tapped, then shuffle. Then if you control four or more lands, untap that land.");
        var strand = Card("flooded-strand", "Flooded Strand", "Land", ["Land"],
            "{T}, Pay 1 life, Sacrifice this land: Search your library for a Plains or Island card, put it onto the battlefield, then shuffle.");

        var bundle = Build(
            terramorphic, Extra(terramorphic, "{T}: Add {C}."),
            fabled, Extra(fabled, "{T}: Add {C}."),
            strand, Extra(strand, "{T}: Add {C}."));

        Assert.Equal(["fabled-passage-extra", "flooded-strand-extra", "terramorphic-expanse-extra"], bundle.UnsupportedCardIds);
        var basic = new SearchSelector("basic_land", []);
        AssertCapability(bundle, "terramorphic-expanse", [Fetch(null, new SearchLibraryToBattlefieldEffect(basic, true, true, null))], []);
        AssertCapability(bundle, "fabled-passage", [Fetch(null, new SearchLibraryToBattlefieldEffect(basic, true, true, new LandCountCondition(4)))], []);
        AssertCapability(
            bundle,
            "flooded-strand",
            [Fetch(1, new SearchLibraryToBattlefieldEffect(new SearchSelector("land_subtype", ["Plains", "Island"]), false, true, null))],
            []);
    }

    [Theory]
    [InlineData("blood-crypt", "Blood Crypt", "B", "R", "Swamp Mountain")]
    [InlineData("breeding-pool", "Breeding Pool", "G", "U", "Forest Island")]
    [InlineData("godless-shrine", "Godless Shrine", "W", "B", "Plains Swamp")]
    [InlineData("hallowed-fountain", "Hallowed Fountain", "W", "U", "Plains Island")]
    [InlineData("overgrown-tomb", "Overgrown Tomb", "B", "G", "Swamp Forest")]
    [InlineData("sacred-foundry", "Sacred Foundry", "R", "W", "Mountain Plains")]
    [InlineData("steam-vents", "Steam Vents", "U", "R", "Island Mountain")]
    [InlineData("stomping-ground", "Stomping Ground", "R", "G", "Mountain Forest")]
    [InlineData("temple-garden", "Temple Garden", "G", "W", "Forest Plains")]
    [InlineData("watery-grave", "Watery Grave", "U", "B", "Island Swamp")]
    public void BuildIncludesShockLandCapabilities(string id, string name, string first, string second, string subtypes)
    {
        var shock = TypedLand(id, name, subtypes,
            $"({{T}}: Add {{{first}}} or {{{second}}}.)\nAs this land enters, you may pay 2 life. If you don't, it enters tapped.");

        var bundle = Build(shock, Extra(shock, Untap));

        Assert.Equal([$"{id}-extra"], bundle.UnsupportedCardIds);
        AssertCapability(bundle, id, [TapFor(ChoiceOf(first, second))], [new EntersTappedUnlessPaysLifeEffect(2)]);
    }

    [Theory]
    [InlineData("natures-lore", "Nature's Lore", "Search your library for a Forest card, put that card onto the battlefield, then shuffle.")]
    [InlineData("three-visits", "Three Visits", "Search your library for a Forest card, put it onto the battlefield, then shuffle.")]
    public void BuildIncludesForestSearchSpellCapabilities(string id, string name, string oracleText)
    {
        var spell = Card(id, name, "Sorcery", ["Sorcery"], oracleText, ["{1}{G}"]);

        var bundle = Build(spell, Extra(spell, DrawLine), Variant(spell, "wrong-cost") with { ManaCosts = ["{G}"] });

        Assert.Equal([$"{id}-extra", $"{id}-wrong-cost"], bundle.UnsupportedCardIds);
        AssertCapability(bundle, id, [], [new SearchLibraryToBattlefieldEffect(new SearchSelector("land_subtype", ["Forest"]), false, true, null)]);
    }

    [Fact]
    public void BuildIncludesSakuraTribeElderBasicLandSearcher()
    {
        var elder = Card("sakura-tribe-elder", "Sakura-Tribe Elder", "Creature — Snake Shaman", ["Creature"],
            "Sacrifice this creature: Search your library for a basic land card, put that card onto the battlefield tapped, then shuffle.",
            ["{1}{G}"], ["Snake", "Shaman"], power: "1", toughness: "1");

        var bundle = Build(
            elder,
            Extra(elder, DrawLine),
            Variant(elder, "wrong-cost") with { ManaCosts = ["{G}"] },
            Variant(elder, "wrong-stats") with { Power = "2" },
            Variant(elder, "wrong-type") with { TypeLine = "Creature — Snake", Subtypes = ["Snake"] });

        Assert.Equal(
            ["sakura-tribe-elder-extra", "sakura-tribe-elder-wrong-cost", "sakura-tribe-elder-wrong-stats", "sakura-tribe-elder-wrong-type"],
            bundle.UnsupportedCardIds);
        AssertCapability(
            bundle,
            "sakura-tribe-elder",
            [
                new ActivatedAbility(
                    new ActivationCost(false, true, false, null, null, false),
                    [new SearchLibraryToBattlefieldEffect(new SearchSelector("basic_land", []), true, true, null)],
                    Zone.Battlefield),
            ],
            [new CreatureCharacteristicsEffect("1", "1")]);
    }

    [Fact]
    public void BuildIncludesChainReactionCapabilities()
    {
        var chain = Card("chain-reaction", "Chain Reaction", "Sorcery", ["Sorcery"],
            "Chain Reaction deals X damage to each creature, where X is the number of creatures on the battlefield.", ["{2}{R}{R}"]);

        var bundle = Build(chain, Extra(chain, DrawLine), Variant(chain, "wrong-cost") with { ManaCosts = ["{3}{R}"] });

        Assert.Equal(["chain-reaction-extra", "chain-reaction-wrong-cost"], bundle.UnsupportedCardIds);
        AssertCapability(bundle, "chain-reaction", [], [new DynamicDamageEffect("creatures_on_battlefield", "all_creatures")]);
    }

    [Fact]
    public void BuildIncludesFumigateSweeperCapabilities()
    {
        var fumigate = Card("fumigate", "Fumigate", "Sorcery", ["Sorcery"],
            "Destroy all creatures. You gain 1 life for each creature destroyed this way.", ["{3}{W}{W}"]);

        var bundle = Build(fumigate, Extra(fumigate, "Scry 1."), Variant(fumigate, "wrong-cost") with { ManaCosts = ["{4}{W}"] });

        Assert.Equal(["fumigate-extra", "fumigate-wrong-cost"], bundle.UnsupportedCardIds);
        AssertCapability(bundle, "fumigate", [], [new DestroyAllCreaturesEffect("all_creatures", 1, null)]);
    }

    [Fact]
    public void BuildIncludesWindsOfRathConditionalSweeperCapabilities()
    {
        var winds = Card("winds-of-rath", "Winds of Rath", "Sorcery", ["Sorcery"],
            "Destroy all creatures that aren't enchanted. They can't be regenerated.", ["{3}{W}{W}"]);

        AssertExactSpell(
            winds,
            [new DestroyAllCreaturesEffect("unenchanted_creatures", null, "prevented")],
            Variant(winds, "wrong-cost") with { ManaCosts = ["{4}{W}"] },
            Variant(winds, "wrong-regeneration-text") with { OracleText = "Destroy all creatures that aren't enchanted." });
    }

    [Fact]
    public void BuildIncludesFractureTargetedRemovalCapabilities()
    {
        var fracture = Card("fracture", "Fracture", "Instant", ["Instant"], "Destroy target artifact, enchantment, or planeswalker.", ["{W}{B}"]);

        AssertExactSpell(
            fracture,
            [new DestroyEffect("artifact_enchantment_or_planeswalker")],
            Variant(fracture, "wrong-cost") with { ManaCosts = ["{1}{W}"] },
            Variant(fracture, "wrong-target-text") with { OracleText = "Destroy target permanent." });
    }

    [Fact]
    public void BuildIncludesInfernalGraspDestroyAndLifeLossCapabilities()
    {
        var grasp = Card("infernal-grasp", "Infernal Grasp", "Instant", ["Instant"], "Destroy target creature. You lose 2 life.", ["{1}{B}"]);

        AssertExactSpell(
            grasp,
            [new DestroyEffect("creature"), new LoseLifeEffect(2, "controller")],
            Variant(grasp, "wrong-cost") with { ManaCosts = ["{B}"] },
            Variant(grasp, "wrong-target") with { OracleText = "Destroy target nonblack creature. You lose 2 life." });
    }

    [Fact]
    public void BuildIncludesSwordsToPlowsharesExileAndLifeGainCapabilities()
    {
        var swords = Card("swords-to-plowshares", "Swords to Plowshares", "Instant", ["Instant"],
            "Exile target creature. Its controller gains life equal to its power.", ["{W}"]);

        AssertExactSpell(
            swords,
            [new ExileEffect("creature", "power")],
            Variant(swords, "wrong-cost") with { ManaCosts = ["{1}{W}"] },
            Variant(swords, "wrong-target") with { OracleText = "Exile target permanent. Its controller gains life equal to its power." });
    }

    [Fact]
    public void BuildIncludesAnguishedUnmakingExileAndLifeLossCapabilities()
    {
        var unmaking = Card("anguished-unmaking", "Anguished Unmaking", "Instant", ["Instant"], "Exile target nonland permanent. You lose 3 life.", ["{1}{W}{B}"]);

        AssertExactSpell(
            unmaking,
            [new ExileEffect("nonland_permanent", null), new LoseLifeEffect(3, "controller")],
            Variant(unmaking, "wrong-cost") with { ManaCosts = ["{W}{B}"] },
            Variant(unmaking, "wrong-target") with { OracleText = "Exile target permanent. You lose 3 life." });
    }

    [Fact]
    public void BuildIncludesNightsWhisperDrawAndLifeLossCapabilities()
    {
        var whisper = Card("nights-whisper", "Night's Whisper", "Sorcery", ["Sorcery"], "You draw two cards and lose 2 life.", ["{1}{B}"]);

        AssertExactSpell(
            whisper,
            [new DrawCardsEffect(2, false, "controller", null), new LoseLifeEffect(2, "controller")],
            Variant(whisper, "wrong-cost") with { ManaCosts = ["{B}"] },
            Variant(whisper, "targeted") with { OracleText = "Target player draws two cards and loses 2 life." });
    }

    [Fact]
    public void BuildIncludesSecretRendezvousTargetOpponentDrawCapabilities()
    {
        var rendezvous = Card("secret-rendezvous", "Secret Rendezvous", "Sorcery", ["Sorcery"], "You and target opponent each draw three cards.", ["{1}{W}{W}"]);

        AssertExactSpell(
            rendezvous,
            [new DrawCardsEffect(3, false, "controller", null), new DrawCardsEffect(3, false, "target_player", "opponent_player")],
            Variant(rendezvous, "wrong-cost") with { ManaCosts = ["{2}{W}"] },
            Variant(rendezvous, "target-player") with { OracleText = "You and target player each draw three cards." });
    }

    [Fact]
    public void BuildIncludesStrokeOfGeniusXTargetPlayerDrawCapabilities()
    {
        var stroke = Card("stroke-of-genius", "Stroke of Genius", "Instant", ["Instant"], "Target player draws X cards.", ["{X}{2}{U}"]);

        AssertExactSpell(
            stroke,
            [new DrawCardsEffect(0, true, "target_player", "player")],
            Variant(stroke, "wrong-cost") with { ManaCosts = ["{X}{U}"] },
            Variant(stroke, "target-opponent") with { OracleText = "Target opponent draws X cards." });
    }

    [Fact]
    public void BuildIncludesEtheriumSculptorCostReducerCapabilities()
    {
        var sculptor = Card("etherium-sculptor", "Etherium Sculptor", "Artifact Creature — Vedalken Artificer", ["Artifact", "Creature"],
            "Artifact spells you cast cost {1} less to cast.", ["{1}{U}"], ["Vedalken", "Artificer"], power: "1", toughness: "2");

        var bundle = Build(
            sculptor,
            Extra(sculptor, "Whenever you cast an artifact spell, draw a card."),
            Variant(sculptor, "wrong-stats") with { Power = "2" });

        Assert.Equal(["etherium-sculptor-extra", "etherium-sculptor-wrong-stats"], bundle.UnsupportedCardIds);
        AssertCapability(bundle, "etherium-sculptor", [], [new CreatureCharacteristicsEffect("1", "2"), new CostReductionEffect("controller_artifact_spells", 1)]);
    }

    [Fact]
    public void BuildIncludesEnthusiasticMechanautCostReducerCapabilities()
    {
        var mechanaut = Card("enthusiastic-mechanaut", "Enthusiastic Mechanaut", "Artifact Creature — Goblin Artificer", ["Artifact", "Creature"],
            "Flying\nArtifact spells you cast cost {1} less to cast.", ["{U}{R}"], ["Goblin", "Artificer"], ["Flying"], "2", "2");

        var bundle = Build(
            mechanaut,
            Extra(mechanaut, "Whenever you cast an artifact spell, draw a card."),
            Variant(mechanaut, "wrong-keyword") with { Keywords = ["Flying", "Haste"] },
            Variant(mechanaut, "wrong-stats") with { Power = "1" });

        Assert.Equal(
            ["enthusiastic-mechanaut-extra", "enthusiastic-mechanaut-wrong-keyword", "enthusiastic-mechanaut-wrong-stats"],
            bundle.UnsupportedCardIds);
        AssertCapability(
            bundle,
            "enthusiastic-mechanaut",
            [new KeywordAbility("flying")],
            [new CreatureCharacteristicsEffect("2", "2"), new CostReductionEffect("controller_artifact_spells", 1)]);
    }

    [Fact]
    public void BuildIncludesTranscendentEnvoyCostReducerCapabilities()
    {
        var envoy = Card("transcendent-envoy", "Transcendent Envoy", "Enchantment Creature — Griffin", ["Enchantment", "Creature"],
            "Flying\nAura spells you cast cost {1} less to cast.", ["{1}{W}"], ["Griffin"], ["Flying"], "1", "2");

        var bundle = Build(
            envoy,
            Extra(envoy, "Whenever you cast an Aura spell, draw a card."),
            Variant(envoy, "wrong-keyword") with { Keywords = [] },
            Variant(envoy, "wrong-stats") with { Power = "2" });

        Assert.Equal(["transcendent-envoy-extra", "transcendent-envoy-wrong-keyword", "transcendent-envoy-wrong-stats"], bundle.UnsupportedCardIds);
        AssertCapability(
            bundle,
            "transcendent-envoy",
            [new KeywordAbility("flying")],
            [new CreatureCharacteristicsEffect("1", "2"), new CostReductionEffect("controller_aura_spells", 1)]);
        Assert.Equal(["Griffin"], bundle.CardsByOracleId["transcendent-envoy"].Subtypes);
    }

    [Fact]
    public void BuildIncludesUnwindingClockStaticUntapCapabilities()
    {
        var clock = Card("unwinding-clock", "Unwinding Clock", "Artifact", ["Artifact"],
            "Untap all artifacts you control during each other player's untap step.", ["{4}"]);

        var bundle = Build(
            clock,
            Extra(clock, DrawLine),
            Variant(clock, "wrong-cost") with { ManaCosts = ["{3}"] },
            Variant(clock, "wrong-type") with { TypeLine = "Enchantment", CardTypes = ["Enchantment"] },
            Variant(clock, "wrong-layout") with { Layout = "transform" });

        Assert.Equal(["unwinding-clock-extra", "unwinding-clock-wrong-cost", "unwinding-clock-wrong-layout", "unwinding-clock-wrong-type"], bundle.UnsupportedCardIds);
        AssertCapability(bundle, "unwinding-clock", [], [new StaticUntapEffect("controller_artifacts", "each_other_player_untap_step")]);
    }

    [Fact]
    public void BuildIncludesVoltaicKeyTargetedUntapCapabilities()
    {
        var key = Card("voltaic-key", "Voltaic Key", "Artifact", ["Artifact"], "{1}, {T}: Untap target artifact.", ["{1}"]);

        var bundle = Build(
            key,
            Extra(key, DrawLine),
            Variant(key, "wrong-cost") with { ManaCosts = ["{2}"] },
            Variant(key, "wrong-target") with { OracleText = "{1}, {T}: Untap target permanent." });

        Assert.Equal(["voltaic-key-extra", "voltaic-key-wrong-cost", "voltaic-key-wrong-target"], bundle.UnsupportedCardIds);
        AssertCapability(
            bundle,
            "voltaic-key",
            [new ActivatedAbility(new ActivationCost(true, false, false, Generic(1), null, false), [new UntapEffect("artifact")], Zone.Battlefield)],
            []);
    }

    [Fact]
    public void BuildIncludesOrdinaryTextlessPermanentCapabilities()
    {
        var bundle = Build(
            Raw("textless-creature", "Textless Creature", ["Artifact", "Creature"], ["{0}"]) with
            {
                TypeLine = "Artifact Creature - Construct",
                Subtypes = ["Construct"],
                Power = "1",
                Toughness = "1",
            },
            Raw("textless-artifact", "Textless Artifact", ["Artifact"], ["{0}"]) with { TypeLine = "Artifact" },
            Raw("textless-enchantment", "Textless Enchantment", ["Enchantment"], ["{1}{W}"]) with { TypeLine = "Enchantment" });

        Assert.Empty(bundle.UnsupportedCardIds);
        AssertCapability(bundle, "textless-creature", [], [new CreatureCharacteristicsEffect("1", "1")]);
        AssertCapability(bundle, "textless-artifact", [], []);
        AssertCapability(bundle, "textless-enchantment", [], []);
    }

    [Fact]
    public void BuildIncludesCombatKeywordCreatureCapabilities()
    {
        var bundle = Build(
            Card("flying-creature", "Flying Creature", "Creature - Griffin", ["Creature"], "Flying", ["{2}{W}"], ["Griffin"], ["Flying"], "2", "2"),
            Raw("vigilant-flyer", "Vigilant Flyer", ["Artifact", "Creature"], ["{3}"]) with
            {
                TypeLine = "Artifact Creature - Construct",
                Subtypes = ["Construct"],
                OracleText = "Flying, vigilance",
                Keywords = ["Flying", "Vigilance"],
                Power = "3",
                Toughness = "3",
            },
            Raw("defensive-reach", "Defensive Reach", ["Creature"], ["{1}{G}"]) with
            {
                TypeLine = "Creature - Wall",
                Subtypes = ["Wall"],
                OracleText = "Defender\nReach",
                Keywords = ["Defender", "Reach"],
                Power = "0",
                Toughness = "4",
            });

        Assert.Empty(bundle.UnsupportedCardIds);
        AssertCapability(bundle, "flying-creature", [new KeywordAbility("flying")], [new CreatureCharacteristicsEffect("2", "2")]);
        AssertCapability(bundle, "vigilant-flyer", [new KeywordAbility("flying"), new KeywordAbility("vigilance")], [new CreatureCharacteristicsEffect("3", "3")]);
        AssertCapability(bundle, "defensive-reach", [new KeywordAbility("defender"), new KeywordAbility("reach")], [new CreatureCharacteristicsEffect("0", "4")]);
    }

    [Fact]
    public void BuildIncludesSimpleAuraCapabilities()
    {
        var bundle = Build(
            Aura("simple-flight", "Simple Flight", "{1}{U}", "Enchant creature\nEnchanted creature gets +1/+2 and has flying."),
            Aura("watchful-growth", "Watchful Growth", "{G}", "Enchant creature\nEnchanted creature gets +0/+1.\nEnchanted creature has vigilance."));

        Assert.Empty(bundle.UnsupportedCardIds);
        AssertCapability(
            bundle,
            "simple-flight",
            [],
            [
                new AttachmentEffect("creature"),
                new PowerToughnessModifierEffect("attached_host", "static", 1, 2),
                new KeywordModifierEffect("attached_host", "static", ["flying"]),
            ]);
        AssertCapability(
            bundle,
            "watchful-growth",
            [],
            [
                new AttachmentEffect("creature"),
                new PowerToughnessModifierEffect("attached_host", "static", 0, 1),
                new KeywordModifierEffect("attached_host", "static", ["vigilance"]),
            ]);
    }

    [Fact]
    public void BuildIncludesSelfEntersDrawTriggerCapabilities()
    {
        var bundle = Build(
            Card("enter-draw-artifact", "Enter Draw Artifact", "Artifact", ["Artifact"], "When this artifact enters, draw a card.", ["{2}"]),
            Raw("enter-draw-creature", "Enter Draw Creature", ["Artifact", "Creature"], ["{3}"]) with
            {
                TypeLine = "Artifact Creature - Construct",
                Subtypes = ["Construct"],
                OracleText = "When this creature enters, draw two cards.",
                Power = "2",
                Toughness = "2",
            });

        Assert.Empty(bundle.UnsupportedCardIds);
        AssertCapability(bundle, "enter-draw-artifact", [EntersDraw(1)], []);
        AssertCapability(bundle, "enter-draw-creature", [EntersDraw(2)], [new CreatureCharacteristicsEffect("2", "2")]);
    }

    [Fact]
    public void EntersDrawProviderRejectsMixedOrUnsupportedTriggerText()
    {
        var bundle = Build(
            Raw("thought-monitor", "Thought Monitor", ["Artifact", "Creature"], ["{6}{U}"]) with
            {
                TypeLine = "Artifact Creature - Construct",
                Subtypes = ["Construct"],
                OracleText = "Affinity for artifacts\nFlying\nWhen this creature enters, draw two cards.",
                Keywords = ["Affinity", "Flying"],
                Power = "2",
                Toughness = "2",
            },
            Raw("target-draw", "Target Draw", ["Artifact"], ["{2}"]) with
            {
                TypeLine = "Artifact",
                OracleText = "When this artifact enters, target player draws a card.",
            },
            Raw("may-draw", "May Draw", ["Creature"], ["{1}{U}"]) with
            {
                TypeLine = "Creature - Human",
                OracleText = "When this creature enters, you may draw a card.",
                Power = "1",
                Toughness = "1",
            },
            Raw("legendary-draw", "Legendary Draw", ["Creature"], ["{1}{U}"]) with
            {
                TypeLine = "Legendary Creature - Human",
                Supertypes = ["Legendary"],
                OracleText = "When this creature enters, draw a card.",
                Power = "1",
                Toughness = "1",
            },
            Raw("artifact-battle-draw", "Artifact Battle Draw", ["Artifact", "Battle"], ["{2}"]) with
            {
                TypeLine = "Artifact Battle",
                OracleText = "When this artifact enters, draw a card.",
            });

        Assert.Equal(["artifact-battle-draw", "legendary-draw", "may-draw", "target-draw", "thought-monitor"], bundle.UnsupportedCardIds);
    }

    [Fact]
    public void SimpleAuraProviderRejectsAttachmentsWithExtraText()
    {
        var bundle = Build(
            Aura("raffines-guidance", "Raffine's Guidance", "{W}",
                "Enchant creature\nEnchanted creature gets +1/+1.\nYou may cast this card from your graveyard by paying {2}{W} in addition to its other costs."),
            Aura("sentinels-eyes", "Sentinel's Eyes", "{W}",
                "Enchant creature\nEnchanted creature gets +1/+1 and has vigilance.\nEscape-{W}, Exile two other cards from your graveyard.") with
            {
                Keywords = ["Enchant", "Escape"],
            },
            Aura("pain-for-all", "Pain for All", "{1}{R}",
                "Enchant creature you control\nWhen this Aura enters, enchanted creature deals damage equal to its power to any other target."),
            Aura("spirit-mantle", "Spirit Mantle", "{1}{W}",
                "Enchant creature\nEnchanted creature gets +1/+1 and has protection from creatures."),
            Raw("fractal-harness", "Fractal Harness", ["Artifact"], ["{X}{G}"]) with
            {
                TypeLine = "Artifact - Equipment",
                Subtypes = ["Equipment"],
                OracleText = "When this Equipment enters, create a 0/0 green and blue Fractal creature token. Attach this Equipment to it.\nWhenever equipped creature attacks, double the number of +1/+1 counters on it.\nEquip {2}",
                Keywords = ["Equip"],
            });

        Assert.Equal(["fractal-harness", "pain-for-all", "raffines-guidance", "sentinels-eyes", "spirit-mantle"], bundle.UnsupportedCardIds);
    }

    [Fact]
    public void CombatKeywordProviderRejectsUnsupportedKeywordsAndExtraText()
    {
        var bundle = Build(
            Raw("haste-creature", "Haste Creature", ["Creature"], ["{1}{R}"]) with { OracleText = "Haste", Keywords = ["Haste"], Power = "2", Toughness = "2" },
            Raw("trample-creature", "Trample Creature", ["Creature"], ["{3}{G}"]) with { OracleText = "Trample", Keywords = ["Trample"], Power = "4", Toughness = "4" },
            Raw("cost-reducer", "Cost Reducer", ["Artifact", "Creature"], ["{U}{R}"]) with
            {
                TypeLine = "Artifact Creature - Goblin Artificer",
                OracleText = "Flying\nArtifact spells you cast cost {1} less to cast.",
                Keywords = ["Flying"],
                Power = "2",
                Toughness = "2",
            },
            Raw("keywordless-text", "Keywordless Text", ["Creature"], ["{2}{W}"]) with { OracleText = "Flying", Power = "2", Toughness = "2" },
            Raw("legendary-flyer", "Legendary Flyer", ["Creature"], ["{2}{W}"]) with
            {
                Supertypes = ["Legendary"],
                OracleText = "Flying",
                Keywords = ["Flying"],
                Power = "2",
                Toughness = "2",
            });

        Assert.Equal(["cost-reducer", "haste-creature", "keywordless-text", "legendary-flyer", "trample-creature"], bundle.UnsupportedCardIds);
    }

    [Fact]
    public void OrdinaryPermanentProviderRejectsUnmodeledPermanentShapes()
    {
        var bundle = Build(
            Raw("rules-text", "Rules Text Creature", ["Creature"], []) with { OracleText = "Flying", Power = "2", Toughness = "2" },
            Raw("keyword-creature", "Keyword Creature", ["Creature"], []) with { Keywords = ["Flying"], Power = "2", Toughness = "2" },
            Raw("variable-creature", "Variable Creature", ["Creature"], ["{2}"]) with { Power = "*", Toughness = "2" },
            Raw("costless-creature", "Costless Creature", ["Creature"], []) with { Power = "2", Toughness = "2" },
            Raw("two-face-creature", "Two Face Creature", ["Creature"], ["{2}"]) with
            {
                FaceNames = ["Front", "Back"],
                FaceOracleTexts = ["", ""],
                Power = "2",
                Toughness = "2",
            },
            Raw("blank-aura", "Blank Aura", ["Enchantment"], ["{2}"]) with { Subtypes = ["Aura"] },
            Raw("blank-equipment", "Blank Equipment", ["Artifact"], ["{2}"]) with { Subtypes = ["Equipment"] },
            Raw("blank-fortification", "Blank Fortification", ["Artifact"], ["{2}"]) with { Subtypes = ["Fortification"] },
            Raw("blank-legendary", "Blank Legendary", ["Artifact"], ["{2}"]) with { Supertypes = ["Legendary"] },
            Raw("blank-vehicle", "Blank Vehicle", ["Artifact"], ["{2}"]) with { Subtypes = ["Vehicle"] },
            Raw("blank-walker", "Blank Walker", ["Planeswalker"], ["{2}"]) with { Loyalty = "3" },
            Raw("blank-battle", "Blank Battle", ["Battle"], ["{2}"]) with { Defense = "3" },
            Raw("artifact-battle", "Artifact Battle", ["Artifact", "Battle"], ["{2}"]),
            Raw("artifact-walker", "Artifact Walker", ["Artifact", "Planeswalker"], ["{2}"]),
            Raw("artifact-land", "Artifact Land", ["Artifact", "Land"], ["{2}"]));

        Assert.Equal(
            [
                "artifact-battle", "artifact-land", "artifact-walker", "blank-aura", "blank-battle", "blank-equipment", "blank-fortification",
                "blank-legendary", "blank-vehicle", "blank-walker", "costless-creature", "keyword-creature", "rules-text", "two-face-creature",
                "variable-creature",
            ],
            bundle.UnsupportedCardIds);
    }

    [Fact]
    public void BuildIncludesTargetedInitialCapabilities()
    {
        var bundle = Build(Snapshot("bolt", "Lightning Bolt"), Snapshot("murder", "Murder"), Snapshot("counterspell", "Counterspell"));

        Assert.Empty(bundle.UnsupportedCardIds);
        AssertCapability(bundle, "bolt", [], [new DamageEffect(3, "any_target", null)]);
        AssertCapability(bundle, "murder", [], [new DestroyEffect("creature")]);
        AssertCapability(bundle, "counterspell", [], [new CounterSpellEffect("spell")]);
    }

    [Fact]
    public void BuildKeepsNonAuthoredCardsUnsupportedInsteadOfGuessing()
    {
        var bundle = Build(Snapshot("unknown", "Unknown Efficient Creature"), Snapshot("swords", "Swords to Plowshares"));

        Assert.Equal(["swords", "unknown"], bundle.UnsupportedCardIds);
        Assert.Equal(SupportStatus.Unsupported, bundle.CardsByOracleId["unknown"].SupportStatus);
        Assert.Contains(NotAuthored, bundle.CardsByOracleId["unknown"].UnsupportedReasons);
        Assert.Equal(SupportStatus.Unsupported, bundle.CardsByOracleId["swords"].SupportStatus);
    }

    [Fact]
    public void BuildKeepsInitialCapabilitiesOptIn()
    {
        var bundle = CapabilityBundle.Build([Snapshot("bolt", "Lightning Bolt")], "manual-v1", false, BuiltAt);

        Assert.Equal(["bolt"], bundle.UnsupportedCardIds);
        Assert.Equal(SupportStatus.Unsupported, bundle.CardsByOracleId["bolt"].SupportStatus);
    }

    [Fact]
    public void ProvidersAreAskedInTheirDeclaredOrder()
    {
        Assert.Equal(
            [
                "InitialCapabilities", "SelectedManaSources", "BasicLandSearchers", "FetchLands", "ForestSearchSpells", "CardDraw",
                "ChainReaction", "CostReducers", "UntapEffects", "Sweepers", "TargetedRemoval", "SimpleAuras", "EnterDrawTriggers",
                "OrdinaryPermanents", "CombatKeywords",
            ],
            CapabilityRegistry.DefaultProviders.Select(static provider => provider.GetType().Name));
    }

    [Fact]
    public void BuildUsesInjectedProvidersOnlyWhenOptedIn()
    {
        var snapshot = Snapshot("registry-bolt", "Registry Bolt");
        ImmutableArray<ICapabilityProvider> providers = [Authoring("Registry Bolt", [new DamageEffect(2, "any_target", null)])];

        var disabled = CapabilityBundle.Build([snapshot], "manual-v1", false, BuiltAt, providers);
        var enabled = BuildWith(providers, snapshot);

        Assert.Equal(["registry-bolt"], disabled.UnsupportedCardIds);
        Assert.Equal(SupportStatus.Unsupported, disabled.CardsByOracleId["registry-bolt"].SupportStatus);
        Assert.Empty(enabled.UnsupportedCardIds);
        AssertCapability(enabled, "registry-bolt", [], [new DamageEffect(2, "any_target", null)]);
    }

    [Fact]
    public void BuildValidatesProviderAuthoredCapabilities()
    {
        var bundle = BuildWith([Authoring("Invalid Provider", [new DestroyEffect("nonblack_creature")])], Snapshot("invalid-provider", "Invalid Provider"));

        var capability = bundle.CardsByOracleId["invalid-provider"];
        Assert.Equal(["invalid-provider"], bundle.UnsupportedCardIds);
        Assert.Equal(SupportStatus.Unsupported, capability.SupportStatus);
        Assert.Empty(capability.Effects);
        Assert.Contains("invalid_capability_schema", capability.UnsupportedReasons);
    }

    [Fact]
    public void BuildKeepsProviderConflictsUnsupportedInsteadOfPickingAWinner()
    {
        var bundle = BuildWith(
            [
                Authoring("Conflicted Spell", [new DamageEffect(2, "any_target", null)]),
                Authoring("Conflicted Spell", [new DrawCardsEffect(1, false, "controller", null)]),
            ],
            Snapshot("conflict", "Conflicted Spell"));

        var capability = bundle.CardsByOracleId["conflict"];
        Assert.Equal(["conflict"], bundle.UnsupportedCardIds);
        Assert.Equal(SupportStatus.Unsupported, capability.SupportStatus);
        Assert.Empty(capability.Effects);
        Assert.Equal(["capability_provider_conflict"], capability.UnsupportedReasons);
    }

    [Fact]
    public void BuildKeepsProviderIdentityMismatchesUnsupportedForTheOriginalSnapshot()
    {
        var mismatched = new FixedProvider("Identity Mismatch", static snapshot => new CardCapability
        {
            OracleCardId = "wrong-card",
            Name = snapshot.Name,
            SupportStatus = SupportStatus.Supported,
            Effects = [new DrawCardsEffect(1, false, "controller", null)],
        });

        var bundle = BuildWith([mismatched], Snapshot("identity", "Identity Mismatch"));

        var capability = bundle.CardsByOracleId["identity"];
        Assert.Equal(["identity"], bundle.UnsupportedCardIds);
        Assert.False(bundle.CardsByOracleId.ContainsKey("wrong-card"));
        Assert.Equal(SupportStatus.Unsupported, capability.SupportStatus);
        Assert.Equal("identity", capability.OracleCardId);
        Assert.Empty(capability.Effects);
        Assert.Equal(["capability_provider_identity_mismatch"], capability.UnsupportedReasons);
    }

    [Fact]
    public void BuildDoesNotUpgradeMalformedExactNameSnapshots()
    {
        var bundle = Build(Snapshot("bolt", "Lightning Bolt") with { UnsupportedReasons = ["missing_type_line"] });

        Assert.Equal(["bolt"], bundle.UnsupportedCardIds);
        Assert.Equal(SupportStatus.Unsupported, bundle.CardsByOracleId["bolt"].SupportStatus);
        Assert.Contains("missing_type_line", bundle.CardsByOracleId["bolt"].UnsupportedReasons);
    }

    /// <summary>Asserts the card is supported with exactly these abilities and effects.</summary>
    private static void AssertCapability(
        CapabilityBundle bundle,
        string id,
        ImmutableArray<CapabilityAbility> abilities,
        ImmutableArray<CapabilityEffect> effects)
    {
        var capability = bundle.CardsByOracleId[id];
        Assert.Equal(SupportStatus.Supported, capability.SupportStatus);
        Assert.Equal(Json(abilities), Json(capability.Abilities));
        Assert.Equal(Json(effects), Json(capability.Effects));
    }

    /// <summary>
    /// Builds an exact spell beside its extra-text, missing-layout, and given variants, and asserts
    /// only the exact spell is supported.
    /// </summary>
    private static void AssertExactSpell(CatalogCardSnapshot exact, ImmutableArray<CapabilityEffect> effects, params ImmutableArray<CatalogCardSnapshot> variants)
    {
        ImmutableArray<CatalogCardSnapshot> rejected = [Extra(exact, DrawLine), Variant(exact, "wrong-layout") with { Layout = null }, .. variants];

        var bundle = Build([exact, .. rejected]);

        Assert.Equal(Sorted(rejected.Select(static snapshot => snapshot.OracleCardId)), bundle.UnsupportedCardIds);
        AssertCapability(bundle, exact.OracleCardId, [], effects);
    }

    /// <summary>A copy of the card under a suffixed id, without face details.</summary>
    private static CatalogCardSnapshot Variant(CatalogCardSnapshot exact, string suffix) =>
        exact with { OracleCardId = $"{exact.OracleCardId}-{suffix}", FaceNames = [], FaceOracleTexts = [] };

    /// <summary>A copy of the card with one more line of rules text.</summary>
    private static CatalogCardSnapshot Extra(CatalogCardSnapshot exact, string extraLine) =>
        Variant(exact, "extra") with { OracleText = $"{exact.OracleText}\n{extraLine}" };

    /// <summary>A normal-layout snapshot with card types and costs but no type line or text.</summary>
    private static CatalogCardSnapshot Raw(string id, string name, ImmutableArray<string> cardTypes, ImmutableArray<string> manaCosts) =>
        Snapshot(id, name) with { Layout = "normal", CardTypes = cardTypes, ManaCosts = manaCosts };

    private static CatalogCardSnapshot TypedLand(string id, string name, string subtypes, string oracleText) =>
        Card(id, name, $"Land — {subtypes}", ["Land"], oracleText, subtypes: [.. subtypes.Split(' ')]);

    private static CatalogCardSnapshot FilterLand(string id, string name, string first, string second) =>
        Card(id, name, "Land", ["Land"], $"{{T}}: Add {{C}}.\n{{{first}/{second}}}, {{T}}: Add {{{first}}}{{{first}}}, {{{first}}}{{{second}}}, or {{{second}}}{{{second}}}.");

    private static CatalogCardSnapshot Aura(string id, string name, string manaCost, string oracleText) =>
        Raw(id, name, ["Enchantment"], [manaCost]) with
        {
            TypeLine = "Enchantment - Aura",
            Subtypes = ["Aura"],
            OracleText = oracleText,
            Keywords = ["Enchant"],
        };

    private static ImmutableArray<string> Sorted(IEnumerable<string> ids) => [.. ids.Order(StringComparer.Ordinal)];

    private static DrawCardsEffect DrawOne => new(1, false, "controller", null);

    private static TriggeredAbility EntersDraw(long amount) => new("enters_battlefield", "self", new DrawCardsEffect(amount, false, "controller", null));

    private static ManaAbility GenericTap(params ImmutableArray<ManaProduction> produces) =>
        new(new ManaAbilityCost(true, Generic(1), null), produces, null, []);

    private static ActivatedAbility Fetch(long? life, SearchLibraryToBattlefieldEffect search) =>
        new(new ActivationCost(true, true, false, null, life, false), [search], Zone.Battlefield);

    private static ImmutableArray<CapabilityAbility> DamageChoice(string first, string second) =>
    [
        TapFor(Mana("C")),
        new ManaAbility(new ManaAbilityCost(true, null, null), [ChoiceOf(first, second)], null, [new DamageEffect(1, null, "controller")]),
    ];

    /// <summary>
    /// "{T}: Add {C}." then, for each hybrid cost, the three outputs: two of the first color, one of
    /// each (in ordinal color order), and two of the second color.
    /// </summary>
    private static ImmutableArray<CapabilityAbility> Filter(ImmutableArray<Cost> costs, string first, string second)
    {
        ImmutableArray<ImmutableArray<ManaProduction>> outputs =
        [
            [Mana(first, 2)],
            string.CompareOrdinal(first, second) < 0 ? [Mana(first), Mana(second)] : [Mana(second), Mana(first)],
            [Mana(second, 2)],
        ];
        return
        [
            TapFor(Mana("C")),
            .. costs.SelectMany(cost => outputs.Select(produces => (CapabilityAbility)new ManaAbility(new ManaAbilityCost(true, cost, null), produces, null, []))),
        ];
    }

    private static FixedProvider Authoring(string name, ImmutableArray<CapabilityEffect> effects) =>
        new(name, snapshot => new CardCapability
        {
            OracleCardId = snapshot.OracleCardId,
            Name = snapshot.Name,
            SupportStatus = SupportStatus.Supported,
            TypeLine = snapshot.TypeLine,
            CardTypes = snapshot.CardTypes,
            Effects = effects,
        });
}
