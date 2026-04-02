defmodule Mix.Tasks.Catalog.Sync do
  @moduledoc """
  Enqueues a persisted MTG catalog refresh job.
  """

  use Mix.Task

  alias Ecto.Changeset
  alias Grimoire.Operations
  alias Grimoire.Operations.JobSummary

  @shortdoc "Enqueues a persisted MTG catalog refresh job"

  @impl Mix.Task
  def run(args) do
    Mix.Task.run("app.start")

    {opts, positional, invalid} =
      OptionParser.parse(args,
        strict: [force: :boolean, from_file: :string, sets_from_file: :string]
      )

    if invalid != [] do
      Mix.raise("Unsupported options: #{inspect(invalid)}")
    end

    case positional do
      ["mtg"] ->
        enqueue_mtg_refresh(opts)

      _ ->
        Mix.raise(
          "Usage: mix catalog.sync mtg [--force] [--from-file /path/to/default-cards.json[.gz]] [--sets-from-file /path/to/sets.json]"
        )
    end
  end

  defp enqueue_mtg_refresh(opts) do
    case Operations.enqueue_mtg_catalog_refresh(:snapshot, opts) do
      {:ok, job} ->
        summary = job |> Operations.summarize_job() |> JobSummary.to_map()

        if summary.conflict do
          Mix.shell().info(
            "Catalog refresh job ##{summary.id} is already queued in #{summary.queue} (state: #{summary.state_label})."
          )
        else
          Mix.shell().info(
            "Queued catalog refresh job ##{summary.id} in #{summary.queue} (state: #{summary.state_label}, source: #{summary.source_kind})."
          )
        end

      {:error, %Changeset{} = changeset} ->
        Mix.raise("MTG catalog refresh enqueue failed: #{format_changeset_errors(changeset)}")
    end
  end

  defp format_changeset_errors(changeset) do
    changeset
    |> Changeset.traverse_errors(fn {message, _opts} -> message end)
    |> Enum.map_join(", ", fn {field, messages} -> "#{field} #{Enum.join(messages, ", ")}" end)
  end
end
