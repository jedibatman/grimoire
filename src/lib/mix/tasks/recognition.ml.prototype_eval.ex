defmodule Mix.Tasks.Recognition.Ml.PrototypeEval do
  @moduledoc """
  Evaluates the Tier A reference-image prototype through the live recognition
  boundary.
  """

  use Mix.Task

  alias Grimoire.Recognition.ML
  alias Grimoire.Recognition.ML.Prototype

  @shortdoc "Runs a Tier A prototype smoke evaluation"

  @impl Mix.Task
  def run(args) do
    {opts, _argv, invalid} =
      OptionParser.parse(args,
        strict: [
          manifest: :string,
          command: :string,
          limit: :integer,
          holdout_limit: :integer,
          timeout_ms: :integer,
          output: :string,
          json_output: :string
        ]
      )

    if invalid != [] do
      Mix.raise("Unsupported options: #{inspect(invalid)}")
    end

    Mix.Task.run("app.start")
    ML.ensure_workspace!()

    manifest_path =
      Keyword.get(opts, :manifest) ||
        ML.workspace_path(["manifests", "reference_runtime_manifest.json"])

    output_path =
      Keyword.get(opts, :output) || ML.workspace_path(["reports", "reference-prototype-eval.md"])

    json_output_path =
      Keyword.get(opts, :json_output) ||
        ML.workspace_path(["reports", "reference-prototype-eval.json"])

    report =
      Prototype.evaluate(manifest_path,
        command: Keyword.get(opts, :command),
        limit: Keyword.get(opts, :limit),
        holdout_limit: Keyword.get(opts, :holdout_limit),
        timeout_ms: Keyword.get(opts, :timeout_ms)
      )

    output_path
    |> Path.dirname()
    |> File.mkdir_p!()

    File.write!(output_path, report.report <> "\n")
    File.write!(json_output_path, Jason.encode_to_iodata!(report, pretty: true))

    Mix.shell().info(report.report)

    if report.exact_match.failed == 0 and report.oracle_holdout.failed == 0 do
      Mix.shell().info("Prototype verdict: PASS")
    else
      Mix.shell().error("Prototype verdict: FAIL")
    end
  end
end
