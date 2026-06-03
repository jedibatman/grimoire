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
  @mana_cost_keys [:tap]
  @mana_entry_keys [:amount, :color]
  @mana_choice_entry_keys [:amount, :choices, :color]
  @creature_characteristics_keys [:power, :toughness, :type]
  @enters_tapped_keys [:type]
  @draw_cards_keys [:amount, :recipient, :type]
  @damage_keys [:amount, :target, :type]
  @targeted_effect_keys [:target, :type]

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
      not exact_keys?(ability, @mana_ability_keys) ->
        {:error, :unsupported_mana_ability_shape}

      Map.get(ability, :timing) != :mana ->
        {:error, :invalid_mana_timing}

      not valid_cost?(Map.get(ability, :cost)) ->
        {:error, :invalid_mana_cost}

      not valid_mana_entries?(Map.get(ability, :produces)) ->
        {:error, :invalid_mana_production}

      not single_selectable_mana_entry?(Map.get(ability, :produces)) ->
        {:error, :unsupported_mana_choice_shape}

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

  defp validate_effect(%{type: :draw_cards} = effect) do
    cond do
      not exact_keys?(effect, @draw_cards_keys) ->
        {:error, :unsupported_draw_cards_shape}

      not positive_integer?(Map.get(effect, :amount)) ->
        {:error, :invalid_draw_amount}

      Map.get(effect, :recipient) != :controller ->
        {:error, :invalid_draw_recipient}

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

  defp validate_effect(%{type: :destroy} = effect) do
    cond do
      not exact_keys?(effect, @targeted_effect_keys) ->
        {:error, :unsupported_destroy_shape}

      Map.get(effect, :target) != :creature ->
        {:error, :invalid_destroy_target}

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

  defp valid_cost?(%{tap: true} = cost), do: exact_keys?(cost, @mana_cost_keys)
  defp valid_cost?(_cost), do: false

  defp valid_mana_entries?([_entry | _rest] = entries),
    do: Enum.all?(entries, &valid_mana_entry?/1)

  defp valid_mana_entries?(_entries), do: false

  defp valid_mana_entry?(%{color: :commander_identity_choice, amount: amount} = entry) do
    exact_keys?(entry, @mana_entry_keys) and positive_integer?(amount)
  end

  defp valid_mana_entry?(%{color: :choice, amount: amount, choices: choices} = entry) do
    exact_keys?(entry, @mana_choice_entry_keys) and positive_integer?(amount) and
      valid_mana_choices?(choices)
  end

  defp valid_mana_entry?(%{color: color, amount: amount} = entry) do
    exact_keys?(entry, @mana_entry_keys) and color in @mana_colors and positive_integer?(amount)
  end

  defp valid_mana_entry?(_entry), do: false

  defp valid_mana_choices?([_choice | _rest] = choices) do
    Enum.all?(choices, &(&1 in @colored_mana_colors)) and choices == Enum.uniq(choices)
  end

  defp valid_mana_choices?(_choices), do: false

  defp single_selectable_mana_entry?(produces) when is_list(produces) do
    selectable_count =
      Enum.count(produces, fn entry ->
        Map.get(entry, :color) in [:choice, :commander_identity_choice]
      end)

    selectable_count <= 1
  end

  defp single_selectable_mana_entry?(_produces), do: false

  defp exact_keys?(map, expected_keys) when is_map(map) do
    MapSet.new(Map.keys(map)) == MapSet.new(expected_keys)
  end

  defp exact_keys?(_map, _expected_keys), do: false

  defp integer_stat?(value) when is_binary(value) do
    case Integer.parse(value) do
      {_integer, ""} -> true
      _parse_failure -> false
    end
  end

  defp integer_stat?(_value), do: false

  defp positive_integer?(value), do: is_integer(value) and value > 0
end
