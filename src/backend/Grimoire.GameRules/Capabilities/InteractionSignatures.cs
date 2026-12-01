using System.Collections.Immutable;
using Grimoire.GameRules.Engine;

namespace Grimoire.GameRules.Capabilities;

/// <summary>What an executable ability or effect does to a game, in the terms a deck builder uses.</summary>
public enum InteractionCategory
{
    ManaProduction,
    LandSearch,
    Ramp,
    CostReduction,
    CardAdvantage,
    CardSelection,
    Removal,
    Disruption,
    GraveyardHate,
    Protection,
    StatModification,
    KeywordGrant,
    Evasion,
    Blocking,
    LifeGain,
    LifeLoss,
    Untap,
}

/// <summary>What an interaction acts on.</summary>
public enum InteractionSubject
{
    /// <summary>The source object itself.</summary>
    Self,

    /// <summary>The source's controller, or that player's objects.</summary>
    Controller,

    /// <summary>The object the source is attached to.</summary>
    AttachedObject,

    /// <summary>A chosen target or player.</summary>
    Chosen,

    /// <summary>Everything in a scope.</summary>
    All,
}

/// <summary>One interaction: a category paired with the subject it acts on.</summary>
public sealed record InteractionEntry(InteractionCategory Category, InteractionSubject Subject);

/// <summary>
/// The interactions an ability or effect declares, and the event types it can itself emit when
/// applied. <see cref="Emits"/> is fixed per kind, ordinal-sorted, and leaves out the four
/// bookkeeping types and anything a later state-based check produces.
/// </summary>
public sealed record InteractionSignature
{
    internal InteractionSignature(ImmutableArray<InteractionEntry> entries, ImmutableArray<string> emits)
    {
        Entries = entries;
        Emits = emits;
    }

    /// <summary>The distinct entries, in declaration order.</summary>
    public ImmutableArray<InteractionEntry> Entries { get; }

    /// <summary>The distinct event types the kind can emit, in ordinal order.</summary>
    public ImmutableArray<string> Emits { get; }

    /// <summary>Equality by entries and emitted types, in order.</summary>
    public bool Equals(InteractionSignature? other) =>
        ReferenceEquals(this, other) ||
        (other is not null && Entries.SequenceEqual(other.Entries) && Emits.SequenceEqual(other.Emits, StringComparer.Ordinal));

    /// <summary>The entry count; equal signatures have equal counts.</summary>
    public override int GetHashCode() => Entries.Length;
}

/// <summary>
/// The declared interaction signature of every executable ability and effect kind. The two
/// <c>Of</c> functions are exhaustive over the sealed hierarchies and read only their argument.
/// </summary>
public static class InteractionSignatures
{
    /// <summary>
    /// The event types every application may also produce and no signature lists: the summary and
    /// deferral of an effect, a mana ability's effect summary, and a trigger going on the stack.
    /// </summary>
    public static ImmutableArray<string> BookkeepingTypes { get; } =
    [
        GameEventTypes.CapabilityEffectApplied,
        GameEventTypes.CapabilityEffectDeferred,
        GameEventTypes.ManaAbilityEffectApplied,
        GameEventTypes.TriggeredAbilityPutOnStack,
    ];

    private static readonly InteractionSignature None = new([], []);

