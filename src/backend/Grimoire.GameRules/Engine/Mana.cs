using System.Collections.Immutable;
using Grimoire.GameRules.Canonical;
using Grimoire.GameRules.Capabilities;

namespace Grimoire.GameRules.Engine;

/// <summary>A mana cost: colored, colorless, and generic amounts.</summary>
public sealed record Cost : ICanonicalRecord
{
    internal Cost()
    {
    }

    public long White { get; internal init; }

    public long Blue { get; internal init; }

    public long Black { get; internal init; }

    public long Red { get; internal init; }

    public long Green { get; internal init; }

    public long Colorless { get; internal init; }

    public long Generic { get; internal init; }

    void ICanonicalRecord.WriteCanonical(CanonicalWriter writer) => writer.BeginObject()
        .Field("white", White)
        .Field("blue", Blue)
        .Field("black", Black)
        .Field("red", Red)
        .Field("green", Green)
        .Field("colorless", Colorless)
        .Field("generic", Generic)
        .EndObject();
}

/// <summary>A player's mana pool: unrestricted amounts plus restricted entries in the order they were added.</summary>
public sealed record ManaPool : ICanonicalRecord
{
    internal ManaPool()
    {
    }

    public long White { get; internal init; }

    public long Blue { get; internal init; }

    public long Black { get; internal init; }

    public long Red { get; internal init; }

    public long Green { get; internal init; }

    public long Colorless { get; internal init; }

    public long Generic { get; internal init; }

    public ImmutableArray<RestrictedMana> Restricted { get; internal init; } = [];

    void ICanonicalRecord.WriteCanonical(CanonicalWriter writer) => writer.BeginObject()
        .Field("white", White)
        .Field("blue", Blue)
        .Field("black", Black)
        .Field("red", Red)
        .Field("green", Green)
        .Field("colorless", Colorless)
        .Field("generic", Generic)
        .FieldRecords("restricted", Restricted)
        .EndObject();
}

/// <summary>Mana that may pay only for what its restriction allows.</summary>
public sealed record RestrictedMana : ICanonicalRecord
{
    internal RestrictedMana()
    {
    }

    public ManaColor Color { get; internal init; }

    public long Amount { get; internal init; }

    public ManaRestriction Restriction { get; internal init; } = new(string.Empty, []);

    void ICanonicalRecord.WriteCanonical(CanonicalWriter writer) => writer.BeginObject()
        .Field("color", CanonicalNames.Of(Color))
        .Field("amount", Amount)
        .Field("restriction", Restriction)
        .EndObject();
}
