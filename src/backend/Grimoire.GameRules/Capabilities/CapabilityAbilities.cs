using System.Collections.Immutable;
using Grimoire.GameRules.Canonical;
using Grimoire.GameRules.Engine;

namespace Grimoire.GameRules.Capabilities;

/// <summary>
/// An executable ability of a card capability. The hierarchy is closed: each kind the schema
/// accepts is one sealed record, so an unknown kind or an extra field cannot be constructed.
/// </summary>
public abstract record CapabilityAbility : ICanonicalRecord
{
    private protected CapabilityAbility()
    {
    }

    void ICanonicalRecord.WriteCanonical(CanonicalWriter writer) => Write(writer);

    internal abstract void Write(CanonicalWriter writer);
}

/// <summary>A mana ability: pay <see cref="Cost"/>, add <see cref="Produces"/>, then apply <see cref="Effects"/>.</summary>
public sealed record ManaAbility(
    ManaAbilityCost Cost,
    ImmutableArray<ManaProduction> Produces,
    LandCountCondition? Condition,
    ImmutableArray<CapabilityEffect> Effects) : CapabilityAbility
{
    internal override void Write(CanonicalWriter writer) => writer.BeginObject()
        .Field("type", "mana_ability")
        .Field("cost", Cost)
        .FieldRecords("produces", Produces)
        .Field("condition", Condition)
        .FieldRecords("effects", Effects)
        .EndObject();
}

/// <summary>An activated ability, activated from <see cref="Zone"/>.</summary>
public sealed record ActivatedAbility(
    ActivationCost Cost,
    ImmutableArray<CapabilityEffect> Effects,
    Zone Zone) : CapabilityAbility
{
    internal override void Write(CanonicalWriter writer) => writer.BeginObject()
        .Field("type", "activated_ability")
        .Field("cost", Cost)
        .FieldRecords("effects", Effects)
        .Field("zone", CanonicalNames.Of(Zone))
        .EndObject();
}

/// <summary>A keyword ability such as <c>flying</c>; the semantic schema limits the keywords.</summary>
public sealed record KeywordAbility(string Keyword) : CapabilityAbility
{
    internal override void Write(CanonicalWriter writer) => writer.BeginObject()
        .Field("type", "keyword_ability")
        .Field("keyword", Keyword)
        .EndObject();
}

/// <summary>A triggered ability: when <see cref="Event"/> happens to <see cref="Source"/>, apply <see cref="Effect"/>.</summary>
public sealed record TriggeredAbility(string Event, string Source, CapabilityEffect Effect) : CapabilityAbility
{
    internal override void Write(CanonicalWriter writer) => writer.BeginObject()
        .Field("type", "triggered_ability")
        .Field("event", Event)
        .Field("source", Source)
        .Field("effect", Effect)
        .EndObject();
}

/// <summary>The cost of a mana ability.</summary>
public sealed record ManaAbilityCost(bool Tap, Cost? Mana, long? Life) : ICanonicalRecord
{
    void ICanonicalRecord.WriteCanonical(CanonicalWriter writer) => writer.BeginObject()
        .Field("tap", Tap)
        .Field("mana", Mana)
        .Field("life", Life)
        .EndObject();
}

/// <summary>
/// The cost of an activated ability. <see cref="LifeFromCommanderColorIdentity"/> pays life equal
/// to the number of colors in the controller's commander color identity.
/// </summary>
public sealed record ActivationCost(
    bool Tap,
    bool SacrificeSelf,
    bool DiscardSelf,
    Cost? Mana,
    long? Life,
    bool LifeFromCommanderColorIdentity) : ICanonicalRecord
{
    void ICanonicalRecord.WriteCanonical(CanonicalWriter writer) => writer.BeginObject()
        .Field("tap", Tap)
        .Field("sacrificeSelf", SacrificeSelf)
        .Field("discardSelf", DiscardSelf)
        .Field("mana", Mana)
        .Field("life", Life)
        .Field("lifeFromCommanderColorIdentity", LifeFromCommanderColorIdentity)
        .EndObject();
}

/// <summary>
/// Mana a mana ability adds. <see cref="Color"/> is a color code (<c>W</c>, <c>U</c>, <c>B</c>,
/// <c>R</c>, <c>G</c>, <c>C</c>) or a choice kind (<c>choice</c>, <c>commander_identity_choice</c>,
/// <c>opponent_land_choice</c>); <see cref="Choices"/> lists the colors of a <c>choice</c>.
/// </summary>
public sealed record ManaProduction(
    string Color,
    long Amount,
    ImmutableArray<string>? Choices,
    ManaRestriction? Restriction) : ICanonicalRecord
{
    void ICanonicalRecord.WriteCanonical(CanonicalWriter writer) => writer.BeginObject()
        .Field("color", Color)
        .Field("amount", Amount)
        .Field("choices", Choices)
        .Field("restriction", Restriction)
        .EndObject();
}

/// <summary>A limit on what mana may pay for, such as <c>cast_card_type</c> with its card types.</summary>
public sealed record ManaRestriction(string Type, ImmutableArray<string> CardTypes) : ICanonicalRecord
{
    void ICanonicalRecord.WriteCanonical(CanonicalWriter writer) => writer.BeginObject()
        .Field("type", Type)
        .Field("cardTypes", CardTypes)
        .EndObject();
}

/// <summary>A condition met when the controller controls at least <see cref="MinLands"/> lands.</summary>
public sealed record LandCountCondition(long MinLands) : ICanonicalRecord
{
    void ICanonicalRecord.WriteCanonical(CanonicalWriter writer) => writer.BeginObject()
        .Field("type", "controller_controls_lands")
        .Field("minLands", MinLands)
        .EndObject();
}

/// <summary>Which library cards a search may find: <c>basic_land</c>, or <c>land_subtype</c> with subtypes.</summary>
public sealed record SearchSelector(string Type, ImmutableArray<string> LandSubtypes) : ICanonicalRecord
{
    void ICanonicalRecord.WriteCanonical(CanonicalWriter writer) => writer.BeginObject()
        .Field("type", Type)
        .Field("landSubtypes", LandSubtypes)
        .EndObject();
}
