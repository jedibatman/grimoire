using Grimoire.GameRules.Capabilities;

namespace Grimoire.GameRules.Engine;

/// <summary>A zone an object can occupy.</summary>
public enum Zone
{
    Library,
    Hand,
    Battlefield,
    Graveyard,
    Exile,
    Command,
    Stack,
}

/// <summary>Whether a game is still being played.</summary>
public enum GameStatus
{
    Waiting,
    Finished,
}

/// <summary>A turn phase.</summary>
public enum TurnPhase
{
    Beginning,
    Main,
    Combat,
    Ending,
}

/// <summary>A turn step.</summary>
public enum TurnStep
{
    Untap,
    Upkeep,
    Draw,
    PrecombatMain,
    BeginningOfCombat,
    DeclareAttackers,
    DeclareBlockers,
    CombatDamage,
    EndOfCombat,
    PostcombatMain,
    EndStep,
    Cleanup,
}

/// <summary>Whether opening hands are still being settled.</summary>
public enum SetupPhase
{
    Mulligans,
    Complete,
}

/// <summary>A player's opening-hand declaration for the current mulligan round.</summary>
public enum MulliganDeclaration
{
    Keep,
    Mulligan,
}

/// <summary>Where combat stands this turn.</summary>
public enum CombatPhase
{
    None,
    DeclareAttackers,
    DeclareBlockers,
    Complete,
}

/// <summary>What a stack item is.</summary>
public enum StackItemType
{
    Spell,
    TriggeredAbility,
    ActivatedAbility,
}

/// <summary>What a target names.</summary>
public enum TargetType
{
    Player,
    GameObject,
    StackItem,
}

/// <summary>The single-target shapes the engine resolves, plus an explicit unsupported shape.</summary>
public enum TargetRequirementType
{
    AnyTarget,
    Artifact,
    ArtifactEnchantmentOrPlaneswalker,
    Creature,
    NonlandPermanent,
    OpponentPlayer,
    Player,
    Spell,
    Unsupported,
}

/// <summary>Who may see an action input's options.</summary>
public enum InputVisibility
{
    Controller,
    Public,
}

/// <summary>A mana type in a pool or cost.</summary>
public enum ManaColor
{
    White,
    Blue,
    Black,
    Red,
    Green,
    Colorless,
    Generic,
}

/// <summary>
/// The snake_case canonical names of the library's enumerations. Each mapping is explicit, so a
/// renamed member never changes a hash; an unmapped value is a programming error.
/// </summary>
internal static class CanonicalNames
{
    public static string Of(Zone value) => value switch
    {
        Zone.Library => "library",
        Zone.Hand => "hand",
        Zone.Battlefield => "battlefield",
        Zone.Graveyard => "graveyard",
        Zone.Exile => "exile",
        Zone.Command => "command",
        Zone.Stack => "stack",
        _ => throw Unmapped(value),
    };

    public static string? Of(Zone? value) => value is { } zone ? Of(zone) : null;

    public static string Of(GameStatus value) => value switch
    {
        GameStatus.Waiting => "waiting",
        GameStatus.Finished => "finished",
        _ => throw Unmapped(value),
    };

    public static string Of(TurnPhase value) => value switch
    {
        TurnPhase.Beginning => "beginning",
        TurnPhase.Main => "main",
        TurnPhase.Combat => "combat",
        TurnPhase.Ending => "ending",
        _ => throw Unmapped(value),
    };

    public static string Of(TurnStep value) => value switch
    {
        TurnStep.Untap => "untap",
        TurnStep.Upkeep => "upkeep",
        TurnStep.Draw => "draw",
        TurnStep.PrecombatMain => "precombat_main",
        TurnStep.BeginningOfCombat => "beginning_of_combat",
        TurnStep.DeclareAttackers => "declare_attackers",
        TurnStep.DeclareBlockers => "declare_blockers",
        TurnStep.CombatDamage => "combat_damage",
        TurnStep.EndOfCombat => "end_of_combat",
        TurnStep.PostcombatMain => "postcombat_main",
        TurnStep.EndStep => "end_step",
        TurnStep.Cleanup => "cleanup",
        _ => throw Unmapped(value),
    };

    public static string Of(SetupPhase value) => value switch
    {
        SetupPhase.Mulligans => "mulligans",
        SetupPhase.Complete => "complete",
        _ => throw Unmapped(value),
    };

    public static string Of(MulliganDeclaration value) => value switch
    {
        MulliganDeclaration.Keep => "keep",
        MulliganDeclaration.Mulligan => "mulligan",
        _ => throw Unmapped(value),
    };

    public static string Of(CombatPhase value) => value switch
    {
        CombatPhase.None => "none",
        CombatPhase.DeclareAttackers => "declare_attackers",
        CombatPhase.DeclareBlockers => "declare_blockers",
        CombatPhase.Complete => "complete",
        _ => throw Unmapped(value),
    };

