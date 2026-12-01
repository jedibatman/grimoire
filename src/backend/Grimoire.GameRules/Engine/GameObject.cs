using System.Collections.Immutable;
using Grimoire.GameRules.Canonical;
using Grimoire.GameRules.Capabilities;

namespace Grimoire.GameRules.Engine;

/// <summary>
/// A card in a game. Its identifier is its deck position (<c>p1:library:12</c>) and survives zone
/// moves; its card identity and characteristics travel with it.
/// </summary>
public sealed record GameObject : ICanonicalRecord
{
    internal GameObject()
    {
    }

    public string Id { get; internal init; } = string.Empty;

    public string CardId { get; internal init; } = string.Empty;

    public string OwnerId { get; internal init; } = string.Empty;

    public string ControllerId { get; internal init; } = string.Empty;

    public string? Name { get; internal init; }

    public Zone Zone { get; internal init; }

    public string? CommanderDesignationId { get; internal init; }

    public string? AttachedToId { get; internal init; }

    public bool Tapped { get; internal init; }

    public bool SummoningSick { get; internal init; }

    public long Damage { get; internal init; }

    /// <summary>The cause of the most recent damage marked on the object; cleared with the damage or when it changes zones.</summary>
    public EventCause? DamageCause { get; internal init; }

    public ObjectCharacteristics Characteristics { get; internal init; } = new();

    void ICanonicalRecord.WriteCanonical(CanonicalWriter writer) => writer.BeginObject()
        .Field("id", Id)
        .Field("cardId", CardId)
        .Field("ownerId", OwnerId)
        .Field("controllerId", ControllerId)
        .Field("name", Name)
        .Field("zone", CanonicalNames.Of(Zone))
        .Field("commanderDesignationId", CommanderDesignationId)
        .Field("attachedToId", AttachedToId)
        .Field("tapped", Tapped)
        .Field("summoningSick", SummoningSick)
        .Field("damage", Damage)
        .Field("damageCause", DamageCause)
        .Field("characteristics", Characteristics)
        .EndObject();
}

/// <summary>
/// What the engine knows about an object's card: seat-supplied facts merged with its capability
/// record. Flags default to false and optional values to null.
/// </summary>
public sealed record ObjectCharacteristics : ICanonicalRecord
{
    internal ObjectCharacteristics()
    {
    }

    public SupportStatus? CapabilitySupportStatus { get; internal init; }

    /// <summary>
    /// The source capability. The type, keyword, ability, and effect members below can differ from it:
    /// values a seat card supplies take precedence, and an object may have them without a capability.
    /// </summary>
    public CardCapability? Capability { get; internal init; }

    public ImmutableArray<string> UnsupportedReasons { get; internal init; } = [];

    public string? TypeLine { get; internal init; }

    public ImmutableArray<string> Supertypes { get; internal init; } = [];

    public ImmutableArray<string> CardTypes { get; internal init; } = [];

    public ImmutableArray<string> Subtypes { get; internal init; } = [];

    public ImmutableArray<string> ColorIdentity { get; internal init; } = [];

    public ImmutableArray<string> Keywords { get; internal init; } = [];

    public ImmutableArray<CapabilityAbility> Abilities { get; internal init; } = [];

    public ImmutableArray<CapabilityEffect> Effects { get; internal init; } = [];

    public bool IsCastable { get; internal init; }

    /// <summary><c>instant</c> or <c>sorcery</c>.</summary>
    public string? SpellTiming { get; internal init; }

    public string? ManaCost { get; internal init; }

    public bool IsLand { get; internal init; }

    public bool IsBasicLand { get; internal init; }

    public bool IsCreature { get; internal init; }

    public long? Power { get; internal init; }

    public long? Toughness { get; internal init; }

    public bool IsAttachment { get; internal init; }

    /// <summary>The kind of permanent the attachment attaches to, such as <c>creature</c>.</summary>
    public string? AttachmentHost { get; internal init; }

    /// <summary>Where the attachment goes when its host leaves: <c>graveyard</c> or null for the battlefield.</summary>
    public string? AttachmentCleanup { get; internal init; }

    public bool EntersTapped { get; internal init; }

    /// <summary>The entry conditions: the permanent enters tapped unless every one of them holds.</summary>
    public ImmutableArray<CapabilityEffect> EntersTappedUnless { get; internal init; } = [];

    public bool IsIndestructible { get; internal init; }

    public bool HasNoMaximumHandSize { get; internal init; }

    void ICanonicalRecord.WriteCanonical(CanonicalWriter writer) => writer.BeginObject()
        .Field("capabilitySupportStatus", CanonicalNames.Of(CapabilitySupportStatus))
        .Field("capability", Capability)
        .Field("unsupportedReasons", UnsupportedReasons)
        .Field("typeLine", TypeLine)
        .Field("supertypes", Supertypes)
        .Field("cardTypes", CardTypes)
        .Field("subtypes", Subtypes)
        .Field("colorIdentity", ColorIdentity)
        .Field("keywords", Keywords)
        .FieldRecords("abilities", Abilities)
        .FieldRecords("effects", Effects)
        .Field("isCastable", IsCastable)
        .Field("spellTiming", SpellTiming)
        .Field("manaCost", ManaCost)
        .Field("isLand", IsLand)
        .Field("isBasicLand", IsBasicLand)
        .Field("isCreature", IsCreature)
        .Field("power", Power)
        .Field("toughness", Toughness)
        .Field("isAttachment", IsAttachment)
        .Field("attachmentHost", AttachmentHost)
        .Field("attachmentCleanup", AttachmentCleanup)
        .Field("entersTapped", EntersTapped)
        .FieldRecords("entersTappedUnless", EntersTappedUnless)
        .Field("isIndestructible", IsIndestructible)
        .Field("hasNoMaximumHandSize", HasNoMaximumHandSize)
        .EndObject();
}
