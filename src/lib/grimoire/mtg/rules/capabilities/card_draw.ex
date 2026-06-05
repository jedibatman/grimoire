defmodule Grimoire.Mtg.Rules.Capabilities.CardDraw do
  @moduledoc """
  Exact card-draw capabilities for selected Commander coverage.

  This provider only claims whole-card draw text whose additional effects are
  fully represented by the current rules engine.
  """

  @behaviour Grimoire.Mtg.Rules.CapabilityProvider

  alias Grimoire.Mtg.Rules.{CardCapability, CatalogCardSnapshot}

  @night_whisper_text "You draw two cards and lose 2 life."
  @secret_rendezvous_text "You and target opponent each draw three cards."
  @stroke_of_genius_text "Target player draws X cards."

  @doc """
  Returns a supported capability for exact card-draw snapshots.
  """
  def for_snapshot(%CatalogCardSnapshot{name: "Night's Whisper"} = snapshot) do
    if exact_night_whisper?(snapshot) do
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
            type: :draw_cards,
            amount: 2,
            recipient: :controller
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

  def for_snapshot(%CatalogCardSnapshot{name: "Secret Rendezvous"} = snapshot) do
    if exact_secret_rendezvous?(snapshot) do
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
            type: :draw_cards,
            amount: 3,
            recipient: :controller
          },
          %{
            type: :draw_cards,
            amount: 3,
            recipient: :target_player,
            target: :opponent_player
          }
        ]
      }
    end
  end

  def for_snapshot(%CatalogCardSnapshot{name: "Stroke of Genius"} = snapshot) do
    if exact_stroke_of_genius?(snapshot) do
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
            type: :draw_cards,
            amount: :x,
            recipient: :target_player,
            target: :player
          }
        ]
      }
    end
  end

  def for_snapshot(%CatalogCardSnapshot{}), do: nil

  defp exact_night_whisper?(%CatalogCardSnapshot{} = snapshot) do
    structurally_authored?(snapshot) and exact_night_whisper_shape?(snapshot) and
      exact_night_whisper_text?(snapshot)
  end

  defp exact_night_whisper_shape?(%CatalogCardSnapshot{} = snapshot) do
    snapshot.layout == "normal" and
      snapshot.type_line == "Sorcery" and
      snapshot.supertypes == [] and
      snapshot.card_types == ["Sorcery"] and
      snapshot.subtypes == [] and
      snapshot.keywords == [] and
      snapshot.mana_costs == ["{1}{B}"]
  end

  defp exact_night_whisper_text?(%CatalogCardSnapshot{} = snapshot) do
    snapshot.oracle_text == @night_whisper_text and
      single_face_text_covered?(snapshot, @night_whisper_text)
  end

  defp exact_secret_rendezvous?(%CatalogCardSnapshot{} = snapshot) do
    structurally_authored?(snapshot) and exact_secret_rendezvous_shape?(snapshot) and
      exact_secret_rendezvous_text?(snapshot)
  end

  defp exact_secret_rendezvous_shape?(%CatalogCardSnapshot{} = snapshot) do
    snapshot.layout == "normal" and
      snapshot.type_line == "Sorcery" and
      snapshot.supertypes == [] and
      snapshot.card_types == ["Sorcery"] and
      snapshot.subtypes == [] and
      snapshot.keywords == [] and
      snapshot.mana_costs == ["{1}{W}{W}"]
  end

  defp exact_secret_rendezvous_text?(%CatalogCardSnapshot{} = snapshot) do
    snapshot.oracle_text == @secret_rendezvous_text and
      single_face_text_covered?(snapshot, @secret_rendezvous_text)
  end

  defp exact_stroke_of_genius?(%CatalogCardSnapshot{} = snapshot) do
    structurally_authored?(snapshot) and exact_stroke_of_genius_shape?(snapshot) and
      exact_stroke_of_genius_text?(snapshot)
  end

  defp exact_stroke_of_genius_shape?(%CatalogCardSnapshot{} = snapshot) do
    snapshot.layout == "normal" and
      snapshot.type_line == "Instant" and
      snapshot.supertypes == [] and
      snapshot.card_types == ["Instant"] and
      snapshot.subtypes == [] and
      snapshot.keywords == [] and
      snapshot.mana_costs == ["{X}{2}{U}"]
  end

  defp exact_stroke_of_genius_text?(%CatalogCardSnapshot{} = snapshot) do
    snapshot.oracle_text == @stroke_of_genius_text and
      single_face_text_covered?(snapshot, @stroke_of_genius_text)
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
