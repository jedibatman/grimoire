defmodule Grimoire.Operations.Workers.CatalogRefreshWorker do
  @moduledoc """
  Runs the real MTG catalog import flow behind a persisted Oban job.
  """

  use Oban.Worker,
    queue: :catalog_refresh,
    max_attempts: 5,
    unique: [period: :infinity, states: :incomplete, keys: [:source_kind]]

  require Logger

  alias Ecto.Changeset
  alias Grimoire.Catalog
  alias Grimoire.Operations
  alias Oban.Job

  @impl Oban.Worker
  def perform(%Job{id: job_id, attempt: attempt, args: args}) do
    with {:ok, normalized_args} <- Operations.normalize_mtg_catalog_refresh_job_args(args),
         {:ok, _result} <-
           Catalog.import_mtg(source_kind(normalized_args), import_opts(normalized_args, job_id)) do
      :ok
    else
      {:error, %Changeset{} = changeset} ->
        message = invalid_args_message(changeset)

        Logger.warning(
          "catalog_refresh_job_cancelled_invalid_args: #{message}",
          job_id: job_id,
          attempt: attempt,
          source_kind: Map.get(args, "source_kind")
        )

        {:cancel, message}

      {:error, reason} ->
        message = format_reason(reason)

        Logger.error(
          "catalog_refresh_job_failed: #{message}",
          job_id: job_id,
          attempt: attempt,
          source_kind: Map.get(args, "source_kind")
        )

        {:error, message}
    end
  rescue
    error ->
      message = Exception.message(error)

      Logger.error(
        "catalog_refresh_job_failed: #{message}",
        job_id: job_id,
        attempt: attempt,
        source_kind: Map.get(args, "source_kind")
      )

      {:error, message}
  end

  @impl Oban.Worker
  def timeout(_job), do: :timer.hours(1)

  defp source_kind(%{"source_kind" => source_kind}), do: source_kind

  defp import_opts(args, job_id) do
    [force: Map.get(args, "force", false), oban_job_id: job_id]
    |> maybe_put_import_opt(:from_file, Map.get(args, "from_file"))
    |> maybe_put_import_opt(:sets_from_file, Map.get(args, "sets_from_file"))
  end

  defp maybe_put_import_opt(opts, _key, nil), do: opts
  defp maybe_put_import_opt(opts, key, value), do: Keyword.put(opts, key, value)

  defp invalid_args_message(changeset) do
    changeset
    |> Changeset.traverse_errors(fn {message, _opts} -> message end)
    |> Enum.map_join(", ", fn {field, messages} ->
      "#{field} #{Enum.join(messages, ", ")}"
    end)
    |> then(&"Invalid catalog refresh job args: #{&1}")
  end

  defp format_reason(%_{} = exception), do: Exception.message(exception)
  defp format_reason(reason) when is_binary(reason), do: reason
  defp format_reason(reason), do: inspect(reason)
end
