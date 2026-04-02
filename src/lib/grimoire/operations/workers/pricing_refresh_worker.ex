defmodule Grimoire.Operations.Workers.PricingRefreshWorker do
  @moduledoc """
  Runs the MTG pricing-only refresh flow behind a persisted Oban job.
  """

  use Oban.Worker,
    queue: :pricing_refresh,
    max_attempts: 5,
    unique: [period: :infinity, states: :incomplete, keys: [:from_file]]

  require Logger

  alias Ecto.Changeset
  alias Grimoire.Catalog
  alias Grimoire.Operations
  alias Oban.Job

  @impl Oban.Worker
  def perform(%Job{id: job_id, attempt: attempt, args: args}) do
    with {:ok, normalized_args} <- Operations.normalize_mtg_pricing_refresh_job_args(args),
         {:ok, refresh} <- Catalog.refresh_mtg_pricing(refresh_opts(normalized_args, job_id)) do
      Logger.info(
        "pricing_refresh_job_completed: status=#{refresh.status} matched=#{refresh.matched_print_count || 0} updated=#{refresh.updated_print_count || 0} missing=#{refresh.missing_print_count || 0}",
        job_id: job_id,
        attempt: attempt
      )

      :ok
    else
      {:error, %Changeset{} = changeset} ->
        message = invalid_args_message(changeset)

        Logger.warning(
          "pricing_refresh_job_cancelled_invalid_args: #{message}",
          job_id: job_id,
          attempt: attempt
        )

        {:cancel, message}

      {:error, reason} ->
        message = format_reason(reason)

        Logger.error(
          "pricing_refresh_job_failed: #{message}",
          job_id: job_id,
          attempt: attempt
        )

        {:error, message}
    end
  rescue
    error ->
      message = Exception.message(error)

      Logger.error(
        "pricing_refresh_job_failed: #{message}",
        job_id: job_id,
        attempt: attempt
      )

      {:error, message}
  end

  @impl Oban.Worker
  def timeout(_job), do: :timer.hours(1)

  defp refresh_opts(args, job_id) do
    [force: Map.get(args, "force", false), oban_job_id: job_id]
    |> maybe_put_refresh_opt(:from_file, Map.get(args, "from_file"))
  end

  defp maybe_put_refresh_opt(opts, _key, nil), do: opts
  defp maybe_put_refresh_opt(opts, key, value), do: Keyword.put(opts, key, value)

  defp invalid_args_message(changeset) do
    changeset
    |> Changeset.traverse_errors(fn {message, _opts} -> message end)
    |> Enum.map_join(", ", fn {field, messages} ->
      "#{field} #{Enum.join(messages, ", ")}"
    end)
    |> then(&"Invalid pricing refresh job args: #{&1}")
  end

  defp format_reason(%_{} = exception), do: Exception.message(exception)
  defp format_reason(reason) when is_binary(reason), do: reason
  defp format_reason(reason), do: inspect(reason)
end
