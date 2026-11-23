using System.Collections.Immutable;
using Grimoire.GameRules.Canonical;

namespace Grimoire.GameRules.Engine;

/// <summary>
/// A legal action. <see cref="Args"/> are bound by the engine; <see cref="InputKeys"/> name the
/// caller arguments it accepts, and <see cref="Inputs"/> describe them.
/// </summary>
public sealed record GameAction : ICanonicalRecord
{
    internal GameAction()
    {
    }

    public string Id { get; internal init; } = string.Empty;

    public string PlayerId { get; internal init; } = string.Empty;

    /// <summary>The snake_case action type, such as <c>pass_priority</c>.</summary>
    public string Type { get; internal init; } = string.Empty;

    public RulesMap Args { get; internal init; } = RulesValue.EmptyMap;

    public ImmutableArray<string> InputKeys { get; internal init; } = [];

    public ImmutableArray<ActionInput> Inputs { get; internal init; } = [];

    public ImmutableArray<ActionCostRequest> Costs { get; internal init; } = [];

    void ICanonicalRecord.WriteCanonical(CanonicalWriter writer) => writer.BeginObject()
        .Field("id", Id)
        .Field("playerId", PlayerId)
        .Field("type", Type)
        .Field("args", Args)
        .Field("inputKeys", InputKeys)
        .FieldRecords("inputs", Inputs)
        .FieldRecords("costs", Costs)
        .EndObject();
}

/// <summary>A caller input a legal action accepts: its kind, options, bounds, and visibility.</summary>
public sealed record ActionInput : ICanonicalRecord
{
    internal ActionInput()
    {
    }

    public string Key { get; internal init; } = string.Empty;

    /// <summary>The snake_case input kind, such as <c>object_id</c> or <c>mana_color</c>.</summary>
    public string Kind { get; internal init; } = string.Empty;

    public bool Required { get; internal init; } = true;

    public long? Min { get; internal init; }

    public long? Max { get; internal init; }

    public ImmutableArray<ActionInputOption> Options { get; internal init; } = [];

    public InputVisibility Visibility { get; internal init; }

    void ICanonicalRecord.WriteCanonical(CanonicalWriter writer) => writer.BeginObject()
        .Field("key", Key)
        .Field("kind", Kind)
        .Field("required", Required)
        .Field("min", Min)
        .Field("max", Max)
        .FieldRecords("options", Options)
        .Field("visibility", CanonicalNames.Of(Visibility))
        .EndObject();
}

/// <summary>
/// One choice for an action input. <see cref="Value"/> is what the caller passes back;
/// <see cref="Details"/> describes the choice for display.
/// </summary>
public sealed record ActionInputOption : ICanonicalRecord
{
    internal ActionInputOption()
    {
    }

    public string Id { get; internal init; } = string.Empty;

    public string? Label { get; internal init; }

    public RulesValue Value { get; internal init; } = RulesValue.Null;

    public RulesMap Details { get; internal init; } = RulesValue.EmptyMap;

    void ICanonicalRecord.WriteCanonical(CanonicalWriter writer) => writer.BeginObject()
        .Field("id", Id)
        .Field("label", Label)
        .Field("value", Value)
        .Field("details", Details)
        .EndObject();
}

/// <summary>The cost a legal action requires; current payment is automatic from the mana pool.</summary>
public abstract record ActionCostRequest : ICanonicalRecord
{
    private protected ActionCostRequest()
    {
    }

    public bool Payable { get; internal init; } = true;

    void ICanonicalRecord.WriteCanonical(CanonicalWriter writer) => Write(writer);

    internal abstract void Write(CanonicalWriter writer);
}

/// <summary>The cost of casting a spell: its base cost, additions such as commander tax, reductions, and total.</summary>
public sealed record CostRequest : ActionCostRequest
{
    internal CostRequest()
    {
    }

    public Zone SourceZone { get; internal init; }

    public Cost? Base { get; internal init; }

    public ImmutableArray<CostAdjustment> Additions { get; internal init; } = [];

    public ImmutableArray<CostAdjustment> Reductions { get; internal init; } = [];

    public Cost? Total { get; internal init; }

    internal override void Write(CanonicalWriter writer) => writer.BeginObject()
        .Field("type", "casting_cost")
        .Field("sourceZone", CanonicalNames.Of(SourceZone))
        .Field("base", Base)
        .FieldRecords("additions", Additions)
        .FieldRecords("reductions", Reductions)
        .Field("total", Total)
        .Field("payable", Payable)
        .EndObject();
}

/// <summary>The cost of activating an ability of an object.</summary>
public sealed record ActivationCostRequest : ActionCostRequest
{
    internal ActivationCostRequest()
    {
    }

    public string ObjectId { get; internal init; } = string.Empty;

    public long AbilityIndex { get; internal init; }

    public bool Tap { get; internal init; }

    public bool SacrificeSelf { get; internal init; }

    public bool DiscardSelf { get; internal init; }

    public Cost? Mana { get; internal init; }

    public long Life { get; internal init; }

    internal override void Write(CanonicalWriter writer) => writer.BeginObject()
        .Field("type", "activation_cost")
        .Field("objectId", ObjectId)
        .Field("abilityIndex", AbilityIndex)
        .Field("tap", Tap)
        .Field("sacrificeSelf", SacrificeSelf)
        .Field("discardSelf", DiscardSelf)
        .Field("mana", Mana)
        .Field("life", Life)
        .Field("payable", Payable)
        .EndObject();
}

/// <summary>A generic-mana addition or reduction, such as commander tax or a cost reducer.</summary>
public sealed record CostAdjustment : ICanonicalRecord
{
    internal CostAdjustment()
    {
    }

    /// <summary><c>commander_tax</c> or <c>cost_reduction</c>.</summary>
    public string Type { get; internal init; } = string.Empty;

    public long Generic { get; internal init; }

    public string? Scope { get; internal init; }

    public string? SourceObjectId { get; internal init; }

    public string? SourceCardId { get; internal init; }

    void ICanonicalRecord.WriteCanonical(CanonicalWriter writer) => writer.BeginObject()
        .Field("type", Type)
        .Field("generic", Generic)
        .Field("scope", Scope)
        .Field("sourceObjectId", SourceObjectId)
        .Field("sourceCardId", SourceCardId)
        .EndObject();
}
