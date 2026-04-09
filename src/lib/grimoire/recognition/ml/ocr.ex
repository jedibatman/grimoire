defmodule Grimoire.Recognition.ML.OCR do
  @moduledoc """
  Thin wrappers around local image preprocessing and OCR tools used by the
  anatomy-first prototype.
  """

  alias Grimoire.Recognition.ML.RegionTemplate

  @regions [:title, :mana_cost, :type_line, :collector_strip]

  @doc """
  Returns whether the local OCR toolchain is available.
  """
  def available? do
    not is_nil(magick_path()) and not is_nil(tesseract_path())
  end

  @doc """
  Extracts OCR text for the configured regions on a rectified reference image.
  """
  def extract_regions(image_path, layout_family, layout)
      when is_binary(image_path) and is_binary(layout_family) and is_binary(layout) do
    ensure_available!()
    regions = fetch_regions!(layout_family, layout)

    with_temp_dir(fn temp_dir ->
      normalized_path = Path.join(temp_dir, "normalized.png")
      normalize_image!(image_path, normalized_path)

      Enum.into(@regions, %{}, fn region_name ->
        {region_name,
         extract_region!(normalized_path, region_name, regions[region_name], temp_dir)}
      end)
    end)
  end

  defp fetch_regions!(layout_family, layout) do
    case RegionTemplate.regions(layout_family, layout) do
      regions when map_size(regions) > 0 -> regions
      _other -> raise "no OCR region template is defined for #{layout_family}/#{layout}"
    end
  end

  defp extract_region!(normalized_path, region_name, region, temp_dir) do
    cropped_path = Path.join(temp_dir, "#{region_name}.png")
    preprocess_region!(normalized_path, cropped_path, region)
    text = run_tesseract!(cropped_path, region[:psm])

    %{
      raw_text: text,
      normalized_text: normalize_region_text(region_name, text)
    }
  end

  defp normalize_image!(input_path, output_path) do
    {width, height} = RegionTemplate.target_size()

    run_cmd!(
      magick_path(),
      [
        input_path,
        "-resize",
        "#{width}x#{height}!",
        output_path
      ],
      "normalize image"
    )
  end

  defp preprocess_region!(normalized_path, cropped_path, region) do
    run_cmd!(
      magick_path(),
      [
        normalized_path,
        "-crop",
        "#{region.width}x#{region.height}+#{region.x}+#{region.y}",
        "+repage",
        "-colorspace",
        "Gray",
        "-contrast-stretch",
        "0",
        "-sharpen",
        "0x1",
        cropped_path
      ],
      "preprocess OCR region"
    )
  end

  defp run_tesseract!(input_path, psm) do
    case System.cmd(
           tesseract_path(),
           [
             input_path,
             "stdout",
             "--psm",
             Integer.to_string(psm),
             "quiet"
           ],
           stderr_to_stdout: true
         ) do
      {output, 0} ->
        String.trim(output)

      {output, exit_code} ->
        raise "tesseract failed while reading #{input_path} with exit_code=#{exit_code}: #{String.trim(output)}"
    end
  end

  defp normalize_region_text(:title, text), do: normalize_text(text)
  defp normalize_region_text(:type_line, text), do: normalize_text(text)
  defp normalize_region_text(:collector_strip, text), do: normalize_text(text)
  defp normalize_region_text(:mana_cost, text), do: normalize_mana_cost(text)

  defp normalize_text(text) when is_binary(text) do
    text
    |> String.replace(~r/[\r\n\t]+/u, " ")
    |> String.replace(~r/[“”‘’"']/u, "")
    |> String.replace(~r/[^[:alnum:]#*+\-\/,: ]/u, " ")
    |> String.replace(~r/\s+/u, " ")
    |> String.trim()
  end

  defp normalize_mana_cost(text) when is_binary(text) do
    text
    |> String.upcase()
    |> String.replace(~r/[^0-9WUBRGCXP\/{}]/u, "")
    |> String.replace("{", "")
    |> String.replace("}", "")
    |> String.graphemes()
    |> Enum.reject(&(&1 == ""))
    |> Enum.map_join("", &"{#{&1}}")
    |> case do
      "" -> nil
      value -> value
    end
  end

  defp ensure_available! do
    unless available?() do
      raise "magick and tesseract are required for the anatomy-first prototype"
    end
  end

  defp magick_path, do: System.find_executable("magick")
  defp tesseract_path, do: System.find_executable("tesseract")

  defp with_temp_dir(fun) do
    temp_dir =
      Path.join(
        System.tmp_dir!(),
        "grimoire-recognition-ocr-#{System.unique_integer([:positive])}"
      )

    File.mkdir_p!(temp_dir)

    try do
      fun.(temp_dir)
    after
      File.rm_rf!(temp_dir)
    end
  end

  defp run_cmd!(command, args, action) do
    case System.cmd(command, args, stderr_to_stdout: true) do
      {_output, 0} ->
        :ok

      {output, exit_code} ->
        raise "#{action} failed with exit_code=#{exit_code}: #{String.trim(output)}"
    end
  end
end
