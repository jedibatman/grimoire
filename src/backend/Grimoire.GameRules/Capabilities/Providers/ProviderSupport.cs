using System.Collections.Immutable;
using Grimoire.GameRules.Canonical;
using Grimoire.GameRules.Snapshots;

namespace Grimoire.GameRules.Capabilities.Providers;

/// <summary>Authors a capability for the snapshots a provider owns, and nothing for the rest.</summary>
internal interface ICapabilityProvider
{
    /// <summary>The authored capability, or null when the snapshot is outside this provider's scope.</summary>
    CardCapability? ForSnapshot(CatalogCardSnapshot snapshot);
}

/// <summary>
/// The printed shape an exact-card provider requires before it claims a snapshot. A null type line,
/// power, or toughness is not checked; every other member must match exactly.
/// </summary>
internal sealed record CardShape
{
    public required string OracleText { get; init; }

    public string? TypeLine { get; init; }

    public bool AllowMissingLayout { get; init; }

    public ImmutableArray<string> Supertypes { get; init; } = [];

    public ImmutableArray<string> CardTypes { get; init; } = [];

    public ImmutableArray<string> Subtypes { get; init; } = [];

    public ImmutableArray<string> Keywords { get; init; } = [];

    public ImmutableArray<string> ManaCosts { get; init; } = [];

    public string? Power { get; init; }

    public string? Toughness { get; init; }
}

/// <summary>One exact card: the shape it must have (null checks the name only) and what it does.</summary>
internal sealed record ExactCard(CardShape? Shape, ImmutableArray<CapabilityAbility> Abilities, ImmutableArray<CapabilityEffect> Effects);

/// <summary>A provider that claims cards by exact name and exact printed shape.</summary>
internal abstract class ExactCardProvider : ICapabilityProvider
{
    /// <summary>The cards this provider owns, keyed by exact name.</summary>
    protected abstract ImmutableSortedDictionary<string, ExactCard> Cards { get; }

    public CardCapability? ForSnapshot(CatalogCardSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (!ProviderSupport.StructurallyAuthored(snapshot) || !Cards.TryGetValue(snapshot.Name, out var card))
        {
            return null;
        }

        return card.Shape is null || ProviderSupport.Matches(snapshot, card.Shape)
            ? ProviderSupport.Supported(snapshot, card.Abilities, card.Effects)
            : null;
    }
}

/// <summary>The checks and builders every provider shares.</summary>
internal static class ProviderSupport
{
    public const string NotAuthored = CapabilityUnsupportedReasons.CapabilityNotAuthored;

    /// <summary>
    /// Whether the snapshot is structurally sound: supported already, or unsupported only because
    /// no capability has been authored for it yet.
    /// </summary>
    public static bool StructurallyAuthored(CatalogCardSnapshot snapshot) =>
        snapshot.SupportStatus == SupportStatus.Supported ||
        OrEmpty(snapshot.UnsupportedReasons) is [NotAuthored];

    /// <summary>Whether the snapshot is a single normal face whose printed shape is exactly <paramref name="shape"/>.</summary>
    public static bool Matches(CatalogCardSnapshot snapshot, CardShape shape) =>
        (snapshot.Layout == "normal" || (shape.AllowMissingLayout && snapshot.Layout is null)) &&
        (shape.TypeLine is null || snapshot.TypeLine == shape.TypeLine) &&
        SameStrings(snapshot.Supertypes, shape.Supertypes) &&
        SameStrings(snapshot.CardTypes, shape.CardTypes) &&
        SameStrings(snapshot.Subtypes, shape.Subtypes) &&
        SameStrings(snapshot.Keywords, shape.Keywords) &&
        SameStrings(snapshot.ManaCosts, shape.ManaCosts) &&
        (shape.Power is null || snapshot.Power == shape.Power) &&
        (shape.Toughness is null || snapshot.Toughness == shape.Toughness) &&
        snapshot.OracleText == shape.OracleText &&
        SingleFaceTextCovered(snapshot, shape.OracleText);

    /// <summary>Whether the card has at most one face and every face's text is blank or the whole text.</summary>
    public static bool SingleFaceTextCovered(CatalogCardSnapshot snapshot, string oracleText) =>
        OrEmpty(snapshot.FaceNames).Length <= 1 &&
        OrEmpty(snapshot.FaceOracleTexts).All(text => string.IsNullOrWhiteSpace(text) || text == oracleText);

    public static bool SameStrings(ImmutableArray<string> left, ImmutableArray<string> right) =>
        OrEmpty(left).SequenceEqual(OrEmpty(right), StringComparer.Ordinal);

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

    /// <summary>An exact-card table keyed by name.</summary>
    public static ImmutableSortedDictionary<string, ExactCard> TableOf(ImmutableArray<KeyValuePair<string, ExactCard>> cards) =>
        SortedKeyed.From(cards);

    /// <summary>One exact card and what it does.</summary>
    public static ExactCard Card(
        CardShape? shape,
        ImmutableArray<CapabilityAbility> abilities = default,
        ImmutableArray<CapabilityEffect> effects = default) => new(shape, OrEmpty(abilities), OrEmpty(effects));

    /// <summary>The shape of a single-type, single-cost card with no supertypes, subtypes, or keywords.</summary>
    public static CardShape Plain(string cardType, string? manaCost, string oracleText) => new()
    {
        TypeLine = cardType,
        CardTypes = [cardType],
        ManaCosts = manaCost is null ? [] : [manaCost],
        OracleText = oracleText,
    };

    /// <summary>A mana ability that taps for each of <paramref name="produces"/>.</summary>
    public static ManaAbility TapFor(params ImmutableArray<ManaProduction> produces) =>
        new(new ManaAbilityCost(true, null, null), produces, null, []);

    /// <summary>One mana of a fixed color, or of a choice kind with no listed choices.</summary>
    public static ManaProduction Mana(string color, long amount = 1) => new(color, amount, null, null);

    /// <summary>One mana of any of <paramref name="choices"/>.</summary>
    public static ManaProduction ChoiceOf(params ImmutableArray<string> choices) => new("choice", 1, choices, null);
}
