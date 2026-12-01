using System.Collections.Immutable;
using Grimoire.GameRules.Canonical;

namespace Grimoire.GameRules.Compilation;

/// <summary>The closed set of typed template slots.</summary>
internal enum OracleSlotKind
{
    /// <summary>One entry of the keyword table, or one keyword the card's catalog keyword list names.</summary>
    Keyword,

    /// <summary>One or more keywords separated by commas.</summary>
    KeywordList,

    /// <summary>One power and toughness change token, kept as printed.</summary>
    PtChange,

    /// <summary><c>a card</c>, or a number word from two to ten followed by <c>cards</c>.</summary>
    CardCount,

    /// <summary>
    /// A self token, <c>this</c> and the lowercased name of a card type or subtype on the card's own
    /// type line, or <c>this spell</c> on an instant or sorcery.
    /// </summary>
    Self,

    /// <summary>One brace symbol for a single color or colorless.</summary>
    ManaSymbol,
}

/// <summary>The closed set of ability node kinds.</summary>
internal enum OracleNodeKind
{
    Keyword,
    Triggered,
    Static,

    /// <summary>A line a characteristic rule claims.</summary>
    Characteristic,

    /// <summary>A mana or non-mana activated ability.</summary>
    Activated,

    /// <summary>An instant or sorcery effect line.</summary>
    Spell,
}

/// <summary>What a keyword-table entry lowers to.</summary>
internal enum OracleKeywordLowering
{
    /// <summary>Recognized, not lowerable: the engine does not execute it.</summary>
    NotLowerable,

    /// <summary>A <c>KeywordAbility</c>, one per catalog keyword, on a creature card only.</summary>
    KeywordAbility,

    /// <summary>An <c>IndestructibleEffect</c>.</summary>
    IndestructibleEffect,

    /// <summary>No records: the keyword changes nothing the engine plays.</summary>
    NoRecords,
}

/// <summary>The closed set of lowerings; one switch in the compiler implements each.</summary>
internal enum OracleLoweringKind
{
    KeywordAbilities,
    EnchantCreature,
    AttachedHostModifier,
    SelfEntersDraw,
    CreatureCharacteristics,
    BasicLandMana,
    PermanentCard,
    LandCard,
}

/// <summary>One template element: a literal token in its printed case, or a typed slot.</summary>
internal sealed record TemplateElement(OracleTokenClass? LiteralClass, string? Literal, OracleSlotKind? Slot) : ICanonicalRecord
{
    void ICanonicalRecord.WriteCanonical(CanonicalWriter writer)
    {
        if (Slot is { } slot)
        {
            writer.BeginObject().Field("slot", OracleGrammar.NameOf(slot)).EndObject();
        }
        else
        {
            writer.BeginObject().Field("class", OracleTokens.NameOf(LiteralClass!.Value)).Field("literal", Literal).EndObject();
        }
    }
}

/// <summary>
/// One production or characteristic rule: its identifier, whether it is a production, the node
/// kind it makes, its template variants, its lowering, the taxonomy capabilities it lowers to, and
/// the catalog keywords its wording accounts for (<see cref="KeywordFacts"/>).
/// </summary>
internal sealed record GrammarRule(
    string Id,
    bool IsProduction,
    OracleNodeKind NodeKind,
    ImmutableArray<ImmutableArray<TemplateElement>> Variants,
    OracleLoweringKind Lowering,
    ImmutableArray<string> Capabilities) : ICanonicalRecord
{
    /// <summary>
    /// The catalog keywords, such as the keyword action <c>Scry</c>, that a line this rule reads
    /// accounts for in the keyword-facts check, in their catalog spelling.
    /// </summary>
    public ImmutableArray<string> KeywordFacts { get; init; } = [];

    void ICanonicalRecord.WriteCanonical(CanonicalWriter writer) => writer.BeginObject()
        .Field("id", Id)
        .Field("kind", IsProduction ? "production" : "characteristic")
        .Field("nodeKind", OracleGrammar.NameOf(NodeKind))
        .FieldArray("variants", Variants, static (inner, variant) => inner.WriteRecords(variant))
        .Field("lowering", OracleGrammar.NameOf(Lowering))
        .Field("capabilities", Capabilities)
        .Field("keywordFacts", KeywordFacts)
        .EndObject();
}

