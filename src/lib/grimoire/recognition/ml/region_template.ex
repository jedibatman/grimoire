defmodule Grimoire.Recognition.ML.RegionTemplate do
  @moduledoc """
  Fixed crop templates for the first anatomy-first recognition prototype.

  The initial prototype is intentionally constrained to `normal` single-face
  cards rendered as already-rectified Tier A images.
  """

  @target_width 1464
  @target_height 2040

  @templates %{
    {"single_face_physical", "normal"} => %{
      title: %{x: 80, y: 35, width: 1200, height: 250, psm: 6},
      mana_cost: %{x: 640, y: 55, width: 700, height: 120, psm: 7},
      type_line: %{x: 110, y: 1180, width: 1080, height: 135, psm: 7},
      collector_strip: %{x: 90, y: 1880, width: 720, height: 110, psm: 7}
    }
  }

  @doc """
  Returns the normalization size used before region cropping.
  """
  def target_size, do: {@target_width, @target_height}

  @doc """
  Returns true when the requested layout family and layout are supported.
  """
  def supported?(
        layout_family,
        layout
      )
      when is_binary(layout_family) and is_binary(layout) do
    Map.has_key?(@templates, {layout_family, layout})
  end

  @doc """
  Returns the configured region templates for the layout.
  """
  def regions(layout_family, layout) when is_binary(layout_family) and is_binary(layout) do
    Map.get(@templates, {layout_family, layout}, %{})
  end

  @doc """
  Fetches one configured region crop definition.
  """
  def fetch_region(layout_family, layout, region_name)
      when is_binary(layout_family) and is_binary(layout) and is_atom(region_name) do
    case get_in(@templates, [{layout_family, layout}, region_name]) do
      nil -> :error
      region -> {:ok, region}
    end
  end
end
