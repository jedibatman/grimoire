using System.Collections.Immutable;
using Grimoire.GameRules.Canonical;

namespace Grimoire.GameRules.Capabilities;

/// <summary>
/// An executable effect of a card capability, a spell, or an ability. The hierarchy is closed: each
/// kind the schema accepts is one sealed record. Values the types cannot restrict (amounts, scopes,
/// target kinds) are checked by the semantic capability schema.
/// </summary>
public abstract record CapabilityEffect : ICanonicalRecord
{
    private protected CapabilityEffect()
    {
    }

    void ICanonicalRecord.WriteCanonical(CanonicalWriter writer) => Write(writer);

    internal abstract void Write(CanonicalWriter writer);

    private protected static CanonicalWriter Begin(CanonicalWriter writer, string type) => writer.BeginObject().Field("type", type);
}

/// <summary>Base power and toughness, as printed integer text.</summary>
public sealed record CreatureCharacteristicsEffect(string Power, string Toughness) : CapabilityEffect
{
    internal override void Write(CanonicalWriter writer) =>
        Begin(writer, "creature_characteristics").Field("power", Power).Field("toughness", Toughness).EndObject();
}

/// <summary>The permanent enters tapped.</summary>
public sealed record EntersTappedEffect : CapabilityEffect
{
    internal override void Write(CanonicalWriter writer) => Begin(writer, "enters_tapped").EndObject();
}

/// <summary>Enters tapped unless the controller controls a land with one of the subtypes.</summary>
public sealed record EntersTappedUnlessControllerControlsLandSubtypeEffect(ImmutableArray<string> LandSubtypes) : CapabilityEffect
{
    internal override void Write(CanonicalWriter writer) =>
        Begin(writer, "enters_tapped_unless_controller_controls_land_subtype").Field("landSubtypes", LandSubtypes).EndObject();
}

/// <summary>Enters tapped unless the controller controls at least <see cref="MinLands"/> basic lands.</summary>
public sealed record EntersTappedUnlessControllerControlsBasicLandsEffect(long MinLands) : CapabilityEffect
{
    internal override void Write(CanonicalWriter writer) =>
        Begin(writer, "enters_tapped_unless_controller_controls_basic_lands").Field("minLands", MinLands).EndObject();
}

/// <summary>Enters tapped unless the controller controls at least <see cref="MinLands"/> other lands.</summary>
public sealed record EntersTappedUnlessControllerControlsOtherLandsEffect(long MinLands) : CapabilityEffect
{
    internal override void Write(CanonicalWriter writer) =>
        Begin(writer, "enters_tapped_unless_controller_controls_other_lands").Field("minLands", MinLands).EndObject();
}

/// <summary>Enters tapped unless the opponents control at least <see cref="MinLands"/> lands.</summary>
public sealed record EntersTappedUnlessOpponentsControlLandsEffect(long MinLands) : CapabilityEffect
{
    internal override void Write(CanonicalWriter writer) =>
        Begin(writer, "enters_tapped_unless_opponents_control_lands").Field("minLands", MinLands).EndObject();
}

/// <summary>Enters tapped unless the controller pays <see cref="Life"/> life.</summary>
public sealed record EntersTappedUnlessPaysLifeEffect(long Life) : CapabilityEffect
{
    internal override void Write(CanonicalWriter writer) =>
        Begin(writer, "enters_tapped_unless_pays_life").Field("life", Life).EndObject();
}

/// <summary>Enters tapped unless the controller reveals a land with one of the subtypes.</summary>
public sealed record EntersTappedUnlessRevealsLandSubtypeEffect(ImmutableArray<string> LandSubtypes) : CapabilityEffect
{
    internal override void Write(CanonicalWriter writer) =>
        Begin(writer, "enters_tapped_unless_reveals_land_subtype").Field("landSubtypes", LandSubtypes).EndObject();
}

/// <summary>The controller has no maximum hand size (inert metadata).</summary>
public sealed record NoMaximumHandSizeEffect : CapabilityEffect
{
    internal override void Write(CanonicalWriter writer) => Begin(writer, MetadataOnlyRecords.NoMaximumHandSize).EndObject();
}

/// <summary>The permanent is indestructible.</summary>
public sealed record IndestructibleEffect : CapabilityEffect
{
    internal override void Write(CanonicalWriter writer) => Begin(writer, "indestructible").EndObject();
}

/// <summary>Spells in <see cref="Scope"/> cost <see cref="Generic"/> less generic mana.</summary>
public sealed record CostReductionEffect(string Scope, long Generic) : CapabilityEffect
{
    internal override void Write(CanonicalWriter writer) =>
        Begin(writer, "cost_reduction").Field("scope", Scope).Field("generic", Generic).EndObject();
}

/// <summary>Search the library for a card matching <see cref="Selector"/> and put it onto the battlefield.</summary>
public sealed record SearchLibraryToBattlefieldEffect(
    SearchSelector Selector,
    bool EntersTapped,
    bool Shuffle,
    LandCountCondition? UntapIf) : CapabilityEffect
{
    internal override void Write(CanonicalWriter writer) => Begin(writer, "search_library_to_battlefield")
        .Field("selector", Selector)
        .Field("entersTapped", EntersTapped)
        .Field("shuffle", Shuffle)
        .Field("untapIf", UntapIf)
        .EndObject();
}

/// <summary>Untap permanents in <see cref="Scope"/> at <see cref="Timing"/>.</summary>
public sealed record StaticUntapEffect(string Scope, string Timing) : CapabilityEffect
{
    internal override void Write(CanonicalWriter writer) =>
        Begin(writer, "static_untap").Field("scope", Scope).Field("timing", Timing).EndObject();
}

