defmodule Grimoire.Mtg.Rules.Capabilities.TargetedRemoval do
  @moduledoc """
  Exact targeted removal capabilities for selected Commander coverage.

  This provider only claims whole-card targeted removal text whose target shape
  and zone movement are fully represented by the current rules engine.
  """

  @behaviour Grimoire.Mtg.Rules.CapabilityProvider

  alias Grimoire.Mtg.Rules.{CardCapability, CatalogCardSnapshot}

  @fracture_text "Destroy target artifact, enchantment, or planeswalker."
  @infernal_grasp_text "Destroy target creature. You lose 2 life."
  @swords_to_plowshares_text "Exile target creature. Its controller gains life equal to its power."
  @anguished_unmaking_text "Exile target nonland permanent. You lose 3 life."

  @doc """
  Returns a supported capability for exact targeted removal snapshots.
  """
  def for_snapshot(%CatalogCardSnapshot{name: "Fracture"} = snapshot) do
    if exact_fracture?(snapshot) do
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
            type: :destroy,
            target: :artifact_enchantment_or_planeswalker
          }
        ]
      }
    end
  end

  def for_snapshot(%CatalogCardSnapshot{name: "Infernal Grasp"} = snapshot) do
    if exact_infernal_grasp?(snapshot) do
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
            type: :destroy,
            target: :creature
          },
          %{
            type: :lose_life,
            amount: 2,
            recipient: :controller
          }
        ]
      }
    end
  end

  def for_snapshot(%CatalogCardSnapshot{name: "Swords to Plowshares"} = snapshot) do
    if exact_swords_to_plowshares?(snapshot) do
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
            type: :exile,
            target: :creature,
            target_controller_gains_life: :power
          }
        ]
      }
    end
  end

  def for_snapshot(%CatalogCardSnapshot{name: "Anguished Unmaking"} = snapshot) do
    if exact_anguished_unmaking?(snapshot) do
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
            type: :exile,
            target: :nonland_permanent
          },
          %{
            type: :lose_life,
            amount: 3,
            recipient: :controller
          }
        ]
      }
    end
  end

  def for_snapshot(%CatalogCardSnapshot{}), do: nil

  defp exact_fracture?(%CatalogCardSnapshot{} = snapshot) do
    structurally_authored?(snapshot) and exact_fracture_shape?(snapshot) and
      exact_fracture_text?(snapshot)
  end

  defp exact_infernal_grasp?(%CatalogCardSnapshot{} = snapshot) do
    structurally_authored?(snapshot) and exact_infernal_grasp_shape?(snapshot) and
      exact_infernal_grasp_text?(snapshot)
  end

  defp exact_swords_to_plowshares?(%CatalogCardSnapshot{} = snapshot) do
    structurally_authored?(snapshot) and exact_swords_to_plowshares_shape?(snapshot) and
      exact_swords_to_plowshares_text?(snapshot)
  end

  defp exact_anguished_unmaking?(%CatalogCardSnapshot{} = snapshot) do
    structurally_authored?(snapshot) and exact_anguished_unmaking_shape?(snapshot) and
      exact_anguished_unmaking_text?(snapshot)
  end

  defp exact_fracture_shape?(%CatalogCardSnapshot{} = snapshot) do
    snapshot.layout == "normal" and
      snapshot.type_line == "Instant" and
      snapshot.supertypes == [] and
      snapshot.card_types == ["Instant"] and
      snapshot.subtypes == [] and
      snapshot.keywords == [] and
      snapshot.mana_costs == ["{W}{B}"]
  end

  defp exact_infernal_grasp_shape?(%CatalogCardSnapshot{} = snapshot) do
    snapshot.layout == "normal" and
      snapshot.type_line == "Instant" and
      snapshot.supertypes == [] and
      snapshot.card_types == ["Instant"] and
      snapshot.subtypes == [] and
      snapshot.keywords == [] and
      snapshot.mana_costs == ["{1}{B}"]
  end

  defp exact_swords_to_plowshares_shape?(%CatalogCardSnapshot{} = snapshot) do
    snapshot.layout == "normal" and
      snapshot.type_line == "Instant" and
      snapshot.supertypes == [] and
      snapshot.card_types == ["Instant"] and
      snapshot.subtypes == [] and
      snapshot.keywords == [] and
      snapshot.mana_costs == ["{W}"]
  end

  defp exact_anguished_unmaking_shape?(%CatalogCardSnapshot{} = snapshot) do
    snapshot.layout == "normal" and
      snapshot.type_line == "Instant" and
      snapshot.supertypes == [] and
      snapshot.card_types == ["Instant"] and
      snapshot.subtypes == [] and
      snapshot.keywords == [] and
      snapshot.mana_costs == ["{1}{W}{B}"]
  end

  defp exact_fracture_text?(%CatalogCardSnapshot{} = snapshot) do
    snapshot.oracle_text == @fracture_text and single_face_text_covered?(snapshot, @fracture_text)
  end

  defp exact_infernal_grasp_text?(%CatalogCardSnapshot{} = snapshot) do
    snapshot.oracle_text == @infernal_grasp_text and
      single_face_text_covered?(snapshot, @infernal_grasp_text)
  end

  defp exact_swords_to_plowshares_text?(%CatalogCardSnapshot{} = snapshot) do
    snapshot.oracle_text == @swords_to_plowshares_text and
      single_face_text_covered?(snapshot, @swords_to_plowshares_text)
  end

  defp exact_anguished_unmaking_text?(%CatalogCardSnapshot{} = snapshot) do
    snapshot.oracle_text == @anguished_unmaking_text and
      single_face_text_covered?(snapshot, @anguished_unmaking_text)
  end

  defp structurally_authored?(%CatalogCardSnapshot{
         support_status: :unsupported,
         unsupported_reasons: reasons
       }) do
    Enum.sort(reasons) == [:capability_not_authored]
  end

  defp structurally_authored?(%CatalogCardSnapshot{support_status: :supported}), do: true
  defp structurally_authored?(_snapshot), do: false

  defp single_face_text_covered?(%CatalogCardSnapshot{} = snapshot, expected_text) do
    length(snapshot.face_names) <= 1 and
      Enum.all?(snapshot.face_oracle_texts, fn face ->
        face_text = Map.get(face, :oracle_text, Map.get(face, "oracle_text"))
        blank?(face_text) or face_text == expected_text
      end)
  end

  defp blank?(nil), do: true
  defp blank?(value) when is_binary(value), do: String.trim(value) == ""
  defp blank?(_value), do: false
end
