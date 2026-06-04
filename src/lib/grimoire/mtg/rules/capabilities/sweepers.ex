defmodule Grimoire.Mtg.Rules.Capabilities.Sweepers do
  @moduledoc """
  Exact sweeper capabilities for selected Commander coverage.

  This provider only claims whole-card sweeper text whose resolution is fully
  represented by a closed executable effect. It does not generalize to broad
  regeneration, arbitrary conditional subsets, or replacement choices.
  """

  @behaviour Grimoire.Mtg.Rules.CapabilityProvider

  alias Grimoire.Mtg.Rules.{CardCapability, CatalogCardSnapshot}

  @fumigate_text "Destroy all creatures. You gain 1 life for each creature destroyed this way."
  @winds_of_rath_text "Destroy all creatures that aren't enchanted. They can't be regenerated."

  @doc """
  Returns a supported capability for exact sweeper snapshots.
  """
  def for_snapshot(%CatalogCardSnapshot{name: "Fumigate"} = snapshot) do
    if exact_fumigate?(snapshot) do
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
            type: :destroy_all_creatures,
            scope: :all_creatures,
            controller_life_gain_per_destroyed: 1
          }
        ]
      }
    end
  end

  def for_snapshot(%CatalogCardSnapshot{name: "Winds of Rath"} = snapshot) do
    if exact_winds_of_rath?(snapshot) do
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
            type: :destroy_all_creatures,
            scope: :unenchanted_creatures,
            regeneration: :prevented
          }
        ]
      }
    end
  end

  def for_snapshot(%CatalogCardSnapshot{}), do: nil

  defp exact_fumigate?(%CatalogCardSnapshot{} = snapshot) do
    structurally_authored?(snapshot) and
      exact_fumigate_shape?(snapshot) and
      exact_fumigate_text?(snapshot)
  end

  defp exact_fumigate_shape?(%CatalogCardSnapshot{} = snapshot) do
    snapshot.layout == "normal" and
      snapshot.type_line == "Sorcery" and
      snapshot.supertypes == [] and
      snapshot.card_types == ["Sorcery"] and
      snapshot.subtypes == [] and
      snapshot.keywords == [] and
      snapshot.mana_costs == ["{3}{W}{W}"]
  end

  defp exact_fumigate_text?(%CatalogCardSnapshot{} = snapshot) do
    snapshot.oracle_text == @fumigate_text and single_face_text_covered?(snapshot, @fumigate_text)
  end

  defp exact_winds_of_rath?(%CatalogCardSnapshot{} = snapshot) do
    structurally_authored?(snapshot) and
      exact_winds_of_rath_shape?(snapshot) and
      exact_winds_of_rath_text?(snapshot)
  end

  defp exact_winds_of_rath_shape?(%CatalogCardSnapshot{} = snapshot) do
    snapshot.layout == "normal" and
      snapshot.type_line == "Sorcery" and
      snapshot.supertypes == [] and
      snapshot.card_types == ["Sorcery"] and
      snapshot.subtypes == [] and
      snapshot.keywords == [] and
      snapshot.mana_costs == ["{3}{W}{W}"]
  end

  defp exact_winds_of_rath_text?(%CatalogCardSnapshot{} = snapshot) do
    snapshot.oracle_text == @winds_of_rath_text and
      single_face_text_covered?(snapshot, @winds_of_rath_text)
  end

  defp structurally_authored?(%CatalogCardSnapshot{
         support_status: :unsupported,
         unsupported_reasons: reasons
       }) do
    Enum.sort(reasons) == [:capability_not_authored]
  end

  defp structurally_authored?(%CatalogCardSnapshot{support_status: :supported}), do: true
  defp structurally_authored?(_snapshot), do: false

  defp single_face_text_covered?(%CatalogCardSnapshot{} = snapshot, text) do
    length(snapshot.face_names) <= 1 and
      Enum.all?(snapshot.face_oracle_texts, fn face ->
        face_text = Map.get(face, :oracle_text, Map.get(face, "oracle_text"))
        blank?(face_text) or face_text == text
      end)
  end

  defp blank?(nil), do: true
  defp blank?(value) when is_binary(value), do: String.trim(value) == ""
  defp blank?(_value), do: false
end
