using System.Collections.Immutable;
using Grimoire.GameRules.Canonical;

namespace Grimoire.GameRules.Engine;

/// <summary>The closed set of rules error codes.</summary>
public static class RulesErrorCodes
{
    public const string AttachmentHostNotFound = "attachment_host_not_found";

    public const string AttachmentNotAttached = "attachment_not_attached";

    public const string AttachmentSelfReference = "attachment_self_reference";

    public const string AttackerNotCreature = "attacker_not_creature";

    public const string AttackerTapped = "attacker_tapped";

    public const string BlockerLacksFlyingOrReach = "blocker_lacks_flying_or_reach";

    public const string BlockerNotCreature = "blocker_not_creature";

    public const string BlockerTapped = "blocker_tapped";

    public const string BlockersAlreadyDeclared = "blockers_already_declared";

    public const string BlockersNotDeclared = "blockers_not_declared";

    public const string CombatDamageUnavailable = "combat_damage_unavailable";

    public const string CombatDeclarationPending = "combat_declaration_pending";

    public const string CommanderInLibrary = "commander_in_library";

    public const string CommanderReplacementRequired = "commander_replacement_required";

    public const string ConditionNotMet = "condition_not_met";

    public const string DefenderCannotAttack = "defender_cannot_attack";

    public const string DefendingPlayerLost = "defending_player_lost";

    public const string DrawStepPending = "draw_step_pending";

    public const string DuplicateAttacker = "duplicate_attacker";

    public const string DuplicateBlocker = "duplicate_blocker";

    public const string DuplicateBottomCards = "duplicate_bottom_cards";

    public const string DuplicateCommanderDesignationId = "duplicate_commander_designation_id";

    public const string DuplicatePlayerId = "duplicate_player_id";

    public const string EmptyLibrary = "empty_library";

    public const string EngineBoundActionArg = "engine_bound_action_arg";

    public const string GameNotActive = "game_not_active";

    public const string IllegalActionId = "illegal_action_id";

    public const string IllegalAttachmentHost = "illegal_attachment_host";

    public const string IllegalTarget = "illegal_target";

    public const string InsufficientLife = "insufficient_life";

    public const string InsufficientMana = "insufficient_mana";

    public const string InvalidActivatedSourceZone = "invalid_activated_source_zone";

    public const string InvalidBottomCount = "invalid_bottom_count";

    public const string InvalidCommanderSeatCount = "invalid_commander_seat_count";

    public const string InvalidLibraryCardChoice = "invalid_library_card_choice";

    public const string InvalidManaColor = "invalid_mana_color";

    public const string InvalidPayLifeChoice = "invalid_pay_life_choice";

    public const string InvalidRevealCardChoice = "invalid_reveal_card_choice";

    public const string InvalidScryChoice = "invalid_scry_choice";

    public const string InvalidSeed = "invalid_seed";

    public const string InvalidTargetPlayer = "invalid_target_player";

    public const string InvalidTrustedInput = "invalid_trusted_input";

    public const string InvalidXValue = "invalid_x_value";

    public const string LandPlayLimitReached = "land_play_limit_reached";

    public const string LibraryCardChoiceRequired = "library_card_choice_required";

    public const string LibraryCardNotFound = "library_card_not_found";

    public const string ManaColorChoiceRequired = "mana_color_choice_required";

    public const string MulliganAlreadyDeclared = "mulligan_already_declared";

    public const string MulliganLimitReached = "mulligan_limit_reached";

    public const string MultipleBlockersUnsupported = "multiple_blockers_unsupported";

    public const string NotActivePlayer = "not_active_player";

    public const string NotCastableLand = "not_castable_land";

    public const string NotCommander = "not_commander";

    public const string NotCommanderOwner = "not_commander_owner";

    public const string NotDeclaringAttackers = "not_declaring_attackers";

    public const string NotDeclaringBlockers = "not_declaring_blockers";

    public const string NotDefendingPlayer = "not_defending_player";

    public const string NotDrawStep = "not_draw_step";

    public const string NotLand = "not_land";

    public const string NotMainPhase = "not_main_phase";

    public const string NotPriorityPlayer = "not_priority_player";

    public const string ObjectNotAttachment = "object_not_attachment";

    public const string ObjectNotInHand = "object_not_in_hand";

    public const string ObjectNotOnBattlefield = "object_not_on_battlefield";

    public const string ObjectTapped = "object_tapped";

    public const string OpeningHandAlreadyKept = "opening_hand_already_kept";

    public const string OpeningHandBottomingNotPending = "opening_hand_bottoming_not_pending";

    public const string OpeningHandBottomingPending = "opening_hand_bottoming_pending";

    public const string PlayerLost = "player_lost";

    public const string SelfAttack = "self_attack";

    public const string SetupDeclarationOutOfOrder = "setup_declaration_out_of_order";

    public const string SetupPhaseClosed = "setup_phase_closed";

    public const string SetupPhaseOpen = "setup_phase_open";

    public const string SnapshotDigestMismatch = "snapshot_digest_mismatch";

    public const string StackNotEmpty = "stack_not_empty";

