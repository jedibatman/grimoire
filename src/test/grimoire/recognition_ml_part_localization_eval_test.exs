defmodule Grimoire.RecognitionMLPartLocalizationEvalTest do
  use ExUnit.Case, async: true

  alias Grimoire.Recognition.ML.PartLocalizationEval

  test "summarize flags stacked-layout ordering issues" do
    report = %{
      "active_scope" => %{"layout" => "normal"},
      "results" => [
        %{
          "capture_id" => "ok",
          "localized_regions" => %{
            "card_name_plate" => %{"y" => 40},
            "card_art" => %{"y" => 180},
            "card_type_plate" => %{"y" => 1100},
            "card_body" => %{"y" => 1230},
            "card_footer" => %{"y" => 1880}
          }
        },
        %{
          "capture_id" => "flagged",
          "localized_regions" => %{
            "card_name_plate" => %{"y" => 220},
            "card_art" => %{"y" => 180},
            "card_type_plate" => %{"y" => 140},
            "card_body" => %{"y" => 120},
            "card_footer" => %{"y" => 100}
          }
        }
      ]
    }

    summary = PartLocalizationEval.summarize(report)

    assert summary["total_localized"] == 2
    assert summary["ordering_pass_count"] == 1

    assert [
             %{"capture_id" => "flagged", "issues" => issues}
           ] = summary["flagged_results"]

    assert "name_plate_not_before_art" in issues
    assert "art_not_before_type_plate" in issues
    assert "type_plate_not_before_body" in issues
    assert "body_not_before_footer" in issues
  end

  test "summarize flags columnar layout seam issues" do
    report = %{
      "active_scope" => %{"layout" => "case"},
      "results" => [
        %{
          "capture_id" => "flagged",
          "localized_regions" => %{
            "card_name_plate" => %{"y" => 40},
            "card_art" => %{"x" => 720, "y" => 180, "height" => 1500},
            "card_body" => %{"x" => 700, "y" => 200, "height" => 1490},
            "card_type_plate" => %{"y" => 1700},
            "card_footer" => %{"y" => 1880}
          }
        }
      ]
    }

    summary = PartLocalizationEval.summarize(report)

    assert summary["ordering_pass_count"] == 0

    assert [
             %{"capture_id" => "flagged", "issues" => issues}
           ] = summary["flagged_results"]

    assert "art_not_left_of_body" in issues
    assert "art_body_top_seam_mismatch" in issues
    assert "body_not_flush_with_type_plate" in issues
  end
end
