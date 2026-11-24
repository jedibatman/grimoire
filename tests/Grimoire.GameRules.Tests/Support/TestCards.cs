using System.Collections.Immutable;
using Grimoire.GameRules.Canonical;
using Grimoire.GameRules.Capabilities;
using Grimoire.GameRules.Engine;
using Grimoire.GameRules.Snapshots;

namespace Grimoire.GameRules.Tests.Support;

/// <summary>
/// Cards for tests: seat cards with supplied characteristics, capability records, snapshot bundles
/// that carry them, and the four fixture seats (decks and commanders) the seeded walker plays.
/// </summary>
internal static class TestCards
{
    /// <summary>A seat card; characteristics left null come from the card's capability, if any.</summary>
    public static SeatCard Card(string cardId, string? name = null, ObjectCharacteristics? characteristics = null) =>
        new() { CardId = cardId, Name = name, Characteristics = characteristics };

    /// <summary>A seat card for every identifier, without names or characteristics.</summary>
    public static ImmutableArray<SeatCard> Cards(params IEnumerable<string> cardIds) => [.. cardIds.Select(static id => Card(id))];

    public static ObjectCharacteristics Creature(long power, long toughness, params ImmutableArray<string> keywords) => new()
    {
        CardTypes = ["Creature"],
        IsCreature = true,
        Power = power,
        Toughness = toughness,
        Keywords = keywords,
    };

    public static ObjectCharacteristics Land(params ImmutableArray<string> subtypes) => new()
    {
        CardTypes = ["Land"],
        Subtypes = subtypes,
        IsLand = true,
    };

    public static ObjectCharacteristics BasicLand(string subtype) => new()
    {
        TypeLine = "Basic Land - " + subtype,
        Supertypes = ["Basic"],
        CardTypes = ["Land"],
        Subtypes = [subtype],
        IsLand = true,
        IsBasicLand = true,
    };

    public static ObjectCharacteristics Artifact() => new() { TypeLine = "Artifact", CardTypes = ["Artifact"] };

    /// <summary>An attachment that applies static modifiers to the creature it is attached to.</summary>
    public static ObjectCharacteristics Attachment(params ImmutableArray<CapabilityEffect> effects) => new()
    {
        IsAttachment = true,
        AttachmentHost = "creature",
        Effects = effects,
    };

    public static PowerToughnessModifierEffect HostPowerToughness(long power, long toughness) =>
        new("attached_host", "static", power, toughness);

    public static KeywordModifierEffect HostKeywords(params ImmutableArray<string> keywords) =>
        new("attached_host", "static", keywords);

    /// <summary>A supported capability with the given types, abilities, and effects.</summary>
    public static CardCapability Supported(
        string oracleCardId,
        string name,
        ImmutableArray<string> cardTypes,
        ImmutableArray<CapabilityAbility> abilities = default,
        ImmutableArray<CapabilityEffect> effects = default,
        string? manaCost = null,
        string? typeLine = null,
        ImmutableArray<string> subtypes = default) => new()
        {
            OracleCardId = oracleCardId,
            Name = name,
            SupportStatus = SupportStatus.Supported,
            TypeLine = typeLine ?? string.Join(' ', cardTypes),
            CardTypes = cardTypes,
            Subtypes = subtypes.IsDefault ? [] : subtypes,
            ManaCosts = manaCost is null ? [] : [manaCost],
            Abilities = abilities.IsDefault ? [] : abilities,
            Effects = effects.IsDefault ? [] : effects,
        };

    public static CardCapability Unsupported(string oracleCardId, string name, params ImmutableArray<string> reasons) => new()
    {
        OracleCardId = oracleCardId,
        Name = name,
        SupportStatus = SupportStatus.Unsupported,
        UnsupportedReasons = reasons,
    };

    /// <summary>A basic land that taps for one mana of its color code.</summary>
    public static CardCapability BasicLandCapability(string oracleCardId, string name, string colorCode) => Supported(
        oracleCardId,
        name,
        ["Land"],
        abilities: [new ManaAbility(new ManaAbilityCost(true, null, null), [new ManaProduction(colorCode, 1, null, null)], null, [])],
        typeLine: "Basic Land - " + name,
        subtypes: [name]);

