defmodule Grimoire.RecognitionMLReleaseCohortTest do
  use ExUnit.Case, async: true

  alias Grimoire.Recognition.ML.ReleaseCohort

  test "frame_family classifies raw Scryfall frames into routing families" do
    assert ReleaseCohort.frame_family(%{"frame" => "2015"}) == "magic_15"
    assert ReleaseCohort.frame_family(%{"frame" => "2003"}) == "post_8th_edition"
    assert ReleaseCohort.frame_family(%{"frame" => "1997"}) == "pre_8th_edition"
    assert ReleaseCohort.frame_family(%{"frame" => "1993"}) == "pre_8th_edition"
    assert ReleaseCohort.frame_family(%{"frame" => "future"}) == "future"
    assert ReleaseCohort.frame_family(%{"frame" => "bogus"}) == "unknown"
    assert ReleaseCohort.frame_family(nil) == "unknown"
  end

  test "frame_values exposes the raw Scryfall frames behind each routing family" do
    assert ReleaseCohort.frame_values("magic_15") == ["2015"]
    assert ReleaseCohort.frame_values("post_8th_edition") == ["2003"]
    assert ReleaseCohort.frame_values("pre_8th_edition") == ["1993", "1997"]
    assert ReleaseCohort.frame_values("future") == ["future"]
    assert ReleaseCohort.frame_values("unknown") == []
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