    public static string Of(StackItemType value) => value switch
    {
        StackItemType.Spell => "spell",
        StackItemType.TriggeredAbility => "triggered_ability",
        StackItemType.ActivatedAbility => "activated_ability",
        _ => throw Unmapped(value),
    };

    public static string Of(TargetType value) => value switch
    {
        TargetType.Player => "player",
        TargetType.GameObject => "object",
        TargetType.StackItem => "stack_item",
        _ => throw Unmapped(value),
    };

    public static string Of(TargetRequirementType value) => value switch
    {
        TargetRequirementType.AnyTarget => "any_target",
        TargetRequirementType.Artifact => "artifact",
        TargetRequirementType.ArtifactEnchantmentOrPlaneswalker => "artifact_enchantment_or_planeswalker",
        TargetRequirementType.Creature => "creature",
        TargetRequirementType.NonlandPermanent => "nonland_permanent",
        TargetRequirementType.OpponentPlayer => "opponent_player",
        TargetRequirementType.Player => "player",
        TargetRequirementType.Spell => "spell",
        TargetRequirementType.Unsupported => "unsupported",
        _ => throw Unmapped(value),
    };

    public static string Of(InputVisibility value) => value switch
    {
        InputVisibility.Controller => "controller",
        InputVisibility.Public => "public",
        _ => throw Unmapped(value),
    };

    public static string Of(ManaColor value) => value switch
    {
        ManaColor.White => "white",
        ManaColor.Blue => "blue",
        ManaColor.Black => "black",
        ManaColor.Red => "red",
        ManaColor.Green => "green",
        ManaColor.Colorless => "colorless",
        ManaColor.Generic => "generic",
        _ => throw Unmapped(value),
    };

    public static string Of(EventCauseKind value) => value switch
    {
        EventCauseKind.Setup => "setup",
        EventCauseKind.PlayerAction => "player_action",
        EventCauseKind.Cost => "cost",
        EventCauseKind.ManaAbility => "mana_ability",
        EventCauseKind.StackItem => "stack_item",
        EventCauseKind.Combat => "combat",
        EventCauseKind.TurnRule => "turn_rule",
        EventCauseKind.StateBasedAction => "state_based_action",
        _ => throw Unmapped(value),
    };

    public static string Of(ZoneChangeReason value) => value switch
    {
        ZoneChangeReason.Played => "played",
        ZoneChangeReason.Cast => "cast",
        ZoneChangeReason.Resolved => "resolved",
        ZoneChangeReason.Countered => "countered",
        ZoneChangeReason.Destroyed => "destroyed",
        ZoneChangeReason.Exiled => "exiled",
        ZoneChangeReason.Sacrificed => "sacrificed",
        ZoneChangeReason.Discarded => "discarded",
        ZoneChangeReason.Searched => "searched",
        ZoneChangeReason.LethalDamage => "lethal_damage",
        ZoneChangeReason.ZeroToughness => "zero_toughness",
        ZoneChangeReason.InvalidAttachment => "invalid_attachment",
        ZoneChangeReason.ReturnedToCommandZone => "returned_to_command_zone",
        ZoneChangeReason.LegendRule => "legend_rule",
        _ => throw Unmapped(value),
    };

    public static string Of(InteractionCategory value) => value switch
    {
        InteractionCategory.ManaProduction => "mana_production",
        InteractionCategory.LandSearch => "land_search",
        InteractionCategory.Ramp => "ramp",
        InteractionCategory.CostReduction => "cost_reduction",
        InteractionCategory.CardAdvantage => "card_advantage",
        InteractionCategory.CardSelection => "card_selection",
        InteractionCategory.Removal => "removal",
        InteractionCategory.Disruption => "disruption",
        InteractionCategory.GraveyardHate => "graveyard_hate",
        InteractionCategory.Protection => "protection",
        InteractionCategory.StatModification => "stat_modification",
        InteractionCategory.KeywordGrant => "keyword_grant",
        InteractionCategory.Evasion => "evasion",
        InteractionCategory.Blocking => "blocking",
        InteractionCategory.LifeGain => "life_gain",
        InteractionCategory.LifeLoss => "life_loss",
        InteractionCategory.Untap => "untap",
        _ => throw Unmapped(value),
    };

    public static string Of(InteractionSubject value) => value switch
    {
        InteractionSubject.Self => "self",
        InteractionSubject.Controller => "controller",
        InteractionSubject.AttachedObject => "attached_object",
        InteractionSubject.Chosen => "chosen",
        InteractionSubject.All => "all",
        _ => throw Unmapped(value),
    };

    public static string Of(SupportStatus value) => value switch
    {
        SupportStatus.Unsupported => "unsupported",
        SupportStatus.Supported => "supported",
        _ => throw Unmapped(value),
    };

    public static string? Of(SupportStatus? value) => value is { } status ? Of(status) : null;

    private static ArgumentOutOfRangeException Unmapped<T>(T value)
        where T : struct, Enum =>
        new(nameof(value), value, "The value has no canonical name.");
}
