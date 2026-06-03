defmodule Grimoire.Mtg.Rules.Capabilities.OrdinaryPermanents do
  @moduledoc """
  Conservative capabilities for permanents with no executable rules text.

  This provider only claims nonland permanents whose current snapshot has no
  Oracle text, no face text, no keywords, and no layout or subtype that implies
  unmodeled behavior. Creature support is limited to fixed integer printed
  power and toughness.
  """

  @behaviour Grimoire.Mtg.Rules.CapabilityProvider

  alias Grimoire.Mtg.Rules.{CardCapability, CatalogCardSnapshot}

  @ordinary_layouts [nil, "normal"]
  @initial_exact_names ["Grizzly Bears"]
  @permanent_card_types ["Artifact", "Creature", "Enchantment"]
  @nonpermanent_card_types ["Instant", "Land", "Sorcery"]
  @unmodeled_supertypes ["Legendary"]
  @unmodeled_subtypes ["Aura", "Equipment", "Fortification", "Vehicle"]

  @doc """
  Returns a supported capability for a textless nonland permanent.
  """
  def for_snapshot(%CatalogCardSnapshot{} = snapshot) do
    if eligible_ordinary_permanent?(snapshot) do
      support_ordinary_permanent(snapshot)
    end
  end

  defp eligible_ordinary_permanent?(%CatalogCardSnapshot{} = snapshot) do
    structurally_authored?(snapshot) and
      snapshot.name not in @initial_exact_names and
      ordinary_permanent?(snapshot) and
      cast_cost_authored?(snapshot) and
      single_faced?(snapshot) and
      textless?(snapshot) and
      snapshot.keywords == [] and
      not unmodeled_supertype?(snapshot) and
      not unmodeled_subtype?(snapshot)
  end

  defp support_ordinary_permanent(%CatalogCardSnapshot{} = snapshot) do
    cond do
      creature?(snapshot) and fixed_integer_stats?(snapshot) ->
        supported(snapshot,
          effects: [
            %{
              type: :creature_characteristics,
              power: snapshot.power,
              toughness: snapshot.toughness
            }
          ]
        )

      creature?(snapshot) ->
        nil

      true ->
        supported(snapshot)
    end
  end

  defp structurally_authored?(%CatalogCardSnapshot{
         support_status: :unsupported,
         unsupported_reasons: reasons
       }) do
    Enum.sort(reasons) == [:capability_not_authored]
  end

  defp structurally_authored?(%CatalogCardSnapshot{support_status: :supported}), do: true
  defp structurally_authored?(_snapshot), do: false

  defp ordinary_permanent?(%CatalogCardSnapshot{} = snapshot) do
    snapshot.layout in @ordinary_layouts and
      snapshot.card_types != [] and
      Enum.all?(snapshot.card_types, &(&1 in @permanent_card_types)) and
      not Enum.any?(snapshot.card_types, &(&1 in @nonpermanent_card_types))
  end

  defp cast_cost_authored?(%CatalogCardSnapshot{mana_costs: mana_costs}) do
    Enum.any?(mana_costs, &(is_binary(&1) and String.trim(&1) != ""))
  end

  defp single_faced?(%CatalogCardSnapshot{} = snapshot) do
    length(snapshot.face_names) <= 1 and length(snapshot.face_oracle_texts) <= 1
  end

  defp textless?(%CatalogCardSnapshot{} = snapshot) do
    blank?(snapshot.oracle_text) and
      Enum.all?(
        snapshot.face_oracle_texts,
        &blank?(Map.get(&1, :oracle_text, Map.get(&1, "oracle_text")))
      )
  end

  defp unmodeled_supertype?(%CatalogCardSnapshot{supertypes: supertypes}),
    do: Enum.any?(supertypes, &(&1 in @unmodeled_supertypes))

  defp unmodeled_subtype?(%CatalogCardSnapshot{subtypes: subtypes}),
    do: Enum.any?(subtypes, &(&1 in @unmodeled_subtypes))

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

  defp blank?(nil), do: true
  defp blank?(value) when is_binary(value), do: String.trim(value) == ""
  defp blank?(_value), do: false

  defp supported(%CatalogCardSnapshot{} = snapshot, attrs \\ []) do
    %CardCapability{
      oracle_card_id: snapshot.oracle_card_id,
      name: snapshot.name,
      support_status: :supported,
      type_line: snapshot.type_line,
      supertypes: snapshot.supertypes,
      card_types: snapshot.card_types,
      mana_costs: snapshot.mana_costs,
      color_identity: snapshot.color_identity,
      abilities: Keyword.get(attrs, :abilities, []),
      effects: Keyword.get(attrs, :effects, [])
    }
  end
end
