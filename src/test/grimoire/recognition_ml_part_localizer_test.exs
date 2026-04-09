defmodule Grimoire.RecognitionMLPartLocalizerTest do
  use ExUnit.Case, async: true

  alias Grimoire.Recognition.ML.PartLocalizer

  @lightning_bolt_path Path.expand(
                         "../../../native/recognizer/assets/reference/lightning-bolt.png",
                         __DIR__
                       )

  test "active_scope defaults to the current top-level layout slice" do
    assert PartLocalizer.active_scope() == %{
             frame_epoch: "m15_frame",
             layout_family: "single_face_physical",
             layout: "saga",
             canonical_card_frame: true
           }
  end

  test "part_names varies by top-level layout" do
    assert PartLocalizer.part_names("normal") == [
             :title,
             :mana_cost,
             :type_line,
             :text_box,
             :lower_metadata
           ]

    assert PartLocalizer.part_names("saga") == [
             :title,
             :mana_cost,
             :chapter_marker_gutter,
             :text_box,
             :type_line,
             :lower_metadata
           ]
  end

  test "supported_scope? matches only the requested release cohort and top-level layout" do
    capture = %{"frame_epoch" => "m15_frame", "canonical_card_frame" => true}

    matching_label = %{
      "layout_family" => "single_face_physical",
      "layout" => "normal"
    }

    non_matching_label = %{
      "layout_family" => "multi_panel_front_physical",
      "layout" => "adventure"
    }

    non_matching_layout = %{
      "layout_family" => "single_face_physical",
      "layout" => "saga"
    }

    assert PartLocalizer.supported_scope?(capture, matching_label, layout: "normal")
    refute PartLocalizer.supported_scope?(capture, non_matching_label, layout: "normal")
    refute PartLocalizer.supported_scope?(capture, non_matching_layout, layout: "normal")

    refute PartLocalizer.supported_scope?(
             %{"frame_epoch" => "post_8ed_frame", "canonical_card_frame" => true},
             matching_label,
             layout: "normal"
           )

    refute PartLocalizer.supported_scope?(
             %{"frame_epoch" => "m15_frame", "canonical_card_frame" => false},
             matching_label,
             layout: "normal"
           )
  end

  test "prepare_input! localizes bounded parts on a normalized recent-format card image" do
    if System.find_executable("magick") do
      artifact_dir =
        System.tmp_dir!()
        |> Path.join("recognition-ml-part-localizer-#{System.unique_integer([:positive])}")

      result = PartLocalizer.prepare_input!(@lightning_bolt_path, artifact_dir, layout: "normal")

      assert result.status == "localized_parts_ready"
      assert File.regular?(Path.join(artifact_dir, "normalized.png"))
      assert File.regular?(Path.join(artifact_dir, "landmarks.json"))

      expected_parts =
        Enum.map(PartLocalizer.part_names("normal"), &Atom.to_string/1) |> Enum.sort()

      assert result.localized_regions |> Map.keys() |> Enum.sort() == expected_parts
      assert result.localized_part_paths |> Map.keys() |> Enum.sort() == expected_parts

      title = result.localized_regions["title"]
      mana_cost = result.localized_regions["mana_cost"]
      type_line = result.localized_regions["type_line"]
      text_box = result.localized_regions["text_box"]
      lower_metadata = result.localized_regions["lower_metadata"]

      assert title.y < type_line.y
      assert type_line.y < text_box.y
      assert text_box.y < lower_metadata.y
      assert type_line.y < lower_metadata.y
      assert mana_cost.x > title.x

      Enum.each(result.localized_part_paths, fn {_part_name, relative_path} ->
        assert File.regular?(Path.expand(relative_path))
      end)
    else
      :ok
    end
  end
end
