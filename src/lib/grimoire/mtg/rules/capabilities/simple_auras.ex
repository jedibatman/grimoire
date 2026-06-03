defmodule Grimoire.Mtg.Rules.Capabilities.SimpleAuras do
  @moduledoc """
  Conservative capabilities for exact static Auras that enchant creatures.

  The provider only claims cards whose entire rules text is represented by an
  `Enchant creature` target plus fixed attached-host modifiers already consumed
  by the rules engine. Auras with triggers, graveyard text, protection, goad,
  activated abilities, variable values, control restrictions, or replacement
  text stay unsupported.
  """

  @behaviour Grimoire.Mtg.Rules.CapabilityProvider

  alias Grimoire.Mtg.Rules.{CardCapability, CatalogCardSnapshot}

  @ordinary_layouts [nil, "normal"]
  @supported_keywords %{
    "defender" => :defender,
    "flying" => :flying,
    "reach" => :reach,
    "vigilance" => :vigilance
  }

  @doc """
  Returns a supported capability for an exact simple creature Aura.
  """
  def for_snapshot(%CatalogCardSnapshot{} = snapshot) do
    with true <- eligible_aura?(snapshot),
         {:ok, effects} <- aura_effects(snapshot.oracle_text) do
      supported(snapshot, effects)
    else
      _not_supported -> nil
    end
  end

  defp eligible_aura?(%CatalogCardSnapshot{} = snapshot) do
    structurally_authored?(snapshot) and
      snapshot.layout in @ordinary_layouts and
      snapshot.card_types == ["Enchantment"] and
      "Aura" in snapshot.subtypes and
      cast_cost_authored?(snapshot) and
      single_faced?(snapshot) and
      supported_keyword_list?(snapshot.keywords) and
      not blank?(snapshot.oracle_text)
  end

  defp structurally_authored?(%CatalogCardSnapshot{
         support_status: :unsupported,
         unsupported_reasons: reasons
       }) do
    Enum.sort(reasons) == [:capability_not_authored]
  end

  defp structurally_authored?(%CatalogCardSnapshot{support_status: :supported}), do: true
  defp structurally_authored?(_snapshot), do: false

  defp cast_cost_authored?(%CatalogCardSnapshot{mana_costs: mana_costs}) do
    Enum.any?(mana_costs, &(is_binary(&1) and String.trim(&1) != ""))
  end

  defp single_faced?(%CatalogCardSnapshot{} = snapshot) do
    length(snapshot.face_names) <= 1 and length(snapshot.face_oracle_texts) <= 1
  end

  defp supported_keyword_list?(keywords) do
    keywords
    |> List.wrap()
    |> Enum.all?(&(&1 == "Enchant"))
  end

  defp aura_effects(text) when is_binary(text) do
    case text |> String.split("\n") |> Enum.map(&String.trim/1) |> Enum.reject(&(&1 == "")) do
      ["Enchant creature" | modifier_lines] when modifier_lines != [] ->
        aura_modifier_effects(modifier_lines)

      _text ->
        :error
    end
  end

  defp aura_effects(_text), do: :error

  defp aura_modifier_effects(modifier_lines) do
    case collect_modifier_effects(modifier_lines) do
      {:ok, modifier_effects} ->
        {:ok,
         [
           %{type: :attachment, target: :creature}
           | compact_modifier_effects(modifier_effects)
         ]}

      :error ->
        :error
    end
  end

  defp collect_modifier_effects(modifier_lines) do
    Enum.reduce_while(modifier_lines, {:ok, []}, fn line, {:ok, effects} ->
      case modifier_effects(line) do
        {:ok, line_effects} -> {:cont, {:ok, effects ++ line_effects}}
        :error -> {:halt, :error}
      end
    end)
  end

  defp modifier_effects(line) do
    with :error <- power_toughness_effect(line),
         :error <- keyword_effect(line) do
      combined_modifier_effects(line)
    end
  end

  defp power_toughness_effect(line) do
    case Regex.run(~r/^Enchanted creature gets ([+-]\d+)\/([+-]\d+)\.$/, line) do
      [_match, power_delta, toughness_delta] ->
        {:ok, [power_toughness_modifier(power_delta, toughness_delta)]}

      _no_match ->
        :error
    end
  end

  defp keyword_effect(line) do
    case Regex.run(~r/^Enchanted creature has (defender|flying|reach|vigilance)\.$/, line) do
      [_match, keyword] ->
        {:ok, [keyword_modifier([Map.fetch!(@supported_keywords, keyword)])]}

      _no_match ->
        :error
    end
  end

  defp combined_modifier_effects(line) do
    case Regex.run(
           ~r/^Enchanted creature gets ([+-]\d+)\/([+-]\d+) and has (defender|flying|reach|vigilance)\.$/,
           line
         ) do
      [_match, power_delta, toughness_delta, keyword] ->
        {:ok,
         [
           power_toughness_modifier(power_delta, toughness_delta),
           keyword_modifier([Map.fetch!(@supported_keywords, keyword)])
         ]}

      _no_match ->
        :error
    end
  end

  defp compact_modifier_effects(effects) do
    {keyword_effects, other_effects} =
      Enum.split_with(effects, &(&1.layer == :keyword))

    keywords =
      keyword_effects
      |> Enum.flat_map(& &1.add_keywords)
      |> Enum.uniq()

    other_effects ++
      if keywords == [] do
        []
      else
        [keyword_modifier(keywords)]
      end
  end

  defp power_toughness_modifier(power_delta, toughness_delta) do
    %{
      type: :continuous_modifier,
      layer: :power_toughness,
      duration: :static,
      applies_to: :attached_host,
      power_delta: parse_delta!(power_delta),
      toughness_delta: parse_delta!(toughness_delta)
    }
  end

  defp keyword_modifier(keywords) do
    %{
      type: :continuous_modifier,
      layer: :keyword,
      duration: :static,
      applies_to: :attached_host,
      add_keywords: keywords
    }
  end

  defp parse_delta!(value) do
    {integer, ""} = Integer.parse(value)
    integer
  end

  defp blank?(nil), do: true
  defp blank?(value) when is_binary(value), do: String.trim(value) == ""
  defp blank?(_value), do: false

  defp supported(%CatalogCardSnapshot{} = snapshot, effects) do
    %CardCapability{
      oracle_card_id: snapshot.oracle_card_id,
      name: snapshot.name,
      support_status: :supported,
      type_line: snapshot.type_line,
      supertypes: snapshot.supertypes,
      card_types: snapshot.card_types,
      mana_costs: snapshot.mana_costs,
      color_identity: snapshot.color_identity,
      effects: effects
    }
  end
end
