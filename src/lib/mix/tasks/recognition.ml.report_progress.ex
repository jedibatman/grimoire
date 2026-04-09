defmodule Mix.Tasks.Recognition.Ml.ReportProgress do
  @moduledoc """
  Emits a Milestone 1 progress report from the current manifest set.
  """

  use Mix.Task

  alias Grimoire.Recognition.ML
  alias Grimoire.Recognition.ML.{Manifest, Progress}

  @shortdoc "Reports Milestone 1 manifest progress"

  @impl Mix.Task
  def run(args) do
    {opts, _argv, _invalid} =
      OptionParser.parse(args,
        strict: [
          captures: :string,
          annotations: :string,
          splits: :string,
          output: :string
        ]
      )

    captures_path =
      Keyword.get(opts, :captures) || ML.workspace_path(["manifests", "captures.jsonl"])

    annotations_path =
      Keyword.get(opts, :annotations) || ML.workspace_path(["manifests", "annotations.jsonl"])

    splits_path =
      Keyword.get(opts, :splits) || ML.workspace_path(["manifests", "splits.jsonl"])

    output_path =
      Keyword.get(opts, :output) || ML.workspace_path(["reports", "m1-progress.json"])

    ML.ensure_workspace!()

    report =
      Progress.report(
        read_rows_if_present(captures_path),
        read_rows_if_present(annotations_path),
        read_rows_if_present(splits_path)
      )

    output_path
    |> Path.dirname()
    |> File.mkdir_p!()

    File.write!(output_path, Jason.encode_to_iodata!(report, pretty: true))

    Mix.shell().info("Wrote M1 progress report to #{output_path}")
    Mix.shell().info("approved_tier_b=#{report.gate_1.approved_tier_b_captures}")
    Mix.shell().info("gate_1_ready=#{report.gate_1_ready}")
  end

  defp read_rows_if_present(path) do
    if File.exists?(path), do: Manifest.read_rows!(path), else: []
  end
end
