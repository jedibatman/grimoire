defmodule Grimoire.Mtg.Rules.Capabilities.SelectedManaSources do
  @moduledoc """
  Exact-name mana source capabilities for selected Commander-deck coverage.

  This provider intentionally only claims cards whose current rules text is
  fully represented by the executable mana-ability schema. Sources with
  damage/life-loss costs, spend restrictions, conditional mana, additional
  activated abilities, or currently unmodeled static text remain unsupported
  until the matching engine primitive exists.
  """

  @behaviour Grimoire.Mtg.Rules.CapabilityProvider

  alias Grimoire.Mtg.Rules.{CardCapability, CatalogCardSnapshot}

  @fixed_tap_sources %{
    "Ancient Den" => [%{color: "W", amount: 1}],
    "Great Furnace" => [%{color: "R", amount: 1}],
    "Seat of the Synod" => [%{color: "U", amount: 1}],
    "Tree of Tales" => [%{color: "G", amount: 1}],
    "Vault of Whispers" => [%{color: "B", amount: 1}]
  }

  @commander_identity_sources %{
    "Command Tower" => [%{color: :commander_identity_choice, amount: 1}]
  }

  @generic_cost_tap_sources %{
    "Azorius Signet" => [%{color: "W", amount: 1}, %{color: "U", amount: 1}],
    "Boros Signet" => [%{color: "R", amount: 1}, %{color: "W", amount: 1}],
    "Desolate Mire" => [%{color: "W", amount: 1}, %{color: "B", amount: 1}],
    "Dimir Signet" => [%{color: "U", amount: 1}, %{color: "B", amount: 1}],
    "Golgari Signet" => [%{color: "B", amount: 1}, %{color: "G", amount: 1}],
    "Gruul Signet" => [%{color: "R", amount: 1}, %{color: "G", amount: 1}],
    "Izzet Signet" => [%{color: "U", amount: 1}, %{color: "R", amount: 1}],
    "Orzhov Signet" => [%{color: "W", amount: 1}, %{color: "B", amount: 1}],
    "Overflowing Basin" => [%{color: "G", amount: 1}, %{color: "U", amount: 1}],
    "Rakdos Signet" => [%{color: "B", amount: 1}, %{color: "R", amount: 1}],
    "Selesnya Signet" => [%{color: "G", amount: 1}, %{color: "W", amount: 1}],
    "Simic Signet" => [%{color: "G", amount: 1}, %{color: "U", amount: 1}],
    "Viridescent Bog" => [%{color: "B", amount: 1}, %{color: "G", amount: 1}]
  }

  @creature_tap_sources %{
    "Elvish Mystic" => %{
      mana_costs: ["{G}"],
      oracle_text: "{T}: Add {G}.",
      power: "1",
      produces: [%{color: "G", amount: 1}],
      subtypes: ["Elf", "Druid"],
      toughness: "1"
    }
  }

  @static_mana_sources %{
    "Thought Vessel" => %{
      effects: [%{type: :no_maximum_hand_size}],
      mana_costs: ["{2}"],
      oracle_text: "You have no maximum hand size.\n{T}: Add {C}.",
      produces: [%{color: "C", amount: 1}],
      type_line: "Artifact"
    }
  }

  @tapped_choice_lands %{
    "Haunted Mire" => %{
      oracle_text: "({T}: Add {B} or {G}.)\nThis land enters tapped.",
      produces: [%{color: :choice, choices: ["B", "G"], amount: 1}],
      subtypes: ["Swamp", "Forest"],
      type_line: "Land — Swamp Forest"
    }
  }

  @doc """
  Returns a supported capability for exact mana sources the engine can execute.
  """
  def for_snapshot(%CatalogCardSnapshot{} = snapshot) do
    cond do
      not structurally_authored?(snapshot) ->
        nil

      produces = Map.get(@fixed_tap_sources, snapshot.name) ->
        supported_mana_source(snapshot, produces)

      produces = Map.get(@commander_identity_sources, snapshot.name) ->
        supported_mana_source(snapshot, produces)

      produces = Map.get(@generic_cost_tap_sources, snapshot.name) ->
        supported_mana_source(snapshot, produces, %{tap: true, mana: %{generic: 1}})

      source = Map.get(@creature_tap_sources, snapshot.name) ->
        supported_creature_mana_source(snapshot, source)

      source = Map.get(@static_mana_sources, snapshot.name) ->
        supported_static_mana_source(snapshot, source)

      source = Map.get(@tapped_choice_lands, snapshot.name) ->
        supported_tapped_choice_land(snapshot, source)

      true ->
        nil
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

  defp supported_mana_source(%CatalogCardSnapshot{} = snapshot, produces, cost \\ %{tap: true}) do
    supported_mana_source(snapshot, produces, cost, [])
  end

  defp supported_creature_mana_source(%CatalogCardSnapshot{} = snapshot, source) do
    if exact_creature_source?(snapshot, source) do
      supported_mana_source(snapshot, source.produces, %{tap: true}, [
        %{
          type: :creature_characteristics,
          power: source.power,
          toughness: source.toughness
        }
      ])
    end
  end

  defp supported_static_mana_source(%CatalogCardSnapshot{} = snapshot, source) do
    if exact_static_mana_source?(snapshot, source) do
      supported_mana_source(snapshot, source.produces, %{tap: true}, source.effects)
    end
  end

  defp supported_tapped_choice_land(%CatalogCardSnapshot{} = snapshot, source) do
    if exact_tapped_choice_land?(snapshot, source) do
      supported_mana_source(snapshot, source.produces, %{tap: true}, [%{type: :enters_tapped}])
    end
  end

  defp exact_creature_source?(%CatalogCardSnapshot{} = snapshot, source) do
    exact_creature_identity?(snapshot, source) and
      exact_creature_cost_and_stats?(snapshot, source) and
      exact_creature_text?(snapshot, source.oracle_text)
  end

  defp exact_creature_identity?(%CatalogCardSnapshot{} = snapshot, source) do
    snapshot.layout in [nil, "normal"] and
      snapshot.supertypes == [] and
      snapshot.card_types == ["Creature"] and
      snapshot.subtypes == source.subtypes and
      snapshot.keywords == []
  end

  defp exact_creature_cost_and_stats?(%CatalogCardSnapshot{} = snapshot, source) do
    snapshot.mana_costs == source.mana_costs and
      snapshot.power == source.power and
      snapshot.toughness == source.toughness
  end

  defp exact_creature_text?(%CatalogCardSnapshot{} = snapshot, oracle_text) do
    snapshot.oracle_text == oracle_text and single_face_text_covered?(snapshot, oracle_text)
  end

  defp exact_static_mana_source?(%CatalogCardSnapshot{} = snapshot, source) do
    snapshot.layout == "normal" and
      snapshot.type_line == source.type_line and
      snapshot.supertypes == [] and
      snapshot.card_types == ["Artifact"] and
      snapshot.subtypes == [] and
      snapshot.keywords == [] and
      snapshot.mana_costs == source.mana_costs and
      exact_static_mana_text?(snapshot, source.oracle_text)
  end

  defp exact_static_mana_text?(%CatalogCardSnapshot{} = snapshot, oracle_text) do
    snapshot.oracle_text == oracle_text and single_face_text_covered?(snapshot, oracle_text)
  end

  defp exact_tapped_choice_land?(%CatalogCardSnapshot{} = snapshot, source) do
    snapshot.layout == "normal" and
      snapshot.type_line == source.type_line and
      snapshot.supertypes == [] and
      snapshot.card_types == ["Land"] and
      snapshot.subtypes == source.subtypes and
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

  defp supported_mana_source(
         %CatalogCardSnapshot{} = snapshot,
         produces,
         cost,
         effects
       ) do
    %CardCapability{
      oracle_card_id: snapshot.oracle_card_id,
      name: snapshot.name,
      support_status: :supported,
      type_line: snapshot.type_line,
      supertypes: snapshot.supertypes,
      card_types: snapshot.card_types,
      mana_costs: snapshot.mana_costs,
      color_identity: snapshot.color_identity,
      abilities: [
        %{
          type: :mana_ability,
          timing: :mana,
          cost: cost,
          produces: produces
        }
      ],
      effects: effects
    }
  end
end
