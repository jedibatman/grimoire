defmodule Mix.Tasks.Recognition.Ml.CompileRuntimeManifest do
  @moduledoc """
  Compiles a runtime manifest into a fingerprinted manifest that loads quickly at
  recognition time.
  """

  use Mix.Task

  alias Grimoire.Recognition.ML

  @shortdoc "Compiles a Tier A runtime manifest into a fingerprinted manifest"

  @impl Mix.Task
  def run(args) do
    {opts, _argv, invalid} =
      OptionParser.parse(args,
        strict: [
          input: :string,
          output: :string,
          command: :string
        ]
      )

    if invalid != [] do
      Mix.raise("Unsupported options: #{inspect(invalid)}")
    end

    Mix.Task.run("app.start")
    ML.ensure_workspace!()

    input_path =
      Keyword.get(opts, :input) ||
        ML.workspace_path(["manifests", "reference_runtime_manifest.json"])

    output_path =
      Keyword.get(opts, :output) ||
        ML.workspace_path(["manifests", "reference_runtime_manifest.compiled.json"])

    command = Keyword.get(opts, :command) || recognition_command()

    {output, exit_code} =
      System.cmd(command, ["compile-corpus", input_path, output_path], stderr_to_stdout: true)

    if exit_code == 0 do
      Mix.shell().info(String.trim(output))
    else
      Mix.raise("compile-corpus failed with exit_code=#{exit_code}: #{String.trim(output)}")
    end
  end

  defp recognition_command do
    Application.get_env(:grimoire, Grimoire.Recognition, [])[:command] ||
      Mix.raise("Recognition command is not configured.")
  end
end
