defmodule Mix.Tasks.Recognition.Ml.LayoutInventory do
  @moduledoc """
  Exports the current physical-print layout inventory from the local catalog.
  """

  use Mix.Task

  alias Grimoire.Recognition.ML
  alias Grimoire.Recognition.ML.{CatalogLabels, LayoutFamilyMap}

  @shortdoc "Exports the recognition layout inventory"

  @impl Mix.Task
  def run(args) do
    {opts, _argv, _invalid} =
      OptionParser.parse(args,
        strict: [
          output: :string,
          frame_family: :string,
          released_after: :string,
          released_before: :string
        ]
      )

    Mix.Task.run("app.start")
    ML.ensure_workspace!()

    output_path =
      Keyword.get(opts, :output) || ML.workspace_path(["manifests", "layout_inventory.json"])

    payload = %{
      generated_at: DateTime.utc_now() |> DateTime.truncate(:second) |> DateTime.to_iso8601(),
      layout_family_map_version: LayoutFamilyMap.version!(),
      annotation_tool: ML.annotation_tool(),
      filters: %{
        frame_family: Keyword.get(opts, :frame_family),
        released_after: Keyword.get(opts, :released_after),
        released_before: Keyword.get(opts, :released_before)
      },
      layouts:
        CatalogLabels.layout_inventory(
          frame_family: Keyword.get(opts, :frame_family),
          released_after:
            parse_optional_date!(Keyword.get(opts, :released_after), :released_after),
          released_before:
            parse_optional_date!(Keyword.get(opts, :released_before), :released_before)
        )
    }

    output_path
    |> Path.dirname()
    |> File.mkdir_p!()

    File.write!(output_path, Jason.encode_to_iodata!(payload, pretty: true))

    Mix.shell().info("Wrote layout inventory to #{output_path}")
  end

  defp parse_optional_date!(nil, _field), do: nil

  defp parse_optional_date!(value, field) when is_binary(value) do
    case Date.from_iso8601(value) do
      {:ok, date} -> date
      {:error, _reason} -> Mix.raise("#{field} must be an ISO-8601 date, got #{inspect(value)}")
    end
  end
end
