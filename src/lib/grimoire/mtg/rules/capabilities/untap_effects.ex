defmodule Grimoire.Mtg.Rules.Capabilities.UntapEffects do
  @moduledoc """
  Exact untap capability support for selected Commander coverage.

  The provider claims only whole-card snapshots whose Oracle text is fully
  represented by the executable untap schemas.
  """

  @behaviour Grimoire.Mtg.Rules.CapabilityProvider

  alias Grimoire.Mtg.Rules.{CardCapability, CatalogCardSnapshot}

  @unwinding_clock_text "Untap all artifacts you control during each other player's untap step."
  @voltaic_key_text "{1}, {T}: Untap target artifact."

  @doc """
  Returns a supported capability for exact untap static-effect snapshots.
  """
  def for_snapshot(%CatalogCardSnapshot{name: "Unwinding Clock"} = snapshot) do
    if exact_unwinding_clock?(snapshot) do
      supported(snapshot,
        effects: [
          %{
            type: :static_untap,
            scope: :controller_artifacts,
            timing: :each_other_player_untap_step
          }
        ]
      )
    end
  end

  def for_snapshot(%CatalogCardSnapshot{name: "Voltaic Key"} = snapshot) do
    if exact_voltaic_key?(snapshot) do
      supported(snapshot,
        abilities: [
          %{
            type: :activated_ability,
            timing: :activated,
            cost: %{tap: true, mana: %{generic: 1}},
            effects: [%{type: :untap, target: :artifact}]
          }
        ]
      )
    end
  end

  def for_snapshot(%CatalogCardSnapshot{}), do: nil

  defp supported(%CatalogCardSnapshot{} = snapshot, attrs) do
    %CardCapability{
      oracle_card_id: snapshot.oracle_card_id,
      name: snapshot.name,
      support_status: :supported,
      type_line: snapshot.type_line,
      supertypes: snapshot.supertypes,
      card_types: snapshot.card_types,
      mana_costs: snapshot.mana_costs,
      color_identity: snapshot.color_identity,
      abilities: Keyword.get(attrs, :abilities, []),
      effects: Keyword.get(attrs, :effects, [])
    }
  end

  defp exact_unwinding_clock?(%CatalogCardSnapshot{} = snapshot) do
    structurally_authored?(snapshot) and
      exact_unwinding_clock_shape?(snapshot) and
      exact_unwinding_clock_text?(snapshot)
  end

  defp exact_voltaic_key?(%CatalogCardSnapshot{} = snapshot) do
    structurally_authored?(snapshot) and
      exact_voltaic_key_shape?(snapshot) and
      exact_voltaic_key_text?(snapshot)
  end

  defp exact_unwinding_clock_shape?(%CatalogCardSnapshot{} = snapshot) do
    snapshot.layout == "normal" and
      snapshot.type_line == "Artifact" and
      snapshot.supertypes == [] and
      snapshot.card_types == ["Artifact"] and
      snapshot.subtypes == [] and
      snapshot.keywords == [] and
      snapshot.mana_costs == ["{4}"]
  end

  defp exact_voltaic_key_shape?(%CatalogCardSnapshot{} = snapshot) do
    snapshot.layout == "normal" and
      snapshot.type_line == "Artifact" and
      snapshot.supertypes == [] and
      snapshot.card_types == ["Artifact"] and
      snapshot.subtypes == [] and
      snapshot.keywords == [] and
      snapshot.mana_costs == ["{1}"]
  end

  defp exact_unwinding_clock_text?(%CatalogCardSnapshot{} = snapshot) do
    snapshot.oracle_text == @unwinding_clock_text and
      single_face_text_covered?(snapshot, @unwinding_clock_text)
  end

  defp exact_voltaic_key_text?(%CatalogCardSnapshot{} = snapshot) do
    snapshot.oracle_text == @voltaic_key_text and
      single_face_text_covered?(snapshot, @voltaic_key_text)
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
