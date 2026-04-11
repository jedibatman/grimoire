defmodule Grimoire.Recognition.ML.PartLocalizer do
  @moduledoc """
  Deterministic fixed-mask part localization for normalized card image assets.

  This module treats card assets as a layout-extraction problem. It normalizes
  a card image to a fixed size, selects a fixed mask template for the requested
  top-level Scryfall layout, and emits the static primary parts for that layout.

  Any secondary look, such as splitting the lifted `card_name_plate` into title
  and mana-cost regions, belongs downstream of this primary deterministic pass.
  """

  @target_width 1464
  @target_height 2040
  @default_frame_family "magic_15"
  @default_layout_family "single_face_physical"
  @default_layout "normal"

  @supported_layout_families %{
    "normal" => "single_face_physical",
    "leveler" => "single_face_physical",
    "class" => "single_face_physical",
    "saga" => "single_face_physical",
    "case" => "single_face_physical",
    "adventure" => "multi_panel_front_physical",
    "split" => "multi_panel_front_physical",
    "flip" => "multi_panel_front_physical",
    "prototype" => "multi_panel_front_physical",
    "mutate" => "multi_panel_front_physical",
    "transform" => "double_faced_physical",
    "modal_dfc" => "double_faced_physical",
    "meld" => "double_faced_physical"
  }

  @stacked_primary_parts [
    :card_name_plate,
    :card_art,
    :card_type_plate,
    :card_body,
    :card_footer
  ]

  @columnar_primary_parts [
    :card_name_plate,
    :card_art,
    :card_body,
    :card_type_plate,
    :card_footer
  ]

  @saga_primary_parts [
    :card_name_plate,
    :card_body,
    :card_art,
    :card_type_plate,
    :card_footer
  ]

  @adventure_primary_parts [
    :card_name_plate,
    :card_art,
    :card_type_plate,
    :adventure_name_plate,
    :card_body,
    :adventure_body,
    :card_footer
  ]

  @split_primary_parts [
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

  @flip_primary_parts [
    :front_face_card_name_plate,
    :front_face_card_body,
    :front_face_card_type_plate,
    :front_face_card_art,
    :back_face_card_name_plate,
    :back_face_card_body,
    :back_face_card_type_plate,
    :back_face_card_art,
    :card_footer
  ]

  @doc """
  Returns the default active scope for fixed-mask localization.
  """
  def active_scope do
    %{
      frame_family: @default_frame_family,
      layout_family: @default_layout_family,
      layout: @default_layout,
      canonical_card_frame: true
    }
  end

  @doc """
  Returns the deterministic primary part names for the requested layout.
  """
  def part_names("normal"), do: @stacked_primary_parts
  def part_names("leveler"), do: @stacked_primary_parts
  def part_names("prototype"), do: @stacked_primary_parts
  def part_names("mutate"), do: @stacked_primary_parts
  def part_names("transform"), do: @stacked_primary_parts
  def part_names("modal_dfc"), do: @stacked_primary_parts
  def part_names("meld"), do: @stacked_primary_parts
  def part_names("class"), do: @columnar_primary_parts
  def part_names("case"), do: @columnar_primary_parts
  def part_names("saga"), do: @saga_primary_parts
  def part_names("adventure"), do: @adventure_primary_parts
  def part_names("split"), do: @split_primary_parts
  def part_names("flip"), do: @flip_primary_parts

  def part_names(layout) when is_binary(layout) do
    raise ArgumentError,
          "unsupported top-level layout for fixed-mask localization: #{inspect(layout)}"
  end

  @doc """
  Returns the normalization size for deterministic mask extraction.
  """
  def target_size, do: {@target_width, @target_height}

  @doc """
  Returns true when a capture plus derived label row matches the requested
  deterministic fixed-mask scope.
  """
  def supported_scope?(capture, label, opts \\ [])
      when is_map(capture) and is_map(label) and is_list(opts) do
    scope = scope_from_opts(opts)

    capture["frame_family"] == scope.frame_family and
      capture["canonical_card_frame"] == scope.canonical_card_frame and
      label["layout_family"] == scope.layout_family and
      label["layout"] == scope.layout and
      layout_scope_filters_match?(scope.layout, label)
  end

  @doc """
  Normalizes one image asset and emits deterministic primary-part crops for the
  requested layout.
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
      frame_family: scope.frame_family,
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
    layout = Keyword.get(opts, :layout, defaults.layout)

    %{
      frame_family: Keyword.get(opts, :frame_family, defaults.frame_family),
      layout_family:
        Keyword.get(opts, :layout_family, Map.fetch!(@supported_layout_families, layout)),
      layout: layout,
      canonical_card_frame:
        Keyword.get(opts, :canonical_card_frame, defaults.canonical_card_frame)
    }
  end

  defp layout_scope_filters_match?("meld", label), do: meld_component_front?(label)

  defp layout_scope_filters_match?("split", label) do
    String.contains?(label["type_line_text"] || "", "Room")
  end

  defp layout_scope_filters_match?(_layout, _label), do: true

  defp localize_parts!(normalized_path, artifact_dir, layout) do
    localized_regions =
      layout
      |> layout_template()
      |> Enum.map(fn {part_name, spec} ->
        {Atom.to_string(part_name), localized_region(spec)}
      end)
      |> Enum.into(%{})

    finalize_localized_regions(localized_regions, normalized_path, artifact_dir)
  end

  defp layout_template("normal"), do: stacked_template()
  defp layout_template("leveler"), do: stacked_template()
  defp layout_template("prototype"), do: stacked_template()
  defp layout_template("mutate"), do: stacked_template()
  defp layout_template("transform"), do: stacked_template()
  defp layout_template("modal_dfc"), do: stacked_template()
  defp layout_template("meld"), do: stacked_template()

  defp layout_template("class") do
    %{
      card_name_plate: round_rect(31, 39, 1394, 128, 34),
      card_art: rect(40, 188, 657, 1559),
      card_body: rect(711, 188, 673, 1559),
      card_type_plate: round_rect(31, 1747, 1394, 125, 28),
      card_footer: rect(20, 1885, 1424, 142)
    }
  end

  defp layout_template("case") do
    %{
      card_name_plate: round_rect(31, 39, 1394, 128, 34),
      card_art: rect(40, 188, 657, 1561),
      card_body: rect(711, 188, 673, 1561),
      card_type_plate: round_rect(31, 1749, 1394, 125, 28),
      card_footer: rect(20, 1885, 1424, 142)
    }
  end

  defp layout_template("saga") do
    %{
      card_name_plate: round_rect(31, 39, 1394, 128, 34),
      card_body: rect(40, 188, 657, 1561),
      card_art: rect(711, 188, 673, 1561),
      card_type_plate: round_rect(31, 1749, 1394, 125, 28),
      card_footer: rect(20, 1885, 1424, 142)
    }
  end

  defp layout_template("adventure") do
    %{
      card_name_plate: round_rect(40, 28, 1380, 124, 34),
      card_art: rect(65, 190, 1334, 728),
      card_type_plate: round_rect(65, 930, 1334, 118, 28),
      adventure_name_plate: rect(46, 1178, 560, 96),
      card_body: rect(620, 1180, 760, 690),
      adventure_body: rect(46, 1370, 560, 490),
      card_footer: rect(20, 1885, 1424, 142)
    }
  end

  defp layout_template("split") do
    %{
      top_face_card_name_plate: rect(18, 28, 190, 760),
      top_face_card_art: rect(210, 28, 470, 760),
      top_face_card_type_plate: rect(682, 28, 160, 760),
      top_face_card_body: rect(844, 28, 560, 760),
      bottom_face_card_name_plate: rect(18, 820, 190, 760),
      bottom_face_card_art: rect(210, 820, 470, 760),
      bottom_face_card_type_plate: rect(682, 820, 160, 760),
      bottom_face_card_body: rect(844, 820, 560, 760),
      card_footer: rect(20, 1885, 1424, 138)
    }
  end

  defp layout_template("flip") do
    %{
      front_face_card_name_plate: round_rect(31, 39, 1394, 128, 34),
      front_face_card_body: rect(59, 181, 1348, 342),
      front_face_card_type_plate: round_rect(61, 527, 1346, 110, 24),
      front_face_card_art: rect(66, 646, 1332, 430),
      back_face_card_name_plate: round_rect(66, 1110, 1332, 110, 24),
      back_face_card_body: rect(59, 1236, 1348, 314),
      back_face_card_type_plate: round_rect(61, 1558, 1346, 108, 24),
      back_face_card_art: rect(66, 1676, 1332, 295),
      card_footer: rect(20, 1884, 1424, 143)
    }
  end

  defp layout_template(layout) do
    raise ArgumentError,
          "unsupported top-level layout for fixed-mask localization: #{inspect(layout)}"
  end

  defp stacked_template do
    %{
      card_name_plate: round_rect(31, 48, 1394, 128, 34),
      card_art: rect(66, 193, 1331, 933),
      card_type_plate: round_rect(65, 1153, 1332, 118, 28),
      card_body:
        rect_with_cutouts(78, 1278, 1316, 582, [
          %{x: 1088, y: 372, width: 228, height: 210, mask_shape: :round_rect, corner_radius: 22}
        ]),
      card_footer: rect(20, 1884, 1424, 143)
    }
  end

  defp finalize_localized_regions(localized_regions, normalized_path, artifact_dir) do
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

  defp localized_region(spec) do
    %{
      x: spec.x,
      y: spec.y,
      width: spec.width,
      height: spec.height,
      search_window: %{x: spec.x, y: spec.y, width: spec.width, height: spec.height},
      template_region: true,
      mask_shape: Map.get(spec, :mask_shape, :rect),
      corner_radius: Map.get(spec, :corner_radius),
      cutouts: Map.get(spec, :cutouts, [])
    }
  end

  defp rect(x, y, width, height) do
    %{x: x, y: y, width: width, height: height}
  end

  defp rect_with_cutouts(x, y, width, height, cutouts) do
    %{x: x, y: y, width: width, height: height, cutouts: cutouts}
  end

  defp round_rect(x, y, width, height, corner_radius) do
    %{
      x: x,
      y: y,
      width: width,
      height: height,
      mask_shape: :round_rect,
      corner_radius: corner_radius
    }
  end

  defp present?(value) when is_binary(value), do: String.trim(value) != ""
  defp present?(_value), do: false

  defp meld_component_front?(label) do
    present?(label["title_text"]) and present?(label["mana_cost_text"])
  end

  defp crop_region!(normalized_path, cropped_path, region) do
    run_cmd!(
      magick_path(),
      [
        normalized_path,
        "-crop",
        "#{region.width}x#{region.height}+#{region.x}+#{region.y}",
        "+repage",
        "(",
        "-size",
        "#{region.width}x#{region.height}",
        "xc:none",
        "-fill",
        "white"
      ] ++
        mask_draw_args(region) ++
        cutout_draw_args(Map.get(region, :cutouts, [])) ++
        [
          ")",
          "-alpha",
          "off",
          "-compose",
          "copy_opacity",
          "-composite",
          cropped_path
        ],
      "crop fixed masked part"
    )
  end

  defp mask_draw_args(region) do
    case Map.get(region, :mask_shape, :rect) do
      :rect ->
        ["-draw", "rectangle 0,0,#{region.width - 1},#{region.height - 1}"]

      :round_rect ->
        radius = Map.get(region, :corner_radius, 24)

        [
          "-draw",
          "roundrectangle 0,0,#{region.width - 1},#{region.height - 1},#{radius},#{radius}"
        ]
    end
  end

  defp cutout_draw_args([]), do: []

  defp cutout_draw_args(cutouts) do
    Enum.flat_map(cutouts, fn cutout ->
      draw =
        case Map.get(cutout, :mask_shape, :rect) do
          :rect ->
            "rectangle #{cutout.x},#{cutout.y},#{cutout.x + cutout.width - 1},#{cutout.y + cutout.height - 1}"

          :round_rect ->
            radius = Map.get(cutout, :corner_radius, 16)

            "roundrectangle #{cutout.x},#{cutout.y},#{cutout.x + cutout.width - 1},#{cutout.y + cutout.height - 1},#{radius},#{radius}"
        end

      ["-fill", "black", "-draw", draw]
    end)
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
