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

    /// <summary>
    /// Activation cost parts in printed order joined by <c>,</c>: <c>{T}</c>, a run of mana symbols,
    /// <c>Sacrifice</c> and a self reference, <c>Pay N life</c>, or the life payment equal to the number
    /// of colors in the controller's commanders' color identity.
    /// </summary>
    Cost,

    /// <summary>
    /// Mana an ability adds: one group of color or colorless symbols, a choice of two or more groups
    /// joined by <c>or</c> (with a serial comma for three or more), one mana of any color in the
    /// commander's color identity, or one mana of any color a land an opponent controls could produce.
    /// </summary>
    ManaOutput,

    /// <summary>One basic land type, or two joined by <c>or</c>, each optionally after <c>a</c> or <c>an</c>.</summary>
    LandSubtypes,

    /// <summary>A number word from one to ten, a run of digits, or <c>X</c>.</summary>
    Amount,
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
    LegendaryPermanent,
    ActivatedMana,
    ActivatedManaLandCount,
    ActivatedManaSelfDamage,
    ActivatedDraw,
    ActivatedScry,
    ActivatedSearchBasicLand,
    ActivatedFetch,
    ActivatedUntapArtifact,
    Cycling,
    SelfEntersScry,
    SelfEntersExileGraveyard,
    EntersTapped,
    EntersTappedUnlessControlSubtype,
    EntersTappedUnlessBasicLands,
    EntersTappedUnlessOtherLands,
    EntersTappedUnlessOpponentsLands,
    EntersPayLifeOrTapped,
    EntersRevealOrTapped,
    NoMaximumHandSize,
    CostReduction,
    StaticUntapArtifacts,
    LandTypeMana,
    SpellDestroyTarget,
    SpellExileTarget,
    SpellDestroyTargetLoseLife,
    SpellExileTargetLoseLife,
    SpellExileControllerGainsLife,
    SpellCounterTarget,
    SpellDamageAnyTarget,
    SpellDraw,
    SpellDrawLoseLife,
    SpellYouAndOpponentDraw,
    SpellTargetPlayerDrawsX,
    SpellDestroyAllCreatures,
    SpellDestroyAllCreaturesGainLife,
    SpellDestroyUnenchantedCreatures,
    SpellDamageEachCreatureByCount,
    SpellSearchLandSubtype,
    SpellCard,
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

