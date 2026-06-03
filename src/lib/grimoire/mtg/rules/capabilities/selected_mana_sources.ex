defmodule Grimoire.Mtg.Rules.Capabilities.SelectedManaSources do
  @moduledoc """
  Exact-name mana source capabilities for selected Commander-deck coverage.

  This provider intentionally only claims cards whose current rules text is
  fully represented by the executable mana-ability schema. Sources with
  entered-tapped text, pay-life costs, spend restrictions, conditional mana,
  additional activated abilities, or currently unmodeled static text remain
  unsupported until the matching engine primitive exists.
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

  defp supported_mana_source(%CatalogCardSnapshot{} = snapshot, produces) do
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
          cost: %{tap: true},
          produces: produces
        }
      ],
      effects: []
    }
  end
end
