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
  @default_layout "normal"
  @part_names [:title, :mana_cost, :type_line, :lower_metadata]
  @search_windows %{
    title: %{
      x: 50,
      y: 20,
      width: 1020,
      height: 270,
      pixel_threshold: 55,
      row_ratio: 0.60,
      col_ratio: 0.55,
      pad_x: 30,
      pad_y: 18
    },
    mana_cost: %{
      x: 1030,
      y: 15,
      width: 320,
      height: 190,
      pixel_threshold: 50,
      row_ratio: 0.50,
      col_ratio: 0.45,
      pad_x: 20,
      pad_y: 18
    },
    type_line: %{
      x: 70,
      y: 1110,
      width: 1150,
      height: 220,
      pixel_threshold: 55,
      row_ratio: 0.55,
      col_ratio: 0.45,
      pad_x: 25,
      pad_y: 18
    },
    lower_metadata: %{
      x: 25,
      y: 1790,
      width: 1410,
      height: 235,
      pixel_threshold: 70,
      row_ratio: 0.50,
      pad_y: 14
    }
  }

  @doc """
  Returns the default active scope for the current part-localization milestone.
  """
  def active_scope do
    %{
      frame_epoch: @default_frame_epoch,
      layout_family: @default_layout_family,
      layout: @default_layout
    }
  end

  @doc """
  Returns the current part names that later geometry work must localize.
  """
  def part_names, do: @part_names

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
    localized = localize_parts!(normalized_path, artifact_dir)

    %{
      status: "localized_parts_ready",
      frame_epoch: scope.frame_epoch,
      layout_family: scope.layout_family,
      layout: scope.layout,
      normalized_image_path: Path.relative_to_cwd(normalized_path),
      planned_parts: Enum.map(@part_names, &Atom.to_string/1),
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
      layout: Keyword.get(opts, :layout, defaults.layout)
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

  defp localize_parts!(normalized_path, artifact_dir) do
    grid = build_darkness_grid!(normalized_path)

    localized_regions =
      @part_names
      |> Enum.map(fn part_name ->
        spec = Map.fetch!(@search_windows, part_name)
        {Atom.to_string(part_name), detect_region(grid, part_name, spec)}
      end)
      |> Enum.into(%{})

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

  defp build_darkness_grid!(normalized_path) do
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
    |> Enum.map(fn row -> Enum.map(row, &darkness/1) end)
  end

  defp detect_region(grid, :lower_metadata, spec) do
    window = scale_window(spec)

    row_scores =
      Enum.map(window.y0..window.y1, &row_darkness_score(grid, &1, window.x0, window.x1))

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

  defp detect_region(grid, :mana_cost, spec) do
    window = scale_window(spec)

    row_scores =
      Enum.map(window.y0..window.y1, fn y ->
        count_dark_pixels(grid, y, window.x0, window.x1, spec.pixel_threshold)
      end)

    rows =
      select_indices(row_scores, spec.row_ratio)
      |> maybe_fallback_rows(window)
      |> pick_densest_cluster()

    row_start = Enum.min(rows)
    row_end = Enum.max(rows)

    col_scores =
      Enum.map(window.x0..window.x1, fn x ->
        count_dark_pixels_in_col(grid, x, row_start, row_end, spec.pixel_threshold)
      end)

    cols =
      select_indices(col_scores, spec.col_ratio)
      |> maybe_fallback_cols(window)
      |> pick_rightmost_cluster()

    col_start = Enum.min(cols)
    col_end = Enum.max(cols)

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

  defp detect_region(grid, _part_name, spec) do
    window = scale_window(spec)

    row_scores =
      Enum.map(window.y0..window.y1, fn y ->
        count_dark_pixels(grid, y, window.x0, window.x1, spec.pixel_threshold)
      end)

    rows =
      select_indices(row_scores, spec.row_ratio)
      |> maybe_fallback_rows(window)
      |> pick_densest_cluster()

    row_start = Enum.min(rows)
    row_end = Enum.max(rows)

    col_scores =
      Enum.map(window.x0..window.x1, fn x ->
        count_dark_pixels_in_col(grid, x, row_start, row_end, spec.pixel_threshold)
      end)

    cols = select_indices(col_scores, spec.col_ratio) |> maybe_fallback_cols(window)
    col_start = Enum.min(cols)
    col_end = Enum.max(cols)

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

  defp pick_densest_cluster(indices), do: pick_cluster(indices, fn cluster -> length(cluster) end)

  defp pick_cluster([], _score_fun), do: []

  defp pick_cluster(indices, score_fun) do
    indices
    |> Enum.sort()
    |> Enum.chunk_while([], &chunk_contiguous/2, &after_chunk/1)
    |> Enum.max_by(fn cluster -> {score_fun.(cluster), length(cluster)} end)
  end

  defp chunk_contiguous(value, []), do: {:cont, [value]}

  defp chunk_contiguous(value, acc) do
    if value == List.last(acc) + 1 do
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

  defp row_darkness_score(grid, y, x0, x1) do
    row = Enum.at(grid, y)
    slice = Enum.slice(row, x0, x1 - x0 + 1)
    round(Enum.sum(slice) / max(length(slice), 1))
  end

  defp scale_window(spec) do
    %{
      x0: round(spec.x / @target_width * @analysis_width),
      y0: round(spec.y / @target_height * @analysis_height),
      x1: round((spec.x + spec.width) / @target_width * @analysis_width) - 1,
      y1: round((spec.y + spec.height) / @target_height * @analysis_height) - 1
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
