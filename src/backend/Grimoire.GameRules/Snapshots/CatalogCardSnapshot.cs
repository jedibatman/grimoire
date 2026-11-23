using System.Collections.Immutable;
using Grimoire.GameRules.Canonical;
using Grimoire.GameRules.Capabilities;
using Grimoire.GameRules.Engine;

namespace Grimoire.GameRules.Snapshots;

/// <summary>Immutable, engine-facing card facts normalized from catalog data.</summary>
public sealed record CatalogCardSnapshot : ICanonicalRecord
{
    public required string OracleCardId { get; init; }

    public required string Name { get; init; }

    public ImmutableArray<string> FaceNames { get; init; } = [];

    public string? Layout { get; init; }

    public string? OracleText { get; init; }

    public ImmutableArray<string> FaceOracleTexts { get; init; } = [];

    public long? ManaValue { get; init; }

    public ImmutableArray<string> ManaCosts { get; init; } = [];

    public string? TypeLine { get; init; }

    public ImmutableArray<string> Supertypes { get; init; } = [];

    public ImmutableArray<string> CardTypes { get; init; } = [];

    public ImmutableArray<string> Subtypes { get; init; } = [];

    public ImmutableArray<string> Keywords { get; init; } = [];

    public ImmutableArray<string> ColorIdentity { get; init; } = [];

    /// <summary>Format legalities by format key, in ordinal order.</summary>
    public ImmutableSortedDictionary<string, string> Legalities
    {
        get;
        init
        {
            ArgumentNullException.ThrowIfNull(value);
            field = SortedKeyed.Ordinal(value);
        }
    } = SortedKeyed.Empty<string>();

    public string? Power { get; init; }

    public string? Toughness { get; init; }

    public string? Loyalty { get; init; }

    public string? Defense { get; init; }

    public bool IsLegendary { get; init; }

    public bool IsCreature { get; init; }

    public bool IsLand { get; init; }

    public bool IsBasicLand { get; init; }

    public bool IsCommanderEligible { get; init; }

    /// <summary>The color codes a basic land's subtypes produce.</summary>
    public ImmutableArray<string> ProducedManaColors { get; init; } = [];

    public SupportStatus SupportStatus { get; init; }

    public ImmutableArray<string> UnsupportedReasons { get; init; } = [];

    void ICanonicalRecord.WriteCanonical(CanonicalWriter writer) => writer.BeginObject()
        .Field("oracleCardId", OracleCardId)
        .Field("name", Name)
        .Field("faceNames", FaceNames)
        .Field("layout", Layout)
        .Field("oracleText", OracleText)
        .Field("faceOracleTexts", FaceOracleTexts)
        .Field("manaValue", ManaValue)
        .Field("manaCosts", ManaCosts)
        .Field("typeLine", TypeLine)
        .Field("supertypes", Supertypes)
        .Field("cardTypes", CardTypes)
        .Field("subtypes", Subtypes)
        .Field("keywords", Keywords)
        .Field("colorIdentity", ColorIdentity)
        .Field("legalities", Legalities)
        .Field("power", Power)
        .Field("toughness", Toughness)
        .Field("loyalty", Loyalty)
        .Field("defense", Defense)
        .Field("isLegendary", IsLegendary)
        .Field("isCreature", IsCreature)
        .Field("isLand", IsLand)
        .Field("isBasicLand", IsBasicLand)
        .Field("isCommanderEligible", IsCommanderEligible)
        .Field("producedManaColors", ProducedManaColors)
        .Field("supportStatus", CanonicalNames.Of(SupportStatus))
        .Field("unsupportedReasons", UnsupportedReasons)
        .EndObject();
}
