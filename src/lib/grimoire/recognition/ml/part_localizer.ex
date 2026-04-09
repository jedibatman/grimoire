defmodule Grimoire.Recognition.ML.PartLocalizer do
  @moduledoc """
  Geometry-first part-localization scaffolding for recent normalized card
  images.

  This module intentionally stops before OCR. Its job is to make the active
  release cohort explicit, normalize candidate images into a stable working
  size, and emit artifact bundles for landmark and region-localization work.
  """

  @target_width 1464
  @target_height 2040
  @default_frame_epoch "m15_frame"
  @default_layout_family "single_face_physical"
  @default_layout "normal"
  @part_names [:title, :mana_cost, :type_line, :lower_metadata]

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
  Normalizes one candidate image and emits a simple artifact bundle for later
  landmark-localization work.
  """
  def prepare_input!(image_path, artifact_dir, opts \\ [])
      when is_binary(image_path) and is_binary(artifact_dir) and is_list(opts) do
    ensure_magick!()
    File.mkdir_p!(artifact_dir)

    normalized_path = Path.join(artifact_dir, "normalized.png")
    normalize_image!(image_path, normalized_path)

    scope = scope_from_opts(opts)

    %{
      status: "ready_for_landmarks",
      frame_epoch: scope.frame_epoch,
      layout_family: scope.layout_family,
      layout: scope.layout,
      normalized_image_path: Path.relative_to_cwd(normalized_path),
      planned_parts: Enum.map(@part_names, &Atom.to_string/1)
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
