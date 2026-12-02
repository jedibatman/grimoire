using System.Collections.Immutable;
using Grimoire.GameRules.Snapshots;

namespace Grimoire.GameRules.Capabilities;

/// <summary>The capability and record builders the compiler and the bundle share (design Decision 12).</summary>
internal static class CapabilityBuilders
{
    /// <summary>
    /// Whether the snapshot is structurally sound: supported already, or unsupported only because
    /// no capability has been authored for it yet.
    /// </summary>
    public static bool StructurallyAuthored(CatalogCardSnapshot snapshot) =>
        snapshot.SupportStatus == SupportStatus.Supported ||
        OrEmpty(snapshot.UnsupportedReasons) is [CapabilityUnsupportedReasons.CapabilityNotAuthored];

    /// <summary>A supported capability carrying the snapshot's printed facts.</summary>
    public static CardCapability Supported(
        CatalogCardSnapshot snapshot,
        ImmutableArray<CapabilityAbility> abilities,
        ImmutableArray<CapabilityEffect> effects) => new()
        {
            OracleCardId = snapshot.OracleCardId,
            Name = snapshot.Name,
            SupportStatus = SupportStatus.Supported,
            TypeLine = snapshot.TypeLine,
            Supertypes = OrEmpty(snapshot.Supertypes),
            CardTypes = OrEmpty(snapshot.CardTypes),
            Subtypes = OrEmpty(snapshot.Subtypes),
            ManaCosts = OrEmpty(snapshot.ManaCosts),
            ColorIdentity = OrEmpty(snapshot.ColorIdentity),
            Abilities = OrEmpty(abilities),
            Effects = OrEmpty(effects),
        };

    /// <summary>An unsupported capability carrying the snapshot's printed facts and <paramref name="reasons"/>.</summary>
    public static CardCapability Unsupported(CatalogCardSnapshot snapshot, ImmutableArray<string> reasons) => new()
    {
        OracleCardId = snapshot.OracleCardId,
        Name = snapshot.Name,
        SupportStatus = SupportStatus.Unsupported,
        TypeLine = snapshot.TypeLine,
        Supertypes = OrEmpty(snapshot.Supertypes),
        CardTypes = OrEmpty(snapshot.CardTypes),
        Subtypes = OrEmpty(snapshot.Subtypes),
        ManaCosts = OrEmpty(snapshot.ManaCosts),
        ColorIdentity = OrEmpty(snapshot.ColorIdentity),
        UnsupportedReasons = reasons,
    };

    /// <summary>Distinct values in first-seen order.</summary>
    public static ImmutableArray<string> Distinct(IEnumerable<string> values) => [.. values.Distinct(StringComparer.Ordinal)];

    public static ImmutableArray<T> OrEmpty<T>(ImmutableArray<T> values) => values.IsDefault ? [] : values;

    /// <summary>A mana ability that taps for each of <paramref name="produces"/>.</summary>
    public static ManaAbility TapFor(params ImmutableArray<ManaProduction> produces) =>
        new(new ManaAbilityCost(true, null, null), produces, null, []);

    /// <summary>One mana of a fixed color, or of a choice kind with no listed choices.</summary>
    public static ManaProduction Mana(string color, long amount = 1) => new(color, amount, null, null);

    /// <summary>One mana of any of <paramref name="choices"/>.</summary>
    public static ManaProduction ChoiceOf(params ImmutableArray<string> choices) => new("choice", 1, choices, null);
}
