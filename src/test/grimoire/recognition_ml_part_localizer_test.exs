defmodule Grimoire.RecognitionMLPartLocalizerTest do
  use ExUnit.Case, async: true

  alias Grimoire.Recognition.ML.PartLocalizer

  test "active_scope defaults to the recent single-face cohort" do
    assert PartLocalizer.active_scope() == %{
             frame_epoch: "m15_frame",
             layout_family: "single_face_physical",
             layout: "normal"
           }
  end

  test "supported_scope? matches only the active release cohort and layout" do
    capture = %{"frame_epoch" => "m15_frame"}

    matching_label = %{
      "layout_family" => "single_face_physical",
      "layout" => "normal"
    }

    non_matching_label = %{
      "layout_family" => "multi_panel_front_physical",
      "layout" => "adventure"
    }

    assert PartLocalizer.supported_scope?(capture, matching_label)
    refute PartLocalizer.supported_scope?(capture, non_matching_label)
    refute PartLocalizer.supported_scope?(%{"frame_epoch" => "post_8ed_frame"}, matching_label)
  end
end
