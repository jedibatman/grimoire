using System.Collections.Immutable;
using Grimoire.GameRules.Engine;
using static Grimoire.GameRules.Capabilities.Providers.ProviderSupport;

namespace Grimoire.GameRules.Capabilities.Providers;

/// <summary>Creatures that sacrifice themselves to put a basic land onto the battlefield tapped.</summary>
internal sealed class BasicLandSearchers : ExactCardProvider
{
    private static readonly ImmutableSortedDictionary<string, ExactCard> Table = TableOf(
    [
        new("Sakura-Tribe Elder", Card(
            new CardShape
            {
                TypeLine = "Creature — Snake Shaman",
                CardTypes = ["Creature"],
                Subtypes = ["Snake", "Shaman"],
                ManaCosts = ["{1}{G}"],
                Power = "1",
                Toughness = "1",
                OracleText = "Sacrifice this creature: Search your library for a basic land card, put that card onto the battlefield tapped, then shuffle.",
            },
            abilities:
            [
                new ActivatedAbility(
                    new ActivationCost(false, true, false, null, null, false),
                    [new SearchLibraryToBattlefieldEffect(new SearchSelector("basic_land", []), true, true, null)],
                    Zone.Battlefield),
            ],
            effects: [new CreatureCharacteristicsEffect("1", "1")])),
    ]);

    protected override ImmutableSortedDictionary<string, ExactCard> Cards => Table;
}

/// <summary>Lands that sacrifice themselves to search for a land.</summary>
internal sealed class FetchLands : ExactCardProvider
{
    private static readonly ImmutableSortedDictionary<string, ExactCard> Table = TableOf(
    [
        new("Fabled Passage", Fetch(
            "{T}, Sacrifice this land: Search your library for a basic land card, put it onto the battlefield tapped, then shuffle. Then if you control four or more lands, untap that land.",
            null,
            new SearchLibraryToBattlefieldEffect(new SearchSelector("basic_land", []), true, true, new LandCountCondition(4)))),
        new("Flooded Strand", Fetch(
            "{T}, Pay 1 life, Sacrifice this land: Search your library for a Plains or Island card, put it onto the battlefield, then shuffle.",
            1,
            new SearchLibraryToBattlefieldEffect(new SearchSelector("land_subtype", ["Plains", "Island"]), false, true, null))),
        new("Terramorphic Expanse", Fetch(
            "{T}, Sacrifice this land: Search your library for a basic land card, put it onto the battlefield tapped, then shuffle.",
            null,
            new SearchLibraryToBattlefieldEffect(new SearchSelector("basic_land", []), true, true, null))),
    ]);

    protected override ImmutableSortedDictionary<string, ExactCard> Cards => Table;

    private static ExactCard Fetch(string oracleText, long? life, SearchLibraryToBattlefieldEffect search) => Card(
        Plain("Land", null, oracleText),
        abilities: [new ActivatedAbility(new ActivationCost(true, true, false, null, life, false), [search], Zone.Battlefield)]);
}

/// <summary>Sorceries that put a Forest card from the library onto the battlefield untapped.</summary>
internal sealed class ForestSearchSpells : ExactCardProvider
{
    private static readonly ImmutableSortedDictionary<string, ExactCard> Table = TableOf(
    [
        new("Nature's Lore", ForestSearch("Search your library for a Forest card, put that card onto the battlefield, then shuffle.")),
        new("Three Visits", ForestSearch("Search your library for a Forest card, put it onto the battlefield, then shuffle.")),
    ]);

    protected override ImmutableSortedDictionary<string, ExactCard> Cards => Table;

    private static ExactCard ForestSearch(string oracleText) => Card(
        Plain("Sorcery", "{1}{G}", oracleText),
        effects: [new SearchLibraryToBattlefieldEffect(new SearchSelector("land_subtype", ["Forest"]), false, true, null)]);
}

/// <summary>Draw spells whose extra effects the engine models.</summary>
internal sealed class CardDraw : ExactCardProvider
{
    private static readonly ImmutableSortedDictionary<string, ExactCard> Table = TableOf(
    [
        new("Night's Whisper", Card(
            Plain("Sorcery", "{1}{B}", "You draw two cards and lose 2 life."),
            effects: [new DrawCardsEffect(2, false, "controller", null), new LoseLifeEffect(2, "controller")])),
        new("Secret Rendezvous", Card(
            Plain("Sorcery", "{1}{W}{W}", "You and target opponent each draw three cards."),
            effects:
            [
                new DrawCardsEffect(3, false, "controller", null),
                new DrawCardsEffect(3, false, "target_player", "opponent_player"),
            ])),
        new("Stroke of Genius", Card(
            Plain("Instant", "{X}{2}{U}", "Target player draws X cards."),
            effects: [new DrawCardsEffect(0, true, "target_player", "player")])),
    ]);

    protected override ImmutableSortedDictionary<string, ExactCard> Cards => Table;
}

/// <summary>Chain Reaction: damage to each creature equal to the number of creatures.</summary>
internal sealed class ChainReaction : ExactCardProvider
{
    private static readonly ImmutableSortedDictionary<string, ExactCard> Table = TableOf(
    [
        new("Chain Reaction", Card(
            Plain("Sorcery", "{2}{R}{R}", "Chain Reaction deals X damage to each creature, where X is the number of creatures on the battlefield."),
            effects: [new DynamicDamageEffect("creatures_on_battlefield", "all_creatures")])),
    ]);