/// <summary>
/// One keyword the grammar recognizes, what it lowers to, and the taxonomy capabilities it needs, in
/// table order: the capabilities a not-lowerable entry waits for, or those a lowerable one lowers to.
/// </summary>
internal sealed record KeywordEntry(string Name, OracleKeywordLowering Lowering, ImmutableArray<string> Capabilities) : ICanonicalRecord
{
    /// <summary>The entry's words, lowercase.</summary>
    public ImmutableArray<string> Words => OracleGrammar.SpaceSeparated(Name);

    /// <summary>Whether the engine executes the keyword.</summary>
    public bool Lowerable => Lowering != OracleKeywordLowering.NotLowerable;

    void ICanonicalRecord.WriteCanonical(CanonicalWriter writer) => writer.BeginObject()
        .Field("name", Name)
        .Field("lowering", OracleGrammar.NameOf(Lowering))
        .Field("capabilities", Capabilities)
        .EndObject();
}

/// <summary>One row of the blocker table: the detail a characteristic no rule models gives, and its capability.</summary>
internal sealed record CharacteristicBlocker(string Detail, string? Capability) : ICanonicalRecord
{
    void ICanonicalRecord.WriteCanonical(CanonicalWriter writer) => writer.BeginObject()
        .Field("detail", Detail)
        .Field("capability", Capability)
        .EndObject();
}

/// <summary>
/// A grammar: its productions in declared order, its characteristic rules, its keyword table, and
/// the blocker table of characteristics no rule models.
/// </summary>
internal sealed record Grammar(
    ImmutableArray<GrammarRule> Productions,
    ImmutableArray<GrammarRule> CharacteristicRules,
    ImmutableArray<KeywordEntry> Keywords,
    ImmutableArray<CharacteristicBlocker> Blockers) : ICanonicalRecord
{
    /// <summary>The canonical hash of the grammar under the caller tag <c>oracle-grammar</c>.</summary>
    public string Digest => CanonicalHash.OfRecord(OracleGrammar.GrammarTag, this);

    public GrammarRule? Rule(string id) => Productions.Concat(CharacteristicRules).FirstOrDefault(rule => rule.Id == id);

    void ICanonicalRecord.WriteCanonical(CanonicalWriter writer) => writer.BeginObject()
        .FieldRecords("rules", Productions.Concat(CharacteristicRules))
        .FieldRecords("keywords", Keywords)
        .FieldRecords("blockers", Blockers)
        .EndObject();
}

/// <summary>
/// The grammar <c>oracle-parser-2</c>: its line-level productions, its characteristic rules, the
/// keyword table, and the blocker table. Templates are data; lowering is one switch over the closed
/// lowering kinds, so nothing here stores a function.
/// </summary>
internal static class OracleGrammar
{
    /// <summary>The parser version; bump it by hand when the normalizer, matcher, renderer, or lowering changes output.</summary>
    public const string ParserVersion = "oracle-parser-2";

    public const string GrammarTag = "oracle-grammar";
    public const string TreeTag = "oracle-tree";
    public const string TextTag = "oracle-text";
    public const string InputTag = "oracle-input";

    public const string KeywordList = "keyword.list";
    public const string EnchantCreature = "keyword.enchant-creature";
    public const string EnchantedCreatureModifier = "static.enchanted-creature-modifier";
    public const string SelfEntersDraw = "triggered.self-enters-draw";
    public const string CreatureStats = "characteristic.creature-stats";
    public const string BasicLandMana = "characteristic.basic-land-mana";
    public const string PermanentCard = "characteristic.permanent-card";
    public const string LandCard = "characteristic.land-card";

