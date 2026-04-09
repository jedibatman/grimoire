defmodule Grimoire.Recognition.ML.PartLocalizationEval do
  @moduledoc """
  Summarizes geometry-only part-localization reports.

  The evaluation stays intentionally upstream of OCR. Its job is to highlight
  ordering failures and regions that are not tightening enough relative to
  their bounded search windows.
  """

  @ordered_parts ~w(title type_line text_box lower_metadata mana_cost)
  @tightening_threshold 0.95

  @doc """
  Summarizes one part-localization report payload.
  """
  def summarize(report) when is_map(report) do
    results = Map.get(report, "results", [])

    flagged_results =
      Enum.map(results, fn result ->
        issues = result |> detect_ordering_issues() |> Kernel.++(detect_tightening_issues(result))

        %{
          "capture_id" => result["capture_id"],
          "issues" => issues
        }
      end)
      |> Enum.reject(&Enum.empty?(&1["issues"]))

    %{
      "generated_at" => DateTime.utc_now() |> DateTime.truncate(:second) |> DateTime.to_iso8601(),
      "active_scope" => Map.get(report, "active_scope", %{}),
      "total_localized" => length(results),
      "ordering_pass_count" => Enum.count(results, &ordering_pass?/1),
      "tightening_by_part" => summarize_tightening(results),
      "flagged_results" => flagged_results
    }
  end

  defp detect_ordering_issues(result) do
    regions = Map.get(result, "localized_regions", %{})

    issues = []

    issues =
      if region_y(regions["title"]) >= region_y(regions["type_line"]),
        do: ["title_not_before_type_line" | issues],
        else: issues

    issues =
      if region_y(regions["type_line"]) >= region_y(regions["lower_metadata"]),
        do: ["type_line_not_before_lower_metadata" | issues],
        else: issues

    issues =
      if region_y(regions["type_line"]) >= region_y(regions["text_box"]),
        do: ["type_line_not_before_text_box" | issues],
        else: issues

    issues =
      if region_y(regions["text_box"]) >= region_y(regions["lower_metadata"]),
        do: ["text_box_not_before_lower_metadata" | issues],
        else: issues

    issues =
      if region_x(regions["mana_cost"]) <= region_x(regions["title"]),
        do: ["mana_cost_not_right_of_title" | issues],
        else: issues

    Enum.reverse(issues)
  end

  defp detect_tightening_issues(result) do
    result
    |> Map.get("localized_regions", %{})
    |> Enum.flat_map(fn {part_name, region} ->
      tightening_issues(part_name, region)
    end)
  end

  defp tightening_issues("title", region) do
    height_ratio = band_height_ratio(region)

    if height_ratio >= @tightening_threshold, do: ["title_height_not_tightened"], else: []
  end

  defp tightening_issues("type_line", region) do
    height_ratio = band_height_ratio(region)

    if height_ratio >= @tightening_threshold, do: ["type_line_height_not_tightened"], else: []
  end

  defp tightening_issues("mana_cost", region) do
    search_height = get_in(region, ["search_window", "height"]) || 1
    detected_bbox = Map.get(region, "detected_bbox", %{})
    height_ratio = safe_ratio(Map.get(detected_bbox, "height", search_height), search_height)

    if height_ratio >= @tightening_threshold, do: ["mana_cost_height_not_tightened"], else: []
  end

  defp tightening_issues("text_box", _region), do: []

  defp tightening_issues("lower_metadata", region) do
    if lower_metadata_overflow_ratio(region) > 0.04,
      do: ["lower_metadata_not_tightened"],
      else: []
  end

  defp tightening_issues(part_name, region) do
    search_width = get_in(region, ["search_window", "width"]) || 1
    search_height = get_in(region, ["search_window", "height"]) || 1
    detected_bbox = Map.get(region, "detected_bbox", %{})
    width_ratio = safe_ratio(Map.get(detected_bbox, "width", search_width), search_width)
    height_ratio = safe_ratio(Map.get(detected_bbox, "height", search_height), search_height)

    [
      if(width_ratio >= @tightening_threshold, do: "#{part_name}_width_not_tightened"),
      if(height_ratio >= @tightening_threshold, do: "#{part_name}_height_not_tightened")
    ]
    |> Enum.reject(&is_nil/1)
  end

  defp summarize_tightening(results) do
    Enum.into(@ordered_parts, %{}, fn part_name ->
      {part_name, part_tightening_summary(results, part_name)}
    end)
  end

  defp part_tightening_summary(results, "title" = part_name) do
    summarize_band_heights(results, part_name)
  end

  defp part_tightening_summary(results, "type_line" = part_name) do
    summarize_band_heights(results, part_name)
  end

  defp part_tightening_summary(results, "mana_cost" = part_name) do
    ratios =
      Enum.map(results, fn result ->
        region = get_in(result, ["localized_regions", part_name]) || %{}
        search_height = get_in(region, ["search_window", "height"]) || 1
        detected_bbox = Map.get(region, "detected_bbox", %{})
        safe_ratio(Map.get(detected_bbox, "height", search_height), search_height)
      end)

    %{
      "height_ratio_avg" => average(ratios),
      "loose_count" => Enum.count(ratios, &(&1 >= @tightening_threshold))
    }
  end

  defp part_tightening_summary(_results, "text_box") do
    %{"loose_count" => 0}
  end

  defp part_tightening_summary(results, "lower_metadata" = part_name) do
    ratios =
      Enum.map(results, fn result ->
        region = get_in(result, ["localized_regions", part_name]) || %{}
        lower_metadata_overflow_ratio(region)
      end)

    %{
      "overflow_ratio_avg" => average(ratios),
      "loose_count" => Enum.count(ratios, &(&1 > 0.04))
    }
  end

  defp part_tightening_summary(results, part_name) do
    width_ratios =
      Enum.map(results, fn result ->
        region = get_in(result, ["localized_regions", part_name]) || %{}
        search_width = get_in(region, ["search_window", "width"]) || 1
        detected_bbox = Map.get(region, "detected_bbox", %{})
        safe_ratio(Map.get(detected_bbox, "width", search_width), search_width)
      end)

    height_ratios =
      Enum.map(results, fn result ->
        region = get_in(result, ["localized_regions", part_name]) || %{}
        search_height = get_in(region, ["search_window", "height"]) || 1
        detected_bbox = Map.get(region, "detected_bbox", %{})
        safe_ratio(Map.get(detected_bbox, "height", search_height), search_height)
      end)

    %{
      "width_ratio_avg" => average(width_ratios),
      "height_ratio_avg" => average(height_ratios),
      "loose_count" =>
        Enum.count(Enum.zip(width_ratios, height_ratios), fn {w, h} ->
          w >= @tightening_threshold or h >= @tightening_threshold
        end)
    }
  end

  defp summarize_band_heights(results, part_name) do
    ratios =
      Enum.map(results, fn result ->
        region = get_in(result, ["localized_regions", part_name]) || %{}
        band_height_ratio(region)
      end)

    %{
      "height_ratio_avg" => average(ratios),
      "loose_count" => Enum.count(ratios, &(&1 >= @tightening_threshold))
    }
  end

  defp ordering_pass?(result), do: detect_ordering_issues(result) == []

  defp average([]), do: 0.0
  defp average(values), do: Float.round(Enum.sum(values) / length(values), 4)

  defp safe_ratio(_num, 0), do: 0.0
  defp safe_ratio(num, den), do: Float.round(num / den, 4)

  defp band_height_ratio(region) do
    search_height = get_in(region, ["search_window", "height"]) || 1

    detected_height =
      get_in(region, ["panel_bbox", "detected_panel_bbox", "height"]) ||
        Map.get(Map.get(region, "detected_bbox", %{}), "height", search_height)

    safe_ratio(detected_height, search_height)
  end

  defp region_x(region), do: Map.get(region || %{}, "x", 0)
  defp region_y(region), do: Map.get(region || %{}, "y", 0)

  defp lower_metadata_overflow_ratio(region) do
    search_y = get_in(region, ["search_window", "y"]) || region_y(region)
    search_height = get_in(region, ["search_window", "height"]) || 1
    search_bottom = search_y + search_height
    region_top = region_y(region)
    region_bottom = region_top + Map.get(region, "height", search_height)
    top_overflow = max(search_y - region_top, 0)
    bottom_overflow = max(region_bottom - search_bottom, 0)

    safe_ratio(max(top_overflow, bottom_overflow), search_height)
  end
end
