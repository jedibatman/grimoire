using System.Collections.Immutable;
using Grimoire.GameRules.Capabilities;
using Grimoire.GameRules.Snapshots;

namespace Grimoire.GameRules.Compilation;

/// <summary>
/// The card-level checks of design Decision 6: the layout gate, when each characteristic rule
/// applies, the blocker table, and the keyword-facts check.
/// </summary>
internal static class OracleCharacteristics
{
    /// <summary>The card types a rule or production models, besides a basic Land.</summary>
    private static ImmutableArray<string> ModeledCardTypes { get; } = ["Artifact", "Creature", "Enchantment", "Instant", "Sorcery"];

    private static ImmutableArray<string> PermanentCardTypes { get; } = ["Artifact", "Creature", "Enchantment"];

    private static ImmutableArray<string> NonlandPermanentCardTypes { get; } = ["Artifact", "Battle", "Creature", "Enchantment", "Planeswalker"];

    /// <summary>Only <c>normal</c>, or an absent layout with a single face, is compiled.</summary>
    public static bool CompilableLayout(CatalogCardFacts facts) =>
        facts.Layout == "normal" || (facts.Layout is null && (facts.CardFaces is not { IsDefaultOrEmpty: false } faces || faces.Length == 1));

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

    /// <summary>
    /// The card-level half of <c>characteristic.basic-land-mana</c>: a basic land with known produced
    /// colors. The compiler checks the text half against the normalized lines.
    /// </summary>
    public static bool BasicLandMayApply(CatalogCardSnapshot snapshot) => snapshot.IsBasicLand && !snapshot.ProducedManaColors.IsEmpty;

    /// <summary>
    /// The blocker table's rows that apply to the card, in table order, then a <c>card_type:&lt;type&gt;</c>
    /// row with no capability for each other card type no rule or production models.
    /// </summary>
    public static ImmutableArray<CharacteristicBlocker> Blockers(CatalogCardSnapshot snapshot, ImmutableArray<CharacteristicBlocker> table)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var blockers = ImmutableArray.CreateBuilder<CharacteristicBlocker>();
        foreach (var row in table)
        {
            if (Applies(row.Detail, snapshot))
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
    /// Whether the catalog keywords equal the keywords the card's keyword nodes name, ignoring case
    /// and order, with the enchant node counted as <c>Enchant</c>.
    /// </summary>
    public static bool KeywordFactsAgree(CatalogCardSnapshot snapshot, ImmutableArray<OracleNode> nodes)
    {
        var named = nodes
            .Where(static node => node.Kind == OracleNodeKind.Keyword)
            .SelectMany(static node => node.Rule == OracleGrammar.EnchantCreature ? ImmutableArray.Create("enchant") : [.. node.Slots.SelectMany(static slot => slot.Values)]);
        return Lowered(snapshot.Keywords).SequenceEqual(Lowered(named), StringComparer.Ordinal);

        static ImmutableArray<string> Lowered(IEnumerable<string> keywords) =>
            [.. keywords.Select(static keyword => keyword.ToLowerInvariant()).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];
    }

    private static bool Applies(string detail, CatalogCardSnapshot snapshot) => detail switch
    {
        OracleGrammar.LegendaryDetail => snapshot.IsLegendary && !snapshot.Subtypes.Contains("Aura", StringComparer.Ordinal),
        OracleGrammar.ManaCostDetail => !snapshot.IsLand &&
            snapshot.CardTypes.Any(type => NonlandPermanentCardTypes.Contains(type, StringComparer.Ordinal)) &&
            !HasManaCost(snapshot),
        OracleGrammar.PowerToughnessDetail => snapshot.IsCreature && !IntegerStats(snapshot),
        _ when detail == OracleGrammar.CardTypePrefix + "Land" => snapshot.IsLand && !snapshot.IsBasicLand,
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
