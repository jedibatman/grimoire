using System.Collections.Immutable;
using Grimoire.GameRules.Canonical;

namespace Grimoire.GameRules.Engine;

/// <summary>
/// The closed set of event types the engine emits. Every event in a game's event list carries one
/// of these as its <see cref="GameEvent.Type"/>, and library code names an event type only
/// through these constants.
/// </summary>
public static class GameEventTypes
{
    public const string ActivatedAbilityActivated = "activated_ability_activated";

    public const string AttackersDeclared = "attackers_declared";

    public const string BlockersDeclared = "blockers_declared";

    public const string CapabilityEffectApplied = "capability_effect_applied";

    public const string CapabilityEffectDeferred = "capability_effect_deferred";

    public const string CardDrawn = "card_drawn";

    public const string CardRevealed = "card_revealed";

    public const string CombatBegun = "combat_begun";

    public const string CombatDamageAssigned = "combat_damage_assigned";

    public const string CombatDamageDealt = "combat_damage_dealt";

    public const string CommanderCastRecorded = "commander_cast_recorded";

    public const string CommanderTaxIncreased = "commander_tax_increased";

    public const string CommanderZoneChosen = "commander_zone_chosen";

    public const string DamageDealt = "damage_dealt";

    public const string DrawEffectFailed = "draw_effect_failed";

    public const string EmptyLibraryDraw = "empty_library_draw";

    public const string GameStarted = "game_started";

    public const string LandPlayed = "land_played";

    public const string LifeGained = "life_gained";

    public const string LifeLost = "life_lost";

    public const string LifePaid = "life_paid";

    public const string ManaAbilityActivated = "mana_ability_activated";

    public const string ManaAbilityEffectApplied = "mana_ability_effect_applied";

    public const string MulliganDeclared = "mulligan_declared";

    public const string MulliganTaken = "mulligan_taken";

    public const string ObjectAttached = "object_attached";

    public const string ObjectDetached = "object_detached";

    public const string ObjectZoneChanged = "object_zone_changed";

    public const string OpeningHandBottomed = "opening_hand_bottomed";

    public const string OpeningHandKept = "opening_hand_kept";

    public const string PermanentsUntapped = "permanents_untapped";

    public const string PriorityPassed = "priority_passed";

    public const string PriorityRoundCompleted = "priority_round_completed";

    public const string SpellCast = "spell_cast";

    public const string StackItemResolved = "stack_item_resolved";

    public const string StateBasedActionApplied = "state_based_action_applied";

    public const string StateBasedActionsChecked = "state_based_actions_checked";

    public const string TriggeredAbilityPutOnStack = "triggered_ability_put_on_stack";

    public const string TurnStepAdvanced = "turn_step_advanced";

    /// <summary>Every event type in the set.</summary>
    public static readonly ImmutableSortedSet<string> All = SortedKeyed.SetFrom(
    [
        ActivatedAbilityActivated,
        AttackersDeclared,
        BlockersDeclared,
        CapabilityEffectApplied,
        CapabilityEffectDeferred,
        CardDrawn,
        CardRevealed,
        CombatBegun,
        CombatDamageAssigned,
        CombatDamageDealt,
        CommanderCastRecorded,
        CommanderTaxIncreased,
        CommanderZoneChosen,
        DamageDealt,
        DrawEffectFailed,
        EmptyLibraryDraw,
        GameStarted,
        LandPlayed,
        LifeGained,
        LifeLost,
        LifePaid,
        ManaAbilityActivated,
        ManaAbilityEffectApplied,
        MulliganDeclared,
        MulliganTaken,
        ObjectAttached,
        ObjectDetached,
        ObjectZoneChanged,
        OpeningHandBottomed,
        OpeningHandKept,
        PermanentsUntapped,
        PriorityPassed,
        PriorityRoundCompleted,
        SpellCast,
        StackItemResolved,
        StateBasedActionApplied,
        StateBasedActionsChecked,
        TriggeredAbilityPutOnStack,
        TurnStepAdvanced,
    ]);
}
