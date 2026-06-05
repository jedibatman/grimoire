defmodule Grimoire.Mtg.Rules.Capabilities.FetchLands do
  @moduledoc """
  Exact fetch-land capabilities for selected Commander-deck coverage.

  This provider only claims lands whose current text is fully represented by
  the activated ability and search-to-battlefield primitives.
  """

  @behaviour Grimoire.Mtg.Rules.CapabilityProvider

  alias Grimoire.Mtg.Rules.{CardCapability, CatalogCardSnapshot}

  @fetch_lands %{
    "Fabled Passage" => %{
      oracle_text:
        "{T}, Sacrifice this land: Search your library for a basic land card, put it onto the battlefield tapped, then shuffle. Then if you control four or more lands, untap that land.",
      cost: %{tap: true, sacrifice_self: true},
      selector: %{type: :basic_land},
      enters: :tapped,
      untap_if: %{type: :controller_controls_lands, min_lands: 4}
    },
    "Flooded Strand" => %{
      oracle_text:
        "{T}, Pay 1 life, Sacrifice this land: Search your library for a Plains or Island card, put it onto the battlefield, then shuffle.",
      cost: %{tap: true, sacrifice_self: true, life: 1},
      selector: %{type: :land_subtype, land_subtypes: ["Plains", "Island"]},
      enters: :untapped
    },
    "Terramorphic Expanse" => %{
      oracle_text:
        "{T}, Sacrifice this land: Search your library for a basic land card, put it onto the battlefield tapped, then shuffle.",
      cost: %{tap: true, sacrifice_self: true},
      selector: %{type: :basic_land},
      enters: :tapped
    }
  }

  @doc """
  Returns supported capabilities for exact fetch lands the engine can execute.
  """
  def for_snapshot(%CatalogCardSnapshot{} = snapshot) do
    with true <- structurally_authored?(snapshot),
         source when not is_nil(source) <- Map.get(@fetch_lands, snapshot.name),
         true <- exact_fetch_land?(snapshot, source) do
      supported_fetch_land(snapshot, source)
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

  defp exact_fetch_land?(%CatalogCardSnapshot{} = snapshot, source) do
    snapshot.layout == "normal" and
      snapshot.type_line == "Land" and
      snapshot.supertypes == [] and
      snapshot.card_types == ["Land"] and
      snapshot.subtypes == [] and
      snapshot.keywords == [] and
      snapshot.mana_costs == [] and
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

  defp supported_fetch_land(%CatalogCardSnapshot{} = snapshot, source) do
    %CardCapability{
      oracle_card_id: snapshot.oracle_card_id,
      name: snapshot.name,
      support_status: :supported,
      type_line: snapshot.type_line,
      supertypes: snapshot.supertypes,
      card_types: snapshot.card_types,
      mana_costs: snapshot.mana_costs,
      color_identity: snapshot.color_identity,
      abilities: [activated_search_ability(source)],
      effects: []
    }
  end

  defp activated_search_ability(source) do
    %{
      type: :activated_ability,
      timing: :activated,
      cost: source.cost,
      effects: [search_effect(source)]
    }
  end

  defp search_effect(source) do
    %{
      type: :search_library_to_battlefield,
      selector: source.selector,
      enters: source.enters,
      shuffle: true
    }
    |> maybe_put_untap_condition(source)
  end

  defp maybe_put_untap_condition(effect, %{untap_if: condition}),
    do: Map.put(effect, :untap_if, condition)

  defp maybe_put_untap_condition(effect, _source), do: effect
end
