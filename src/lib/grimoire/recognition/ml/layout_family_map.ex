defmodule Grimoire.Recognition.ML.LayoutFamilyMap do
  @moduledoc """
  Loads and applies the versioned raw-layout to layout-family mapping used by
  recognition planning and bundle packaging.
  """

  alias Grimoire.Recognition.ML

  @doc """
  Loads the versioned layout-family mapping file.
  """
  def load! do
    ML.layout_family_map_path()
    |> File.read!()
    |> Jason.decode!()
  end

  @doc """
  Returns the mapping version.
  """
  def version! do
    load!()["version"]
  end

  @doc """
  Classifies a raw layout into a supported family or explicit fallback bucket.
  """
  def classify(layout) when is_binary(layout) do
    map = load!()

    cond do
      family = get_in(map, ["mapping", layout]) ->
        family

      layout in Map.get(map, "physical_but_out_of_scope", []) ->
        "physical_but_out_of_scope"

      true ->
        "unsupported_layout"
    end
  end

  @doc """
  Returns the raw layouts from the given list that are not explicitly mapped.
  """
  def unmapped(layouts) when is_list(layouts) do
    map = load!()
    mapping = Map.keys(Map.get(map, "mapping", %{}))
    physical_but_out_of_scope = Map.get(map, "physical_but_out_of_scope", [])
    unsupported_layout = Map.get(map, "unsupported_layout", [])
    known = MapSet.new(mapping ++ physical_but_out_of_scope ++ unsupported_layout)

    layouts
    |> Enum.uniq()
    |> Enum.reject(&MapSet.member?(known, &1))
  end
end
