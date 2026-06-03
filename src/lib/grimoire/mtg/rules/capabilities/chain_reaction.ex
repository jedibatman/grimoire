defmodule Grimoire.Mtg.Rules.Capabilities.ChainReaction do
  @moduledoc """
  Exact `Chain Reaction` capability support.

  The provider claims only the current whole-card Oracle text for Chain Reaction.
  Other dynamic damage spells remain unsupported until each effect shape is
  modeled explicitly.
  """

  @behaviour Grimoire.Mtg.Rules.CapabilityProvider

  alias Grimoire.Mtg.Rules.{CardCapability, CatalogCardSnapshot}

  @oracle_text "Chain Reaction deals X damage to each creature, where X is the number of creatures on the battlefield."

  @doc """
  Returns a supported capability for exact `Chain Reaction` snapshots.
  """
  def for_snapshot(%CatalogCardSnapshot{name: "Chain Reaction"} = snapshot) do
    if exact_chain_reaction?(snapshot) do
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
            type: :dynamic_damage,
            amount: :creatures_on_battlefield,
            scope: :all_creatures
          }
        ]
      }
    end
  end

  def for_snapshot(%CatalogCardSnapshot{}), do: nil

  defp exact_chain_reaction?(%CatalogCardSnapshot{} = snapshot) do
    structurally_authored?(snapshot) and
      exact_chain_reaction_shape?(snapshot) and
      exact_chain_reaction_text?(snapshot)
  end

  defp exact_chain_reaction_shape?(%CatalogCardSnapshot{} = snapshot) do
    snapshot.type_line == "Sorcery" and
      snapshot.card_types == ["Sorcery"] and
      snapshot.mana_costs == ["{2}{R}{R}"] and
      snapshot.layout == "normal" and
      snapshot.supertypes == [] and
      snapshot.subtypes == [] and
      snapshot.keywords == []
  end

  defp exact_chain_reaction_text?(%CatalogCardSnapshot{} = snapshot) do
    snapshot.oracle_text == @oracle_text and single_face_text_covered?(snapshot)
  end

  defp structurally_authored?(%CatalogCardSnapshot{
         support_status: :unsupported,
         unsupported_reasons: reasons
       }) do
    Enum.sort(reasons) == [:capability_not_authored]
  end

  defp structurally_authored?(%CatalogCardSnapshot{support_status: :supported}), do: true
  defp structurally_authored?(_snapshot), do: false

  defp single_face_text_covered?(%CatalogCardSnapshot{} = snapshot) do
    length(snapshot.face_names) <= 1 and
      Enum.all?(snapshot.face_oracle_texts, fn face ->
        face_text = Map.get(face, :oracle_text, Map.get(face, "oracle_text"))
        blank?(face_text) or face_text == @oracle_text
      end)
  end

  defp blank?(nil), do: true
  defp blank?(value) when is_binary(value), do: String.trim(value) == ""
  defp blank?(_value), do: false
end
