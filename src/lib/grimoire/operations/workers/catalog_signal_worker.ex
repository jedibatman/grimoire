defmodule Grimoire.Operations.Workers.CatalogSignalWorker do
  @moduledoc """
  Evaluates conservative MTG catalog smart signals behind a persisted Oban job.
  """

  use Oban.Worker,
    queue: :catalog_signal,
    max_attempts: 5,
    unique: [period: :infinity, states: :incomplete]

  require Logger

  alias Ecto.Changeset
  alias Grimoire.Catalog.RefreshSignalEvaluation
  alias Grimoire.Operations
  alias Oban.Job

  @impl Oban.Worker
  def perform(%Job{id: job_id, attempt: attempt, args: args}) do
    case Operations.normalize_mtg_catalog_signal_job_args(args) do
      {:ok, _normalized_args} ->
        run_signal_evaluation(job_id, attempt)

      {:error, %Changeset{} = changeset} ->
        message = invalid_args_message(changeset)

        Logger.warning(
          "catalog_signal_job_cancelled_invalid_args: #{message}",
          job_id: job_id,
          attempt: attempt
        )

        {:cancel, message}
    end
  rescue
    error ->
      message = Exception.message(error)

      Logger.error(
        "catalog_signal_job_failed: #{message}",
        job_id: job_id,
        attempt: attempt
      )

      {:error, message}
  end

  @impl Oban.Worker
  def timeout(_job), do: :timer.hours(1)

  defp run_signal_evaluation(job_id, attempt) do
    case Operations.run_mtg_catalog_refresh_signals() do
      {:ok, %RefreshSignalEvaluation{} = evaluation} ->
        Logger.info(
          "catalog_signal_job_completed: decision=#{evaluation.decision} snapshot_job_id=#{evaluation.snapshot_job_id || "none"}",
          job_id: job_id,
          attempt: attempt
        )

        :ok

      {:error, %Changeset{} = changeset} ->
        message = invalid_evaluation_message(changeset)

        Logger.error(
          "catalog_signal_job_failed: #{message}",
          job_id: job_id,
          attempt: attempt
        )

        {:error, message}

      {:error, reason} ->
        message = format_reason(reason)

        Logger.error(
          "catalog_signal_job_failed: #{message}",
          job_id: job_id,
          attempt: attempt
        )

        {:error, message}
    end
  end

  defp invalid_args_message(changeset) do
    invalid_changeset_message(changeset, "Invalid catalog signal job args")
  end

  defp invalid_evaluation_message(changeset) do
    invalid_changeset_message(changeset, "Catalog signal evaluation could not be persisted")
  end

  defp invalid_changeset_message(changeset, prefix) do
    changeset
    |> Changeset.traverse_errors(fn {message, _opts} -> message end)
    |> Enum.map_join(", ", fn {field, messages} ->
      "#{field} #{Enum.join(messages, ", ")}"
    end)
    |> then(&"#{prefix}: #{&1}")
  end

  defp format_reason(%_{} = exception), do: Exception.message(exception)
  defp format_reason(reason) when is_binary(reason), do: reason
  defp format_reason(reason), do: inspect(reason)
end
