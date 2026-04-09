defmodule Mix.Tasks.Recognition.Ml.AnatomyEval do
  @moduledoc """
  Runs the anatomy-first metadata extraction prototype on Tier A reference
  images.
  """

  use Mix.Task

  alias Grimoire.Recognition.ML
  alias Grimoire.Recognition.ML.Anatomy

  @shortdoc "Evaluates the anatomy-first Tier A prototype"

  @impl Mix.Task
  def run(args) do
    {opts, _argv, invalid} =
      OptionParser.parse(args,
        strict: [
          captures: :string,
          labels: :string,
          limit: :integer,
          output: :string,
          json_output: :string
        ]
      )

    if invalid != [] do
      Mix.raise("Unsupported options: #{inspect(invalid)}")
    end

    Mix.Task.run("app.start")
    ML.ensure_workspace!()

    output_path =
      Keyword.get(opts, :output) || ML.workspace_path(["reports", "reference-anatomy-eval.md"])

    json_output_path =
      Keyword.get(opts, :json_output) ||
        ML.workspace_path(["reports", "reference-anatomy-eval.json"])

    report =
      Anatomy.evaluate(
        captures: Keyword.get(opts, :captures),
        labels: Keyword.get(opts, :labels),
        limit: Keyword.get(opts, :limit, 20)
      )

    output_path
    |> Path.dirname()
    |> File.mkdir_p!()

    File.write!(output_path, report.report <> "\n")
    File.write!(json_output_path, Jason.encode_to_iodata!(report, pretty: true))

    Mix.shell().info(report.report)
  end
end
