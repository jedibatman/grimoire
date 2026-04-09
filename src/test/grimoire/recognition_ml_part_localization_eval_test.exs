defmodule Grimoire.RecognitionMLPartLocalizationEvalTest do
  use ExUnit.Case, async: true

  alias Grimoire.Recognition.ML.PartLocalizationEval

  test "summarize flags ordering and tightening issues" do
    report = %{
      "active_scope" => %{"frame_epoch" => "m15_frame"},
      "results" => [
        %{
          "capture_id" => "ok",
          "localized_regions" => %{
            "title" => %{
              "x" => 30,
              "y" => 20,
              "search_window" => %{"width" => 100, "height" => 40},
              "detected_bbox" => %{"width" => 60, "height" => 16}
            },
            "mana_cost" => %{
              "x" => 120,
              "y" => 24,
              "search_window" => %{"width" => 50, "height" => 30},
              "detected_bbox" => %{"width" => 28, "height" => 18}
            },
            "type_line" => %{
              "x" => 40,
              "y" => 200,
              "search_window" => %{"width" => 110, "height" => 35},
              "detected_bbox" => %{"width" => 70, "height" => 18}
            },
            "text_box" => %{
              "x" => 40,
              "y" => 240,
              "height" => 90,
              "search_window" => %{"y" => 240, "width" => 110, "height" => 90}
            },
            "lower_metadata" => %{
              "x" => 20,
              "y" => 340,
              "height" => 45,
              "search_window" => %{"y" => 340, "width" => 140, "height" => 50},
              "detected_rows" => [345, 370]
            }
          }
        },
        %{
          "capture_id" => "flagged",
          "localized_regions" => %{
            "title" => %{
              "x" => 80,
              "y" => 220,
              "search_window" => %{"width" => 100, "height" => 40},
              "detected_bbox" => %{"width" => 100, "height" => 40}
            },
            "mana_cost" => %{
              "x" => 40,
              "y" => 210,
              "search_window" => %{"width" => 50, "height" => 30},
              "detected_bbox" => %{"width" => 50, "height" => 30}
            },
            "type_line" => %{
              "x" => 50,
              "y" => 180,
              "search_window" => %{"width" => 110, "height" => 35},
              "detected_bbox" => %{"width" => 110, "height" => 35}
            },
            "text_box" => %{
              "x" => 40,
              "y" => 150,
              "height" => 70,
              "search_window" => %{"y" => 150, "width" => 110, "height" => 70}
            },
            "lower_metadata" => %{
              "x" => 20,
              "y" => 150,
              "height" => 72,
              "search_window" => %{"y" => 160, "width" => 140, "height" => 50},
              "detected_rows" => [160, 208]
            }
          }
        }
      ]
    }

    summary = PartLocalizationEval.summarize(report)

    assert summary["total_localized"] == 2
    assert summary["ordering_pass_count"] == 1
    assert summary["tightening_by_part"]["title"]["loose_count"] == 1
    assert summary["tightening_by_part"]["type_line"]["loose_count"] == 1
    assert summary["tightening_by_part"]["mana_cost"]["loose_count"] == 1

    assert [
             %{
               "capture_id" => "flagged",
               "issues" => issues
             }
           ] = summary["flagged_results"]

    assert "title_not_before_type_line" in issues
    assert "type_line_not_before_text_box" in issues
    assert "type_line_not_before_lower_metadata" in issues
    assert "text_box_not_before_lower_metadata" in issues
    assert "mana_cost_not_right_of_title" in issues
    assert "title_height_not_tightened" in issues
    assert "type_line_height_not_tightened" in issues
    assert "mana_cost_height_not_tightened" in issues
    assert "lower_metadata_not_tightened" in issues
  end
end