    public const string BasicCombatKeywords = "cap.basic-combat-keywords";
    public const string SimpleAuras = "cap.simple-auras";
    public const string SelfEntryTriggers = "cap.self-entry-triggers";
    public const string FixedCardDraw = "cap.fixed-card-draw";
    public const string BasicCastingAndCosts = "cap.basic-casting-and-costs";
    public const string ManaAbilities = "cap.mana-abilities";
    public const string ComputedAmounts = "cap.computed-amounts";
    public const string Equipment = "cap.equipment";
    public const string Planeswalkers = "cap.planeswalkers";
    public const string Indestructible = "cap.indestructible";
    public const string LandPlay = "cap.land-play";
    public const string LegendRule = "cap.legend-rule";
    public const string TypeChanging = "cap.type-changing";
    public const string Restrictions = "cap.restrictions";

    public const string LegendaryDetail = "supertype:Legendary";
    public const string ManaCostDetail = "mana_cost";
    public const string PowerToughnessDetail = "power_toughness";
    public const string CardShapeDetail = "card_shape";
    public const string KeywordDetailPrefix = "keyword:";
    public const string CardTypePrefix = "card_type:";
    public const string SubtypePrefix = "subtype:";

    /// <summary>The number words <c>card_count</c> accepts before <c>cards</c>.</summary>
    public static ImmutableArray<string> NumberWords { get; } = ["two", "three", "four", "five", "six", "seven", "eight", "nine", "ten"];

    /// <summary>The colors <c>mana_symbol</c> accepts.</summary>
    public static ImmutableArray<string> ManaSymbolColors { get; } = ["W", "U", "B", "R", "G", "C"];

