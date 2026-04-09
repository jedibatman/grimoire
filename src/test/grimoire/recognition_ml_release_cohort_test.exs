defmodule Grimoire.RecognitionMLReleaseCohortTest do
  use ExUnit.Case, async: true

  alias Grimoire.Recognition.ML.ReleaseCohort

  test "frame_epoch classifies recent releases into the newest cohort first" do
    assert ReleaseCohort.frame_epoch(~D[2025-08-01]) == "m15_frame"
    assert ReleaseCohort.frame_epoch(~D[2014-07-18]) == "m15_frame"
    assert ReleaseCohort.frame_epoch(~D[2010-07-16]) == "post_8ed_frame"
    assert ReleaseCohort.frame_epoch(~D[1999-01-01]) == "pre_8ed_frame"
    assert ReleaseCohort.frame_epoch(nil) == "unknown"
  end

  test "date_bounds returns the expected cohort ranges" do
    assert ReleaseCohort.date_bounds("m15_frame") == %{
             released_after_or_on: ~D[2014-07-18],
             released_before_or_on: nil
           }

    assert ReleaseCohort.date_bounds("post_8ed_frame") == %{
             released_after_or_on: ~D[2003-07-28],
             released_before_or_on: ~D[2014-07-17]
           }

    assert ReleaseCohort.date_bounds("pre_8ed_frame") == %{
             released_after_or_on: nil,
             released_before_or_on: ~D[2003-07-27]
           }
  end

  test "canonical_card_frame? rejects full-art, borderless, and noncanonical frame effects" do
    assert ReleaseCohort.canonical_card_frame?(%{"full_art" => false, "border_color" => "black"})

    assert ReleaseCohort.canonical_card_frame?(%{
             "full_art" => false,
             "border_color" => "black",
             "frame_effects" => ["legendary"]
           })

    refute ReleaseCohort.canonical_card_frame?(%{"full_art" => true, "border_color" => "black"})

    refute ReleaseCohort.canonical_card_frame?(%{
             "full_art" => false,
             "border_color" => "borderless"
           })

    refute ReleaseCohort.canonical_card_frame?(%{
             "full_art" => false,
             "border_color" => "black",
             "frame_effects" => ["showcase", "legendary"]
           })
  end
end
