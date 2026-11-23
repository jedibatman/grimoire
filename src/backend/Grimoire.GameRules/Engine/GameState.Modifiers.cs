using System.Collections.Immutable;
using Grimoire.GameRules.Capabilities;

namespace Grimoire.GameRules.Engine;

/// <summary>
/// Continuous modifiers: static power, toughness, and keyword modifiers of battlefield attachments
/// apply to the creature each one is attached to. The stored objects keep their printed values;
/// these queries derive the current ones.
/// </summary>
public sealed partial record GameState
{
    private const string AttachedHost = "attached_host";
    private const string StaticDuration = "static";

    /// <summary>The keywords a keyword modifier may add.</summary>
    private static readonly ImmutableSortedSet<string> CombatKeywords =
        Canonical.SortedKeyed.SetFrom(["defender", "flying", "reach", "vigilance"]);

    /// <summary>The continuous modifiers that apply to <paramref name="card"/>, in battlefield order.</summary>
    internal ImmutableArray<CapabilityEffect> ModifiersOf(GameObject card)
    {
        if (!card.Characteristics.IsCreature)
        {
            return [];
        }

        return
        [
            .. BattlefieldObjects()
                .Where(source => source.Characteristics.IsAttachment &&
                                 string.Equals(source.AttachedToId, card.Id, StringComparison.Ordinal))
                .SelectMany(static source => source.Characteristics.Effects.Where(IsContinuousModifier)),
        ];
    }

    /// <summary>The printed power plus every applicable power modifier; a missing power counts as 0.</summary>
    internal long CurrentPower(GameObject card) => CurrentPower(card, ModifiersOf(card));

    internal long CurrentToughness(GameObject card) => CurrentToughness(card, ModifiersOf(card));

    /// <summary>Printed keywords plus granted ones, lowercased and without repeats.</summary>
    internal ImmutableArray<string> CurrentKeywords(GameObject card) => CurrentKeywords(card, ModifiersOf(card));

    internal bool HasKeyword(GameObject card, string keyword) => CurrentKeywords(card).Contains(keyword, StringComparer.Ordinal);

    /// <summary>
    /// A permanent as viewers see it. Power and toughness are the printed values adjusted by static
    /// modifiers; keywords always go through the same normalization, modified or not.
    /// </summary>
    internal PermanentView PermanentViewOf(GameObject card)
    {
        var modifiers = ModifiersOf(card);
        return new PermanentView
        {
            Card = card,
            Power = modifiers.IsEmpty ? card.Characteristics.Power : CurrentPower(card, modifiers),
            Toughness = modifiers.IsEmpty ? card.Characteristics.Toughness : CurrentToughness(card, modifiers),
            Keywords = CurrentKeywords(card, modifiers),
            IsModified = !modifiers.IsEmpty,
        };
    }

    private static long CurrentPower(GameObject card, ImmutableArray<CapabilityEffect> modifiers) =>
        (card.Characteristics.Power ?? 0) + modifiers.OfType<PowerToughnessModifierEffect>().Sum(static effect => effect.PowerDelta);

    private static long CurrentToughness(GameObject card, ImmutableArray<CapabilityEffect> modifiers) =>
        (card.Characteristics.Toughness ?? 0) + modifiers.OfType<PowerToughnessModifierEffect>().Sum(static effect => effect.ToughnessDelta);

    private static ImmutableArray<string> CurrentKeywords(GameObject card, ImmutableArray<CapabilityEffect> modifiers) =>
    [
        .. card.Characteristics.Keywords
            .Concat(modifiers.OfType<KeywordModifierEffect>().SelectMany(static effect => effect.AddKeywords))
            .Select(static keyword => keyword.ToLowerInvariant())
            .Distinct(StringComparer.Ordinal),
    ];

    private static bool IsContinuousModifier(CapabilityEffect effect) => effect switch
    {
        PowerToughnessModifierEffect modifier =>
            IsStaticHostModifier(modifier.AppliesTo, modifier.Duration) &&
            (modifier.PowerDelta != 0 || modifier.ToughnessDelta != 0),
        KeywordModifierEffect modifier =>
            IsStaticHostModifier(modifier.AppliesTo, modifier.Duration) &&
            !modifier.AddKeywords.IsDefaultOrEmpty &&
            modifier.AddKeywords.Distinct(StringComparer.Ordinal).Count() == modifier.AddKeywords.Length &&
            modifier.AddKeywords.All(CombatKeywords.Contains),
        _ => false,
    };

    private static bool IsStaticHostModifier(string appliesTo, string duration) =>
        string.Equals(appliesTo, AttachedHost, StringComparison.Ordinal) &&
        string.Equals(duration, StaticDuration, StringComparison.Ordinal);
}
