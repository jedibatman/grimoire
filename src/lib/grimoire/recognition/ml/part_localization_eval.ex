defmodule Grimoire.Recognition.ML.PartLocalizationEval do
  @moduledoc """
  Summarizes deterministic fixed-mask localization reports.

  Because the current localizer emits exact template regions, this evaluator
  only checks layout-consistent ordering and seam relationships. It does not
  attempt to score per-pixel "tightening".
  """

  @doc """
  Summarizes one fixed-mask part-localization report payload.
  """
  def summarize(report) when is_map(report) do
    results = Map.get(report, "results", [])
    layout = get_in(report, ["active_scope", "layout"]) || "normal"

    flagged_results =
      Enum.map(results, fn result ->
        issues = detect_geometry_issues(result, layout)
        %{"capture_id" => result["capture_id"], "issues" => issues}
      end)
      |> Enum.reject(&Enum.empty?(&1["issues"]))

    %{
      "generated_at" => DateTime.utc_now() |> DateTime.truncate(:second) |> DateTime.to_iso8601(),
      "active_scope" => Map.get(report, "active_scope", %{}),
      "total_localized" => length(results),
      "ordering_pass_count" =>
        Enum.count(results, &Enum.empty?(detect_geometry_issues(&1, layout))),
      "flagged_results" => flagged_results
    }
  end

  defp detect_geometry_issues(result, "class"), do: columnar_issues(result)
  defp detect_geometry_issues(result, "case"), do: columnar_issues(result)
  defp detect_geometry_issues(result, "saga"), do: saga_issues(result)
  defp detect_geometry_issues(result, "adventure"), do: adventure_issues(result)
  defp detect_geometry_issues(result, "split"), do: split_issues(result)
  defp detect_geometry_issues(result, "flip"), do: flip_issues(result)
  defp detect_geometry_issues(result, _layout), do: stacked_issues(result)

  defp stacked_issues(result) do
    regions = Map.get(result, "localized_regions", %{})

    []
    |> maybe_issue(
      region_y(regions["card_name_plate"]) >= region_y(regions["card_art"]),
      "name_plate_not_before_art"
    )
    |> maybe_issue(
      region_y(regions["card_art"]) >= region_y(regions["card_type_plate"]),
      "art_not_before_type_plate"
    )
    |> maybe_issue(
      region_y(regions["card_type_plate"]) >= region_y(regions["card_body"]),
      "type_plate_not_before_body"
    )
    |> maybe_issue(
      region_y(regions["card_body"]) >= region_y(regions["card_footer"]),
      "body_not_before_footer"
    )
    |> Enum.reverse()
  end

  defp columnar_issues(result) do
    regions = Map.get(result, "localized_regions", %{})

    art = regions["card_art"] || %{}
    body = regions["card_body"] || %{}
    type_plate = regions["card_type_plate"] || %{}

    []
    |> maybe_issue(
      region_y(regions["card_name_plate"]) >= region_y(art),
      "name_plate_not_before_columns"
    )
    |> maybe_issue(region_x(art) >= region_x(body), "art_not_left_of_body")
    |> maybe_issue(region_y(art) != region_y(body), "art_body_top_seam_mismatch")
    |> maybe_issue(region_bottom(art) != region_y(type_plate), "art_not_flush_with_type_plate")
    |> maybe_issue(region_bottom(body) != region_y(type_plate), "body_not_flush_with_type_plate")
    |> maybe_issue(
      region_y(type_plate) >= region_y(regions["card_footer"]),
      "type_plate_not_before_footer"
    )
    |> Enum.reverse()
  end

  defp saga_issues(result) do
    regions = Map.get(result, "localized_regions", %{})

    body = regions["card_body"] || %{}
    art = regions["card_art"] || %{}
    type_plate = regions["card_type_plate"] || %{}

    []
    |> maybe_issue(
      region_y(regions["card_name_plate"]) >= region_y(body),
      "name_plate_not_before_columns"
    )
    |> maybe_issue(region_x(body) >= region_x(art), "body_not_left_of_art")
    |> maybe_issue(region_y(body) != region_y(art), "body_art_top_seam_mismatch")
    |> maybe_issue(region_bottom(body) != region_y(type_plate), "body_not_flush_with_type_plate")
    |> maybe_issue(region_bottom(art) != region_y(type_plate), "art_not_flush_with_type_plate")
    |> maybe_issue(
      region_y(type_plate) >= region_y(regions["card_footer"]),
      "type_plate_not_before_footer"
    )
    |> Enum.reverse()
  end

  defp adventure_issues(result) do
    regions = Map.get(result, "localized_regions", %{})

    []
    |> maybe_issue(
      region_y(regions["card_name_plate"]) >= region_y(regions["card_art"]),
      "name_plate_not_before_art"
    )
    |> maybe_issue(
      region_y(regions["card_art"]) >= region_y(regions["card_type_plate"]),
      "art_not_before_type_plate"
    )
    |> maybe_issue(
      region_y(regions["card_type_plate"]) >= region_y(regions["adventure_name_plate"]),
      "type_plate_not_before_adventure_name_plate"
    )
    |> maybe_issue(
      region_y(regions["adventure_name_plate"]) >= region_y(regions["adventure_body"]),
      "adventure_name_plate_not_before_adventure_body"
    )
    |> maybe_issue(
      region_y(regions["card_type_plate"]) >= region_y(regions["card_body"]),
      "type_plate_not_before_body"
    )
    |> maybe_issue(
      region_bottom(regions["card_body"]) > region_y(regions["card_footer"]),
      "body_overlaps_footer"
    )
    |> maybe_issue(
      region_bottom(regions["adventure_body"]) > region_y(regions["card_footer"]),
      "adventure_body_overlaps_footer"
    )
    |> Enum.reverse()
  end

  defp split_issues(result) do
    regions = Map.get(result, "localized_regions", %{})

    []
    |> maybe_issue(
      region_x(regions["top_face_card_name_plate"]) >= region_x(regions["top_face_card_art"]),
      "top_name_plate_not_before_top_art"
    )
    |> maybe_issue(
      region_x(regions["top_face_card_art"]) >= region_x(regions["top_face_card_type_plate"]),
      "top_art_not_before_top_type_plate"
    )
    |> maybe_issue(
      region_x(regions["top_face_card_type_plate"]) >= region_x(regions["top_face_card_body"]),
      "top_type_plate_not_before_top_body"
    )
    |> maybe_issue(
      region_x(regions["bottom_face_card_name_plate"]) >=
        region_x(regions["bottom_face_card_art"]),
      "bottom_name_plate_not_before_bottom_art"
    )
    |> maybe_issue(
      region_x(regions["bottom_face_card_art"]) >=
        region_x(regions["bottom_face_card_type_plate"]),
      "bottom_art_not_before_bottom_type_plate"
    )
    |> maybe_issue(
      region_x(regions["bottom_face_card_type_plate"]) >=
        region_x(regions["bottom_face_card_body"]),
      "bottom_type_plate_not_before_bottom_body"
    )
    |> maybe_issue(
      region_y(regions["top_face_card_name_plate"]) >=
        region_y(regions["bottom_face_card_name_plate"]),
      "top_face_not_before_bottom_face"
    )
    |> maybe_issue(
      region_bottom(regions["bottom_face_card_body"]) > region_y(regions["card_footer"]),
      "bottom_face_overlaps_footer"
    )
    |> Enum.reverse()
  end

  defp flip_issues(result) do
    regions = Map.get(result, "localized_regions", %{})

    []
    |> maybe_issue(
      region_y(regions["front_face_card_name_plate"]) >= region_y(regions["front_face_card_body"]),
      "front_name_plate_not_before_front_body"
    )
    |> maybe_issue(
      region_y(regions["front_face_card_body"]) >= region_y(regions["front_face_card_type_plate"]),
      "front_body_not_before_front_type_plate"
    )
    |> maybe_issue(
      region_y(regions["front_face_card_type_plate"]) >= region_y(regions["front_face_card_art"]),
      "front_type_plate_not_before_front_art"
    )
    |> maybe_issue(
      region_y(regions["front_face_card_art"]) >= region_y(regions["back_face_card_name_plate"]),
      "front_face_not_before_back_face"
    )
    |> maybe_issue(
      region_y(regions["back_face_card_name_plate"]) >= region_y(regions["back_face_card_body"]),
      "back_name_plate_not_before_back_body"
    )
    |> maybe_issue(
      region_y(regions["back_face_card_body"]) >= region_y(regions["back_face_card_type_plate"]),
      "back_body_not_before_back_type_plate"
    )
    |> maybe_issue(
      region_y(regions["back_face_card_type_plate"]) >= region_y(regions["back_face_card_art"]),
      "back_type_plate_not_before_back_art"
    )
    |> maybe_issue(
      region_bottom(regions["back_face_card_art"]) > region_y(regions["card_footer"]),
      "back_face_overlaps_footer"
    )
    |> Enum.reverse()
  end

  defp maybe_issue(issues, true, issue), do: [issue | issues]
  defp maybe_issue(issues, false, _issue), do: issues

  defp region_x(%{"x" => x}), do: x
  defp region_x(%{x: x}), do: x
  defp region_x(_), do: 0

  defp region_y(%{"y" => y}), do: y
  defp region_y(%{y: y}), do: y
  defp region_y(_), do: 0

  defp region_height(%{"height" => height}), do: height
  defp region_height(%{height: height}), do: height
  defp region_height(_), do: 0

  defp region_bottom(region), do: region_y(region) + region_height(region)
end
