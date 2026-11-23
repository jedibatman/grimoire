using System.Collections.Immutable;
using Grimoire.GameRules.Canonical;

namespace Grimoire.GameRules.Capabilities;

/// <summary>A versioned set of card capabilities used by one simulation.</summary>
public sealed partial record CapabilityBundle : ICanonicalRecord
{
    public required string Version { get; init; }

    /// <summary>Capabilities by oracle card identifier, in ordinal order.</summary>
    public ImmutableSortedDictionary<string, CardCapability> CardsByOracleId
    {
        get;
        init
        {
            ArgumentNullException.ThrowIfNull(value);
            field = SortedKeyed.Ordinal(value);
        }
    } = SortedKeyed.Empty<CardCapability>();

    /// <summary>The identifiers of every card that is not supported, in ordinal order.</summary>
    public ImmutableArray<string> UnsupportedCardIds { get; init; } = [];

    /// <summary>When the bundle was built, normalized to UTC.</summary>
    public DateTimeOffset BuiltAt
    {
        get;
        init => field = value.ToUniversalTime();
    }

    void ICanonicalRecord.WriteCanonical(CanonicalWriter writer) => writer.BeginObject()
        .Field("version", Version)
        .FieldMap("cardsByOracleId", CardsByOracleId, static (inner, capability) => inner.WriteRecord(capability))
        .Field("unsupportedCardIds", UnsupportedCardIds)
        .Field("builtAt", (DateTimeOffset?)BuiltAt)
        .EndObject();
}
