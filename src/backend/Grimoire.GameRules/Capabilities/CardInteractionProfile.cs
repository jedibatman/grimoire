using System.Collections.Immutable;
using Grimoire.GameRules.Engine;

namespace Grimoire.GameRules.Capabilities;

/// <summary>How many signature entries of one category and subject a card's abilities and effects declare.</summary>
public sealed record InteractionCount(InteractionCategory Category, InteractionSubject Subject, long Count);

/// <summary>
/// Diagnostic data about one card's current executable capability: its interaction counts and the
/// union of the event types its abilities and effects can emit. It describes the executable
/// records only, never the card's Oracle text, and nothing stores or hashes it.
/// </summary>
public sealed record CardInteractionProfile
{
    internal CardInteractionProfile(
        string oracleCardId,
        SupportStatus supportStatus,
        ImmutableArray<InteractionCount> entries,
        ImmutableArray<string> emits)
    {
        OracleCardId = oracleCardId;
        SupportStatus = supportStatus;
        Entries = entries;
        Emits = emits;
    }

    public string OracleCardId { get; }

    public SupportStatus SupportStatus { get; }

    /// <summary>The counts, in ordinal order of canonical category name and then canonical subject name.</summary>
    public ImmutableArray<InteractionCount> Entries { get; }

    /// <summary>The distinct event types, in ordinal order.</summary>
    public ImmutableArray<string> Emits { get; }

    /// <summary>Equality by every field, with entries and emitted types compared in order.</summary>
    public bool Equals(CardInteractionProfile? other) =>
        ReferenceEquals(this, other) ||
        (other is not null &&
         string.Equals(OracleCardId, other.OracleCardId, StringComparison.Ordinal) &&
         SupportStatus == other.SupportStatus &&
         Entries.SequenceEqual(other.Entries) &&
         Emits.SequenceEqual(other.Emits, StringComparer.Ordinal));

    /// <summary>The entry count; equal profiles have equal counts.</summary>
    public override int GetHashCode() => Entries.Length;
}

/// <summary>Builds card interaction profiles from a capability bundle without changing it.</summary>
public static class InteractionProfiles
{
    /// <summary>
    /// One profile per card, in ordinal order of card identifier. An effect inside an ability is
    /// counted once, through the ability's signature.
    /// </summary>
    public static ImmutableArray<CardInteractionProfile> Build(CapabilityBundle bundle)
    {
        ArgumentNullException.ThrowIfNull(bundle);
        return [.. bundle.CardsByOracleId.Values.OrderBy(static card => card.OracleCardId, StringComparer.Ordinal).Select(Profile)];
    }

    /// <summary>The profile of one card.</summary>
    public static CardInteractionProfile Profile(CardCapability card)
    {
        ArgumentNullException.ThrowIfNull(card);
        if (card.SupportStatus != SupportStatus.Supported)
        {
            return new CardInteractionProfile(card.OracleCardId, card.SupportStatus, [], []);
        }

        var abilities = card.Abilities.IsDefault ? [] : card.Abilities;
        var effects = card.Effects.IsDefault ? [] : card.Effects;
        var signatures = abilities.Select(InteractionSignatures.Of).Concat(effects.Select(InteractionSignatures.Of)).ToArray();
        var entries = signatures.SelectMany(static signature => signature.Entries);
        if (IsRamp(card, abilities, effects))
        {
            entries = entries.Append(new InteractionEntry(InteractionCategory.Ramp, InteractionSubject.Controller));
        }

        ImmutableArray<InteractionCount> counts =
        [
            .. entries
                .GroupBy(static entry => entry)
                .Select(static group => new InteractionCount(group.Key.Category, group.Key.Subject, group.LongCount()))
                .OrderBy(static count => CanonicalNames.Of(count.Category), StringComparer.Ordinal)
                .ThenBy(static count => CanonicalNames.Of(count.Subject), StringComparer.Ordinal),
        ];
        ImmutableArray<string> emits =
        [
            .. signatures.SelectMany(static signature => signature.Emits).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal),
        ];
        return new CardInteractionProfile(card.OracleCardId, card.SupportStatus, counts, emits);
    }

    /// <summary>
    /// A supported nonland card with known card types that makes mana or searches a library for a
    /// land. A fetch land and a card with unknown types are not ramp.
    /// </summary>
    private static bool IsRamp(CardCapability card, ImmutableArray<CapabilityAbility> abilities, ImmutableArray<CapabilityEffect> effects)
    {
        var cardTypes = card.CardTypes.IsDefault ? [] : card.CardTypes;
        if (cardTypes.IsEmpty || cardTypes.Contains("Land", StringComparer.Ordinal))
        {
            return false;
        }

        return abilities.Any(static ability => ability is ManaAbility) ||
               effects.Any(static effect => effect is SearchLibraryToBattlefieldEffect) ||
               abilities.Any(static ability => AbilityEffects(ability).Any(static effect => effect is SearchLibraryToBattlefieldEffect));
    }

    private static ImmutableArray<CapabilityEffect> AbilityEffects(CapabilityAbility ability) => ability switch
    {
        ManaAbility mana => mana.Effects.IsDefault ? [] : mana.Effects,
        ActivatedAbility activated => activated.Effects.IsDefault ? [] : activated.Effects,
        TriggeredAbility triggered => [triggered.Effect],
        _ => [],
    };
}