    protected override ImmutableSortedDictionary<string, ExactCard> Cards => Table;
}

/// <summary>Creatures that make one kind of spell cost one generic mana less.</summary>
internal sealed class CostReducers : ExactCardProvider
{
    private static readonly ImmutableSortedDictionary<string, ExactCard> Table = TableOf(
    [
        new("Enthusiastic Mechanaut", Reducer(
            "Artifact Creature — Goblin Artificer", ["Artifact", "Creature"], ["Goblin", "Artificer"], true, "{U}{R}", "2", "2",
            "Flying\nArtifact spells you cast cost {1} less to cast.", "controller_artifact_spells")),
        new("Etherium Sculptor", Reducer(
            "Artifact Creature — Vedalken Artificer", ["Artifact", "Creature"], ["Vedalken", "Artificer"], false, "{1}{U}", "1", "2",
            "Artifact spells you cast cost {1} less to cast.", "controller_artifact_spells")),
        new("Transcendent Envoy", Reducer(
            "Enchantment Creature — Griffin", ["Enchantment", "Creature"], ["Griffin"], true, "{1}{W}", "1", "2",
            "Flying\nAura spells you cast cost {1} less to cast.", "controller_aura_spells")),
    ]);

    protected override ImmutableSortedDictionary<string, ExactCard> Cards => Table;

    private static ExactCard Reducer(
        string typeLine,
        ImmutableArray<string> cardTypes,
        ImmutableArray<string> subtypes,
        bool flying,
        string manaCost,
        string power,
        string toughness,
        string oracleText,
        string scope) => Card(
            new CardShape
            {
                TypeLine = typeLine,
                CardTypes = cardTypes,
                Subtypes = subtypes,
                Keywords = flying ? ["Flying"] : [],
                ManaCosts = [manaCost],
                Power = power,
                Toughness = toughness,
                OracleText = oracleText,
            },
            abilities: flying ? [new KeywordAbility("flying")] : [],
            effects: [new CreatureCharacteristicsEffect(power, toughness), new CostReductionEffect(scope, 1)]);
}

/// <summary>Artifacts that untap artifacts.</summary>
internal sealed class UntapEffects : ExactCardProvider
{
    private static readonly ImmutableSortedDictionary<string, ExactCard> Table = TableOf(
    [
        new("Unwinding Clock", Card(
            Plain("Artifact", "{4}", "Untap all artifacts you control during each other player's untap step."),
            effects: [new StaticUntapEffect("controller_artifacts", "each_other_player_untap_step")])),
        new("Voltaic Key", Card(
            Plain("Artifact", "{1}", "{1}, {T}: Untap target artifact."),
            abilities:
            [
                new ActivatedAbility(
                    new ActivationCost(true, false, false, new Cost { Generic = 1 }, null, false),
                    [new UntapEffect("artifact")],
                    Zone.Battlefield),
            ])),
    ]);

    protected override ImmutableSortedDictionary<string, ExactCard> Cards => Table;
}

/// <summary>Sorceries that destroy all creatures, with a life-gain or regeneration rider.</summary>
internal sealed class Sweepers : ExactCardProvider
{
    private static readonly ImmutableSortedDictionary<string, ExactCard> Table = TableOf(
    [
        new("Fumigate", Card(
            Plain("Sorcery", "{3}{W}{W}", "Destroy all creatures. You gain 1 life for each creature destroyed this way."),
            effects: [new DestroyAllCreaturesEffect("all_creatures", 1, null)])),
        new("Winds of Rath", Card(
            Plain("Sorcery", "{3}{W}{W}", "Destroy all creatures that aren't enchanted. They can't be regenerated."),
            effects: [new DestroyAllCreaturesEffect("unenchanted_creatures", null, "prevented")])),
    ]);

    protected override ImmutableSortedDictionary<string, ExactCard> Cards => Table;
}

/// <summary>Instants that destroy or exile one target.</summary>
internal sealed class TargetedRemoval : ExactCardProvider
{
    private static readonly ImmutableSortedDictionary<string, ExactCard> Table = TableOf(
    [
        new("Anguished Unmaking", Card(
            Plain("Instant", "{1}{W}{B}", "Exile target nonland permanent. You lose 3 life."),
            effects: [new ExileEffect("nonland_permanent", null), new LoseLifeEffect(3, "controller")])),
        new("Fracture", Card(
            Plain("Instant", "{W}{B}", "Destroy target artifact, enchantment, or planeswalker."),
            effects: [new DestroyEffect("artifact_enchantment_or_planeswalker")])),
        new("Infernal Grasp", Card(
            Plain("Instant", "{1}{B}", "Destroy target creature. You lose 2 life."),
            effects: [new DestroyEffect("creature"), new LoseLifeEffect(2, "controller")])),
        new("Swords to Plowshares", Card(
            Plain("Instant", "{W}", "Exile target creature. Its controller gains life equal to its power."),
            effects: [new ExileEffect("creature", "power")])),
    ]);

    protected override ImmutableSortedDictionary<string, ExactCard> Cards => Table;
}