/// <summary>A target phrase a single-target spell template prints, and the record target it lowers to.</summary>
internal sealed record TargetPhrase(string Phrase, string Target);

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
    public const string RecordsTag = "oracle-records";

    public const string KeywordList = "keyword.list";
    public const string EnchantCreature = "keyword.enchant-creature";
    public const string EnchantedCreatureModifier = "static.enchanted-creature-modifier";
    public const string SelfEntersDraw = "triggered.self-enters-draw";
    public const string CreatureStats = "characteristic.creature-stats";
    public const string BasicLandMana = "characteristic.basic-land-mana";
    public const string PermanentCard = "characteristic.permanent-card";
    public const string LandCard = "characteristic.land-card";
    public const string LegendaryPermanent = "characteristic.legendary-permanent";
    public const string LandTypeMana = "characteristic.land-type-mana";
    public const string ActivatedMana = "activated.mana";
    public const string ActivatedManaLandCount = "activated.mana-land-count";
    public const string ActivatedManaSelfDamage = "activated.mana-self-damage";
    public const string ActivatedDraw = "activated.draw";
    public const string ActivatedScry = "activated.scry";
    public const string ActivatedSearchBasicLand = "activated.search-basic-land";
    public const string ActivatedFetch = "activated.fetch";
    public const string ActivatedUntapArtifact = "activated.untap-artifact";
    public const string KeywordCycling = "keyword.cycling";
    public const string SelfEntersScry = "triggered.self-enters-scry";
    public const string SelfEntersExileGraveyard = "triggered.self-enters-exile-graveyard";
    public const string EntersTapped = "static.enters-tapped";
    public const string EntersTappedUnlessControlSubtype = "static.enters-tapped-unless-control-subtype";
    public const string EntersTappedUnlessBasicLands = "static.enters-tapped-unless-basic-lands";
    public const string EntersTappedUnlessOtherLands = "static.enters-tapped-unless-other-lands";
    public const string EntersTappedUnlessOpponentsLands = "static.enters-tapped-unless-opponents-lands";
    public const string EntersPayLifeOrTapped = "static.enters-pay-life-or-tapped";
    public const string EntersRevealOrTapped = "static.enters-reveal-or-tapped";
    public const string NoMaximumHandSize = "static.no-maximum-hand-size";
    public const string CostReduction = "static.cost-reduction";
    public const string UntapArtifactsEachUntap = "static.untap-artifacts-each-untap";
    public const string SpellCard = "characteristic.spell-card";
    public const string DestroyTarget = "spell.destroy-target";
    public const string ExileTarget = "spell.exile-target";
    public const string DestroyTargetLoseLife = "spell.destroy-target-lose-life";
    public const string ExileTargetLoseLife = "spell.exile-target-lose-life";
    public const string ExileCreatureControllerGainsLife = "spell.exile-creature-controller-gains-life";
    public const string CounterTargetSpell = "spell.counter-target-spell";
    public const string DamageAnyTarget = "spell.damage-any-target";
    public const string SpellDraw = "spell.draw";
    public const string SpellDrawLoseLife = "spell.draw-lose-life";
    public const string YouAndTargetOpponentDraw = "spell.you-and-target-opponent-draw";
    public const string TargetPlayerDrawsX = "spell.target-player-draws-x";
    public const string DestroyAllCreatures = "spell.destroy-all-creatures";
    public const string DestroyAllCreaturesGainLife = "spell.destroy-all-creatures-gain-life";
    public const string DestroyUnenchantedCreatures = "spell.destroy-unenchanted-creatures";
    public const string DamageEachCreatureByCount = "spell.damage-each-creature-by-count";
    public const string SearchLandSubtype = "spell.search-land-subtype";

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
    public const string SimpleActivatedAbilities = "cap.simple-activated-abilities";
    public const string LibrarySearchToBattlefield = "cap.library-search-to-battlefield";
    public const string StaticArtifactUntap = "cap.static-artifact-untap";
    public const string EntersTappedLands = "cap.enters-tapped-lands";
    public const string TurnStructure = "cap.turn-structure";
    public const string ScopedCostReduction = "cap.scoped-cost-reduction";
    public const string XCosts = "cap.x-costs";
    public const string SingleTargetDestroyAndExile = "cap.single-target-destroy-and-exile";
    public const string Counterspells = "cap.counterspells";
    public const string DirectDamage = "cap.direct-damage";
    public const string Sweepers = "cap.sweepers";

    public const string LegendaryDetail = "supertype:Legendary";
    public const string ManaCostDetail = "mana_cost";
    public const string PowerToughnessDetail = "power_toughness";
    public const string CardShapeDetail = "card_shape";
    public const string KeywordDetailPrefix = "keyword:";
    public const string CardTypePrefix = "card_type:";
    public const string SubtypePrefix = "subtype:";

    /// <summary>The number words <c>card_count</c> accepts before <c>cards</c>.</summary>
    public static ImmutableArray<string> NumberWords { get; } = ["two", "three", "four", "five", "six", "seven", "eight", "nine", "ten"];

    /// <summary>The number words <c>amount</c> accepts, one to ten.</summary>
    public static ImmutableArray<string> AmountWords { get; } = ["one", .. NumberWords];

    /// <summary>The basic land types <c>land_subtypes</c> accepts, each with the color of mana its land taps for.</summary>
    public static ImmutableSortedDictionary<string, string> BasicLandColors { get; } = SortedKeyed.From<string>(
    [
        new("Plains", "W"),
        new("Island", "U"),
        new("Swamp", "B"),
        new("Mountain", "R"),
        new("Forest", "G"),
    ]);

    /// <summary>The colors <c>mana_symbol</c> accepts.</summary>
    public static ImmutableArray<string> ManaSymbolColors { get; } = ["W", "U", "B", "R", "G", "C"];

    /// <summary>
    /// The targets a single-target destroy accepts, in variant order, each with the record target it
    /// lowers to: a creature, or an artifact, enchantment, or planeswalker.
    /// </summary>
    public static ImmutableArray<TargetPhrase> DestroyTargets { get; } =
    [
        new("creature", "creature"),
        new("artifact , enchantment , or planeswalker", "artifact_enchantment_or_planeswalker"),
    ];

    /// <summary>The targets a single-target exile accepts, in variant order: a creature or a nonland permanent.</summary>
    public static ImmutableArray<TargetPhrase> ExileTargets { get; } =
    [
        new("creature", "creature"),
        new("nonland permanent", "nonland_permanent"),
    ];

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
            new(ActivatedMana, true, OracleNodeKind.Activated, [Template("{cost} : Add {mana_output} .")], OracleLoweringKind.ActivatedMana, [ManaAbilities]),
            new(
                ActivatedManaLandCount,
                true,
                OracleNodeKind.Activated,
                [Template("{cost} : Add {mana_output} . Activate only if you control {amount} or more lands .")],
                OracleLoweringKind.ActivatedManaLandCount,
                [ManaAbilities]),
            new(ActivatedManaSelfDamage, true, OracleNodeKind.Activated, [Template("{T} : Add {mana_output} . {self} deals 1 damage to you .")], OracleLoweringKind.ActivatedManaSelfDamage, [ManaAbilities]),
            new(ActivatedDraw, true, OracleNodeKind.Activated, [Template("{cost} : Draw {card_count} .")], OracleLoweringKind.ActivatedDraw, [SimpleActivatedAbilities, FixedCardDraw]),
            new(ActivatedScry, true, OracleNodeKind.Activated, [Template("{cost} : Scry 1 .")], OracleLoweringKind.ActivatedScry, [SimpleActivatedAbilities]) { KeywordFacts = ["Scry"] },
            new(
                ActivatedSearchBasicLand,
                true,
                OracleNodeKind.Activated,
                [
                    Template("{cost} : Search your library for a basic land card , put it onto the battlefield tapped , then shuffle ."),
                    Template("{cost} : Search your library for a basic land card , put that card onto the battlefield tapped , then shuffle ."),
                    Template("{cost} : Search your library for a basic land card , put it onto the battlefield tapped , then shuffle . Then if you control {amount} or more lands , untap that land ."),
                    Template("{cost} : Search your library for a basic land card , put that card onto the battlefield tapped , then shuffle . Then if you control {amount} or more lands , untap that land ."),
                ],
                OracleLoweringKind.ActivatedSearchBasicLand,
                [SimpleActivatedAbilities, LibrarySearchToBattlefield]),
            new(
                ActivatedFetch,
                true,
                OracleNodeKind.Activated,
                [
                    Template("{cost} : Search your library for {land_subtypes} card , put it onto the battlefield , then shuffle ."),
                    Template("{cost} : Search your library for {land_subtypes} card , put that card onto the battlefield , then shuffle ."),
                ],
                OracleLoweringKind.ActivatedFetch,
                [SimpleActivatedAbilities, LibrarySearchToBattlefield]),
            new(ActivatedUntapArtifact, true, OracleNodeKind.Activated, [Template("{cost} : Untap target artifact .")], OracleLoweringKind.ActivatedUntapArtifact, [SimpleActivatedAbilities]),
            new(KeywordCycling, true, OracleNodeKind.Keyword, [Template("cycling {cost}")], OracleLoweringKind.Cycling, [SimpleActivatedAbilities, FixedCardDraw]) { KeywordFacts = ["Cycling"] },
            new(SelfEntersScry, true, OracleNodeKind.Triggered, [Template("when {self} enters , scry 1 .")], OracleLoweringKind.SelfEntersScry, [SelfEntryTriggers]) { KeywordFacts = ["Scry"] },
            new(SelfEntersExileGraveyard, true, OracleNodeKind.Triggered, [Template("when {self} enters , exile target player's graveyard .")], OracleLoweringKind.SelfEntersExileGraveyard, [SelfEntryTriggers]),
            new(EntersTapped, true, OracleNodeKind.Static, [Template("{self} enters tapped .")], OracleLoweringKind.EntersTapped, [EntersTappedLands]),
            new(EntersTappedUnlessControlSubtype, true, OracleNodeKind.Static, [Template("{self} enters tapped unless you control {land_subtypes} .")], OracleLoweringKind.EntersTappedUnlessControlSubtype, [EntersTappedLands]),
            new(EntersTappedUnlessBasicLands, true, OracleNodeKind.Static, [Template("{self} enters tapped unless you control {amount} or more basic lands .")], OracleLoweringKind.EntersTappedUnlessBasicLands, [EntersTappedLands]),
            new(EntersTappedUnlessOtherLands, true, OracleNodeKind.Static, [Template("{self} enters tapped unless you control {amount} or more other lands .")], OracleLoweringKind.EntersTappedUnlessOtherLands, [EntersTappedLands]),
            new(EntersTappedUnlessOpponentsLands, true, OracleNodeKind.Static, [Template("{self} enters tapped unless your opponents control {amount} or more lands .")], OracleLoweringKind.EntersTappedUnlessOpponentsLands, [EntersTappedLands]),
            new(EntersPayLifeOrTapped, true, OracleNodeKind.Static, [Template("as {self} enters , you may pay {amount} life . If you don't , it enters tapped .")], OracleLoweringKind.EntersPayLifeOrTapped, [EntersTappedLands]),
            new(
                EntersRevealOrTapped,
                true,
                OracleNodeKind.Static,
                [Template("as {self} enters , you may reveal {land_subtypes} card from your hand . If you don't , {self} enters tapped .")],
                OracleLoweringKind.EntersRevealOrTapped,
                [EntersTappedLands]),
            new(NoMaximumHandSize, true, OracleNodeKind.Static, [Template("you have no maximum hand size .")], OracleLoweringKind.NoMaximumHandSize, [TurnStructure]),
            new(
                CostReduction,
                true,
                OracleNodeKind.Static,
                [Template("artifact spells you cast cost {1} less to cast ."), Template("aura spells you cast cost {1} less to cast .")],
                OracleLoweringKind.CostReduction,
                [ScopedCostReduction]),
            new(UntapArtifactsEachUntap, true, OracleNodeKind.Static, [Template("untap all artifacts you control during each other player's untap step .")], OracleLoweringKind.StaticUntapArtifacts, [StaticArtifactUntap]),
            new(DestroyTarget, true, OracleNodeKind.Spell, TargetTemplates("destroy", DestroyTargets, ""), OracleLoweringKind.SpellDestroyTarget, [SingleTargetDestroyAndExile]),
            new(ExileTarget, true, OracleNodeKind.Spell, TargetTemplates("exile", ExileTargets, ""), OracleLoweringKind.SpellExileTarget, [SingleTargetDestroyAndExile]),
            new(DestroyTargetLoseLife, true, OracleNodeKind.Spell, TargetTemplates("destroy", DestroyTargets, " You lose {amount} life ."), OracleLoweringKind.SpellDestroyTargetLoseLife, [SingleTargetDestroyAndExile]),
            new(ExileTargetLoseLife, true, OracleNodeKind.Spell, TargetTemplates("exile", ExileTargets, " You lose {amount} life ."), OracleLoweringKind.SpellExileTargetLoseLife, [SingleTargetDestroyAndExile]),
            new(
                ExileCreatureControllerGainsLife,
                true,
                OracleNodeKind.Spell,
                [Template("exile target creature . Its controller gains life equal to its power .")],
                OracleLoweringKind.SpellExileControllerGainsLife,
                [SingleTargetDestroyAndExile]),
            new(CounterTargetSpell, true, OracleNodeKind.Spell, [Template("counter target spell .")], OracleLoweringKind.SpellCounterTarget, [Counterspells]),
            new(DamageAnyTarget, true, OracleNodeKind.Spell, [Template("{self} deals {amount} damage to any target .")], OracleLoweringKind.SpellDamageAnyTarget, [DirectDamage]),
            new(SpellDraw, true, OracleNodeKind.Spell, [Template("draw {card_count} .")], OracleLoweringKind.SpellDraw, [FixedCardDraw]),
            new(SpellDrawLoseLife, true, OracleNodeKind.Spell, [Template("you draw {card_count} and lose {amount} life .")], OracleLoweringKind.SpellDrawLoseLife, [FixedCardDraw]),
            new(YouAndTargetOpponentDraw, true, OracleNodeKind.Spell, [Template("you and target opponent each draw {card_count} .")], OracleLoweringKind.SpellYouAndOpponentDraw, [FixedCardDraw]),
            new(TargetPlayerDrawsX, true, OracleNodeKind.Spell, [Template("target player draws {amount} cards .")], OracleLoweringKind.SpellTargetPlayerDrawsX, [FixedCardDraw]),
            new(DestroyAllCreatures, true, OracleNodeKind.Spell, [Template("destroy all creatures .")], OracleLoweringKind.SpellDestroyAllCreatures, [Sweepers]),
            new(
                DestroyAllCreaturesGainLife,
                true,
                OracleNodeKind.Spell,
                [Template("destroy all creatures . You gain {amount} life for each creature destroyed this way .")],
                OracleLoweringKind.SpellDestroyAllCreaturesGainLife,
                [Sweepers]),
            new(
                DestroyUnenchantedCreatures,
                true,
                OracleNodeKind.Spell,
                [Template("destroy all creatures that aren't enchanted . They can't be regenerated .")],
                OracleLoweringKind.SpellDestroyUnenchantedCreatures,
                [Sweepers]),
            new(
                DamageEachCreatureByCount,
                true,
                OracleNodeKind.Spell,
                [Template("{self} deals X damage to each creature , where X is the number of creatures on the battlefield .")],
                OracleLoweringKind.SpellDamageEachCreatureByCount,
                [Sweepers]),
            new(
                SearchLandSubtype,
                true,
                OracleNodeKind.Spell,
                [
                    Template("search your library for {land_subtypes} card , put it onto the battlefield , then shuffle ."),
                    Template("search your library for {land_subtypes} card , put that card onto the battlefield , then shuffle ."),
                ],
                OracleLoweringKind.SpellSearchLandSubtype,
                [LibrarySearchToBattlefield]),
        ],
        [
            new(CreatureStats, false, OracleNodeKind.Characteristic, [], OracleLoweringKind.CreatureCharacteristics, [BasicCastingAndCosts]),
            new(BasicLandMana, false, OracleNodeKind.Characteristic, [Template("{T} : Add {mana_symbol} .")], OracleLoweringKind.BasicLandMana, [ManaAbilities]),
            new(PermanentCard, false, OracleNodeKind.Characteristic, [], OracleLoweringKind.PermanentCard, [BasicCastingAndCosts]),
            new(LandCard, false, OracleNodeKind.Characteristic, [], OracleLoweringKind.LandCard, [LandPlay]),
            new(LandTypeMana, false, OracleNodeKind.Characteristic, [], OracleLoweringKind.LandTypeMana, [ManaAbilities]),
            new(SpellCard, false, OracleNodeKind.Characteristic, [], OracleLoweringKind.SpellCard, [BasicCastingAndCosts]),
            new(LegendaryPermanent, false, OracleNodeKind.Characteristic, [], OracleLoweringKind.LegendaryPermanent, [LegendRule]),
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
            new(LegendaryDetail, null),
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

    /// <summary>One template per target: the verb, <c>target</c>, the target phrase, a period, and any second sentence.</summary>
    private static ImmutableArray<ImmutableArray<TemplateElement>> TargetTemplates(string verb, ImmutableArray<TargetPhrase> targets, string rest) =>
        [.. targets.Select(target => Template(verb + " target " + target.Phrase + " ." + rest))];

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
            : IsWord(element) ? OracleTokenClass.Word
            : null;
        return literalClass is { } known
            ? new TemplateElement(known, element, null)
            : throw new ArgumentException("Template element \"" + element + "\" is neither a slot nor a literal.", nameof(element));
    }

    /// <summary>Letters, with internal apostrophes or hyphens between letters, as the tokenizer reads a word.</summary>
    private static bool IsWord(string element) =>
        element.Length > 0 && char.IsLetter(element[0]) && char.IsLetter(element[^1]) &&
        element.All(static character => char.IsLetter(character) || character is '\'' or '-') &&
        !element.Contains("''", StringComparison.Ordinal) && !element.Contains("--", StringComparison.Ordinal);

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
        "{cost}" => OracleSlotKind.Cost,
        "{mana_output}" => OracleSlotKind.ManaOutput,
        "{land_subtypes}" => OracleSlotKind.LandSubtypes,
        "{amount}" => OracleSlotKind.Amount,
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
        OracleSlotKind.Cost => "cost",
        OracleSlotKind.ManaOutput => "mana_output",
        OracleSlotKind.LandSubtypes => "land_subtypes",
        OracleSlotKind.Amount => "amount",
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
        OracleLoweringKind.LegendaryPermanent => "legendary_permanent",
        OracleLoweringKind.ActivatedMana => "activated_mana",
        OracleLoweringKind.ActivatedManaLandCount => "activated_mana_land_count",
        OracleLoweringKind.ActivatedManaSelfDamage => "activated_mana_self_damage",
        OracleLoweringKind.ActivatedDraw => "activated_draw",
        OracleLoweringKind.ActivatedScry => "activated_scry",
        OracleLoweringKind.ActivatedSearchBasicLand => "activated_search_basic_land",
        OracleLoweringKind.ActivatedFetch => "activated_fetch",
        OracleLoweringKind.ActivatedUntapArtifact => "activated_untap_artifact",
        OracleLoweringKind.Cycling => "cycling",
        OracleLoweringKind.SelfEntersScry => "self_enters_scry",
        OracleLoweringKind.SelfEntersExileGraveyard => "self_enters_exile_graveyard",
        OracleLoweringKind.EntersTapped => "enters_tapped",
        OracleLoweringKind.EntersTappedUnlessControlSubtype => "enters_tapped_unless_control_subtype",
        OracleLoweringKind.EntersTappedUnlessBasicLands => "enters_tapped_unless_basic_lands",
        OracleLoweringKind.EntersTappedUnlessOtherLands => "enters_tapped_unless_other_lands",
        OracleLoweringKind.EntersTappedUnlessOpponentsLands => "enters_tapped_unless_opponents_lands",
        OracleLoweringKind.EntersPayLifeOrTapped => "enters_pay_life_or_tapped",
        OracleLoweringKind.EntersRevealOrTapped => "enters_reveal_or_tapped",
        OracleLoweringKind.NoMaximumHandSize => "no_maximum_hand_size_record",
        OracleLoweringKind.CostReduction => "cost_reduction",
        OracleLoweringKind.StaticUntapArtifacts => "static_untap_artifacts",
        OracleLoweringKind.LandTypeMana => "land_type_mana",
        OracleLoweringKind.SpellDestroyTarget => "spell_destroy_target",
        OracleLoweringKind.SpellExileTarget => "spell_exile_target",
        OracleLoweringKind.SpellDestroyTargetLoseLife => "spell_destroy_target_lose_life",
        OracleLoweringKind.SpellExileTargetLoseLife => "spell_exile_target_lose_life",
        OracleLoweringKind.SpellExileControllerGainsLife => "spell_exile_controller_gains_life",
        OracleLoweringKind.SpellCounterTarget => "spell_counter_target",
        OracleLoweringKind.SpellDamageAnyTarget => "spell_damage_any_target",
        OracleLoweringKind.SpellDraw => "spell_draw",
        OracleLoweringKind.SpellDrawLoseLife => "spell_draw_lose_life",
        OracleLoweringKind.SpellYouAndOpponentDraw => "spell_you_and_opponent_draw",
        OracleLoweringKind.SpellTargetPlayerDrawsX => "spell_target_player_draws_x",
        OracleLoweringKind.SpellDestroyAllCreatures => "spell_destroy_all_creatures",
        OracleLoweringKind.SpellDestroyAllCreaturesGainLife => "spell_destroy_all_creatures_gain_life",
        OracleLoweringKind.SpellDestroyUnenchantedCreatures => "spell_destroy_unenchanted_creatures",
        OracleLoweringKind.SpellDamageEachCreatureByCount => "spell_damage_each_creature_by_count",
        OracleLoweringKind.SpellSearchLandSubtype => "spell_search_land_subtype",
        OracleLoweringKind.SpellCard => "spell_card",
        _ => throw new ArgumentOutOfRangeException(nameof(value), value, null),
    };
}
