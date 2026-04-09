defmodule Mix.Tasks.Recognition.Ml.EvaluatePartLocalization do
  @moduledoc """
  Evaluates geometry-only part-localization output and flags loose regions.
  """

  use Mix.Task

  alias Grimoire.Recognition.ML
  alias Grimoire.Recognition.ML.PartLocalizationEval

  @shortdoc "Evaluates part-localization report quality"

  @impl Mix.Task
  def run(args) do
    {opts, _argv, invalid} =
      OptionParser.parse(args,
        strict: [
          report: :string,
          output: :string
        ]
      )

    if invalid != [] do
      Mix.raise("Unsupported options: #{inspect(invalid)}")
    end

    ML.ensure_workspace!()

    report_path =
      Keyword.get(opts, :report) ||
        ML.workspace_path(["reports", "part-localization-inputs.json"])

    output_path =
      Keyword.get(opts, :output) ||
        ML.workspace_path(["reports", "part-localization-eval.json"])

    report_path
    |> File.read!()
    |> Jason.decode!()
    |> PartLocalizationEval.summarize()
    |> then(fn summary ->
      output_path
      |> Path.dirname()
      |> File.mkdir_p!()

      File.write!(output_path, Jason.encode_to_iodata!(summary, pretty: true))

      Mix.shell().info(
        "Evaluated #{summary["total_localized"]} part-localization results into #{output_path}"
      )
    end)
  end
end
