defmodule Grimoire.Mtg.Rules.Capabilities.BasicLandSearchers do
  @moduledoc """
  Exact creature sacrifice-to-basic-land search capabilities.

  This provider only claims whole-card creature searchers whose current text is
  fully represented by the existing activated sacrifice and basic-land search
  primitives.
  """

  @behaviour Grimoire.Mtg.Rules.CapabilityProvider

  alias Grimoire.Mtg.Rules.{CardCapability, CatalogCardSnapshot}

  @basic_land_searchers %{
    "Sakura-Tribe Elder" => %{
      mana_costs: ["{1}{G}"],
      oracle_text:
        "Sacrifice this creature: Search your library for a basic land card, put that card onto the battlefield tapped, then shuffle.",
      power: "1",
      subtypes: ["Snake", "Shaman"],
      toughness: "1",
      type_line: "Creature — Snake Shaman"
    }
  }

  @doc """
  Returns supported capabilities for exact creature basic-land searchers.
  """
  def for_snapshot(%CatalogCardSnapshot{} = snapshot) do
    with true <- structurally_authored?(snapshot),
         source when not is_nil(source) <- Map.get(@basic_land_searchers, snapshot.name),
         true <- exact_basic_land_searcher?(snapshot, source) do
      supported_basic_land_searcher(snapshot, source)
    else
      _no_match -> nil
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

  defp exact_basic_land_searcher?(%CatalogCardSnapshot{} = snapshot, source) do
    exact_creature_shape?(snapshot, source) and
      exact_creature_stats?(snapshot, source) and
      exact_card_text?(snapshot, source)
  end

  defp exact_creature_shape?(%CatalogCardSnapshot{} = snapshot, source) do
    snapshot.layout == "normal" and
      snapshot.type_line == source.type_line and
      snapshot.supertypes == [] and
      snapshot.card_types == ["Creature"] and
      snapshot.subtypes == source.subtypes and
      snapshot.keywords == [] and
      snapshot.mana_costs == source.mana_costs
  end

  defp exact_creature_stats?(%CatalogCardSnapshot{} = snapshot, source) do
    snapshot.power == source.power and snapshot.toughness == source.toughness
  end

  defp exact_card_text?(%CatalogCardSnapshot{} = snapshot, source) do
    snapshot.oracle_text == source.oracle_text and
      single_face_text_covered?(snapshot, source.oracle_text)
  end

  defp single_face_text_covered?(%CatalogCardSnapshot{} = snapshot, oracle_text) do
    length(snapshot.face_names) <= 1 and
      Enum.all?(snapshot.face_oracle_texts, fn face ->
        face_text = Map.get(face, :oracle_text, Map.get(face, "oracle_text"))
        blank?(face_text) or face_text == oracle_text
      end)
  end

  defp blank?(nil), do: true
  defp blank?(value) when is_binary(value), do: String.trim(value) == ""
  defp blank?(_value), do: false

  defp supported_basic_land_searcher(%CatalogCardSnapshot{} = snapshot, source) do
    %CardCapability{
      oracle_card_id: snapshot.oracle_card_id,
      name: snapshot.name,
      support_status: :supported,
      type_line: snapshot.type_line,
      supertypes: snapshot.supertypes,
      card_types: snapshot.card_types,
      subtypes: snapshot.subtypes,
      mana_costs: snapshot.mana_costs,
      color_identity: snapshot.color_identity,
      abilities: [activated_search_ability()],
      effects: [
        %{
          type: :creature_characteristics,
          power: source.power,
          toughness: source.toughness
        }
      ]
    }
  end

  defp activated_search_ability do
    %{
      type: :activated_ability,
      timing: :activated,
      cost: %{sacrifice_self: true},
      effects: [
        %{
          type: :search_library_to_battlefield,
          selector: %{type: :basic_land},
          enters: :tapped,
          shuffle: true
        }
      ]
    }
  end
end
