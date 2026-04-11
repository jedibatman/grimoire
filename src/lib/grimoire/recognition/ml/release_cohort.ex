defmodule Grimoire.Recognition.ML.ReleaseCohort do
  @moduledoc """
  Helpers for classifying MTG prints into recognition-ML frame families.

  Mask routing must use the rendered card frame, not the set release date.
  Release-era projections can still be derived from `released_at` elsewhere
  when needed, but they are not the same thing as the frame family.
  """

  @known_frame_families ~w(magic_15 post_8th_edition pre_8th_edition future)
  @recognized_raw_frames ~w(1993 1997 2003 2015 future)
  @canonical_frame_effect_allowlist MapSet.new(~w(legendary))

  @doc """
  Returns the known frame-family identifiers.
  """
  def known_frame_families, do: @known_frame_families

  @doc """
  Returns the raw Scryfall frame values used by the given frame family.
  """
  def frame_values("magic_15"), do: ["2015"]
  def frame_values("post_8th_edition"), do: ["2003"]
  def frame_values("pre_8th_edition"), do: ["1993", "1997"]
  def frame_values("future"), do: ["future"]
  def frame_values("unknown"), do: []
  def frame_values(_family), do: nil

  @doc """
  Classifies a print, payload, or raw frame into a model-facing frame family.
  """
  def frame_family(%{payload: payload}), do: frame_family(payload)

  def frame_family(payload) when is_map(payload) do
    payload
    |> Map.get("frame")
    |> frame_family_from_raw_frame()
  end

  def frame_family(raw_frame) when is_binary(raw_frame),
    do: frame_family_from_raw_frame(raw_frame)

  def frame_family(_value), do: "unknown"

  @doc """
  Returns true when the provided raw Scryfall frame value is recognized.
  """
  def recognized_raw_frame?(raw_frame) when is_binary(raw_frame),
    do: raw_frame in @recognized_raw_frames

  def recognized_raw_frame?(_raw_frame), do: false

  @doc """
  Returns true when the given print or payload belongs to the canonical
  fully-framed cohort for geometry learning.

  The active M2 cohort excludes borderless/full-art treatments so landmark
  learning stays anchored on visible card-frame geometry before later template
  projection onto special treatments.
  """
  def canonical_card_frame?(%{payload: payload}), do: canonical_card_frame?(payload)

  def canonical_card_frame?(payload) when is_map(payload) do
    full_art? = Map.get(payload, "full_art") == true
    borderless? = Map.get(payload, "border_color") == "borderless"

    canonical_frame_effects? =
      payload
      |> Map.get("frame_effects", [])
      |> List.wrap()
      |> Enum.all?(&MapSet.member?(@canonical_frame_effect_allowlist, &1))

    not (full_art? or borderless?) and canonical_frame_effects?
  end

  def canonical_card_frame?(_payload), do: true

  defp frame_family_from_raw_frame("2015"), do: "magic_15"
  defp frame_family_from_raw_frame("2003"), do: "post_8th_edition"
  defp frame_family_from_raw_frame("1993"), do: "pre_8th_edition"
  defp frame_family_from_raw_frame("1997"), do: "pre_8th_edition"
  defp frame_family_from_raw_frame("future"), do: "future"
  defp frame_family_from_raw_frame(_raw_frame), do: "unknown"
end
