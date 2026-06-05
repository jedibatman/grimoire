defmodule Grimoire.Mtg.Rules.Capabilities.ForestSearchSpells do
  @moduledoc """
  Exact Forest-search spell capabilities for selected Commander-deck coverage.

  This provider only claims whole-card search spells whose current text is
  fully represented by the rules engine's library-search-to-battlefield effect.
  """

  @behaviour Grimoire.Mtg.Rules.CapabilityProvider

  alias Grimoire.Mtg.Rules.{CardCapability, CatalogCardSnapshot}

  @forest_search_spells %{
    "Nature's Lore" => %{
      mana_costs: ["{1}{G}"],
      oracle_text:
        "Search your library for a Forest card, put that card onto the battlefield, then shuffle."
    },
    "Three Visits" => %{
      mana_costs: ["{1}{G}"],
      oracle_text:
        "Search your library for a Forest card, put that card onto the battlefield, then shuffle."
    }
  }

  @doc """
  Returns supported capabilities for exact Forest-search spells the engine can execute.
  """
  def for_snapshot(%CatalogCardSnapshot{} = snapshot) do
    with true <- structurally_authored?(snapshot),
         source when not is_nil(source) <- Map.get(@forest_search_spells, snapshot.name),
         true <- exact_forest_search_spell?(snapshot, source) do
      supported_forest_search_spell(snapshot, source)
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

  defp exact_forest_search_spell?(%CatalogCardSnapshot{} = snapshot, source) do
    snapshot.layout == "normal" and
      snapshot.type_line == "Sorcery" and
      snapshot.supertypes == [] and
      snapshot.card_types == ["Sorcery"] and
      snapshot.subtypes == [] and
      snapshot.keywords == [] and
      snapshot.mana_costs == source.mana_costs and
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

  defp supported_forest_search_spell(%CatalogCardSnapshot{} = snapshot, _source) do
    %CardCapability{
      oracle_card_id: snapshot.oracle_card_id,
      name: snapshot.name,
      support_status: :supported,
      type_line: snapshot.type_line,
      supertypes: snapshot.supertypes,
      card_types: snapshot.card_types,
      mana_costs: snapshot.mana_costs,
      color_identity: snapshot.color_identity,
      effects: [
        %{
          type: :search_library_to_battlefield,
          selector: %{type: :land_subtype, land_subtypes: ["Forest"]},
          enters: :untapped,
          shuffle: true
        }
      ]
    }
  end
end
