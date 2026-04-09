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

  test "summarize respects saga-specific ordering and tightening rules" do
    report = %{
      "active_scope" => %{"frame_epoch" => "m15_frame", "layout" => "saga"},
      "results" => [
        %{
          "capture_id" => "ok-saga",
          "localized_regions" => %{
            "title" => %{
              "x" => 20,
              "y" => 20,
              "search_window" => %{"width" => 120, "height" => 42},
              "panel_bbox" => %{"detected_panel_bbox" => %{"height" => 20}}
            },
            "mana_cost" => %{
              "x" => 140,
              "y" => 24,
              "search_window" => %{"width" => 50, "height" => 30},
              "detected_bbox" => %{"width" => 20, "height" => 12}
            },
            "chapter_marker_gutter" => %{
              "x" => 30,
              "y" => 90,
              "search_window" => %{"width" => 60, "height" => 220},
              "detected_bbox" => %{"width" => 24, "height" => 180}
            },
            "text_box" => %{
              "x" => 100,
              "y" => 92,
              "height" => 220,
              "search_window" => %{"y" => 92, "width" => 180, "height" => 220}
            },
            "type_line" => %{
              "x" => 24,
              "y" => 330,
              "search_window" => %{"width" => 220, "height" => 36},
              "panel_bbox" => %{"detected_panel_bbox" => %{"height" => 18}}
            },
            "lower_metadata" => %{
              "x" => 20,
              "y" => 380,
              "height" => 30,
              "search_window" => %{"y" => 380, "width" => 240, "height" => 36}
            }
          }
        },
        %{
          "capture_id" => "flagged-saga",
          "localized_regions" => %{
            "title" => %{
              "x" => 80,
              "y" => 160,
              "search_window" => %{"width" => 120, "height" => 42},
              "panel_bbox" => %{"detected_panel_bbox" => %{"height" => 42}}
            },
            "mana_cost" => %{
              "x" => 30,
              "y" => 160,
              "search_window" => %{"width" => 50, "height" => 30},
              "detected_bbox" => %{"width" => 45, "height" => 30}
            },
            "chapter_marker_gutter" => %{
              "x" => 150,
              "y" => 150,
              "search_window" => %{"width" => 60, "height" => 220},
              "detected_bbox" => %{"width" => 58, "height" => 200}
            },
            "text_box" => %{
              "x" => 120,
              "y" => 130,
              "height" => 180,
              "search_window" => %{"y" => 130, "width" => 180, "height" => 180}
            },
            "type_line" => %{
              "x" => 24,
              "y" => 120,
              "search_window" => %{"width" => 220, "height" => 36},
              "panel_bbox" => %{"detected_panel_bbox" => %{"height" => 36}}
            },
            "lower_metadata" => %{
              "x" => 20,
              "y" => 120,
              "height" => 60,
              "search_window" => %{"y" => 130, "width" => 240, "height" => 36}
            }
          }
        }
      ]
    }

    summary = PartLocalizationEval.summarize(report)

    assert summary["total_localized"] == 2
    assert summary["ordering_pass_count"] == 1
    assert summary["tightening_by_part"]["chapter_marker_gutter"]["loose_count"] == 1

    assert [
             %{
               "capture_id" => "flagged-saga",
               "issues" => issues
             }
           ] = summary["flagged_results"]

    assert "title_not_before_text_box" in issues
    assert "title_not_before_type_line" in issues
    assert "text_box_not_before_type_line" in issues
    assert "type_line_not_before_lower_metadata" in issues
    assert "mana_cost_not_right_of_title" in issues
    assert "chapter_marker_not_left_of_text_box" in issues
    assert "chapter_marker_not_below_title" in issues
    assert "title_height_not_tightened" in issues
    assert "type_line_height_not_tightened" in issues
    assert "mana_cost_height_not_tightened" in issues
    assert "chapter_marker_width_not_tightened" in issues
    assert "lower_metadata_not_tightened" in issues
  end
end