    public const string StaleGameState = "stale_game_state";

    public const string StepBudgetExhausted = "step_budget_exhausted";

    public const string SummoningSick = "summoning_sick";

    public const string TargetMissing = "target_missing";

    public const string TargetPlayerRequired = "target_player_required";

    public const string TargetRequired = "target_required";

    public const string UnauthorizedViewer = "unauthorized_viewer";

    public const string UnexpectedActionArgs = "unexpected_action_args";

    public const string UnexpectedTargets = "unexpected_targets";

    public const string UnknownActivatedAbility = "unknown_activated_ability";

    public const string UnknownAttacker = "unknown_attacker";

    public const string UnknownCommanderDesignation = "unknown_commander_designation";

    public const string UnknownDefendingPlayer = "unknown_defending_player";

    public const string UnknownManaAbility = "unknown_mana_ability";

    public const string UnknownPlayer = "unknown_player";

    public const string UnsupportedAction = "unsupported_action";

    public const string UnsupportedActivatedSourceCost = "unsupported_activated_source_cost";

    public const string UnsupportedActivatedSourceZone = "unsupported_activated_source_zone";

    public const string UnsupportedAttachmentHost = "unsupported_attachment_host";

    public const string UnsupportedCast = "unsupported_cast";

    public const string UnsupportedCastSourceZone = "unsupported_cast_source_zone";

    public const string UnsupportedCommanderCardType = "unsupported_commander_card_type";

    public const string UnsupportedManaAbilityCondition = "unsupported_mana_ability_condition";

    public const string UnsupportedManaCost = "unsupported_mana_cost";

    public const string UnsupportedTargetRequirement = "unsupported_target_requirement";

    public const string XValueRequired = "x_value_required";

    /// <summary>Every code in the set.</summary>
    public static readonly ImmutableSortedSet<string> All = SortedKeyed.SetFrom(
    [
        AttachmentHostNotFound,
        AttachmentNotAttached,
        AttachmentSelfReference,
        AttackerNotCreature,
        AttackerTapped,
        BlockerLacksFlyingOrReach,
        BlockerNotCreature,
        BlockerTapped,
        BlockersAlreadyDeclared,
        BlockersNotDeclared,
        CombatDamageUnavailable,
        CombatDeclarationPending,
        CommanderInLibrary,
        CommanderReplacementRequired,
        ConditionNotMet,
        DefenderCannotAttack,
        DefendingPlayerLost,
        DrawStepPending,
        DuplicateAttacker,
        DuplicateBlocker,
        DuplicateBottomCards,
        DuplicateCommanderDesignationId,
        DuplicatePlayerId,
        EmptyLibrary,
        EngineBoundActionArg,
        GameNotActive,
        IllegalActionId,
        IllegalAttachmentHost,
        IllegalTarget,
        InsufficientLife,
        InsufficientMana,
        InvalidActivatedSourceZone,
        InvalidBottomCount,
        InvalidCommanderSeatCount,
        InvalidLibraryCardChoice,
        InvalidManaColor,
        InvalidPayLifeChoice,
        InvalidRevealCardChoice,
        InvalidScryChoice,
        InvalidSeed,
        InvalidTargetPlayer,
        InvalidTrustedInput,
        InvalidXValue,
        LandPlayLimitReached,
        LibraryCardChoiceRequired,
        LibraryCardNotFound,
        ManaColorChoiceRequired,
        MulliganAlreadyDeclared,
        MulliganLimitReached,
        MultipleBlockersUnsupported,
        NotActivePlayer,
        NotCastableLand,
        NotCommander,
        NotCommanderOwner,
        NotDeclaringAttackers,
        NotDeclaringBlockers,
        NotDefendingPlayer,
        NotDrawStep,
        NotLand,
        NotMainPhase,
        NotPriorityPlayer,
        ObjectNotAttachment,
        ObjectNotInHand,
        ObjectNotOnBattlefield,
        ObjectTapped,
        OpeningHandAlreadyKept,
        OpeningHandBottomingNotPending,
        OpeningHandBottomingPending,
        PlayerLost,
        SelfAttack,
        SetupDeclarationOutOfOrder,
        SetupPhaseClosed,
        SetupPhaseOpen,
        SnapshotDigestMismatch,
        StackNotEmpty,
        StaleGameState,
        StepBudgetExhausted,
        SummoningSick,
        TargetMissing,
        TargetPlayerRequired,
        TargetRequired,
        UnauthorizedViewer,
        UnexpectedActionArgs,
        UnexpectedTargets,
        UnknownActivatedAbility,
        UnknownAttacker,
        UnknownCommanderDesignation,
        UnknownDefendingPlayer,
        UnknownManaAbility,
        UnknownPlayer,
        UnsupportedAction,
        UnsupportedActivatedSourceCost,
        UnsupportedActivatedSourceZone,
        UnsupportedAttachmentHost,
        UnsupportedCast,
        UnsupportedCastSourceZone,
        UnsupportedCommanderCardType,
        UnsupportedManaAbilityCondition,
        UnsupportedManaCost,
        UnsupportedTargetRequirement,
        XValueRequired,
    ]);
}