    /// <summary>A vanilla creature spell.</summary>
    public static CardCapability CreatureCapability(string oracleCardId, string name, string manaCost, long power, long toughness) => Supported(
        oracleCardId,
        name,
        ["Creature"],
        effects: [new CreatureCharacteristicsEffect(power.ToString(System.Globalization.CultureInfo.InvariantCulture), toughness.ToString(System.Globalization.CultureInfo.InvariantCulture))],
        manaCost: manaCost);

    /// <summary>A sorcery that makes its controller draw cards.</summary>
    public static CardCapability DrawSorceryCapability(string oracleCardId, string name, string manaCost, long amount) => Supported(
        oracleCardId,
        name,
        ["Sorcery"],
        effects: [new DrawCardsEffect(amount, false, "controller", null)],
        manaCost: manaCost);

    /// <summary>A snapshot bundle with fixed manifests and the given capabilities.</summary>
    public static SnapshotBundle Bundle(params IEnumerable<CardCapability> capabilities) => new()
    {
        Ruleset = new RulesetManifest { RulesVersion = "rules-v1", SourceSha256 = new string('a', 64), ParserVersion = "structural-v1" },
        Banlist = new BanlistManifest { Version = "banlist-v1" },
        Catalog = new CatalogManifest { Version = "catalog-v1" },
        Capabilities = new CapabilityBundle
        {
            Version = "capabilities-v1",
            CardsByOracleId = SortedKeyed.From(capabilities.Select(static capability => KeyValuePair.Create(capability.OracleCardId, capability))),
            BuiltAt = DateTimeOffset.UnixEpoch,
        },
    };

