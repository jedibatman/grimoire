using System.Collections.Immutable;
using Grimoire.GameRules.Canonical;
using Grimoire.GameRules.Capabilities;
using Grimoire.GameRules.Engine;
using Grimoire.GameRules.Snapshots;

namespace Grimoire.GameRules.Tests.Support;

/// <summary>
/// Cards for tests: seat cards with supplied characteristics, capability records, snapshot bundles
/// that carry them, and the four fixture decks the seeded walker plays.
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

    /// <summary>The capabilities the fixture decks use: the five basic lands and a few supported spells.</summary>
    public static ImmutableArray<CardCapability> FixtureCapabilities =>
    [
        BasicLandCapability("plains", "Plains", "W"),
        BasicLandCapability("island", "Island", "U"),
        BasicLandCapability("swamp", "Swamp", "B"),
        BasicLandCapability("mountain", "Mountain", "R"),
        BasicLandCapability("forest", "Forest", "G"),
        CreatureCapability("grizzly-bears", "Grizzly Bears", "{1}{G}", 2, 2),
        CreatureCapability("hill-giant", "Hill Giant", "{3}{R}", 3, 3),
        CreatureCapability("coral-merfolk", "Coral Merfolk", "{1}{U}", 2, 1),
        DrawSorceryCapability("divination", "Divination", "{2}{U}", 2),
    ];

    /// <summary>
    /// Four fixture decks mixing basic lands and supported spells, one per seat. A card appears at
    /// most once per deck as a card identifier; repeated copies differ by object position.
    /// </summary>
    public static ImmutableArray<ImmutableArray<SeatCard>> FixtureDecks =>
    [
        Deck(("forest", 12), ("island", 6), ("grizzly-bears", 6), ("coral-merfolk", 4), ("divination", 2)),
        Deck(("mountain", 12), ("forest", 6), ("hill-giant", 6), ("grizzly-bears", 6)),
        Deck(("island", 12), ("plains", 6), ("coral-merfolk", 8), ("divination", 4)),
        Deck(("swamp", 10), ("mountain", 8), ("hill-giant", 8), ("grizzly-bears", 4)),
    ];

    private static ImmutableArray<SeatCard> Deck(params IEnumerable<(string CardId, int Count)> entries) =>
        [.. entries.SelectMany(static entry => Enumerable.Repeat(Card(entry.CardId), entry.Count))];
}