    public static Grammar Starter { get; } = new(
        [
            new(KeywordList, true, OracleNodeKind.Keyword, [Template("{keyword_list}")], OracleLoweringKind.KeywordAbilities, [BasicCombatKeywords, Indestructible]),
            new(EnchantCreature, true, OracleNodeKind.Keyword, [Template("enchant creature")], OracleLoweringKind.EnchantCreature, [SimpleAuras]) { KeywordFacts = ["Enchant"] },
            new(
                EnchantedCreatureModifier,
                true,
                OracleNodeKind.Static,
                [
                    Template("enchanted creature gets {pt_change} ."),
                    Template("enchanted creature has {keyword} ."),
                    Template("enchanted creature gets {pt_change} and has {keyword} ."),
                ],
                OracleLoweringKind.AttachedHostModifier,
                [SimpleAuras]),
            new(SelfEntersDraw, true, OracleNodeKind.Triggered, [Template("when {self} enters , draw {card_count} .")], OracleLoweringKind.SelfEntersDraw, [SelfEntryTriggers, FixedCardDraw]),
        ],
        [
            new(CreatureStats, false, OracleNodeKind.Characteristic, [], OracleLoweringKind.CreatureCharacteristics, [BasicCastingAndCosts]),
            new(BasicLandMana, false, OracleNodeKind.Characteristic, [Template("{T} : Add {mana_symbol} .")], OracleLoweringKind.BasicLandMana, [ManaAbilities]),
            new(PermanentCard, false, OracleNodeKind.Characteristic, [], OracleLoweringKind.PermanentCard, [BasicCastingAndCosts]),
            new(LandCard, false, OracleNodeKind.Characteristic, [], OracleLoweringKind.LandCard, [LandPlay]),
        ],
        [
            Keyword("flying", OracleKeywordLowering.KeywordAbility, BasicCombatKeywords),
            Keyword("reach", OracleKeywordLowering.KeywordAbility, BasicCombatKeywords),
            Keyword("defender", OracleKeywordLowering.KeywordAbility, BasicCombatKeywords),
            Keyword("vigilance", OracleKeywordLowering.KeywordAbility, BasicCombatKeywords),
            Keyword("first strike", OracleKeywordLowering.NotLowerable, "cap.first-and-double-strike"),
            Keyword("double strike", OracleKeywordLowering.NotLowerable, "cap.first-and-double-strike"),
            Keyword("deathtouch", OracleKeywordLowering.NotLowerable, "cap.deathtouch"),
            Keyword("haste", OracleKeywordLowering.NotLowerable, "cap.haste"),
            Keyword("trample", OracleKeywordLowering.NotLowerable, "cap.trample"),
            Keyword("lifelink", OracleKeywordLowering.NotLowerable, "cap.lifelink"),
            Keyword("menace", OracleKeywordLowering.NotLowerable, "cap.menace"),
            Keyword("hexproof", OracleKeywordLowering.NotLowerable, "cap.hexproof-and-ward"),
            Keyword("flash", OracleKeywordLowering.NotLowerable, "cap.flash-and-timing-permissions"),
            Keyword("indestructible", OracleKeywordLowering.IndestructibleEffect, Indestructible),
            Keyword("partner", OracleKeywordLowering.NoRecords),
            Keyword("prowess", OracleKeywordLowering.NotLowerable, "cap.trigger-system", "cap.until-end-of-turn-effects"),
            Keyword("extort", OracleKeywordLowering.NotLowerable, "cap.trigger-system", "cap.resolution-payments", "cap.life-gain-and-loss-effects", "cap.mana-cost-symbols"),
            Keyword("skulk", OracleKeywordLowering.NotLowerable, Restrictions),
            Keyword("swampwalk", OracleKeywordLowering.NotLowerable, Restrictions),
            Keyword("islandwalk", OracleKeywordLowering.NotLowerable, Restrictions),
            Keyword("forestwalk", OracleKeywordLowering.NotLowerable, Restrictions),
            Keyword("mountainwalk", OracleKeywordLowering.NotLowerable, Restrictions),
            Keyword("plainswalk", OracleKeywordLowering.NotLowerable, Restrictions),
            Keyword("desertwalk", OracleKeywordLowering.NotLowerable, Restrictions),
            Keyword("legendary landwalk", OracleKeywordLowering.NotLowerable, Restrictions),
            Keyword("nonbasic landwalk", OracleKeywordLowering.NotLowerable, Restrictions),
            Keyword("shroud", OracleKeywordLowering.NotLowerable, "cap.hexproof-and-ward"),
            Keyword("phasing", OracleKeywordLowering.NotLowerable, "cap.phasing"),
            Keyword("station", OracleKeywordLowering.NotLowerable, "cap.station"),
        ],
        [
            new(LegendaryDetail, LegendRule),
            new(SubtypePrefix + "Equipment", Equipment),
            new(SubtypePrefix + "Vehicle", null),
            new(SubtypePrefix + "Fortification", null),
            new(CardTypePrefix + "Planeswalker", Planeswalkers),
            new(CardTypePrefix + "Battle", null),
            new(CardTypePrefix + "Land", null),
            new(ManaCostDetail, null),
            new(PowerToughnessDetail, ComputedAmounts),
            new(CardShapeDetail, null),
        ]);

    private static KeywordEntry Keyword(string name, OracleKeywordLowering lowering, params ImmutableArray<string> capabilities) => new(name, lowering, capabilities);

    /// <summary>
    /// A template from space-separated elements: <c>{name}</c> is a slot when it names one, any
    /// other brace group in uppercase is a symbol literal, a run of digits is a number literal, a
    /// single punctuation character is a punctuation literal, and a run of letters is a word literal
    /// in its printed case. Anything else, such as a misspelled slot, is refused.
    /// </summary>
    public static ImmutableArray<TemplateElement> Template(string text) => [.. SpaceSeparated(text).Select(Element)];

