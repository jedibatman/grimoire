defmodule Mix.Tasks.Recognition.Ml.MaterializeSplits do
  @moduledoc """
  Materializes `splits.jsonl` from capture and derived-label manifests.
  """

  use Mix.Task

  alias Grimoire.Recognition.ML
  alias Grimoire.Recognition.ML.{Manifest, Splits}

  @shortdoc "Materializes recognition split assignments"

  @impl Mix.Task
  def run(args) do
    {opts, _argv, _invalid} =
      OptionParser.parse(args,
        strict: [
          captures: :string,
          labels: :string,
          output: :string,
          held_out_set_code: :keep
        ]
      )

    captures_path = Keyword.get(opts, :captures) || Mix.raise("--captures is required")
    labels_path = Keyword.get(opts, :labels) || Mix.raise("--labels is required")

    output_path =
      Keyword.get(opts, :output) || ML.workspace_path(["manifests", "splits.jsonl"])

    held_out_set_codes =
      opts
      |> Keyword.get_values(:held_out_set_code)
      |> Enum.map(&String.downcase/1)

    ML.ensure_workspace!()

    captures = Manifest.read_rows!(captures_path)
    labels = Manifest.read_rows!(labels_path)

    %{rows: rows, leakage_errors: leakage_errors} =
      Splits.materialize(captures, labels, held_out_set_codes: held_out_set_codes)

    if leakage_errors != [] do
      Mix.raise("""
      Split materialization produced leakage errors

      #{Enum.join(leakage_errors, "\n")}
      """)
    end

    Manifest.write_rows!(output_path, rows)
    report = Manifest.validate_file(:splits, output_path)

    if report.valid? do
      Mix.shell().info("Wrote split assignments to #{output_path}")
      Mix.shell().info("rows=#{report.row_count} digest=#{report.digest}")
    else
      Mix.raise("""
      Split output failed validation

      #{Enum.join(report.errors, "\n")}
      """)
    end
  end
end
