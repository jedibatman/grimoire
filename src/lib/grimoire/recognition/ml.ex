defmodule Grimoire.Recognition.ML do
  @moduledoc """
  Workspace and artifact helpers for recognition-ML planning infrastructure.
  """

  @default_workspace_dirs ~w(raw annotations manifests embeddings checkpoints exports reports)

  @doc """
  Returns the configured recognition-ML workspace root.
  """
  def workspace_root do
    Application.get_env(:grimoire, __MODULE__, [])
    |> Keyword.get(:workspace_root, "tmp/recognition-ml")
  end

  @doc """
  Returns the configured annotation tool.
  """
  def annotation_tool do
    Application.get_env(:grimoire, __MODULE__, [])
    |> Keyword.get(:annotation_tool, :cvat)
  end

  @doc """
  Returns the path to the versioned layout-family mapping file.
  """
  def layout_family_map_path do
    Application.get_env(:grimoire, __MODULE__, [])
    |> Keyword.fetch!(:layout_family_map_path)
  end

  @doc """
  Returns the default subdirectories tracked under the workspace root.
  """
  def default_workspace_dirs, do: @default_workspace_dirs

  @doc """
  Joins one or more path segments onto the workspace root.
  """
  def workspace_path(parts \\ []) when is_list(parts) do
    Path.join([workspace_root() | parts])
  end

  @doc """
  Creates the configured workspace directories if they do not already exist.
  """
  def ensure_workspace! do
    File.mkdir_p!(workspace_root())

    Enum.each(@default_workspace_dirs, fn dir ->
      File.mkdir_p!(workspace_path([dir]))
    end)

    :ok
  end

  @doc """
  Builds a deterministic UUID from a stable string key.
  """
  def stable_uuid(key) when is_binary(key) do
    <<a1::32, a2::16, a3::16, a4::16, a5::48, _rest::binary>> =
      :crypto.hash(:sha256, key)

    "#{hex(a1, 8)}-#{hex(a2, 4)}-#{hex(version_bits(a3), 4)}-#{hex(variant_bits(a4), 4)}-#{hex(a5, 12)}"
  end

  defp version_bits(value), do: Bitwise.bor(Bitwise.band(value, 0x0FFF), 0x4000)
  defp variant_bits(value), do: Bitwise.bor(Bitwise.band(value, 0x3FFF), 0x8000)

  defp hex(value, width) do
    value
    |> Integer.to_string(16)
    |> String.pad_leading(width, "0")
  end
end
