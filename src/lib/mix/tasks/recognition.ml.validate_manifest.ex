defmodule Mix.Tasks.Recognition.Ml.ValidateManifest do
  @moduledoc """
  Validates a recognition-ML JSONL manifest against one of the planned schemas.
  """

  use Mix.Task

  alias Grimoire.Recognition.ML.Manifest

  @shortdoc "Validates a recognition-ML manifest"

  @impl Mix.Task
  def run(args) do
    {opts, _argv, _invalid} =
      OptionParser.parse(args,
        strict: [schema: :string, path: :string]
      )

    schema = Keyword.get(opts, :schema) || Mix.raise("--schema is required")
    path = Keyword.get(opts, :path) || Mix.raise("--path is required")
    report = Manifest.validate_file(schema, path)

    if report.valid? do
      Mix.shell().info("Manifest valid: #{path}")
      Mix.shell().info("schema=#{schema} rows=#{report.row_count} digest=#{report.digest}")
    else
      Mix.raise("""
      Manifest validation failed for #{path}

      #{Enum.join(report.errors, "\n")}
      """)
    end
  end
end
