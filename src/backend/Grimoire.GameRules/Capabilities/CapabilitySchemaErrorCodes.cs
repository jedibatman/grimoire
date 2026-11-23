using System.Collections.Immutable;
using Grimoire.GameRules.Canonical;

namespace Grimoire.GameRules.Capabilities;

/// <summary>
/// The closed set of semantic capability-schema error codes. Shape errors (unknown kinds, extra or
/// missing fields, and empty slots) are not codes here: the closed ability and effect records cannot
/// express the first three, and <see cref="CapabilitySchema.Validate"/> rejects an empty slot as an
/// invalid argument.
/// </summary>
public static class CapabilitySchemaErrorCodes
{
    public const string InvalidManaCost = "invalid_mana_cost";

    public const string InvalidManaProduction = "invalid_mana_production";

    public const string InvalidManaAbilityCondition = "invalid_mana_ability_condition";

    public const string UnsupportedManaChoiceShape = "unsupported_mana_choice_shape";

    public const string InvalidManaAbilityEffect = "invalid_mana_ability_effect";

    public const string InvalidActivatedZone = "invalid_activated_zone";

    public const string InvalidActivatedAbilityCost = "invalid_activated_ability_cost";

    public const string InvalidActivatedAbilityEffect = "invalid_activated_ability_effect";

    public const string UnsupportedKeywordAbility = "unsupported_keyword_ability";

    public const string UnsupportedTriggerEvent = "unsupported_trigger_event";

    public const string UnsupportedTriggerSource = "unsupported_trigger_source";

    public const string UnsupportedTriggerEffect = "unsupported_trigger_effect";

    public const string InvalidCreatureCharacteristics = "invalid_creature_characteristics";

    public const string UnsupportedConditionalEntersTappedShape = "unsupported_conditional_enters_tapped_shape";

    public const string UnsupportedCostReductionScope = "unsupported_cost_reduction_scope";

    public const string InvalidCostReductionAmount = "invalid_cost_reduction_amount";

    public const string UnsupportedSearchLibraryToBattlefieldShape = "unsupported_search_library_to_battlefield_shape";

    public const string UnsupportedStaticUntapScope = "unsupported_static_untap_scope";

    public const string UnsupportedStaticUntapTiming = "unsupported_static_untap_timing";

    public const string UnsupportedContinuousModifierDuration = "unsupported_continuous_modifier_duration";

    public const string UnsupportedContinuousModifierApplication = "unsupported_continuous_modifier_application";

    public const string UnsupportedContinuousModifierKeyword = "unsupported_continuous_modifier_keyword";

    public const string EmptyContinuousModifier = "empty_continuous_modifier";

    public const string UnsupportedAttachmentTarget = "unsupported_attachment_target";

    public const string InvalidDrawAmount = "invalid_draw_amount";

    public const string InvalidDrawRecipient = "invalid_draw_recipient";

    public const string InvalidDrawTarget = "invalid_draw_target";

    public const string UnsupportedScryAmount = "unsupported_scry_amount";

    public const string UnsupportedExileGraveyardTarget = "unsupported_exile_graveyard_target";

    public const string InvalidLoseLifeAmount = "invalid_lose_life_amount";

    public const string InvalidLoseLifeRecipient = "invalid_lose_life_recipient";

    /// <summary>A spell damage effect names a fixed recipient or no target kind.</summary>
    public const string UnsupportedDamageShape = "unsupported_damage_shape";

    public const string InvalidDamageAmount = "invalid_damage_amount";

    public const string InvalidDamageTarget = "invalid_damage_target";

    public const string InvalidUntapTarget = "invalid_untap_target";

    public const string InvalidDynamicDamageAmount = "invalid_dynamic_damage_amount";

    public const string InvalidDynamicDamageScope = "invalid_dynamic_damage_scope";

    public const string InvalidDestroyTarget = "invalid_destroy_target";

    public const string InvalidExileTarget = "invalid_exile_target";

    public const string InvalidExileLifeGain = "invalid_exile_life_gain";

    /// <summary>A sweeper carries both a life-gain rider and a regeneration marker.</summary>
    public const string UnsupportedDestroyAllCreaturesShape = "unsupported_destroy_all_creatures_shape";

    public const string InvalidDestroyAllCreaturesScope = "invalid_destroy_all_creatures_scope";

    public const string InvalidDestroyAllCreaturesLifeGain = "invalid_destroy_all_creatures_life_gain";

    public const string InvalidDestroyAllCreaturesRegeneration = "invalid_destroy_all_creatures_regeneration";

    public const string InvalidCounterSpellTarget = "invalid_counter_spell_target";

    /// <summary>Every code in the set.</summary>
    public static ImmutableSortedSet<string> All { get; } = SortedKeyed.SetFrom(
    [
        InvalidManaCost,
        InvalidManaProduction,
        InvalidManaAbilityCondition,
        UnsupportedManaChoiceShape,
        InvalidManaAbilityEffect,
        InvalidActivatedZone,
        InvalidActivatedAbilityCost,
        InvalidActivatedAbilityEffect,
        UnsupportedKeywordAbility,
        UnsupportedTriggerEvent,
        UnsupportedTriggerSource,
        UnsupportedTriggerEffect,
        InvalidCreatureCharacteristics,
        UnsupportedConditionalEntersTappedShape,
        UnsupportedCostReductionScope,
        InvalidCostReductionAmount,
        UnsupportedSearchLibraryToBattlefieldShape,
        UnsupportedStaticUntapScope,
        UnsupportedStaticUntapTiming,
        UnsupportedContinuousModifierDuration,
        UnsupportedContinuousModifierApplication,
        UnsupportedContinuousModifierKeyword,
        EmptyContinuousModifier,
        UnsupportedAttachmentTarget,
        InvalidDrawAmount,
        InvalidDrawRecipient,
        InvalidDrawTarget,
        UnsupportedScryAmount,
        UnsupportedExileGraveyardTarget,
        InvalidLoseLifeAmount,
        InvalidLoseLifeRecipient,
        UnsupportedDamageShape,
        InvalidDamageAmount,
        InvalidDamageTarget,
        InvalidUntapTarget,
        InvalidDynamicDamageAmount,
        InvalidDynamicDamageScope,
        InvalidDestroyTarget,
        InvalidExileTarget,
        InvalidExileLifeGain,
        UnsupportedDestroyAllCreaturesShape,
        InvalidDestroyAllCreaturesScope,
        InvalidDestroyAllCreaturesLifeGain,
        InvalidDestroyAllCreaturesRegeneration,
        InvalidCounterSpellTarget,
    ]);
}
