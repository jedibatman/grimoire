defmodule Mix.Tasks.Recognition.Eval do
  @moduledoc """
  Runs the local recognition smoke corpus plus synthetic hardening checks through the Elixir boundary.
  """

  use Mix.Task

  alias Grimoire.Recognition.Eval
  alias Grimoire.Recognition.Runtime.SystemAdapter

  @shortdoc "Runs the recognition hardening coverage report"

  @impl Mix.Task
  def run(args) do
    Mix.Task.run("app.start")

    {opts, positional, invalid} =
      OptionParser.parse(args, strict: [dataset: :string, command: :string])

    if invalid != [] do
      Mix.raise("Unsupported options: #{inspect(invalid)}")
    end

    if positional != [] do
      Mix.raise("Usage: mix recognition.eval [--dataset smoke] [--command /path/to/recognizer]")
    end

    dataset = Keyword.get(opts, :dataset, "smoke")

    report =
      Eval.evaluate_dataset(dataset,
        adapter: SystemAdapter,
        command: Keyword.get(opts, :command, recognition_command())
      )

    Mix.shell().info(report.report)

    verdict =
      "Overall verdict: #{if(report.success?, do: "PASS", else: "FAIL")} (#{report.passed}/#{report.passed + report.failed} passed)"

    if report.success? do
      Mix.shell().info(verdict)
    else
      Mix.shell().error(verdict)
    end
  end

  defp recognition_command do
    Application.get_env(:grimoire, Grimoire.Recognition, [])[:command] ||
      Mix.raise("Recognition command is not configured.")
  end
end
