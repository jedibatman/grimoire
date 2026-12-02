using System.Collections.Immutable;
using Grimoire.GameRules.Capabilities;
using Grimoire.GameRules.Snapshots;

namespace Grimoire.GameRules.Compilation;

/// <summary>
/// The card-level checks: the layout gate, when each characteristic rule applies, the blocker
/// table, and the keyword-facts check.
/// </summary>
internal static class OracleCharacteristics
{
    /// <summary>The card types a rule or production models, besides a basic Land.</summary>
    private static ImmutableArray<string> ModeledCardTypes { get; } = ["Artifact", "Creature", "Enchantment", "Instant", "Sorcery"];

    private static ImmutableArray<string> PermanentCardTypes { get; } = ["Artifact", "Creature", "Enchantment"];

    private static ImmutableArray<string> LandCardTypes { get; } = ["Artifact", "Land"];

    private static ImmutableArray<string> NonlandPermanentCardTypes { get; } = ["Artifact", "Battle", "Creature", "Enchantment", "Planeswalker"];

    private static ImmutableArray<string> PermanentTypes { get; } = ["Artifact", "Battle", "Creature", "Enchantment", "Land", "Planeswalker"];

    /// <summary>Only a <c>normal</c> or absent layout with at most one face is compiled.</summary>
    public static bool CompilableLayout(CatalogCardFacts facts) =>
        facts.Layout is null or "normal" && (facts.CardFaces is not { IsDefaultOrEmpty: false } faces || faces.Length == 1);

    /// <summary><c>characteristic.creature-stats</c>: the card types include Creature and power and toughness are integers.</summary>
    public static bool CreatureStatsApply(CatalogCardSnapshot snapshot) => snapshot.IsCreature && IntegerStats(snapshot);

    /// <summary>
    /// <c>characteristic.permanent-card</c>: layout <c>normal</c> or absent, card types only
    /// Artifact, Creature, and Enchantment, a printed mana cost, and a single face.
    /// </summary>
    public static bool PermanentCardApplies(CatalogCardSnapshot snapshot) =>
        snapshot.Layout is null or "normal" &&
        !snapshot.CardTypes.IsEmpty && snapshot.CardTypes.All(type => PermanentCardTypes.Contains(type, StringComparer.Ordinal)) &&
        HasManaCost(snapshot) &&
        snapshot.FaceNames.Length <= 1 && snapshot.FaceOracleTexts.Length <= 1;

    /// <summary>Whether the card types are exactly Instant or exactly Sorcery, the cards spell productions are offered to.</summary>
    public static bool SpellTyped(CatalogCardSnapshot snapshot) => snapshot.CardTypes is ["Instant"] or ["Sorcery"];

    /// <summary>
    /// The card-level half of <c>characteristic.spell-card</c>: layout <c>normal</c> or absent, card
    /// types exactly Instant or exactly Sorcery, a printed mana cost, and a single face. The compiler
    /// also requires a line that a spell production read.
    /// </summary>
    public static bool SpellCardApplies(CatalogCardSnapshot snapshot) =>
        snapshot.Layout is null or "normal" &&
        SpellTyped(snapshot) &&
        HasManaCost(snapshot) &&
        snapshot.FaceNames.Length <= 1 && snapshot.FaceOracleTexts.Length <= 1;

    /// <summary>
    /// <c>characteristic.land-type-mana</c>: a land with no Basic supertype and one or more basic land
    /// types; each type grants the land a tap for its color, beside any mana line the land prints.
    /// </summary>
    public static bool LandTypeManaApplies(CatalogCardSnapshot snapshot) =>
        snapshot.CardTypes.Contains("Land", StringComparer.Ordinal) &&
        !snapshot.Supertypes.Contains("Basic", StringComparer.Ordinal) &&
        !LandTypeColors(snapshot).IsEmpty;

    /// <summary>The color each basic land type on the card's type line taps for, in type-line order.</summary>
    public static ImmutableArray<string> LandTypeColors(CatalogCardSnapshot snapshot) =>
    [
        .. snapshot.Subtypes
            .Where(static subtype => OracleGrammar.BasicLandColors.ContainsKey(subtype))
            .Select(static subtype => OracleGrammar.BasicLandColors[subtype])
            .Distinct(StringComparer.Ordinal),
    ];

    /// <summary>
    /// <c>characteristic.land-card</c>: layout <c>normal</c> or absent, no Basic supertype, card types
    /// Land with at most Artifact beside it, no mana cost, and a single face.
    /// </summary>
    public static bool LandCardApplies(CatalogCardSnapshot snapshot) =>
        snapshot.Layout is null or "normal" &&
        !snapshot.Supertypes.Contains("Basic", StringComparer.Ordinal) &&
        snapshot.CardTypes.Contains("Land", StringComparer.Ordinal) &&
        snapshot.CardTypes.All(type => LandCardTypes.Contains(type, StringComparer.Ordinal)) &&
        !HasManaCost(snapshot) &&
        snapshot.FaceNames.Length <= 1 && snapshot.FaceOracleTexts.Length <= 1;

