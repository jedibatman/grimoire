defmodule Grimoire.Recognition.ML.ReleaseCohort do
  @moduledoc """
  Helpers for grouping MTG prints into release-era cohorts for recognition-ML
  bootstrapping.

  The initial execution path works backward from the newest frame era first so
  geometry and part-localization work can focus on the most relevant card
  formatting before expanding into older frames.
  """

  @m15_frame_start ~D[2014-07-18]
  @eighth_edition_start ~D[2003-07-28]
  @known_frame_epochs ~w(m15_frame post_8ed_frame pre_8ed_frame)
  @canonical_frame_effect_allowlist MapSet.new(~w(legendary))

  @doc """
  Returns the known frame-epoch identifiers in newest-to-oldest order.
  """
  def known_frame_epochs, do: @known_frame_epochs

  @doc """
  Classifies a release date into a model-facing frame epoch.
  """
  def frame_epoch(%Date{} = released_at) do
    cond do
      Date.compare(released_at, @m15_frame_start) in [:eq, :gt] ->
        "m15_frame"

      Date.compare(released_at, @eighth_edition_start) in [:eq, :gt] ->
        "post_8ed_frame"

      true ->
        "pre_8ed_frame"
    end
  end

  def frame_epoch(_released_at), do: "unknown"

  @doc """
  Returns release-date bounds for a known frame epoch.
  """
  def date_bounds("m15_frame") do
    %{released_after_or_on: @m15_frame_start, released_before_or_on: nil}
  end

  def date_bounds("post_8ed_frame") do
    %{
      released_after_or_on: @eighth_edition_start,
      released_before_or_on: Date.add(@m15_frame_start, -1)
    }
  end

  def date_bounds("pre_8ed_frame") do
    %{released_after_or_on: nil, released_before_or_on: Date.add(@eighth_edition_start, -1)}
  end

  def date_bounds(_epoch), do: nil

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
end