    private static TemplateElement Element(string element)
    {
        if (SlotNamed(element) is { } slot)
        {
            return new TemplateElement(null, null, slot);
        }

        OracleTokenClass? literalClass =
            element.Length > 2 && element[0] == '{' && element[^1] == '}' && !element[1..^1].Any(static character => character is '{' or '}' || char.IsLower(character)) ? OracleTokenClass.Symbol
            : element.Length > 0 && element.All(char.IsAsciiDigit) ? OracleTokenClass.Number
            : element.Length == 1 && (char.IsPunctuation(element[0]) || char.IsSymbol(element[0])) ? OracleTokenClass.Punctuation
            : element.Length > 0 && element.All(char.IsLetter) ? OracleTokenClass.Word
            : null;
        return literalClass is { } known
            ? new TemplateElement(known, element, null)
            : throw new ArgumentException("Template element \"" + element + "\" is neither a slot nor a literal.", nameof(element));
    }

    /// <summary>The parts of <paramref name="text"/> between single spaces.</summary>
    internal static ImmutableArray<string> SpaceSeparated(string text)
    {
        var parts = ImmutableArray.CreateBuilder<string>();
        var start = 0;
        for (var space = text.IndexOf(' ', StringComparison.Ordinal); space >= 0; space = text.IndexOf(' ', start))
        {
            parts.Add(text[start..space]);
            start = space + 1;
        }

        parts.Add(text[start..]);
        return parts.ToImmutable();
    }

    private static OracleSlotKind? SlotNamed(string element) => element switch
    {
        "{keyword}" => OracleSlotKind.Keyword,
        "{keyword_list}" => OracleSlotKind.KeywordList,
        "{pt_change}" => OracleSlotKind.PtChange,
        "{card_count}" => OracleSlotKind.CardCount,
        "{self}" => OracleSlotKind.Self,
        "{mana_symbol}" => OracleSlotKind.ManaSymbol,
        _ => null,
    };

    public static string NameOf(OracleSlotKind value) => value switch
    {
        OracleSlotKind.Keyword => "keyword",
        OracleSlotKind.KeywordList => "keyword_list",
        OracleSlotKind.PtChange => "pt_change",
        OracleSlotKind.CardCount => "card_count",
        OracleSlotKind.Self => "self",
        OracleSlotKind.ManaSymbol => "mana_symbol",
        _ => throw new ArgumentOutOfRangeException(nameof(value), value, null),
    };

    public static string NameOf(OracleKeywordLowering value) => value switch
    {
        OracleKeywordLowering.NotLowerable => "recognized_only",
        OracleKeywordLowering.KeywordAbility => "keyword_ability",
        OracleKeywordLowering.IndestructibleEffect => "indestructible_effect",
        OracleKeywordLowering.NoRecords => "no_records",
        _ => throw new ArgumentOutOfRangeException(nameof(value), value, null),
    };

    public static string NameOf(OracleNodeKind value) => value switch
    {
        OracleNodeKind.Keyword => "keyword",
        OracleNodeKind.Triggered => "triggered",
        OracleNodeKind.Static => "static",
        OracleNodeKind.Characteristic => "characteristic",
        OracleNodeKind.Activated => "activated",
        OracleNodeKind.Spell => "spell",
        _ => throw new ArgumentOutOfRangeException(nameof(value), value, null),
    };

    public static string NameOf(OracleLoweringKind value) => value switch
    {
        OracleLoweringKind.KeywordAbilities => "keyword_abilities",
        OracleLoweringKind.EnchantCreature => "enchant_creature",
        OracleLoweringKind.AttachedHostModifier => "attached_host_modifier",
        OracleLoweringKind.SelfEntersDraw => "self_enters_draw",
        OracleLoweringKind.CreatureCharacteristics => "creature_characteristics",
        OracleLoweringKind.BasicLandMana => "basic_land_mana",
        OracleLoweringKind.PermanentCard => "permanent_card",
        OracleLoweringKind.LandCard => "land_card",
        _ => throw new ArgumentOutOfRangeException(nameof(value), value, null),
    };
}
