defmodule Mix.Tasks.Recognition.Ml.DeriveLabels do
  @moduledoc """
  Builds `derived_labels.jsonl` from a capture manifest and the local catalog.
  """

  use Mix.Task

  alias Grimoire.Recognition.ML
  alias Grimoire.Recognition.ML.{CatalogLabels, Manifest}

  @shortdoc "Derives catalog-backed recognition labels from captures"

  @impl Mix.Task
  def run(args) do
    {opts, _argv, _invalid} =
      OptionParser.parse(args,
        strict: [captures: :string, output: :string]
      )

    captures_path = Keyword.get(opts, :captures) || Mix.raise("--captures is required")

    output_path =
      Keyword.get(opts, :output) || ML.workspace_path(["manifests", "derived_labels.jsonl"])

    Mix.Task.run("app.start")
    ML.ensure_workspace!()

    captures = Manifest.read_rows!(captures_path)
    rows = CatalogLabels.derive_labels_rows(captures)
    Manifest.write_rows!(output_path, rows)

    report = Manifest.validate_file(:derived_labels, output_path)

    if report.valid? do
      Mix.shell().info("Wrote derived labels to #{output_path}")
      Mix.shell().info("rows=#{report.row_count} digest=#{report.digest}")
    else
      Mix.raise("""
      Derived-label output failed validation

      #{Enum.join(report.errors, "\n")}
      """)
    end
  end
end
