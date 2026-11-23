using System.Collections.Immutable;
using Grimoire.GameRules.Canonical;
using Grimoire.GameRules.Engine;

namespace Grimoire.GameRules.Capabilities;

/// <summary>Whether the engine can execute a card.</summary>
public enum SupportStatus
{
    Unsupported,
    Supported,
}

/// <summary>
/// A card's executable capability. Unsupported cards stay visible with their reasons instead of
/// being approximated.
/// </summary>
public sealed record CardCapability : ICanonicalRecord
{
    public required string OracleCardId { get; init; }

    public required string Name { get; init; }

    public SupportStatus SupportStatus { get; init; }

    public string? TypeLine { get; init; }

    public ImmutableArray<string> Supertypes { get; init; } = [];

    public ImmutableArray<string> CardTypes { get; init; } = [];

    public ImmutableArray<string> Subtypes { get; init; } = [];

    public ImmutableArray<string> ManaCosts { get; init; } = [];

    public ImmutableArray<string> ColorIdentity { get; init; } = [];

    public ImmutableArray<CapabilityAbility> Abilities { get; init; } = [];

    public ImmutableArray<CapabilityEffect> Effects { get; init; } = [];

    /// <summary>The snake_case reasons an unsupported card cannot be executed.</summary>
    public ImmutableArray<string> UnsupportedReasons { get; init; } = [];

    void ICanonicalRecord.WriteCanonical(CanonicalWriter writer) => writer.BeginObject()
        .Field("oracleCardId", OracleCardId)
        .Field("name", Name)
        .Field("supportStatus", CanonicalNames.Of(SupportStatus))
        .Field("typeLine", TypeLine)
        .Field("supertypes", Supertypes)
        .Field("cardTypes", CardTypes)
        .Field("subtypes", Subtypes)
        .Field("manaCosts", ManaCosts)
        .Field("colorIdentity", ColorIdentity)
        .FieldRecords("abilities", Abilities)
        .FieldRecords("effects", Effects)
        .Field("unsupportedReasons", UnsupportedReasons)
        .EndObject();
}
