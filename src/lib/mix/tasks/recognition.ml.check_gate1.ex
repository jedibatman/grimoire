defmodule Mix.Tasks.Recognition.Ml.CheckGate1 do
  @moduledoc """
  Checks whether the current manifest set satisfies Milestone 1 Gate 1.
  """

  use Mix.Task

  alias Grimoire.Recognition.ML
  alias Grimoire.Recognition.ML.{Manifest, Progress}

  @shortdoc "Checks Milestone 1 Gate 1 readiness"

  @impl Mix.Task
  def run(args) do
    {opts, _argv, _invalid} =
      OptionParser.parse(args,
        strict: [
          captures: :string,
          annotations: :string,
          splits: :string
        ]
      )

    captures_path =
      Keyword.get(opts, :captures) || ML.workspace_path(["manifests", "captures.jsonl"])

    annotations_path =
      Keyword.get(opts, :annotations) || ML.workspace_path(["manifests", "annotations.jsonl"])

    splits_path =
      Keyword.get(opts, :splits) || ML.workspace_path(["manifests", "splits.jsonl"])

    report =
      Progress.report(
        read_rows_if_present(captures_path),
        read_rows_if_present(annotations_path),
        read_rows_if_present(splits_path)
      )

    if report.gate_1_ready do
      Mix.shell().info("Gate 1 is ready")
    else
      Mix.raise("""
      Gate 1 is not ready

      approved_tier_b_captures=#{report.gate_1.approved_tier_b_captures}
      approved_tier_b_ready=#{report.gate_1.approved_tier_b_ready}
      all_benchmark_suites_materialized=#{report.gate_1.all_benchmark_suites_materialized}
      materialized_suites=#{Enum.join(report.gate_1.materialized_suites, ",")}
      """)
    end
  end

  defp read_rows_if_present(path) do
    if File.exists?(path), do: Manifest.read_rows!(path), else: []
  end
end
