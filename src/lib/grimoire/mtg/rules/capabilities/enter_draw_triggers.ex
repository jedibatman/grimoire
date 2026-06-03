defmodule Grimoire.Mtg.Rules.Capabilities.EnterDrawTriggers do
  @moduledoc """
  Conservative capabilities for exact self ETB card-draw triggers.

  This provider only claims nonland permanents whose whole rules text is a
  single no-choice, no-target draw trigger when that permanent enters the
  battlefield. Cards with additional text remain unsupported until every part of
  their rules text has an executable primitive.
  """

  @behaviour Grimoire.Mtg.Rules.CapabilityProvider

  alias Grimoire.Mtg.Rules.{CardCapability, CatalogCardSnapshot}

  @ordinary_layouts [nil, "normal"]
  @permanent_card_types ["Artifact", "Creature", "Enchantment"]
  @unmodeled_supertypes ["Legendary"]
  @unmodeled_subtypes ["Aura", "Equipment", "Fortification", "Vehicle"]

  @doc """
  Returns a supported capability for an exact self ETB draw trigger.
  """
  def for_snapshot(%CatalogCardSnapshot{} = snapshot) do
    with true <- eligible_permanent?(snapshot),
         {:ok, amount} <- trigger_draw_amount(snapshot) do
      supported(snapshot,
        abilities: [
          %{
            type: :triggered_ability,
            event: :enters_battlefield,
            source: :self,
            effect: %{type: :draw_cards, amount: amount, recipient: :controller}
          }
        ],
        effects: creature_effects(snapshot)
      )
    else
      _not_supported -> nil
    end
  end

  defp eligible_permanent?(%CatalogCardSnapshot{} = snapshot) do
    structurally_authored?(snapshot) and
      modeled_simple_permanent?(snapshot) and
      no_unmodeled_card_shape?(snapshot) and
      creature_stats_supported?(snapshot)
  end

  defp modeled_simple_permanent?(%CatalogCardSnapshot{} = snapshot) do
    snapshot.layout in @ordinary_layouts and
      snapshot.card_types != [] and
      Enum.all?(snapshot.card_types, &(&1 in @permanent_card_types)) and
      cast_cost_authored?(snapshot) and
      single_faced?(snapshot) and
      snapshot.keywords == []
  end

  defp no_unmodeled_card_shape?(%CatalogCardSnapshot{} = snapshot) do
    not unmodeled_supertype?(snapshot) and not unmodeled_subtype?(snapshot)
  end

  defp creature_stats_supported?(%CatalogCardSnapshot{} = snapshot) do
    not creature?(snapshot) or fixed_integer_stats?(snapshot)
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

  defp unmodeled_supertype?(%CatalogCardSnapshot{supertypes: supertypes}),
    do: Enum.any?(supertypes, &(&1 in @unmodeled_supertypes))

  defp unmodeled_subtype?(%CatalogCardSnapshot{subtypes: subtypes}),
    do: Enum.any?(subtypes, &(&1 in @unmodeled_subtypes))

  defp trigger_draw_amount(%CatalogCardSnapshot{} = snapshot) do
    with true <- blank_or_duplicate_face_texts?(snapshot),
         {:ok, subject} <- trigger_subject(snapshot),
         {:ok, amount} <- parse_trigger_draw_amount(snapshot.oracle_text, subject) do
      {:ok, amount}
    else
      _not_supported -> :error
    end
  end

  defp trigger_subject(%CatalogCardSnapshot{} = snapshot) do
    cond do
      "Creature" in snapshot.card_types -> {:ok, "this creature"}
      "Artifact" in snapshot.card_types -> {:ok, "this artifact"}
      "Enchantment" in snapshot.card_types -> {:ok, "this enchantment"}
      true -> :error
    end
  end

  defp parse_trigger_draw_amount(text, subject) when is_binary(text) do
    normalized = normalize_text(text)

    cond do
      normalized == "when #{subject} enters draw a card" -> {:ok, 1}
      normalized == "when #{subject} enters draw two cards" -> {:ok, 2}
      true -> :error
    end
  end

  defp parse_trigger_draw_amount(_text, _subject), do: :error

  defp blank_or_duplicate_face_texts?(%CatalogCardSnapshot{} = snapshot) do
    card_text = normalize_text(snapshot.oracle_text)

    Enum.all?(snapshot.face_oracle_texts, fn text ->
      face_text = Map.get(text, :oracle_text, Map.get(text, "oracle_text"))
      blank?(face_text) or normalize_text(face_text) == card_text
    end)
  end

  defp creature_effects(%CatalogCardSnapshot{} = snapshot) do
    if creature?(snapshot) do
      [
        %{
          type: :creature_characteristics,
          power: snapshot.power,
          toughness: snapshot.toughness
        }
      ]
    else
      []
    end
  end

  defp creature?(%CatalogCardSnapshot{card_types: card_types}), do: "Creature" in card_types

  defp fixed_integer_stats?(%CatalogCardSnapshot{} = snapshot) do
    integer_stat?(snapshot.power) and integer_stat?(snapshot.toughness)
  end

  defp integer_stat?(value) when is_binary(value) do
    case Integer.parse(value) do
      {_integer, ""} -> true
      _parse_failure -> false
    end
  end

  defp integer_stat?(_value), do: false

  defp normalize_text(nil), do: ""

  defp normalize_text(text) do
    text
    |> String.downcase()
    |> String.replace(~r/\([^)]*\)/u, " ")
    |> String.replace(~r/[^a-z0-9]+/u, " ")
    |> String.trim()
  end

  defp blank?(nil), do: true
  defp blank?(value) when is_binary(value), do: String.trim(value) == ""
  defp blank?(_value), do: false

  defp supported(%CatalogCardSnapshot{} = snapshot, attrs) do
    %CardCapability{
      oracle_card_id: snapshot.oracle_card_id,
      name: snapshot.name,
      support_status: :supported,
      type_line: snapshot.type_line,
      supertypes: snapshot.supertypes,
      card_types: snapshot.card_types,
      mana_costs: snapshot.mana_costs,
      color_identity: snapshot.color_identity,
      abilities: Keyword.fetch!(attrs, :abilities),
      effects: Keyword.fetch!(attrs, :effects)
    }
  end
end
