defmodule Grimoire.Mtg.Rules.CapabilitySchema do
  @moduledoc """
  Validates the executable shape of supported card capabilities.

  This schema is intentionally limited to mechanics the rules engine currently
  knows how to consume. Unsupported capability records pass through validation
  unchanged so they remain visible to readiness and coverage reports.
  """

  alias Grimoire.Mtg.Rules.CardCapability

  @mana_colors ["W", "U", "B", "R", "G", "C"]
  @colored_mana_colors ["W", "U", "B", "R", "G"]
  @mana_ability_keys [:cost, :produces, :timing, :type]
  @mana_ability_with_condition_keys [:condition, :cost, :produces, :timing, :type]
  @mana_ability_with_effects_keys [:cost, :effects, :produces, :timing, :type]
  @mana_ability_condition_with_effects_keys [
    :condition,
    :cost,
    :effects,
    :produces,
    :timing,
    :type
  ]
  @mana_ability_damage_effect_keys [:amount, :recipient, :type]
  @mana_ability_condition_keys [:min_lands, :type]
  @mana_cost_keys [:life, :mana, :tap]
  @activated_ability_keys [:cost, :effects, :timing, :type]
  @activated_ability_keys_with_zone [:cost, :effects, :timing, :type, :zone]
  @activated_ability_cost_keys [:discard_self, :life, :mana, :sacrifice_self, :tap]
  @search_library_to_battlefield_keys [:enters, :selector, :shuffle, :type]
  @search_library_to_battlefield_untap_keys [:enters, :selector, :shuffle, :type, :untap_if]
  @search_selector_keys [:type]
  @search_selector_land_subtype_keys [:land_subtypes, :type]
  @search_untap_condition_keys [:min_lands, :type]
  @mana_entry_keys [:amount, :color]
  @mana_restricted_entry_keys [:amount, :color, :restriction]
  @mana_choice_entry_keys [:amount, :choices, :color]
  @mana_choice_restricted_entry_keys [:amount, :choices, :color, :restriction]
  @mana_restriction_keys [:card_types, :type]
  @keyword_ability_keys [:keyword, :type]
  @triggered_ability_keys [:effect, :event, :source, :type]
  @combat_keywords [:defender, :flying, :reach, :vigilance]
  @creature_characteristics_keys [:power, :toughness, :type]
  @enters_tapped_keys [:type]
  @enters_tapped_unless_basic_lands_keys [:min_lands, :type]
  @enters_tapped_unless_land_subtype_keys [:land_subtypes, :type]
  @enters_tapped_unless_other_lands_keys [:min_lands, :type]
  @enters_tapped_unless_opponents_lands_keys [:min_lands, :type]
  @enters_tapped_unless_pay_life_keys [:life, :type]
  @enters_tapped_unless_reveal_land_subtype_keys [:land_subtypes, :type]
  @indestructible_keys [:type]
  @no_maximum_hand_size_keys [:type]
  @cost_reduction_keys [:amount, :scope, :type]
  @cost_reduction_amount_keys [:generic]
  @static_untap_keys [:scope, :timing, :type]
  @continuous_keyword_modifier_keys [:add_keywords, :applies_to, :duration, :layer, :type]
  @continuous_pt_modifier_keys [
    :applies_to,
    :duration,
    :layer,
    :power_delta,
    :toughness_delta,
    :type
  ]
  @draw_cards_keys [:amount, :recipient, :type]
  @target_player_draw_cards_keys [:amount, :recipient, :target, :type]
  @scry_keys [:amount, :type]
  @exile_graveyard_keys [:target, :type]
  @lose_life_keys [:amount, :recipient, :type]
  @damage_keys [:amount, :target, :type]
  @untap_keys [:target, :type]
  @dynamic_damage_keys [:amount, :scope, :type]
  @destroy_all_creatures_keys [:scope, :type]
  @destroy_all_creatures_life_gain_keys [:controller_life_gain_per_destroyed, :scope, :type]
  @destroy_all_creatures_regeneration_keys [:regeneration, :scope, :type]
  @attachment_keys [:target, :type]
  @targeted_effect_keys [:target, :type]
  @targeted_exile_life_gain_keys [:target, :target_controller_gains_life, :type]

  @doc """
  Validates a capability record.

  Returns `:ok` for unsupported records and supported records with known
  executable ability/effect shapes. Returns detailed error maps for supported
  records that would otherwise mark unsupported or partial behavior as
  executable.
  """
  def validate(%CardCapability{support_status: :supported} = capability) do
    errors =
      []
      |> validate_collection(:abilities, capability.abilities, &validate_ability/1)
      |> validate_collection(:effects, capability.effects, &validate_effect/1)

    case errors do
      [] -> :ok
      errors -> {:error, Enum.reverse(errors)}
    end
  end

  def validate(%CardCapability{}), do: :ok

  defp validate_collection(errors, field, values, validator) when is_list(values) do
    values
    |> Enum.with_index()
    |> Enum.reduce(errors, fn {value, index}, errors ->
      case validator.(value) do
        :ok -> errors
        {:error, reason} -> [%{field: field, index: index, reason: reason} | errors]
      end
    end)
  end

  defp validate_collection(errors, field, _values, _validator) do
    [%{field: field, index: nil, reason: :not_a_list} | errors]
  end

  defp validate_ability(%{type: :mana_ability} = ability) do
    cond do
      not valid_mana_ability_keys?(ability) ->
        {:error, :unsupported_mana_ability_shape}

      Map.get(ability, :timing) != :mana ->
        {:error, :invalid_mana_timing}

      not valid_cost?(Map.get(ability, :cost)) ->
        {:error, :invalid_mana_cost}

      not valid_mana_entries?(Map.get(ability, :produces)) ->
        {:error, :invalid_mana_production}

      not valid_mana_ability_condition?(Map.get(ability, :condition)) ->
        {:error, :invalid_mana_ability_condition}

      not single_selectable_mana_entry?(Map.get(ability, :produces)) ->
        {:error, :unsupported_mana_choice_shape}

      not valid_mana_ability_effects?(Map.get(ability, :effects, [])) ->
        {:error, :invalid_mana_ability_effect}

      true ->
        :ok
    end
  end

  defp validate_ability(%{type: :activated_ability} = ability) do
    cond do
      not activated_ability_keys?(ability) ->
        {:error, :unsupported_activated_ability_shape}

      Map.get(ability, :timing) != :activated ->
        {:error, :invalid_activated_timing}

      not valid_activated_zone?(Map.get(ability, :zone, :battlefield)) ->
        {:error, :invalid_activated_zone}

      not valid_activated_cost?(Map.get(ability, :cost)) ->
        {:error, :invalid_activated_ability_cost}

      not valid_activated_cost_for_zone?(
        Map.get(ability, :zone, :battlefield),
        Map.get(ability, :cost)
      ) ->
        {:error, :invalid_activated_ability_cost}

      not valid_activated_ability_effects?(Map.get(ability, :effects)) ->
        {:error, :invalid_activated_ability_effect}

      true ->
        :ok
    end
  end

  defp validate_ability(%{type: :keyword_ability} = ability) do
    cond do
      not exact_keys?(ability, @keyword_ability_keys) ->
        {:error, :unsupported_keyword_ability_shape}

      Map.get(ability, :keyword) not in @combat_keywords ->
        {:error, :unsupported_keyword_ability}

      true ->
        :ok
    end
  end

  defp validate_ability(%{type: :triggered_ability} = ability) do
    cond do
      not exact_keys?(ability, @triggered_ability_keys) ->
        {:error, :unsupported_triggered_ability_shape}

      Map.get(ability, :event) != :enters_battlefield ->
        {:error, :unsupported_trigger_event}

      Map.get(ability, :source) != :self ->
        {:error, :unsupported_trigger_source}

      not supported_trigger_effect?(Map.get(ability, :effect)) ->
        {:error, :unsupported_trigger_effect}

      true ->
        :ok
    end
  end

  defp validate_ability(%{type: type}) when is_atom(type),
    do: {:error, {:unsupported_ability, type}}

  defp validate_ability(_ability), do: {:error, :invalid_ability_shape}

  defp validate_effect(%{type: :creature_characteristics} = effect) do
    cond do
      not exact_keys?(effect, @creature_characteristics_keys) ->
        {:error, :unsupported_creature_characteristics_shape}

      not integer_stat?(Map.get(effect, :power)) or
          not integer_stat?(Map.get(effect, :toughness)) ->
        {:error, :invalid_creature_characteristics}

      true ->
        :ok
    end
  end

  defp validate_effect(%{type: :enters_tapped} = effect) do
    if exact_keys?(effect, @enters_tapped_keys) do
      :ok
    else
      {:error, :unsupported_enters_tapped_shape}
    end
  end

  defp validate_effect(%{type: :enters_tapped_unless_controller_controls_land_subtype} = effect) do
    if exact_keys?(effect, @enters_tapped_unless_land_subtype_keys) and
         valid_basic_land_subtype_pair?(Map.get(effect, :land_subtypes)) do
      :ok
    else
      {:error, :unsupported_conditional_enters_tapped_shape}
    end
  end

  defp validate_effect(%{type: :enters_tapped_unless_controller_controls_basic_lands} = effect) do
    if exact_keys?(effect, @enters_tapped_unless_basic_lands_keys) and
         Map.get(effect, :min_lands) == 2 do
      :ok
    else
      {:error, :unsupported_conditional_enters_tapped_shape}
    end
  end

  defp validate_effect(%{type: :enters_tapped_unless_controller_controls_other_lands} = effect) do
    if exact_keys?(effect, @enters_tapped_unless_other_lands_keys) and
         Map.get(effect, :min_lands) == 2 do
      :ok
    else
      {:error, :unsupported_conditional_enters_tapped_shape}
    end
  end

  defp validate_effect(%{type: :enters_tapped_unless_opponents_control_lands} = effect) do
    if exact_keys?(effect, @enters_tapped_unless_opponents_lands_keys) and
         Map.get(effect, :min_lands) == 8 do
      :ok
    else
      {:error, :unsupported_conditional_enters_tapped_shape}
    end
  end

  defp validate_effect(%{type: :enters_tapped_unless_pays_life} = effect) do
    if exact_keys?(effect, @enters_tapped_unless_pay_life_keys) and Map.get(effect, :life) == 2 do
      :ok
    else
      {:error, :unsupported_conditional_enters_tapped_shape}
    end
  end

  defp validate_effect(%{type: :enters_tapped_unless_reveals_land_subtype} = effect) do
    if exact_keys?(effect, @enters_tapped_unless_reveal_land_subtype_keys) and
         valid_basic_land_subtype_pair?(Map.get(effect, :land_subtypes)) do
      :ok
    else
      {:error, :unsupported_conditional_enters_tapped_shape}
    end
  end

  defp validate_effect(%{type: :no_maximum_hand_size} = effect) do
    if exact_keys?(effect, @no_maximum_hand_size_keys) do
      :ok
    else
      {:error, :unsupported_no_maximum_hand_size_shape}
    end
  end

  defp validate_effect(%{type: :indestructible} = effect) do
    if exact_keys?(effect, @indestructible_keys) do
      :ok
    else
      {:error, :unsupported_indestructible_shape}
    end
  end

  defp validate_effect(%{type: :cost_reduction} = effect) do
    cond do
      not exact_keys?(effect, @cost_reduction_keys) ->
        {:error, :unsupported_cost_reduction_shape}

      Map.get(effect, :scope) not in [:controller_artifact_spells, :controller_aura_spells] ->
        {:error, :unsupported_cost_reduction_scope}

      not valid_cost_reduction_amount?(Map.get(effect, :amount)) ->
        {:error, :invalid_cost_reduction_amount}

      true ->
        :ok
    end
  end

  defp validate_effect(%{type: :search_library_to_battlefield} = effect) do
    if valid_forest_search_spell_effect?(effect) do
      :ok
    else
      {:error, :unsupported_search_library_to_battlefield_shape}
    end
  end

  defp validate_effect(%{type: :static_untap} = effect) do
    cond do
      not exact_keys?(effect, @static_untap_keys) ->
        {:error, :unsupported_static_untap_shape}

      Map.get(effect, :scope) != :controller_artifacts ->
        {:error, :unsupported_static_untap_scope}

      Map.get(effect, :timing) != :each_other_player_untap_step ->
        {:error, :unsupported_static_untap_timing}

      true ->
        :ok
    end
  end

  defp validate_effect(%{type: :continuous_modifier, layer: :power_toughness} = effect) do
    cond do
      not exact_keys?(effect, @continuous_pt_modifier_keys) ->
        {:error, :unsupported_continuous_power_toughness_modifier_shape}

      Map.get(effect, :duration) != :static ->
        {:error, :unsupported_continuous_modifier_duration}

      Map.get(effect, :applies_to) != :attached_host ->
        {:error, :unsupported_continuous_modifier_application}

      not integer_delta?(Map.get(effect, :power_delta)) or
          not integer_delta?(Map.get(effect, :toughness_delta)) ->
        {:error, :invalid_continuous_modifier_delta}

      Map.get(effect, :power_delta) == 0 and Map.get(effect, :toughness_delta) == 0 ->
        {:error, :empty_continuous_modifier}

      true ->
        :ok
    end
  end

  defp validate_effect(%{type: :continuous_modifier, layer: :keyword} = effect) do
    cond do
      not exact_keys?(effect, @continuous_keyword_modifier_keys) ->
        {:error, :unsupported_continuous_keyword_modifier_shape}

      Map.get(effect, :duration) != :static ->
        {:error, :unsupported_continuous_modifier_duration}

      Map.get(effect, :applies_to) != :attached_host ->
        {:error, :unsupported_continuous_modifier_application}

      not valid_continuous_modifier_keywords?(Map.get(effect, :add_keywords)) ->
        {:error, :unsupported_continuous_modifier_keyword}

      Map.get(effect, :add_keywords) == [] ->
        {:error, :empty_continuous_modifier}

      true ->
        :ok
    end
  end

  defp validate_effect(%{type: :continuous_modifier}) do
    {:error, :unsupported_continuous_modifier_layer}
  end

  defp validate_effect(%{type: :attachment} = effect) do
    cond do
      not exact_keys?(effect, @attachment_keys) ->
        {:error, :unsupported_attachment_shape}

      Map.get(effect, :target) != :creature ->
        {:error, :unsupported_attachment_target}

      true ->
        :ok
    end
  end

  defp validate_effect(%{type: :draw_cards} = effect) do
    cond do
      exact_keys?(effect, @draw_cards_keys) ->
        validate_controller_draw_effect(effect)

      exact_keys?(effect, @target_player_draw_cards_keys) ->
        validate_target_player_draw_effect(effect)

      not positive_integer?(Map.get(effect, :amount)) ->
        {:error, :invalid_draw_amount}

      true ->
        {:error, :unsupported_draw_cards_shape}
    end
  end

  defp validate_effect(%{type: :scry} = effect) do
    cond do
      not exact_keys?(effect, @scry_keys) ->
        {:error, :unsupported_scry_shape}

      Map.get(effect, :amount) != 1 ->
        {:error, :unsupported_scry_amount}

      true ->
        :ok
    end
  end

  defp validate_effect(%{type: :exile_graveyard} = effect) do
    cond do
      not exact_keys?(effect, @exile_graveyard_keys) ->
        {:error, :unsupported_exile_graveyard_shape}

      Map.get(effect, :target) != :player ->
        {:error, :unsupported_exile_graveyard_target}

      true ->
        :ok
    end
  end

  defp validate_effect(%{type: :lose_life} = effect) do
    cond do
      not exact_keys?(effect, @lose_life_keys) ->
        {:error, :unsupported_lose_life_shape}

      not positive_integer?(Map.get(effect, :amount)) ->
        {:error, :invalid_lose_life_amount}

      Map.get(effect, :recipient) != :controller ->
        {:error, :invalid_lose_life_recipient}

      true ->
        :ok
    end
  end

  defp validate_effect(%{type: :damage} = effect) do
    cond do
      not exact_keys?(effect, @damage_keys) ->
        {:error, :unsupported_damage_shape}

      not positive_integer?(Map.get(effect, :amount)) ->
        {:error, :invalid_damage_amount}

      Map.get(effect, :target) != :any_target ->
        {:error, :invalid_damage_target}

      true ->
        :ok
    end
  end

  defp validate_effect(%{type: :untap} = effect) do
    cond do
      not exact_keys?(effect, @untap_keys) ->
        {:error, :unsupported_untap_shape}

      Map.get(effect, :target) != :artifact ->
        {:error, :invalid_untap_target}

      true ->
        :ok
    end
  end

  defp validate_effect(%{type: :dynamic_damage} = effect) do
    cond do
      not exact_keys?(effect, @dynamic_damage_keys) ->
        {:error, :unsupported_dynamic_damage_shape}

      Map.get(effect, :amount) != :creatures_on_battlefield ->
        {:error, :invalid_dynamic_damage_amount}

      Map.get(effect, :scope) != :all_creatures ->
        {:error, :invalid_dynamic_damage_scope}

      true ->
        :ok
    end
  end

  defp validate_effect(%{type: :destroy} = effect) do
    cond do
      not exact_keys?(effect, @targeted_effect_keys) ->
        {:error, :unsupported_destroy_shape}

      Map.get(effect, :target) not in [:creature, :artifact_enchantment_or_planeswalker] ->
        {:error, :invalid_destroy_target}

      true ->
        :ok
    end
  end

  defp validate_effect(%{type: :exile} = effect) do
    cond do
      not targeted_exile_keys?(effect) ->
        {:error, :unsupported_exile_shape}

      Map.get(effect, :target) not in [:creature, :nonland_permanent] ->
        {:error, :invalid_exile_target}

      not valid_targeted_exile_life_gain?(effect) ->
        {:error, :invalid_exile_life_gain}

      true ->
        :ok
    end
  end

  defp validate_effect(%{type: :destroy_all_creatures} = effect) do
    cond do
      not destroy_all_creatures_keys?(effect) ->
        {:error, :unsupported_destroy_all_creatures_shape}

      not valid_destroy_all_creatures_scope?(effect) ->
        {:error, :invalid_destroy_all_creatures_scope}

      not valid_destroy_all_creatures_life_gain?(effect) ->
        {:error, :invalid_destroy_all_creatures_life_gain}

      not valid_destroy_all_creatures_regeneration?(effect) ->
        {:error, :invalid_destroy_all_creatures_regeneration}

      true ->
        :ok
    end
  end

  defp validate_effect(%{type: :counter_spell} = effect) do
    cond do
      not exact_keys?(effect, @targeted_effect_keys) ->
        {:error, :unsupported_counter_spell_shape}

      Map.get(effect, :target) != :spell ->
        {:error, :invalid_counter_spell_target}

      true ->
        :ok
    end
  end

  defp validate_effect(%{type: type}) when is_atom(type),
    do: {:error, {:unsupported_effect, type}}

  defp validate_effect(_effect), do: {:error, :invalid_effect_shape}

  defp validate_controller_draw_effect(effect) do
    cond do
      not positive_integer?(Map.get(effect, :amount)) ->
        {:error, :invalid_draw_amount}

      Map.get(effect, :recipient) != :controller ->
        {:error, :invalid_draw_recipient}

      true ->
        :ok
    end
  end

  defp validate_target_player_draw_effect(effect) do
    cond do
      Map.get(effect, :recipient) != :target_player ->
        {:error, :invalid_draw_recipient}

      Map.get(effect, :target) not in [:opponent_player, :player] ->
        {:error, :invalid_draw_target}

      Map.get(effect, :target) == :opponent_player and
          not positive_integer?(Map.get(effect, :amount)) ->
        {:error, :invalid_draw_amount}

      Map.get(effect, :target) == :player and Map.get(effect, :amount) != :x ->
        {:error, :invalid_draw_amount}

      true ->
        :ok
    end
  end

  defp targeted_exile_keys?(effect) do
    exact_keys?(effect, @targeted_effect_keys) or
      exact_keys?(effect, @targeted_exile_life_gain_keys)
  end

  defp valid_targeted_exile_life_gain?(effect) do
    case Map.fetch(effect, :target_controller_gains_life) do
      {:ok, value} -> value == :power and Map.get(effect, :target) == :creature
      :error -> true
    end
  end

  defp destroy_all_creatures_keys?(effect) do
    exact_keys?(effect, @destroy_all_creatures_keys) or
      exact_keys?(effect, @destroy_all_creatures_life_gain_keys) or
      exact_keys?(effect, @destroy_all_creatures_regeneration_keys)
  end

  defp valid_destroy_all_creatures_scope?(effect),
    do: Map.get(effect, :scope) in [:all_creatures, :unenchanted_creatures]

  defp valid_destroy_all_creatures_life_gain?(effect) do
    case Map.fetch(effect, :controller_life_gain_per_destroyed) do
      :error -> true
      {:ok, value} -> positive_integer?(value)
    end
  end

  defp valid_destroy_all_creatures_regeneration?(%{
         scope: :unenchanted_creatures,
         regeneration: :prevented
       }),
       do: true

  defp valid_destroy_all_creatures_regeneration?(%{scope: :unenchanted_creatures}), do: false
  defp valid_destroy_all_creatures_regeneration?(%{regeneration: value}), do: value == :prevented
  defp valid_destroy_all_creatures_regeneration?(_effect), do: true

  defp valid_cost?(%{tap: true} = cost) do
    valid_keys_subset?(cost, @mana_cost_keys) and
      valid_activation_mana_cost?(Map.get(cost, :mana)) and
      valid_life_cost?(Map.get(cost, :life))
  end

  defp valid_cost?(_cost), do: false

  defp valid_activation_mana_cost?(nil), do: true

  defp valid_activation_mana_cost?(cost) when is_map(cost) do
    valid_keys_subset?(cost, [:white, :blue, :black, :red, :green, :colorless, :generic]) and
      Enum.all?(cost, fn {_key, amount} -> non_negative_integer?(amount) end) and
      Enum.any?(cost, fn {_key, amount} -> amount > 0 end)
  end

  defp valid_activation_mana_cost?(_cost), do: false

  defp valid_life_cost?(nil), do: true
  defp valid_life_cost?(amount), do: positive_integer?(amount)

  defp valid_activated_life_cost?(nil), do: true
  defp valid_activated_life_cost?(:commander_color_identity_count), do: true
  defp valid_activated_life_cost?(amount), do: positive_integer?(amount)

  defp valid_activated_cost?(cost) when is_map(cost) do
    valid_keys_subset?(cost, @activated_ability_cost_keys) and
      valid_activated_tap_cost?(cost) and
      valid_activated_sacrifice_self_cost?(cost) and
      valid_activated_discard_self_cost?(cost) and
      valid_activated_non_tap_cost?(cost) and
      valid_activation_mana_cost?(Map.get(cost, :mana)) and
      valid_activated_life_cost?(Map.get(cost, :life))
  end

  defp valid_activated_cost?(_cost), do: false

  defp valid_activated_cost_for_zone?(:hand, cost) when is_map(cost) do
    not Map.get(cost, :tap, false) and
      not Map.get(cost, :sacrifice_self, false) and
      Map.get(cost, :discard_self, false) == true and
      valid_activated_hand_discard_mana_cost?(Map.get(cost, :mana))
  end

  defp valid_activated_cost_for_zone?(:battlefield, cost) when is_map(cost) do
    not Map.get(cost, :discard_self, false)
  end

  defp valid_activated_cost_for_zone?(_zone, _cost), do: false

  defp valid_activated_hand_discard_mana_cost?(%{generic: generic} = cost),
    do: exact_keys?(cost, [:generic]) and positive_integer?(generic)

  defp valid_activated_hand_discard_mana_cost?(_cost), do: false

  defp valid_activated_tap_cost?(%{tap: value}), do: value == true
  defp valid_activated_tap_cost?(_cost), do: true

  defp valid_activated_sacrifice_self_cost?(%{sacrifice_self: value}), do: value == true
  defp valid_activated_sacrifice_self_cost?(_cost), do: true

  defp valid_activated_discard_self_cost?(%{discard_self: value}), do: value == true
  defp valid_activated_discard_self_cost?(_cost), do: true

  defp valid_activated_non_tap_cost?(%{sacrifice_self: true}), do: true
  defp valid_activated_non_tap_cost?(%{discard_self: true}), do: true
  defp valid_activated_non_tap_cost?(%{mana: mana}) when not is_nil(mana), do: true
  defp valid_activated_non_tap_cost?(_cost), do: false

  defp valid_cost_reduction_amount?(%{generic: amount} = amount_map) do
    exact_keys?(amount_map, @cost_reduction_amount_keys) and positive_integer?(amount)
  end

  defp valid_cost_reduction_amount?(_amount), do: false

  defp valid_mana_entries?([_entry | _rest] = entries),
    do: Enum.all?(entries, &valid_mana_entry?/1)

  defp valid_mana_entries?(_entries), do: false

  defp valid_mana_entry?(%{color: :commander_identity_choice, amount: amount} = entry) do
    valid_mana_entry_keys?(entry) and positive_integer?(amount) and
      valid_mana_restriction?(Map.get(entry, :restriction))
  end

  defp valid_mana_entry?(%{color: :opponent_land_choice, amount: amount} = entry) do
    valid_mana_entry_keys?(entry) and positive_integer?(amount) and
      valid_mana_restriction?(Map.get(entry, :restriction))
  end

  defp valid_mana_entry?(%{color: :choice, amount: amount, choices: choices} = entry) do
    valid_mana_choice_entry_keys?(entry) and positive_integer?(amount) and
      valid_mana_choices?(choices) and valid_mana_restriction?(Map.get(entry, :restriction))
  end

  defp valid_mana_entry?(%{color: color, amount: amount} = entry) do
    valid_mana_entry_keys?(entry) and color in @mana_colors and positive_integer?(amount) and
      valid_mana_restriction?(Map.get(entry, :restriction))
  end

  defp valid_mana_entry?(_entry), do: false

  defp valid_mana_entry_keys?(entry) do
    exact_keys?(entry, @mana_entry_keys) or exact_keys?(entry, @mana_restricted_entry_keys)
  end

  defp valid_mana_choice_entry_keys?(entry) do
    exact_keys?(entry, @mana_choice_entry_keys) or
      exact_keys?(entry, @mana_choice_restricted_entry_keys)
  end

  defp valid_mana_restriction?(nil), do: true

  defp valid_mana_restriction?(
         %{type: :cast_card_type, card_types: [_ | _] = card_types} = restriction
       ) do
    exact_keys?(restriction, @mana_restriction_keys) and
      Enum.all?(card_types, &valid_card_type?/1)
  end

  defp valid_mana_restriction?(_restriction), do: false

  defp valid_mana_choices?([_choice | _rest] = choices) do
    Enum.all?(choices, &(&1 in @colored_mana_colors)) and choices == Enum.uniq(choices)
  end

  defp valid_mana_choices?(_choices), do: false

  defp valid_mana_ability_keys?(ability) do
    exact_keys?(ability, @mana_ability_keys) or
      exact_keys?(ability, @mana_ability_with_condition_keys) or
      exact_keys?(ability, @mana_ability_with_effects_keys) or
      exact_keys?(ability, @mana_ability_condition_with_effects_keys)
  end

  defp valid_mana_ability_condition?(nil), do: true

  defp valid_mana_ability_condition?(
         %{type: :controller_controls_lands, min_lands: min_lands} = condition
       ) do
    exact_keys?(condition, @mana_ability_condition_keys) and positive_integer?(min_lands)
  end

  defp valid_mana_ability_condition?(_condition), do: false

  defp valid_basic_land_subtype_pair?(subtypes) when is_list(subtypes) do
    length(subtypes) == 2 and
      subtypes == Enum.uniq(subtypes) and
      Enum.all?(subtypes, &(&1 in ["Plains", "Island", "Swamp", "Mountain", "Forest"]))
  end

  defp valid_basic_land_subtype_pair?(_subtypes), do: false

  defp valid_mana_ability_effects?(effects) when is_list(effects) do
    Enum.all?(effects, &valid_mana_ability_effect?/1)
  end

  defp valid_mana_ability_effects?(_effects), do: false

  defp valid_mana_ability_effect?(%{type: :damage, amount: 1, recipient: :controller} = effect) do
    exact_keys?(effect, @mana_ability_damage_effect_keys)
  end

  defp valid_mana_ability_effect?(_effect), do: false

  defp valid_activated_ability_effects?([_effect | _rest] = effects) do
    Enum.all?(effects, &valid_activated_ability_effect?/1)
  end

  defp valid_activated_ability_effects?(_effects), do: false

  defp valid_activated_ability_effect?(%{type: :search_library_to_battlefield} = effect) do
    valid_search_library_to_battlefield_effect?(effect)
  end

  defp valid_activated_ability_effect?(%{type: :scry} = effect) do
    validate_effect(effect) == :ok
  end

  defp valid_activated_ability_effect?(%{type: :draw_cards} = effect) do
    valid_ability_draw_effect?(effect)
  end

  defp valid_activated_ability_effect?(%{type: :untap} = effect) do
    validate_effect(effect) == :ok
  end

  defp valid_activated_ability_effect?(_effect), do: false

  defp valid_search_library_to_battlefield_effect?(effect) do
    search_library_to_battlefield_keys?(effect) and
      valid_search_selector?(Map.get(effect, :selector)) and
      Map.get(effect, :enters) in [:tapped, :untapped] and
      Map.get(effect, :shuffle) == true and
      valid_search_untap_condition?(Map.get(effect, :untap_if))
  end

  defp valid_forest_search_spell_effect?(effect) do
    exact_keys?(effect, @search_library_to_battlefield_keys) and
      Map.get(effect, :selector) == %{type: :land_subtype, land_subtypes: ["Forest"]} and
      Map.get(effect, :enters) == :untapped and
      Map.get(effect, :shuffle) == true
  end

  defp search_library_to_battlefield_keys?(effect) do
    exact_keys?(effect, @search_library_to_battlefield_keys) or
      exact_keys?(effect, @search_library_to_battlefield_untap_keys)
  end

  defp valid_search_selector?(%{type: :basic_land} = selector),
    do: exact_keys?(selector, @search_selector_keys)

  defp valid_search_selector?(%{type: :land_subtype, land_subtypes: subtypes} = selector) do
    exact_keys?(selector, @search_selector_land_subtype_keys) and
      subtypes == ["Plains", "Island"]
  end

  defp valid_search_selector?(_selector), do: false

  defp valid_search_untap_condition?(nil), do: true

  defp valid_search_untap_condition?(
         %{type: :controller_controls_lands, min_lands: min_lands} = condition
       ) do
    exact_keys?(condition, @search_untap_condition_keys) and positive_integer?(min_lands)
  end

  defp valid_search_untap_condition?(_condition), do: false

  defp valid_continuous_modifier_keywords?(keywords) when is_list(keywords) do
    Enum.all?(keywords, &(&1 in @combat_keywords)) and keywords == Enum.uniq(keywords)
  end

  defp valid_continuous_modifier_keywords?(_keywords), do: false

  defp supported_trigger_effect?(%{type: :draw_cards} = effect) do
    valid_ability_draw_effect?(effect)
  end

  defp supported_trigger_effect?(%{type: :scry} = effect) do
    validate_effect(effect) == :ok
  end

  defp supported_trigger_effect?(%{type: :exile_graveyard} = effect) do
    validate_effect(effect) == :ok
  end

  defp supported_trigger_effect?(_effect), do: false

  defp valid_ability_draw_effect?(
         %{type: :draw_cards, amount: amount, recipient: :controller} = effect
       ) do
    exact_keys?(effect, @draw_cards_keys) and positive_integer?(amount)
  end

  defp valid_ability_draw_effect?(_effect), do: false

  defp single_selectable_mana_entry?(produces) when is_list(produces) do
    selectable_count =
      Enum.count(produces, fn entry ->
        Map.get(entry, :color) in [:choice, :commander_identity_choice, :opponent_land_choice]
      end)

    selectable_count <= 1
  end

  defp single_selectable_mana_entry?(_produces), do: false

  defp activated_ability_keys?(ability) do
    exact_keys?(ability, @activated_ability_keys) or
      exact_keys?(ability, @activated_ability_keys_with_zone)
  end

  defp valid_activated_zone?(zone), do: zone in [:battlefield, :hand]

  defp exact_keys?(map, expected_keys) when is_map(map) do
    MapSet.new(Map.keys(map)) == MapSet.new(expected_keys)
  end

  defp exact_keys?(_map, _expected_keys), do: false

  defp valid_keys_subset?(map, expected_keys) when is_map(map) do
    map
    |> Map.keys()
    |> MapSet.new()
    |> MapSet.subset?(MapSet.new(expected_keys))
  end

  defp integer_stat?(value) when is_binary(value) do
    case Integer.parse(value) do
      {_integer, ""} -> true
      _parse_failure -> false
    end
  end

  defp integer_stat?(_value), do: false

  defp valid_card_type?(value), do: is_binary(value) and value != ""
  defp integer_delta?(value), do: is_integer(value)
  defp non_negative_integer?(value), do: is_integer(value) and value >= 0
  defp positive_integer?(value), do: is_integer(value) and value > 0
end
