defmodule Mix.Tasks.Recognition.Ml.BuildRuntimeManifest do
  @moduledoc """
  Builds a native recognizer manifest from downloaded Tier A reference images.
  """

  use Mix.Task

  alias Grimoire.Recognition.ML
  alias Grimoire.Recognition.ML.RuntimeManifest

  @shortdoc "Builds a runtime manifest for the Tier A recognizer prototype"

  @impl Mix.Task
  def run(args) do
    {opts, _argv, invalid} =
      OptionParser.parse(args,
        strict: [
          captures: :string,
          labels: :string,
          output: :string,
          limit: :integer,
          one_per_oracle: :boolean
        ]
      )

    if invalid != [] do
      Mix.raise("Unsupported options: #{inspect(invalid)}")
    end

    Mix.Task.run("app.start")
    ML.ensure_workspace!()

    captures_path =
      Keyword.get(opts, :captures) || ML.workspace_path(["manifests", "reference_captures.jsonl"])

    labels_path =
      Keyword.get(opts, :labels) ||
        ML.workspace_path(["manifests", "reference_derived_labels.jsonl"])

    output_path =
      Keyword.get(opts, :output) ||
        ML.workspace_path(["manifests", "reference_runtime_manifest.json"])

    report =
      RuntimeManifest.build_file!(captures_path, labels_path, output_path,
        limit: Keyword.get(opts, :limit),
        one_per_oracle: Keyword.get(opts, :one_per_oracle, false)
      )

    Mix.shell().info("Wrote runtime manifest to #{report.output_path}")

    Mix.shell().info(
      "cards=#{report.card_count} unique_oracles=#{report.unique_oracle_count} digest=#{report.digest}"
    )

    Mix.shell().info("skipped=#{inspect(report.skipped)}")
  end
end
