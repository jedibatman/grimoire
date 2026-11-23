using System.Collections.Immutable;
using Grimoire.GameRules.Canonical;
using Grimoire.GameRules.Capabilities;

namespace Grimoire.GameRules.Engine;

/// <summary>A spell or ability on the stack.</summary>
public sealed record StackItem : ICanonicalRecord
{
    internal StackItem()
    {
    }

    public string Id { get; internal init; } = string.Empty;

    public StackItemType Type { get; internal init; }

    public string ControllerId { get; internal init; } = string.Empty;

    public string? OwnerId { get; internal init; }

    /// <summary>The spell's object, or the triggering source; null for an activated ability.</summary>
    public GameObject? Card { get; internal init; }

    public string? SourceObjectId { get; internal init; }

    public StackPayload Payload { get; internal init; } = new();

    void ICanonicalRecord.WriteCanonical(CanonicalWriter writer) => writer.BeginObject()
        .Field("id", Id)
        .Field("type", CanonicalNames.Of(Type))
        .Field("controllerId", ControllerId)
        .Field("ownerId", OwnerId)
        .Field("card", Card)
        .Field("sourceObjectId", SourceObjectId)
        .Field("payload", Payload)
        .EndObject();
}

/// <summary>What a stack item resolves: its effects, chosen targets, and resolution choices.</summary>
public sealed record StackPayload : ICanonicalRecord
{
    internal StackPayload()
    {
    }

    public string? CardId { get; internal init; }

    public Zone? SourceZone { get; internal init; }

    public string? CommanderDesignationId { get; internal init; }

    public ImmutableArray<Target> Targets { get; internal init; } = [];

    public string? SelectedLibraryCardId { get; internal init; }

    public long? XValue { get; internal init; }

    public CardCapability? Capability { get; internal init; }

    public ImmutableArray<CapabilityEffect> Effects { get; internal init; } = [];

    public ImmutableArray<CapabilityAbility> Abilities { get; internal init; } = [];

    public CapabilityAbility? Ability { get; internal init; }

    public long? AbilityIndex { get; internal init; }

    public TriggerCondition? Trigger { get; internal init; }

    public string? TargetPlayerId { get; internal init; }

    public bool? ScryBottom { get; internal init; }

    void ICanonicalRecord.WriteCanonical(CanonicalWriter writer) => writer.BeginObject()
        .Field("cardId", CardId)
        .Field("sourceZone", CanonicalNames.Of(SourceZone))
        .Field("commanderDesignationId", CommanderDesignationId)
        .FieldRecords("targets", Targets)
        .Field("selectedLibraryCardId", SelectedLibraryCardId)
        .Field("xValue", XValue)
        .Field("capability", Capability)
        .FieldRecords("effects", Effects)
        .FieldRecords("abilities", Abilities)
        .Field("ability", Ability)
        .Field("abilityIndex", AbilityIndex)
        .Field("trigger", Trigger)
        .Field("targetPlayerId", TargetPlayerId)
        .Field("scryBottom", ScryBottom)
        .EndObject();
}

/// <summary>The event and source that put a triggered ability on the stack.</summary>
public sealed record TriggerCondition : ICanonicalRecord
{
    internal TriggerCondition()
    {
    }

    public string Event { get; internal init; } = string.Empty;

    public string Source { get; internal init; } = string.Empty;

    void ICanonicalRecord.WriteCanonical(CanonicalWriter writer) => writer.BeginObject()
        .Field("event", Event)
        .Field("source", Source)
        .EndObject();
}

/// <summary>A chosen target's identity; legality is checked when it is chosen and again on resolution.</summary>
public sealed record Target : ICanonicalRecord
{
    internal Target()
    {
    }

    public string Id { get; internal init; } = string.Empty;

    public TargetType Type { get; internal init; }

    void ICanonicalRecord.WriteCanonical(CanonicalWriter writer) => writer.BeginObject()
        .Field("id", Id)
        .Field("type", CanonicalNames.Of(Type))
        .EndObject();
}

/// <summary>A single-target requirement, or an explicit unsupported shape with its reason.</summary>
public sealed record TargetRequirement : ICanonicalRecord
{
    internal TargetRequirement()
    {
    }

    public TargetRequirementType Type { get; internal init; }

    public long Min { get; internal init; } = 1;

    public long Max { get; internal init; } = 1;

    public string? Reason { get; internal init; }

    void ICanonicalRecord.WriteCanonical(CanonicalWriter writer) => writer.BeginObject()
        .Field("type", CanonicalNames.Of(Type))
        .Field("min", Min)
        .Field("max", Max)
        .Field("reason", Reason)
        .EndObject();
}
