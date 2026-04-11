defmodule Grimoire.RecognitionMLPartLocalizerTest do
  use ExUnit.Case, async: true

  alias Grimoire.Recognition.ML.PartLocalizer

  @lightning_bolt_path Path.expand(
                         "../../../native/recognizer/assets/reference/lightning-bolt.png",
                         __DIR__
                       )

  test "active_scope defaults to the normal fixed-mask layout slice" do
    assert PartLocalizer.active_scope() == %{
             frame_family: "magic_15",
             layout_family: "single_face_physical",
             layout: "normal",
             canonical_card_frame: true
           }
  end

  test "part_names returns deterministic primary parts for supported layouts" do
    assert PartLocalizer.part_names("normal") == [
             :card_name_plate,
             :card_art,
             :card_type_plate,
             :card_body,
             :card_footer
           ]

    assert PartLocalizer.part_names("class") == [
             :card_name_plate,
             :card_art,
             :card_body,
             :card_type_plate,
             :card_footer
           ]

    assert PartLocalizer.part_names("saga") == [
             :card_name_plate,
             :card_body,
             :card_art,
             :card_type_plate,
             :card_footer
           ]

    assert PartLocalizer.part_names("adventure") == [
             :card_name_plate,
             :card_art,
             :card_type_plate,
             :adventure_name_plate,
             :card_body,
             :adventure_body,
             :card_footer
           ]

    assert PartLocalizer.part_names("split") == [
             :top_face_card_name_plate,
             :top_face_card_art,
             :top_face_card_type_plate,
             :top_face_card_body,
             :bottom_face_card_name_plate,
             :bottom_face_card_art,
             :bottom_face_card_type_plate,
             :bottom_face_card_body,
             :card_footer
           ]
  end

  test "supported_scope? matches only the requested layout family and top-level layout" do
    capture = %{"frame_family" => "magic_15", "canonical_card_frame" => true}

    matching_label = %{
      "layout_family" => "single_face_physical",
      "layout" => "normal"
    }

    refute PartLocalizer.supported_scope?(
             capture,
             %{"layout_family" => "single_face_physical", "layout" => "saga"},
             layout: "normal"
           )

    refute PartLocalizer.supported_scope?(
             capture,
             %{"layout_family" => "multi_panel_front_physical", "layout" => "adventure"},
             layout: "normal"
           )

    assert PartLocalizer.supported_scope?(capture, matching_label, layout: "normal")
  end

  test "prepare_input! emits deterministic fixed-mask regions for the requested layout" do
    if System.find_executable("magick") do
      artifact_dir =
        System.tmp_dir!()
        |> Path.join("recognition-ml-part-localizer-#{System.unique_integer([:positive])}")

      result = PartLocalizer.prepare_input!(@lightning_bolt_path, artifact_dir, layout: "normal")

      assert result.status == "localized_parts_ready"
      assert File.regular?(Path.join(artifact_dir, "normalized.png"))
      assert File.regular?(Path.join(artifact_dir, "landmarks.json"))

      expected_parts =
        Enum.map(PartLocalizer.part_names("normal"), &Atom.to_string/1)

      assert result.localized_regions |> Map.keys() |> Enum.sort() == Enum.sort(expected_parts)
      assert result.localized_part_paths |> Map.keys() |> Enum.sort() == Enum.sort(expected_parts)

      assert result.localized_regions["card_name_plate"] == %{
               x: 31,
               y: 48,
               width: 1394,
               height: 128,
               search_window: %{x: 31, y: 48, width: 1394, height: 128},
               template_region: true,
               mask_shape: :round_rect,
               corner_radius: 34,
               cutouts: []
             }

      assert result.localized_regions["card_type_plate"] == %{
               x: 65,
               y: 1153,
               width: 1332,
               height: 118,
               search_window: %{x: 65, y: 1153, width: 1332, height: 118},
               template_region: true,
               mask_shape: :round_rect,
               corner_radius: 28,
               cutouts: []
             }

      Enum.each(result.localized_part_paths, fn {_part_name, relative_path} ->
        assert File.regular?(Path.expand(relative_path))
      end)
    else
      :ok
    end
  end

  test "class and case masks use a disjoint columnar body and art seam" do
    if System.find_executable("magick") do
      for layout <- ["class", "case"] do
        artifact_dir =
          System.tmp_dir!()
          |> Path.join("recognition-ml-columnar-#{layout}-#{System.unique_integer([:positive])}")

        result = PartLocalizer.prepare_input!(@lightning_bolt_path, artifact_dir, layout: layout)

        art = result.localized_regions["card_art"]
        body = result.localized_regions["card_body"]
        type_plate = result.localized_regions["card_type_plate"]

        assert art.y == body.y
        assert art.height == body.height
        assert art.x + art.width <= body.x
        assert body.y + body.height == type_plate.y
      end
    else
      :ok
    end
  end
end
