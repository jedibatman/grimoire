defmodule Grimoire.Mtg.Rules.Capabilities.CostReducers do
  @moduledoc """
  Exact cost-reducer capability support for selected Commander coverage.

  The provider claims only whole-card snapshots whose current Oracle text is
  fully represented by the executable static cost-reduction schema.
  """

  @behaviour Grimoire.Mtg.Rules.CapabilityProvider

  alias Grimoire.Mtg.Rules.{CardCapability, CatalogCardSnapshot}

  @etherium_sculptor_text "Artifact spells you cast cost {1} less to cast."
  @enthusiastic_mechanaut_text "Flying\nArtifact spells you cast cost {1} less to cast."
  @transcendent_envoy_text "Flying\nAura spells you cast cost {1} less to cast."

  @doc """
  Returns a supported capability for exact cost-reducer snapshots.
  """
  def for_snapshot(%CatalogCardSnapshot{name: "Etherium Sculptor"} = snapshot) do
    if exact_etherium_sculptor?(snapshot) do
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
            type: :creature_characteristics,
            power: "1",
            toughness: "2"
          },
          cost_reduction_effect(:controller_artifact_spells)
        ]
      }
    end
  end

  def for_snapshot(%CatalogCardSnapshot{name: "Enthusiastic Mechanaut"} = snapshot) do
    if exact_enthusiastic_mechanaut?(snapshot) do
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
            type: :keyword_ability,
            keyword: :flying
          }
        ],
        effects: [
          %{
            type: :creature_characteristics,
            power: "2",
            toughness: "2"
          },
          cost_reduction_effect(:controller_artifact_spells)
        ]
      }
    end
  end

  def for_snapshot(%CatalogCardSnapshot{name: "Transcendent Envoy"} = snapshot) do
    if exact_transcendent_envoy?(snapshot) do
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
            type: :keyword_ability,
            keyword: :flying
          }
        ],
        effects: [
          %{
            type: :creature_characteristics,
            power: "1",
            toughness: "2"
          },
          cost_reduction_effect(:controller_aura_spells)
        ]
      }
    end
  end

  def for_snapshot(%CatalogCardSnapshot{}), do: nil

  defp cost_reduction_effect(scope) do
    %{
      type: :cost_reduction,
      scope: scope,
      amount: %{generic: 1}
    }
  end

  defp exact_etherium_sculptor?(%CatalogCardSnapshot{} = snapshot) do
    structurally_authored?(snapshot) and
      exact_etherium_sculptor_shape?(snapshot) and
      exact_etherium_sculptor_text?(snapshot)
  end

  defp exact_enthusiastic_mechanaut?(%CatalogCardSnapshot{} = snapshot) do
    structurally_authored?(snapshot) and
      exact_enthusiastic_mechanaut_shape?(snapshot) and
      exact_enthusiastic_mechanaut_text?(snapshot)
  end

  defp exact_transcendent_envoy?(%CatalogCardSnapshot{} = snapshot) do
    structurally_authored?(snapshot) and
      exact_transcendent_envoy_shape?(snapshot) and
      exact_transcendent_envoy_text?(snapshot)
  end

  defp exact_etherium_sculptor_shape?(%CatalogCardSnapshot{} = snapshot) do
    snapshot.layout == "normal" and
      snapshot.type_line == "Artifact Creature — Vedalken Artificer" and
      snapshot.supertypes == [] and
      snapshot.card_types == ["Artifact", "Creature"] and
      snapshot.subtypes == ["Vedalken", "Artificer"] and
      snapshot.keywords == [] and
      snapshot.mana_costs == ["{1}{U}"] and
      snapshot.power == "1" and
      snapshot.toughness == "2"
  end

  defp exact_enthusiastic_mechanaut_shape?(%CatalogCardSnapshot{} = snapshot) do
    snapshot.layout == "normal" and
      snapshot.type_line == "Artifact Creature — Goblin Artificer" and
      snapshot.supertypes == [] and
      snapshot.card_types == ["Artifact", "Creature"] and
      snapshot.subtypes == ["Goblin", "Artificer"] and
      snapshot.keywords == ["Flying"] and
      snapshot.mana_costs == ["{U}{R}"] and
      snapshot.power == "2" and
      snapshot.toughness == "2"
  end

  defp exact_transcendent_envoy_shape?(%CatalogCardSnapshot{} = snapshot) do
    snapshot.layout == "normal" and
      snapshot.type_line == "Enchantment Creature — Griffin" and
      snapshot.supertypes == [] and
      snapshot.card_types == ["Enchantment", "Creature"] and
      snapshot.subtypes == ["Griffin"] and
      snapshot.keywords == ["Flying"] and
      snapshot.mana_costs == ["{1}{W}"] and
      snapshot.power == "1" and
      snapshot.toughness == "2"
  end

  defp exact_etherium_sculptor_text?(%CatalogCardSnapshot{} = snapshot) do
    snapshot.oracle_text == @etherium_sculptor_text and
      single_face_text_covered?(snapshot, @etherium_sculptor_text)
  end

  defp exact_enthusiastic_mechanaut_text?(%CatalogCardSnapshot{} = snapshot) do
    snapshot.oracle_text == @enthusiastic_mechanaut_text and
      single_face_text_covered?(snapshot, @enthusiastic_mechanaut_text)
  end

  defp exact_transcendent_envoy_text?(%CatalogCardSnapshot{} = snapshot) do
    snapshot.oracle_text == @transcendent_envoy_text and
      single_face_text_covered?(snapshot, @transcendent_envoy_text)
  end

  defp structurally_authored?(%CatalogCardSnapshot{
         support_status: :unsupported,
         unsupported_reasons: reasons
       }) do
    Enum.sort(reasons) == [:capability_not_authored]
  end

  defp structurally_authored?(%CatalogCardSnapshot{support_status: :supported}), do: true
  defp structurally_authored?(_snapshot), do: false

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
end
