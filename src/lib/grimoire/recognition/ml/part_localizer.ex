defmodule Grimoire.Recognition.ML.PartLocalizer do
  @moduledoc """
  Geometry-first part-localization scaffolding for recent normalized card
  images.

  This module intentionally stops before OCR. Its job is to make the active
  release cohort explicit, normalize candidate images into a stable working
  size, detect bounded part landmarks for that cohort, and emit artifact
  bundles for region-localization work.
  """

  @target_width 1464
  @target_height 2040
  @analysis_width 366
  @analysis_height 510
  @default_frame_epoch "m15_frame"
  @default_layout_family "single_face_physical"
  @default_layout "saga"
  @layout_part_names %{
    "normal" => [:title, :mana_cost, :type_line, :text_box, :lower_metadata],
    "saga" => [:title, :mana_cost, :chapter_marker_gutter, :text_box, :type_line, :lower_metadata]
  }
  @normal_search_windows %{
    title: %{
      x: 52,
      y: 20,
      width: 1350,
      height: 270,
      panel_threshold: 165,
      panel_row_ratio: 0.40,
      panel_col_ratio: 0.40,
      panel_center_ratio: 0.42,
      panel_height_ratio: 0.36,
      panel_target_height: 108,
      pixel_threshold: 55,
      row_ratio: 0.60,
      col_ratio: 0.55,
      pad_x: 30,
      pad_y: 18,
      interior_pad_x: 24,
      interior_pad_y: 14
    },
    mana_cost: %{
      x: 1030,
      y: 15,
      width: 320,
      height: 190,
      pixel_threshold: 50,
      row_ratio: 0.50,
      col_ratio: 0.60,
      pad_x: 20,
      pad_y: 18
    },
    type_line: %{
      x: 64,
      y: 1080,
      width: 1300,
      height: 260,
      panel_threshold: 165,
      panel_row_ratio: 0.45,
      panel_col_ratio: 0.45,
      panel_center_ratio: 0.52,
      panel_height_ratio: 0.18,
      panel_target_height: 72,
      pixel_threshold: 55,
      row_ratio: 0.55,
      col_ratio: 0.45,
      pad_x: 25,
      pad_y: 18,
      interior_pad_x: 18,
      interior_pad_y: 12
    },
    lower_metadata: %{
      x: 25,
      y: 1790,
      width: 1410,
      height: 235,
      pixel_threshold: 70,
      row_ratio: 0.50,
      pad_y: 4
    }
  }
  @saga_search_windows %{
    title: %{
      x: 40,
      y: 18,
      width: 1384,
      height: 225,
      panel_threshold: 160,
      panel_row_ratio: 0.42,
      panel_col_ratio: 0.40,
      panel_center_ratio: 0.42,
      panel_height_ratio: 0.30,
      panel_target_height: 104,
      pixel_threshold: 50,
      row_ratio: 0.55,
      col_ratio: 0.55,
      pad_x: 24,
      pad_y: 14,
      interior_pad_x: 24,
      interior_pad_y: 12
    },
    mana_cost: %{
      x: 1030,
      y: 12,
      width: 320,
      height: 160,
      pixel_threshold: 45,
      row_ratio: 0.45,
      col_ratio: 0.55,
      pad_x: 18,
      pad_y: 12
    },
    type_line: %{
      x: 44,
      y: 1740,
      width: 1376,
      height: 180,
      panel_threshold: 160,
      panel_row_ratio: 0.40,
      panel_col_ratio: 0.40,
      panel_center_ratio: 0.50,
      panel_height_ratio: 0.32,
      panel_target_height: 92,
      pixel_threshold: 50,
      row_ratio: 0.50,
      col_ratio: 0.40,
      pad_x: 22,
      pad_y: 12,
      interior_pad_x: 22,
      interior_pad_y: 10
    },
    lower_metadata: %{
      x: 20,
      y: 1888,
      width: 1424,
      height: 135,
      pixel_threshold: 70,
      row_ratio: 0.48,
      pad_y: 3
    },
    chapter_marker_gutter: %{
      x: 18,
      y: 235,
      width: 190,
      height: 1455,
      pixel_threshold: 85,
      row_ratio: 0.28,
      col_ratio: 0.52,
      pad_x: 10,
      pad_y: 8
    },
    art_boundary: %{
      x: 610,
      y: 220,
      width: 250,
      height: 1465,
      pixel_threshold: 82,
      row_ratio: 0.55,
      col_ratio: 0.62,
      pad_x: 10,
      pad_y: 16
    }
  }

  @doc """
  Returns the default active scope for the current part-localization milestone.
  """
  def active_scope do
    %{
      frame_epoch: @default_frame_epoch,
      layout_family: @default_layout_family,
      layout: @default_layout,
      canonical_card_frame: true
    }
  end

  @doc """
  Returns the current part names that later geometry work must localize.
  """
  def part_names(layout \\ active_scope().layout) when is_binary(layout) do
    Map.get(@layout_part_names, layout, Map.fetch!(@layout_part_names, "normal"))
  end

  @doc """
  Returns the normalization size for geometry-first artifact preparation.
  """
  def target_size, do: {@target_width, @target_height}

  @doc """
  Returns true when a capture plus derived label row is in the active scope.
  """
  def supported_scope?(capture, label, opts \\ [])
      when is_map(capture) and is_map(label) and is_list(opts) do
    scope = scope_from_opts(opts)

    capture["frame_epoch"] == scope.frame_epoch and
      capture["canonical_card_frame"] == scope.canonical_card_frame and
      label["layout_family"] == scope.layout_family and
      label["layout"] == scope.layout
  end

  @doc """
  Normalizes one candidate image, detects bounded part landmarks, and emits a
  simple artifact bundle for downstream localization-quality inspection.
  """
  def prepare_input!(image_path, artifact_dir, opts \\ [])
      when is_binary(image_path) and is_binary(artifact_dir) and is_list(opts) do
    ensure_magick!()
    File.mkdir_p!(artifact_dir)

    normalized_path = Path.join(artifact_dir, "normalized.png")
    normalize_image!(image_path, normalized_path)

    scope = scope_from_opts(opts)
    localized = localize_parts!(normalized_path, artifact_dir, scope.layout)

    %{
      status: "localized_parts_ready",
      frame_epoch: scope.frame_epoch,
      layout_family: scope.layout_family,
      layout: scope.layout,
      normalized_image_path: Path.relative_to_cwd(normalized_path),
      planned_parts: Enum.map(part_names(scope.layout), &Atom.to_string/1),
      landmarks_path: Path.relative_to_cwd(localized.landmarks_path),
      localized_regions: localized.localized_regions,
      localized_part_paths: localized.localized_part_paths
    }
  end

  defp scope_from_opts(opts) do
    defaults = active_scope()

    %{
      frame_epoch: Keyword.get(opts, :frame_epoch, defaults.frame_epoch),
      layout_family: Keyword.get(opts, :layout_family, defaults.layout_family),
      layout: Keyword.get(opts, :layout, defaults.layout),
      canonical_card_frame:
        Keyword.get(opts, :canonical_card_frame, defaults.canonical_card_frame)
    }
  end

  defp normalize_image!(input_path, output_path) do
    {width, height} = target_size()

    run_cmd!(
      magick_path(),
      [
        input_path,
        "-resize",
        "#{width}x#{height}!",
        output_path
      ],
      "normalize part-localization input"
    )
  end

  defp localize_parts!(normalized_path, artifact_dir, "normal") do
    gray_grid = build_gray_grid!(normalized_path)
    darkness_grid = Enum.map(gray_grid, fn row -> Enum.map(row, &darkness/1) end)

    title =
      detect_title_region(
        gray_grid,
        darkness_grid,
        Map.fetch!(@normal_search_windows, :title),
        Map.fetch!(@normal_search_windows, :mana_cost)
      )

    mana_cost =
      detect_mana_cost_region(
        gray_grid,
        darkness_grid,
        Map.fetch!(@normal_search_windows, :title),
        Map.fetch!(@normal_search_windows, :mana_cost)
      )

    type_line = detect_type_line_region(gray_grid, Map.fetch!(@normal_search_windows, :type_line))

    lower_metadata =
      detect_lower_metadata_region(
        darkness_grid,
        Map.fetch!(@normal_search_windows, :lower_metadata)
      )

    localized_regions =
      %{
        "title" => title,
        "mana_cost" => mana_cost,
        "type_line" => type_line,
        "lower_metadata" => lower_metadata
      }
      |> Map.put(
        "text_box",
        derive_text_box_region(%{"type_line" => type_line, "lower_metadata" => lower_metadata})
      )

    finalize_localized_regions(normalized_path, artifact_dir, localized_regions)
  end

  defp localize_parts!(normalized_path, artifact_dir, "saga") do
    gray_grid = build_gray_grid!(normalized_path)
    darkness_grid = Enum.map(gray_grid, fn row -> Enum.map(row, &darkness/1) end)

    title =
      detect_title_region(
        gray_grid,
        darkness_grid,
        Map.fetch!(@saga_search_windows, :title),
        Map.fetch!(@saga_search_windows, :mana_cost)
      )

    mana_cost =
      detect_mana_cost_region(
        gray_grid,
        darkness_grid,
        Map.fetch!(@saga_search_windows, :title),
        Map.fetch!(@saga_search_windows, :mana_cost)
      )

    type_line = detect_type_line_region(gray_grid, Map.fetch!(@saga_search_windows, :type_line))

    lower_metadata =
      detect_lower_metadata_region(
        darkness_grid,
        Map.fetch!(@saga_search_windows, :lower_metadata)
      )

    chapter_marker_gutter =
      detect_vertical_band_region(
        darkness_grid,
        Map.fetch!(@saga_search_windows, :chapter_marker_gutter)
      )
      |> tighten_saga_chapter_marker_gutter()

    art_boundary =
      detect_vertical_band_region(darkness_grid, Map.fetch!(@saga_search_windows, :art_boundary))

    text_box =
      derive_saga_text_box_region(
        title,
        type_line,
        chapter_marker_gutter,
        art_boundary,
        Map.fetch!(@saga_search_windows, :art_boundary)
      )

    localized_regions = %{
      "title" => title,
      "mana_cost" => mana_cost,
      "chapter_marker_gutter" => chapter_marker_gutter,
      "text_box" => text_box,
      "type_line" => type_line,
      "lower_metadata" => lower_metadata
    }

    finalize_localized_regions(normalized_path, artifact_dir, localized_regions)
  end

  defp localize_parts!(_normalized_path, _artifact_dir, layout) do
    raise ArgumentError, "unsupported top-level layout for part localization: #{inspect(layout)}"
  end

  defp finalize_localized_regions(normalized_path, artifact_dir, localized_regions) do
    crop_dir = Path.join(artifact_dir, "parts")
    File.mkdir_p!(crop_dir)

    localized_part_paths =
      localized_regions
      |> Enum.map(fn {part_name, region} ->
        crop_path = Path.join(crop_dir, "#{part_name}.png")
        crop_region!(normalized_path, crop_path, region)
        {part_name, Path.relative_to_cwd(crop_path)}
      end)
      |> Enum.into(%{})

    landmarks_path = Path.join(artifact_dir, "landmarks.json")

    File.write!(
      landmarks_path,
      Jason.encode_to_iodata!(
        %{
          generated_at: DateTime.utc_now() |> DateTime.truncate(:second) |> DateTime.to_iso8601(),
          target_size: %{width: @target_width, height: @target_height},
          analysis_size: %{width: @analysis_width, height: @analysis_height},
          localized_regions: localized_regions
        },
        pretty: true
      )
    )

    %{
      landmarks_path: landmarks_path,
      localized_regions: localized_regions,
      localized_part_paths: localized_part_paths
    }
  end

  defp build_gray_grid!(normalized_path) do
    {output, 0} =
      System.cmd(
        magick_path(),
        [
          normalized_path,
          "-colorspace",
          "Gray",
          "-alpha",
          "off",
          "-resize",
          "#{@analysis_width}x#{@analysis_height}!",
          "gray:-"
        ],
        stderr_to_stdout: true
      )

    output
    |> :binary.bin_to_list()
    |> Enum.chunk_every(@analysis_width)
  end

  defp detect_lower_metadata_region(darkness_grid, spec) do
    window = scale_window(spec)

    row_scores =
      Enum.map(window.y0..window.y1, &row_darkness_score(darkness_grid, &1, window.x0, window.x1))

    rows =
      select_indices(row_scores, spec.row_ratio, fn score ->
        score >= spec.pixel_threshold
      end)
      |> maybe_fallback_rows(window)

    y0 = Enum.min(rows)
    y1 = Enum.max(rows)

    region = %{
      x: spec.x,
      y: max(0, scale_y(y0) - spec.pad_y),
      width: spec.width,
      height:
        min(@target_height - 1, scale_y(y1 + 1) + spec.pad_y) - max(0, scale_y(y0) - spec.pad_y),
      search_window: full_res_window(spec),
      detected_rows: [scale_y(y0), scale_y(y1)]
    }

    clamp_region(region)
  end

  defp detect_title_region(gray_grid, darkness_grid, title_spec, mana_spec) do
    panel = detect_panel_region(gray_grid, title_spec)
    default_mana_start = panel.x + round(panel.width * 0.84)

    mana_region = detect_mana_region_in_panel(darkness_grid, panel, mana_spec)

    effective_mana_start = max(mana_region.x, panel.x + round(panel.width * 0.82))

    title_right =
      min(
        max(default_mana_start - title_spec.interior_pad_x, panel.x + round(panel.width * 0.65)),
        effective_mana_start - title_spec.interior_pad_x
      )

    region = %{
      x: panel.x + title_spec.interior_pad_x,
      y: panel.y + title_spec.interior_pad_y,
      width: max(title_right - (panel.x + title_spec.interior_pad_x), div(panel.width, 2)),
      height: max(panel.height - title_spec.interior_pad_y * 2, 1),
      search_window: full_res_window(title_spec),
      panel_bbox: panel
    }

    clamp_region(region)
  end

  defp detect_mana_cost_region(gray_grid, darkness_grid, title_spec, mana_spec) do
    panel = detect_panel_region(gray_grid, title_spec)
    detected = detect_mana_region_in_panel(darkness_grid, panel, mana_spec)

    default_region = %{
      x: panel.x + round(panel.width * 0.82),
      y: panel.y + mana_spec.pad_y,
      width: max(round(panel.width * 0.16), 1),
      height: max(panel.height - mana_spec.pad_y * 2, 1),
      search_window: detected.search_window,
      panel_bbox: panel,
      detected_bbox: detected.detected_bbox
    }

    region = %{
      default_region
      | x: max(default_region.x, detected.x - 10),
        width:
          min(
            max(default_region.width, detected.width + 20),
            panel.x + panel.width - max(default_region.x, detected.x - 10)
          ),
        y: max(default_region.y, detected.y - 8),
        height:
          min(
            max(default_region.height, detected.height + 16),
            panel.y + panel.height - max(default_region.y, detected.y - 8)
          )
    }

    clamp_region(region)
  end

  defp detect_type_line_region(gray_grid, spec) do
    panel = detect_panel_region(gray_grid, spec)
    symbol_region = detect_right_side_symbol_in_panel(gray_grid, panel)
    default_right_bound = panel.x + panel.width - spec.interior_pad_x

    right_bound =
      case symbol_region do
        %{x: x} when x > panel.x + round(panel.width * 0.82) ->
          min(x - spec.interior_pad_x, default_right_bound)

        _other ->
          default_right_bound
      end

    region = %{
      x: panel.x + spec.interior_pad_x,
      y: panel.y + spec.interior_pad_y,
      width: max(right_bound - (panel.x + spec.interior_pad_x), round(panel.width * 0.78)),
      height: max(panel.height - spec.interior_pad_y * 2, 1),
      search_window: full_res_window(spec),
      panel_bbox: panel,
      excluded_symbol_bbox: symbol_region
    }

    clamp_region(region)
  end

  defp detect_vertical_band_region(darkness_grid, spec) do
    window = scale_window(spec)

    col_scores =
      Enum.map(window.x0..window.x1, fn x ->
        count_dark_pixels_in_col(darkness_grid, x, window.y0, window.y1, spec.pixel_threshold)
      end)

    cols =
      select_indices(col_scores, spec.col_ratio)
      |> maybe_fallback_cols(window)
      |> pick_densest_cluster()

    col_start = Enum.min(cols)
    col_end = Enum.max(cols)

    row_scores =
      Enum.map(window.y0..window.y1, fn y ->
        count_dark_pixels(darkness_grid, y, col_start, col_end, spec.pixel_threshold)
      end)

    rows =
      select_indices(row_scores, spec.row_ratio)
      |> maybe_fallback_rows(window)
      |> pick_densest_cluster()

    row_start = Enum.min(rows)
    row_end = Enum.max(rows)

    region =
      %{
        x: max(0, scale_x(col_start) - spec.pad_x),
        y: max(0, scale_y(row_start) - spec.pad_y),
        width:
          min(@target_width - 1, scale_x(col_end + 1) + spec.pad_x) -
            max(0, scale_x(col_start) - spec.pad_x),
        height:
          min(@target_height - 1, scale_y(row_end + 1) + spec.pad_y) -
            max(0, scale_y(row_start) - spec.pad_y),
        search_window: full_res_window(spec),
        detected_bbox: %{
          x: scale_x(col_start),
          y: scale_y(row_start),
          width: max(scale_x(col_end + 1) - scale_x(col_start), 1),
          height: max(scale_y(row_end + 1) - scale_y(row_start), 1)
        }
      }

    clamp_region(region)
  end

  defp derive_saga_text_box_region(
         title,
         type_line,
         chapter_marker_gutter,
         art_boundary,
         art_spec
       ) do
    search_window = full_res_window(art_spec)
    x = chapter_marker_gutter.x + chapter_marker_gutter.width + 14
    y = title.y + title.height + 16
    right_bound = max(art_boundary.x - 16, x + 120)
    bottom = max(type_line.y - 14, y + 120)

    %{
      x: x,
      y: y,
      width: max(right_bound - x, 1),
      height: max(bottom - y, 1),
      search_window: %{
        x: x,
        y: y,
        width: max(search_window.x + search_window.width - x, right_bound - x),
        height: max(type_line.y - y, bottom - y)
      },
      derived_from: %{
        chapter_marker_gutter_right: chapter_marker_gutter.x + chapter_marker_gutter.width,
        art_boundary_x: art_boundary.x,
        type_line_y: type_line.y
      }
    }
    |> clamp_region()
  end

  defp tighten_saga_chapter_marker_gutter(region) do
    trim_left = round(region.width * 0.18)
    trim_right = round(region.width * 0.12)
    x = region.x + trim_left
    width = max(region.width - trim_left - trim_right, 1)

    detected_bbox =
      region
      |> Map.get("detected_bbox") ||
        Map.get(region, :detected_bbox)

    refined =
      case detected_bbox do
        nil ->
          region

        bbox ->
          Map.put(region, :detected_bbox, %{
            bbox
            | x: bbox.x + trim_left,
              width: max(bbox.width - trim_left - trim_right, 1)
          })
      end

    %{refined | x: x, width: width}
    |> clamp_region()
  end

  defp derive_text_box_region(regions) do
    type_line = Map.fetch!(regions, "type_line")
    lower_metadata = Map.fetch!(regions, "lower_metadata")
    x = type_line.x
    y = type_line.y + type_line.height + 10
    lower_top = lower_metadata.y
    height = max(lower_top - y - 10, 1)

    %{
      x: x,
      y: y,
      width: type_line.width,
      height: height,
      search_window: %{
        x: x,
        y: y,
        width: type_line.width,
        height: height
      }
    }
  end

  defp detect_panel_region(gray_grid, spec) do
    window = scale_window(spec)

    row_scores =
      Enum.map(window.y0..window.y1, fn y ->
        count_bright_pixels(gray_grid, y, window.x0, window.x1, spec.panel_threshold)
      end)

    rows =
      select_indices(row_scores, spec.panel_row_ratio)
      |> maybe_fallback_rows(window)
      |> pick_target_cluster(
        row_scores,
        window.y0,
        spec.panel_center_ratio,
        spec.panel_height_ratio
      )

    row_start = Enum.min(rows)
    row_end = Enum.max(rows)
    row_center = round((row_start + row_end) / 2)

    panel_height =
      Map.get(spec, :panel_target_height, max(scale_y(row_end + 1) - scale_y(row_start), 1))

    panel_y = clamp(scale_y(row_center) - div(panel_height, 2), 0, @target_height - panel_height)

    region = %{
      x: spec.x,
      y: max(0, panel_y - spec.pad_y),
      width: spec.width,
      height: min(panel_height + spec.pad_y * 2, @target_height - max(0, panel_y - spec.pad_y)),
      search_window: full_res_window(spec),
      detected_panel_bbox: %{
        x: spec.x,
        y: panel_y,
        width: spec.width,
        height: panel_height
      }
    }

    clamp_region(region)
  end

  defp detect_mana_region_in_panel(darkness_grid, panel, spec) do
    subwindow = %{
      x0:
        min(
          round((panel.x + div(panel.width * 74, 100)) / @target_width * @analysis_width),
          @analysis_width - 1
        ),
      y0: max(round(panel.y / @target_height * @analysis_height), 0),
      x1:
        min(
          round((panel.x + panel.width) / @target_width * @analysis_width) - 1,
          @analysis_width - 1
        ),
      y1:
        min(
          round((panel.y + panel.height) / @target_height * @analysis_height) - 1,
          @analysis_height - 1
        )
    }

    row_scores =
      Enum.map(subwindow.y0..subwindow.y1, fn y ->
        count_dark_pixels(darkness_grid, y, subwindow.x0, subwindow.x1, spec.pixel_threshold)
      end)

    rows =
      select_indices(row_scores, spec.row_ratio)
      |> maybe_fallback_rows(subwindow)
      |> pick_densest_cluster()

    row_start = Enum.min(rows)
    row_end = Enum.max(rows)
    row_margin = max(div(max(row_end - row_start, 1), 5), 1)
    inner_row_start = min(row_end, row_start + row_margin)
    inner_row_end = max(inner_row_start, row_end - row_margin)

    col_scores =
      Enum.map(subwindow.x0..subwindow.x1, fn x ->
        count_dark_pixels_in_col(
          darkness_grid,
          x,
          inner_row_start,
          inner_row_end,
          spec.pixel_threshold
        )
      end)

    cols =
      select_indices(col_scores, spec.col_ratio)
      |> maybe_fallback_cols(subwindow)
      |> pick_rightmost_cluster_with_gap(6)

    col_start = Enum.min(cols)
    col_end = Enum.max(cols)

    region = %{
      x: max(0, scale_x(col_start) - spec.pad_x),
      y: max(0, scale_y(row_start) - spec.pad_y),
      width:
        min(@target_width - 1, scale_x(col_end + 1) + spec.pad_x) -
          max(0, scale_x(col_start) - spec.pad_x),
      height:
        min(@target_height - 1, scale_y(row_end + 1) + spec.pad_y) -
          max(0, scale_y(row_start) - spec.pad_y),
      search_window: full_res_window(subwindow),
      panel_bbox: panel,
      detected_bbox: %{
        x: scale_x(col_start),
        y: scale_y(row_start),
        width: max(scale_x(col_end + 1) - scale_x(col_start), 1),
        height: max(scale_y(row_end + 1) - scale_y(row_start), 1)
      }
    }

    clamp_region(region)
  end

  defp detect_right_side_symbol_in_panel(gray_grid, panel) do
    x0 =
      min(
        round((panel.x + div(panel.width * 78, 100)) / @target_width * @analysis_width),
        @analysis_width - 1
      )

    y0 = max(round(panel.y / @target_height * @analysis_height), 0)

    x1 =
      min(
        round((panel.x + panel.width) / @target_width * @analysis_width) - 1,
        @analysis_width - 1
      )

    y1 =
      min(
        round((panel.y + panel.height) / @target_height * @analysis_height) - 1,
        @analysis_height - 1
      )

    row_scores =
      Enum.map(y0..y1, fn y ->
        count_darkish_pixels(gray_grid, y, x0, x1, 150)
      end)

    rows =
      select_indices(row_scores, 0.35)
      |> maybe_fallback_rows(%{y0: y0, y1: y1})
      |> pick_densest_cluster()

    row_start = Enum.min(rows)
    row_end = Enum.max(rows)

    col_scores =
      Enum.map(x0..x1, fn x ->
        count_darkish_pixels_in_col(gray_grid, x, row_start, row_end, 150)
      end)

    cols =
      select_indices(col_scores, 0.35)
      |> maybe_fallback_cols(%{x0: x0, x1: x1})
      |> pick_rightmost_cluster()

    col_start = Enum.min(cols)
    col_end = Enum.max(cols)

    if col_end - col_start >= 3 do
      %{
        x: scale_x(col_start),
        y: scale_y(row_start),
        width: max(scale_x(col_end + 1) - scale_x(col_start), 1),
        height: max(scale_y(row_end + 1) - scale_y(row_start), 1)
      }
    else
      nil
    end
  end

  defp select_indices(scores, ratio, keep_if \\ fn _score -> true end) do
    max_score = Enum.max(scores, fn -> 0 end)
    threshold = max(1, round(max_score * ratio))

    scores
    |> Enum.with_index()
    |> Enum.filter(fn {score, _index} ->
      score >= threshold and keep_if.(score)
    end)
    |> Enum.map(fn {_score, index} -> index end)
  end

  defp maybe_fallback_rows([], window), do: Enum.to_list(window.y0..window.y1)
  defp maybe_fallback_rows(rows, window), do: Enum.map(rows, &(&1 + window.y0))

  defp maybe_fallback_cols([], window), do: Enum.to_list(window.x0..window.x1)
  defp maybe_fallback_cols(cols, window), do: Enum.map(cols, &(&1 + window.x0))

  defp pick_rightmost_cluster(indices),
    do: pick_cluster(indices, fn cluster -> Enum.max(cluster) end)

  defp pick_rightmost_cluster_with_gap(indices, max_gap),
    do: pick_cluster_with_gap(indices, max_gap, fn cluster -> Enum.max(cluster) end)

  defp pick_densest_cluster(indices), do: pick_cluster(indices, fn cluster -> length(cluster) end)

  defp pick_target_cluster([], _scores, _offset, _center_ratio, _height_ratio), do: []

  defp pick_target_cluster(indices, scores, offset, center_ratio, height_ratio) do
    max_index = max(length(scores) - 1, 0)
    target_center = offset + max_index * center_ratio
    target_height = max(round((max_index + 1) * height_ratio), 1)

    indices
    |> contiguous_clusters()
    |> Enum.max_by(fn cluster ->
      center = (Enum.min(cluster) + Enum.max(cluster)) / 2
      height = length(cluster)
      avg_score = cluster_average_score(cluster, scores, offset)

      {
        -abs(center - target_center),
        -abs(height - target_height),
        avg_score,
        height
      }
    end)
  end

  defp pick_cluster([], _score_fun), do: []

  defp pick_cluster(indices, score_fun) do
    indices
    |> contiguous_clusters()
    |> Enum.max_by(fn cluster -> {score_fun.(cluster), length(cluster)} end)
  end

  defp pick_cluster_with_gap([], _max_gap, _score_fun), do: []

  defp pick_cluster_with_gap(indices, max_gap, score_fun) do
    indices
    |> contiguous_clusters(max_gap)
    |> Enum.max_by(fn cluster -> {score_fun.(cluster), length(cluster)} end)
  end

  defp contiguous_clusters(indices) do
    contiguous_clusters(indices, 1)
  end

  defp contiguous_clusters(indices, max_gap) do
    indices
    |> Enum.sort()
    |> Enum.chunk_while([], &chunk_contiguous(&1, &2, max_gap), &after_chunk/1)
  end

  defp chunk_contiguous(value, [], _max_gap), do: {:cont, [value]}

  defp chunk_contiguous(value, acc, max_gap) do
    if value <= List.last(acc) + max_gap do
      {:cont, acc ++ [value]}
    else
      {:cont, acc, [value]}
    end
  end

  defp after_chunk([]), do: {:cont, []}
  defp after_chunk(acc), do: {:cont, acc, []}

  defp count_dark_pixels(grid, y, x0, x1, pixel_threshold) do
    row = Enum.at(grid, y)

    row
    |> Enum.slice(x0, x1 - x0 + 1)
    |> Enum.count(&(&1 >= pixel_threshold))
  end

  defp count_dark_pixels_in_col(grid, x, y0, y1, pixel_threshold) do
    y0..y1
    |> Enum.count(fn y ->
      grid |> Enum.at(y) |> Enum.at(x) >= pixel_threshold
    end)
  end

  defp count_bright_pixels(grid, y, x0, x1, pixel_threshold) do
    row = Enum.at(grid, y)

    row
    |> Enum.slice(x0, x1 - x0 + 1)
    |> Enum.count(&(&1 >= pixel_threshold))
  end

  defp count_darkish_pixels(grid, y, x0, x1, pixel_threshold) do
    row = Enum.at(grid, y)

    row
    |> Enum.slice(x0, x1 - x0 + 1)
    |> Enum.count(&(&1 <= pixel_threshold))
  end

  defp count_darkish_pixels_in_col(grid, x, y0, y1, pixel_threshold) do
    y0..y1
    |> Enum.count(fn y ->
      grid |> Enum.at(y) |> Enum.at(x) <= pixel_threshold
    end)
  end

  defp row_darkness_score(grid, y, x0, x1) do
    row = Enum.at(grid, y)
    slice = Enum.slice(row, x0, x1 - x0 + 1)
    round(Enum.sum(slice) / max(length(slice), 1))
  end

  defp cluster_average_score(cluster, scores, offset) do
    values =
      Enum.map(cluster, fn absolute_index ->
        Enum.at(scores, absolute_index - offset, 0)
      end)

    Enum.sum(values) / max(length(values), 1)
  end

  defp scale_window(spec) do
    %{
      x0: round(spec.x / @target_width * @analysis_width),
      y0: round(spec.y / @target_height * @analysis_height),
      x1: round((spec.x + spec.width) / @target_width * @analysis_width) - 1,
      y1: round((spec.y + spec.height) / @target_height * @analysis_height) - 1
    }
  end

  defp full_res_window(%{x0: x0, y0: y0, x1: x1, y1: y1}) do
    %{
      x: scale_x(x0),
      y: scale_y(y0),
      width: max(scale_x(x1 + 1) - scale_x(x0), 1),
      height: max(scale_y(y1 + 1) - scale_y(y0), 1)
    }
  end

  defp full_res_window(spec) do
    %{x: spec.x, y: spec.y, width: spec.width, height: spec.height}
  end

  defp scale_x(index), do: round(index / @analysis_width * @target_width)
  defp scale_y(index), do: round(index / @analysis_height * @target_height)

  defp clamp_region(region) do
    x = clamp(region.x, 0, @target_width - 1)
    y = clamp(region.y, 0, @target_height - 1)
    width = clamp(region.width, 1, @target_width - x)
    height = clamp(region.height, 1, @target_height - y)

    %{region | x: x, y: y, width: width, height: height}
  end

  defp clamp(value, min, max), do: value |> max(min) |> min(max)

  defp crop_region!(normalized_path, cropped_path, region) do
    run_cmd!(
      magick_path(),
      [
        normalized_path,
        "-crop",
        "#{region.width}x#{region.height}+#{region.x}+#{region.y}",
        "+repage",
        cropped_path
      ],
      "crop localized part"
    )
  end

  defp darkness(gray_byte), do: 255 - gray_byte

  defp ensure_magick! do
    unless magick_path() do
      raise "ImageMagick `magick` is required for part-localization scaffolding"
    end
  end

  defp magick_path, do: System.find_executable("magick")

  defp run_cmd!(command, args, action) do
    case System.cmd(command, args, stderr_to_stdout: true) do
      {_output, 0} ->
        :ok

      {output, exit_code} ->
        raise "#{action} failed with exit_code=#{exit_code}: #{String.trim(output)}"
    end
  end
end
