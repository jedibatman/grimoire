defmodule Grimoire.Mtg.Rules.InitialCapabilities do
  @moduledoc """
  Hand-authored capability records for the first deterministic simulation slice.

  This module deliberately recognizes only exact card names. It is not an
  Oracle-text parser and does not infer behavior from text.
  """

  alias Grimoire.Mtg.Rules.{CardCapability, CatalogCardSnapshot}

  @doc """
  Returns a hand-authored capability for an exact supported card snapshot.
  """
  def for_snapshot(%CatalogCardSnapshot{} = snapshot) do
    if structurally_authored?(snapshot) do
      capability_for_snapshot(snapshot)
    else
      nil
    end
  end

  defp capability_for_snapshot(%CatalogCardSnapshot{} = snapshot) do
    case snapshot.name do
      "Sol Ring" ->
        supported(snapshot,
          abilities: [
            %{
              type: :mana_ability,
              timing: :mana,
              cost: %{tap: true},
              produces: [%{color: "C", amount: 2}]
            }
          ]
        )

      "Arcane Signet" ->
        supported(snapshot,
          abilities: [
            %{
              type: :mana_ability,
              timing: :mana,
              cost: %{tap: true},
              produces: [%{color: :commander_identity_choice, amount: 1}]
            }
          ]
        )

      "Grizzly Bears" ->
        supported(snapshot,
          effects: [
            %{
              type: :creature_characteristics,
              power: snapshot.power,
              toughness: snapshot.toughness
            }
          ]
        )

      "Divination" ->
        supported(snapshot,
          effects: [
            %{
              type: :draw_cards,
              amount: 2,
              recipient: :controller
            }
          ]
        )

      "Lightning Bolt" ->
        unsupported(snapshot,
          reasons: [:target_selection_not_modeled],
          effects: [
            %{
              type: :damage,
              amount: 3,
              target: :any_target
            }
          ]
        )

      "Murder" ->
        unsupported(snapshot,
          reasons: [:target_selection_not_modeled],
          effects: [
            %{
              type: :destroy,
              target: :creature
            }
          ]
        )

      "Counterspell" ->
        unsupported(snapshot,
          reasons: [:target_selection_not_modeled],
          effects: [
            %{
              type: :counter_spell,
              target: :spell
            }
          ]
        )

      _name ->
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

  defp supported(%CatalogCardSnapshot{} = snapshot, attrs) do
    %CardCapability{
      oracle_card_id: snapshot.oracle_card_id,
      name: snapshot.name,
      support_status: :supported,
      abilities: Keyword.get(attrs, :abilities, []),
      effects: Keyword.get(attrs, :effects, [])
    }
  end

  defp unsupported(%CatalogCardSnapshot{} = snapshot, attrs) do
    %CardCapability{
      oracle_card_id: snapshot.oracle_card_id,
      name: snapshot.name,
      support_status: :unsupported,
      effects: Keyword.get(attrs, :effects, []),
      unsupported_reasons: Keyword.fetch!(attrs, :reasons)
    }
  end
end