    /// <summary>
    /// The capabilities the fixture seats use: the five basic lands, nonbasic lands with an entry
    /// choice, a fetch, an enter-tapped scry, and a graveyard-exile trigger, cheap creatures with and
    /// without enter triggers, targeted burn, removal, and a counter, an Aura, a search spell, an X
    /// draw, two activated artifacts, and one two-color commander per seat.
    /// </summary>
    public static ImmutableArray<CardCapability> FixtureCapabilities =>
    [
        BasicLandCapability("plains", "Plains", "W"),
        BasicLandCapability("island", "Island", "U"),
        BasicLandCapability("swamp", "Swamp", "B"),
        BasicLandCapability("mountain", "Mountain", "R"),
        BasicLandCapability("forest", "Forest", "G"),
        ShockLandCapability("breeding-pool", "Breeding Pool", "Forest", "G", "Island", "U"),
        ShockLandCapability("stomping-ground", "Stomping Ground", "Mountain", "R", "Forest", "G"),
        ShockLandCapability("hallowed-fountain", "Hallowed Fountain", "Plains", "W", "Island", "U"),
        ShockLandCapability("blood-crypt", "Blood Crypt", "Swamp", "B", "Mountain", "R"),
        Supported(
            "evolving-wilds",
            "Evolving Wilds",
            ["Land"],
            abilities:
            [
                new ActivatedAbility(
                    new ActivationCost(true, true, false, null, null, false),
                    [new SearchLibraryToBattlefieldEffect(new SearchSelector("basic_land", []), true, true, null)],
                    Zone.Battlefield),
            ]),
        Supported(
            "temple-of-enlightenment",
            "Temple of Enlightenment",
            ["Land"],
            abilities: [TapFor(new ManaProduction("choice", 1, ["W", "U"], null)), new TriggeredAbility("enters_battlefield", "self", new ScryEffect(1))],
            effects: [new EntersTappedEffect()]),
        Supported(
            "bojuka-bog",
            "Bojuka Bog",
            ["Land"],
            abilities: [TapFor(new ManaProduction("B", 1, null, null)), new TriggeredAbility("enters_battlefield", "self", new ExileGraveyardEffect("player"))],
            effects: [new EntersTappedEffect()]),
        CreatureCapability("grizzly-bears", "Grizzly Bears", "{1}{G}", 2, 2),
        CreatureCapability("hill-giant", "Hill Giant", "{3}{R}", 3, 3),
        CreatureCapability("coral-merfolk", "Coral Merfolk", "{1}{U}", 2, 1),
        CreatureCapability("goblin-recruit", "Goblin Recruit", "{R}", 1, 1),
        CreatureCapability("savannah-lions", "Savannah Lions", "{W}", 2, 1),
        CreatureCapability("marsh-rats", "Marsh Rats", "{B}", 2, 1),
        Supported("memnite", "Memnite", ["Artifact", "Creature"], effects: [new CreatureCharacteristicsEffect("1", "1")], manaCost: "{0}", typeLine: "Artifact Creature"),
        Supported(
            "ornithopter",
            "Ornithopter",
            ["Artifact", "Creature"],
            abilities: [new KeywordAbility("flying")],
            effects: [new CreatureCharacteristicsEffect("0", "2")],
            manaCost: "{0}",
            typeLine: "Artifact Creature"),
        Supported(
            "elvish-visionary",
            "Elvish Visionary",
            ["Creature"],
            abilities: [new TriggeredAbility("enters_battlefield", "self", new DrawCardsEffect(1, false, "controller", null))],
            effects: [new CreatureCharacteristicsEffect("1", "1")],
            manaCost: "{1}{G}"),
        Supported(
            "mist-seer",
            "Mist Seer",
            ["Creature"],
            abilities: [new KeywordAbility("flying"), new TriggeredAbility("enters_battlefield", "self", new ScryEffect(1))],
            effects: [new CreatureCharacteristicsEffect("1", "1")],
            manaCost: "{U}"),
        DrawSorceryCapability("divination", "Divination", "{2}{U}", 2),
        Supported(
            "nights-whisper",
            "Night's Whisper",
            ["Sorcery"],
            effects: [new DrawCardsEffect(2, false, "controller", null), new LoseLifeEffect(2, "controller")],
            manaCost: "{1}{B}"),
        Supported("shock", "Shock", ["Instant"], effects: [new DamageEffect(2, "any_target", null)], manaCost: "{R}"),
        Supported("infernal-grasp", "Infernal Grasp", ["Instant"], effects: [new DestroyEffect("creature"), new LoseLifeEffect(2, "controller")], manaCost: "{1}{B}"),
        Supported("swords-to-plowshares", "Swords to Plowshares", ["Instant"], effects: [new ExileEffect("creature", "power")], manaCost: "{W}"),
        Supported("quick-denial", "Quick Denial", ["Instant"], effects: [new CounterSpellEffect("spell")], manaCost: "{U}"),
        Supported("minor-insight", "Minor Insight", ["Instant"], effects: [new DrawCardsEffect(0, true, "target_player", "player")], manaCost: "{X}{U}"),
        Supported(
            "natures-lore",
            "Nature's Lore",
            ["Sorcery"],
            effects: [new SearchLibraryToBattlefieldEffect(new SearchSelector("land_subtype", ["Forest"]), false, true, null)],
            manaCost: "{1}{G}"),
        Supported(
            "verdant-mantle",
            "Verdant Mantle",
            ["Enchantment"],
            effects: [new AttachmentEffect("creature"), new PowerToughnessModifierEffect("attached_host", "static", 2, 2)],
            manaCost: "{G}",
            typeLine: "Enchantment - Aura",
            subtypes: ["Aura"]),
        Supported(
            "chromatic-shard",
            "Chromatic Shard",
            ["Artifact"],
            abilities: [TapFor(new ManaProduction("choice", 1, ["W", "U", "B", "R", "G"], null))],
            manaCost: "{1}"),
        Supported(
            "voltaic-key",
            "Voltaic Key",
            ["Artifact"],
            abilities: [new ActivatedAbility(new ActivationCost(true, false, false, new Cost { Generic = 1 }, null, false), [new UntapEffect("artifact")], Zone.Battlefield)],
            manaCost: "{1}"),
        CommanderCapability("fixture-commander-1", "Simic Envoy", "{1}{G}", ["G", "U"], 2, 2),
        CommanderCapability("fixture-commander-2", "Gruul Envoy", "{1}{R}", ["R", "G"], 2, 2),
        CommanderCapability("fixture-commander-3", "Azorius Envoy", "{1}{W}", ["W", "U"], 1, 3),
        CommanderCapability("fixture-commander-4", "Rakdos Envoy", "{1}{B}", ["B", "R"], 2, 1),
    ];