    /// <summary>The signature of an effect kind; entries may depend on the record's fields.</summary>
    public static InteractionSignature Of(CapabilityEffect effect)
    {
        ArgumentNullException.ThrowIfNull(effect);
        return effect switch
        {
            CreatureCharacteristicsEffect
                or EntersTappedEffect
                or EntersTappedUnlessControllerControlsLandSubtypeEffect
                or EntersTappedUnlessControllerControlsBasicLandsEffect
                or EntersTappedUnlessControllerControlsOtherLandsEffect
                or EntersTappedUnlessOpponentsControlLandsEffect
                or NoMaximumHandSizeEffect
                or AttachmentEffect => None,
            EntersTappedUnlessPaysLifeEffect => Signature([], GameEventTypes.LifePaid),
            EntersTappedUnlessRevealsLandSubtypeEffect => Signature([], GameEventTypes.CardRevealed),
            IndestructibleEffect => Signature([Entry(InteractionCategory.Protection, InteractionSubject.Self)]),
            CostReductionEffect => Signature([Entry(InteractionCategory.CostReduction, InteractionSubject.Controller)]),
            SearchLibraryToBattlefieldEffect => Signature(
                [Entry(InteractionCategory.LandSearch, InteractionSubject.Controller)],
                GameEventTypes.ObjectZoneChanged),
            StaticUntapEffect => Signature(
                [Entry(InteractionCategory.Untap, InteractionSubject.Controller)],
                GameEventTypes.PermanentsUntapped),
            PowerToughnessModifierEffect => Signature([Entry(InteractionCategory.StatModification, InteractionSubject.AttachedObject)]),
            KeywordModifierEffect => Signature([Entry(InteractionCategory.KeywordGrant, InteractionSubject.AttachedObject)]),
            DrawCardsEffect draw => Signature(
                [Entry(InteractionCategory.CardAdvantage, draw.Recipient == "controller" ? InteractionSubject.Controller : InteractionSubject.Chosen)],
                GameEventTypes.CardDrawn,
                GameEventTypes.DrawEffectFailed),
            ScryEffect => Signature([Entry(InteractionCategory.CardSelection, InteractionSubject.Controller)]),
            ExileGraveyardEffect => Signature(
                [Entry(InteractionCategory.GraveyardHate, InteractionSubject.Chosen)],
                GameEventTypes.ObjectZoneChanged),
            LoseLifeEffect => Signature([Entry(InteractionCategory.LifeLoss, InteractionSubject.Controller)], GameEventTypes.LifeLost),
            DamageEffect { Target: not null } => Signature(
                [Entry(InteractionCategory.Removal, InteractionSubject.Chosen), Entry(InteractionCategory.LifeLoss, InteractionSubject.Chosen)],
                GameEventTypes.DamageDealt,
                GameEventTypes.LifeLost),
            DamageEffect => Signature(
                [Entry(InteractionCategory.LifeLoss, InteractionSubject.Controller)],
                GameEventTypes.DamageDealt,
                GameEventTypes.LifeLost),
            UntapEffect => Signature([Entry(InteractionCategory.Untap, InteractionSubject.Chosen)]),
            DynamicDamageEffect => Signature([Entry(InteractionCategory.Removal, InteractionSubject.All)], GameEventTypes.DamageDealt),
            DestroyEffect => Signature([Entry(InteractionCategory.Removal, InteractionSubject.Chosen)], GameEventTypes.ObjectZoneChanged),
            ExileEffect exile => Signature(
                exile.TargetControllerGainsLife is null
                    ? [Entry(InteractionCategory.Removal, InteractionSubject.Chosen)]
                    : [Entry(InteractionCategory.Removal, InteractionSubject.Chosen), Entry(InteractionCategory.LifeGain, InteractionSubject.Chosen)],
                GameEventTypes.ObjectZoneChanged,
                GameEventTypes.LifeGained),
            DestroyAllCreaturesEffect sweep => Signature(
                sweep.ControllerLifeGainPerDestroyed is null
                    ? [Entry(InteractionCategory.Removal, InteractionSubject.All)]
                    : [Entry(InteractionCategory.Removal, InteractionSubject.All), Entry(InteractionCategory.LifeGain, InteractionSubject.Controller)],
                GameEventTypes.ObjectZoneChanged,
                GameEventTypes.LifeGained),
            CounterSpellEffect => Signature([Entry(InteractionCategory.Disruption, InteractionSubject.Chosen)], GameEventTypes.ObjectZoneChanged),
            _ => throw new ArgumentException("The effect kind has no declared signature.", nameof(effect)),
        };
    }

    /// <summary>
    /// The signature of an ability kind: the union of its effects' signatures, plus a mana
    /// ability's own production entry and activation event, or a keyword's own entry.
    /// </summary>
    public static InteractionSignature Of(CapabilityAbility ability)
    {
        ArgumentNullException.ThrowIfNull(ability);
        return ability switch
        {
            ManaAbility mana => Union(
                Signature([Entry(InteractionCategory.ManaProduction, InteractionSubject.Controller)], GameEventTypes.ManaAbilityActivated),
                mana.Effects),
            ActivatedAbility activated => Union(None, activated.Effects),
            TriggeredAbility triggered => Of(triggered.Effect),
            KeywordAbility { Keyword: "flying" } => Signature([Entry(InteractionCategory.Evasion, InteractionSubject.Self)]),
            KeywordAbility { Keyword: "defender" or "reach" or "vigilance" } => Signature([Entry(InteractionCategory.Blocking, InteractionSubject.Self)]),
            KeywordAbility => None,
            _ => throw new ArgumentException("The ability kind has no declared signature.", nameof(ability)),
        };
    }

    private static InteractionEntry Entry(InteractionCategory category, InteractionSubject subject) => new(category, subject);

    private static InteractionSignature Signature(ImmutableArray<InteractionEntry> entries, params ImmutableArray<string> emits) =>
        new([.. entries.Distinct()], [.. emits.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)]);

    private static InteractionSignature Union(InteractionSignature own, ImmutableArray<CapabilityEffect> effects)
    {
        var signatures = (effects.IsDefault ? [] : effects).Select(Of).Prepend(own).ToArray();
        return Signature([.. signatures.SelectMany(static signature => signature.Entries)], [.. signatures.SelectMany(static signature => signature.Emits)]);
    }
}