    /// <summary>
    /// <c>characteristic.legendary-permanent</c>: the Legendary supertype, at least one permanent card
    /// type, and neither Instant nor Sorcery. It lowers to no records and claims no card shape.
    /// </summary>
    public static bool LegendaryPermanentApplies(CatalogCardSnapshot snapshot) =>
        snapshot.IsLegendary &&
        snapshot.CardTypes.Any(type => PermanentTypes.Contains(type, StringComparer.Ordinal)) &&
        !snapshot.CardTypes.Contains("Instant", StringComparer.Ordinal) &&
        !snapshot.CardTypes.Contains("Sorcery", StringComparer.Ordinal);

    /// <summary>
    /// The card-level half of <c>characteristic.basic-land-mana</c>: a basic land with known produced
    /// colors. The compiler checks the text half against the normalized lines.
    /// </summary>
    public static bool BasicLandMayApply(CatalogCardSnapshot snapshot) => snapshot.IsBasicLand && !snapshot.ProducedManaColors.IsEmpty;

    /// <summary>
    /// The blocker table's rows that apply to the card, in table order, then a <c>card_type:&lt;type&gt;</c>
    /// row with no capability for each other card type no rule or production models. The
    /// <c>card_type:Land</c> row applies to a land no applied rule claims, and the <c>card_shape</c>
    /// row to a card no shape rule claims. The <c>supertype:Legendary</c> row applies to a legendary
    /// card <c>characteristic.legendary-permanent</c> does not claim.
    /// </summary>
    public static ImmutableArray<CharacteristicBlocker> Blockers(
        CatalogCardSnapshot snapshot,
        ImmutableArray<CharacteristicBlocker> table,
        ImmutableArray<string> appliedRules,
        bool shaped)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var blockers = ImmutableArray.CreateBuilder<CharacteristicBlocker>();
        foreach (var row in table)
        {
            var applies = row.Detail switch
            {
                OracleGrammar.CardShapeDetail => !shaped,
                OracleGrammar.LegendaryDetail => snapshot.IsLegendary &&
                    !appliedRules.Contains(OracleGrammar.LegendaryPermanent, StringComparer.Ordinal),
                _ when row.Detail == OracleGrammar.CardTypePrefix + "Land" => snapshot.IsLand &&
                    !appliedRules.Contains(OracleGrammar.BasicLandMana, StringComparer.Ordinal) &&
                    !appliedRules.Contains(OracleGrammar.LandCard, StringComparer.Ordinal),
                _ => Applies(row.Detail, snapshot),
            };
            if (applies)
            {
                blockers.Add(row);
            }
        }

        foreach (var type in snapshot.CardTypes.Distinct(StringComparer.Ordinal))
        {
            var detail = OracleGrammar.CardTypePrefix + type;
            if (type != "Land" && !ModeledCardTypes.Contains(type, StringComparer.Ordinal) && !table.Any(row => row.Detail == detail))
            {
                blockers.Add(new CharacteristicBlocker(detail, null));
            }
        }

        return blockers.ToImmutable();
    }

    /// <summary>
    /// Whether the catalog keywords equal, ignoring case and order, the keywords the card's keyword
    /// nodes name together with the declared <c>keywordFacts</c> of every rule a node matched.
    /// </summary>
    public static bool KeywordFactsAgree(CatalogCardSnapshot snapshot, ImmutableArray<OracleNode> nodes, Grammar grammar)
    {
        ArgumentNullException.ThrowIfNull(grammar);
        var named = nodes
            .Where(static node => node.Kind == OracleNodeKind.Keyword)
            .SelectMany(static node => node.Slots.Where(static slot => slot.Slot is OracleSlotKind.Keyword or OracleSlotKind.KeywordList).SelectMany(static slot => slot.Values))
            .Concat(nodes.SelectMany(node => grammar.Rule(node.Rule)?.KeywordFacts ?? []));
        return Lowered(snapshot.Keywords).SequenceEqual(Lowered(named), StringComparer.Ordinal);

        static ImmutableArray<string> Lowered(IEnumerable<string> keywords) =>
            [.. keywords.Select(static keyword => keyword.ToLowerInvariant()).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];
    }

    private static bool Applies(string detail, CatalogCardSnapshot snapshot) => detail switch
    {
        OracleGrammar.ManaCostDetail => !snapshot.IsLand &&
            snapshot.CardTypes.Any(type => NonlandPermanentCardTypes.Contains(type, StringComparer.Ordinal)) &&
            !HasManaCost(snapshot),
        OracleGrammar.PowerToughnessDetail => snapshot.IsCreature && !IntegerStats(snapshot),
        _ when detail.StartsWith(OracleGrammar.CardTypePrefix, StringComparison.Ordinal) =>
            snapshot.CardTypes.Contains(detail[OracleGrammar.CardTypePrefix.Length..], StringComparer.Ordinal),
        _ when detail.StartsWith(OracleGrammar.SubtypePrefix, StringComparison.Ordinal) =>
            snapshot.Subtypes.Contains(detail[OracleGrammar.SubtypePrefix.Length..], StringComparer.Ordinal),
        _ => throw new ArgumentOutOfRangeException(nameof(detail), detail, null),
    };

    private static bool IntegerStats(CatalogCardSnapshot snapshot) =>
        CapabilitySchema.IsIntegerStat(snapshot.Power) && CapabilitySchema.IsIntegerStat(snapshot.Toughness);

    private static bool HasManaCost(CatalogCardSnapshot snapshot) => snapshot.ManaCosts.Any(static cost => !string.IsNullOrWhiteSpace(cost));
}