    /// <summary>
    /// Four 30-card fixture decks, one per seat, each with 13 lands and a curve where most spells
    /// cost zero to two mana. A card appears at most once per deck as a card identifier; repeated
    /// copies differ by object position.
    /// </summary>
    public static ImmutableArray<ImmutableArray<SeatCard>> FixtureDecks =>
    [
        Deck(
            ("forest", 7), ("island", 4), ("breeding-pool", 1), ("evolving-wilds", 1),
            ("memnite", 2), ("ornithopter", 1), ("grizzly-bears", 1), ("coral-merfolk", 1), ("elvish-visionary", 2), ("mist-seer", 2),
            ("verdant-mantle", 2), ("natures-lore", 1), ("minor-insight", 1), ("quick-denial", 2), ("chromatic-shard", 1), ("voltaic-key", 1)),
        Deck(
            ("mountain", 7), ("forest", 4), ("stomping-ground", 1), ("evolving-wilds", 1),
            ("memnite", 2), ("ornithopter", 1), ("shock", 3), ("goblin-recruit", 2), ("grizzly-bears", 1), ("elvish-visionary", 2),
            ("verdant-mantle", 2), ("hill-giant", 1), ("natures-lore", 1), ("chromatic-shard", 1), ("voltaic-key", 1)),
        Deck(
            ("island", 6), ("plains", 4), ("hallowed-fountain", 1), ("temple-of-enlightenment", 1), ("evolving-wilds", 1),
            ("memnite", 1), ("ornithopter", 2), ("savannah-lions", 3), ("swords-to-plowshares", 2), ("coral-merfolk", 1), ("mist-seer", 2),
            ("quick-denial", 2), ("minor-insight", 1), ("divination", 1), ("chromatic-shard", 1), ("voltaic-key", 1)),
        Deck(
            ("swamp", 6), ("mountain", 5), ("blood-crypt", 1), ("bojuka-bog", 1),
            ("memnite", 2), ("ornithopter", 1), ("marsh-rats", 2), ("goblin-recruit", 2), ("infernal-grasp", 3), ("shock", 2),
            ("nights-whisper", 2), ("hill-giant", 1), ("chromatic-shard", 1), ("voltaic-key", 1)),
    ];

    /// <summary>The commander of each fixture seat, in seat order.</summary>
    public static ImmutableArray<string> FixtureCommanders => ["fixture-commander-1", "fixture-commander-2", "fixture-commander-3", "fixture-commander-4"];

    /// <summary>The fixture seats p1 to p4: each fixture deck as the library and the seat's commander.</summary>
    public static ImmutableArray<Seat> FixtureSeats =>
    [
        .. FixtureDecks.Select(static (deck, index) => new Seat
        {
            PlayerId = "p" + (index + 1).ToString(System.Globalization.CultureInfo.InvariantCulture),
            Library = deck,
            Commanders = [Card(FixtureCommanders[index])],
        }),
    ];

    /// <summary>The fixture capabilities in a snapshot bundle.</summary>
    public static SnapshotBundle FixtureBundle => Bundle(FixtureCapabilities);

    private static ManaAbility TapFor(ManaProduction production) => new(new ManaAbilityCost(true, null, null), [production], null, []);

    /// <summary>A two-subtype land that taps for either color and enters tapped unless its controller pays 2 life.</summary>
    private static CardCapability ShockLandCapability(string oracleCardId, string name, string firstSubtype, string firstColor, string secondSubtype, string secondColor) => Supported(
        oracleCardId,
        name,
        ["Land"],
        abilities: [TapFor(new ManaProduction("choice", 1, [firstColor, secondColor], null))],
        effects: [new EntersTappedUnlessPaysLifeEffect(2)],
        typeLine: "Land - " + firstSubtype + " " + secondSubtype,
        subtypes: [firstSubtype, secondSubtype]);

    /// <summary>A vanilla legendary creature with a color identity, to sit in the command zone.</summary>
    private static CardCapability CommanderCapability(string oracleCardId, string name, string manaCost, ImmutableArray<string> colorIdentity, long power, long toughness) =>
        CreatureCapability(oracleCardId, name, manaCost, power, toughness) with
        {
            Supertypes = ["Legendary"],
            TypeLine = "Legendary Creature",
            ColorIdentity = colorIdentity,
        };

    private static ImmutableArray<SeatCard> Deck(params IEnumerable<(string CardId, int Count)> entries) =>
        [.. entries.SelectMany(static entry => Enumerable.Repeat(Card(entry.CardId), entry.Count))];
}