/// <summary>A continuous power and toughness modifier.</summary>
public sealed record PowerToughnessModifierEffect(string AppliesTo, string Duration, long PowerDelta, long ToughnessDelta) : CapabilityEffect
{
    internal override void Write(CanonicalWriter writer) => Begin(writer, "continuous_modifier")
        .Field("layer", "power_toughness")
        .Field("appliesTo", AppliesTo)
        .Field("duration", Duration)
        .Field("powerDelta", PowerDelta)
        .Field("toughnessDelta", ToughnessDelta)
        .EndObject();
}

/// <summary>A continuous keyword modifier.</summary>
public sealed record KeywordModifierEffect(string AppliesTo, string Duration, ImmutableArray<string> AddKeywords) : CapabilityEffect
{
    internal override void Write(CanonicalWriter writer) => Begin(writer, "continuous_modifier")
        .Field("layer", "keyword")
        .Field("appliesTo", AppliesTo)
        .Field("duration", Duration)
        .Field("addKeywords", AddKeywords)
        .EndObject();
}

/// <summary>The permanent attaches to a <see cref="Target"/> kind, such as <c>creature</c>.</summary>
public sealed record AttachmentEffect(string Target) : CapabilityEffect
{
    internal override void Write(CanonicalWriter writer) => Begin(writer, "attachment").Field("target", Target).EndObject();
}

/// <summary>
/// Draw cards. <see cref="Recipient"/> is <c>controller</c> or <c>target_player</c>, with
/// <see cref="Target"/> naming the target kind; <see cref="AmountIsX"/> draws the spell's X.
/// </summary>
public sealed record DrawCardsEffect(long Amount, bool AmountIsX, string Recipient, string? Target) : CapabilityEffect
{
    internal override void Write(CanonicalWriter writer) => Begin(writer, "draw_cards")
        .Field("amount", Amount)
        .Field("amountIsX", AmountIsX)
        .Field("recipient", Recipient)
        .Field("target", Target)
        .EndObject();
}

/// <summary>Scry <see cref="Amount"/>.</summary>
public sealed record ScryEffect(long Amount) : CapabilityEffect
{
    internal override void Write(CanonicalWriter writer) => Begin(writer, "scry").Field("amount", Amount).EndObject();
}

/// <summary>Exile a target player's graveyard.</summary>
public sealed record ExileGraveyardEffect(string Target) : CapabilityEffect
{
    internal override void Write(CanonicalWriter writer) => Begin(writer, "exile_graveyard").Field("target", Target).EndObject();
}

/// <summary>The <see cref="Recipient"/> loses <see cref="Amount"/> life.</summary>
public sealed record LoseLifeEffect(long Amount, string Recipient) : CapabilityEffect
{
    internal override void Write(CanonicalWriter writer) =>
        Begin(writer, "lose_life").Field("amount", Amount).Field("recipient", Recipient).EndObject();
}

/// <summary>
/// Deal <see cref="Amount"/> damage to a <see cref="Target"/> kind, or, from a mana ability, to a
/// fixed <see cref="Recipient"/> such as <c>controller</c>.
/// </summary>
public sealed record DamageEffect(long Amount, string? Target, string? Recipient) : CapabilityEffect
{
    internal override void Write(CanonicalWriter writer) => Begin(writer, "damage")
        .Field("amount", Amount)
        .Field("target", Target)
        .Field("recipient", Recipient)
        .EndObject();
}

/// <summary>Untap a target of the <see cref="Target"/> kind.</summary>
public sealed record UntapEffect(string Target) : CapabilityEffect
{
    internal override void Write(CanonicalWriter writer) => Begin(writer, "untap").Field("target", Target).EndObject();
}

/// <summary>Deal damage counted by <see cref="Amount"/> to everything in <see cref="Scope"/>.</summary>
public sealed record DynamicDamageEffect(string Amount, string Scope) : CapabilityEffect
{
    internal override void Write(CanonicalWriter writer) =>
        Begin(writer, "dynamic_damage").Field("amount", Amount).Field("scope", Scope).EndObject();
}

/// <summary>Destroy a target of the <see cref="Target"/> kind.</summary>
public sealed record DestroyEffect(string Target) : CapabilityEffect
{
    internal override void Write(CanonicalWriter writer) => Begin(writer, "destroy").Field("target", Target).EndObject();
}

/// <summary>Exile a target; <see cref="TargetControllerGainsLife"/> names a life-gain basis such as <c>power</c>.</summary>
public sealed record ExileEffect(string Target, string? TargetControllerGainsLife) : CapabilityEffect
{
    internal override void Write(CanonicalWriter writer) => Begin(writer, "exile")
        .Field("target", Target)
        .Field("targetControllerGainsLife", TargetControllerGainsLife)
        .EndObject();
}

/// <summary>Destroy every creature in <see cref="Scope"/>.</summary>
public sealed record DestroyAllCreaturesEffect(string Scope, long? ControllerLifeGainPerDestroyed, string? Regeneration) : CapabilityEffect
{
    internal override void Write(CanonicalWriter writer) => Begin(writer, "destroy_all_creatures")
        .Field("scope", Scope)
        .Field("controllerLifeGainPerDestroyed", ControllerLifeGainPerDestroyed)
        .Field("regeneration", Regeneration)
        .EndObject();
}

/// <summary>Counter a target of the <see cref="Target"/> kind.</summary>
public sealed record CounterSpellEffect(string Target) : CapabilityEffect
{
    internal override void Write(CanonicalWriter writer) => Begin(writer, "counter_spell").Field("target", Target).EndObject();
}
