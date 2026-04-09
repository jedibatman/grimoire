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
        strict: [output: :string]
      )

    Mix.Task.run("app.start")
    ML.ensure_workspace!()

    output_path =
      Keyword.get(opts, :output) || ML.workspace_path(["manifests", "layout_inventory.json"])

    payload = %{
      generated_at: DateTime.utc_now() |> DateTime.truncate(:second) |> DateTime.to_iso8601(),
      layout_family_map_version: LayoutFamilyMap.version!(),
      annotation_tool: ML.annotation_tool(),
      layouts: CatalogLabels.layout_inventory()
    }

    output_path
    |> Path.dirname()
    |> File.mkdir_p!()

    File.write!(output_path, Jason.encode_to_iodata!(payload, pretty: true))

    Mix.shell().info("Wrote layout inventory to #{output_path}")
  end
end
