defmodule Grimoire.Recognition.Workers.ArtifactPurgeWorker do
  @moduledoc """
  Deletes expired retained-recognition files behind persisted Oban jobs while
  preserving inspectable metadata rows.
  """

  use Oban.Worker,
    queue: :recognition_retention,
    max_attempts: 5,
    unique: [period: :infinity, states: :incomplete, keys: [:artifact_id]]

  require Logger

  alias Ecto.Changeset
  alias Grimoire.Recognition.Retention
  alias Oban.Job

  @impl Oban.Worker
  def perform(%Job{id: job_id, attempt: attempt, args: args}) do
    with {:ok, normalized_args} <- Retention.normalize_purge_job_args(args),
         {:ok, artifact} <- Retention.purge_artifact(normalized_args.artifact_id) do
      Logger.info(
        "recognition_artifact_purged: artifact_id=#{artifact.id}",
        job_id: job_id,
        attempt: attempt
      )

      :ok
    else
      {:error, %Changeset{} = changeset} ->
        message = invalid_args_message(changeset)

        Logger.warning(
          "recognition_artifact_purge_cancelled_invalid_args: #{message}",
          job_id: job_id,
          attempt: attempt,
          artifact_id: Map.get(args, "artifact_id")
        )

        {:cancel, message}

      {:error, :not_found} ->
        message = "Retained artifact was not found."

        Logger.warning(
          "recognition_artifact_purge_cancelled_not_found: #{message}",
          job_id: job_id,
          attempt: attempt,
          artifact_id: Map.get(args, "artifact_id")
        )

        {:cancel, message}

      {:error, {:purge_failed, message}} ->
        Logger.error(
          "recognition_artifact_purge_failed: #{message}",
          job_id: job_id,
          attempt: attempt,
          artifact_id: Map.get(args, "artifact_id")
        )

        {:error, message}
    end
  rescue
    error ->
      message = "recognition artifact purge raised #{inspect(error.__struct__)}"

      Logger.error(
        "recognition_artifact_purge_failed: #{message}",
        job_id: job_id,
        attempt: attempt,
        artifact_id: Map.get(args, "artifact_id")
      )

      {:error, message}
  end

  @impl Oban.Worker
  def timeout(_job), do: :timer.minutes(1)

  defp invalid_args_message(changeset) do
    changeset
    |> Changeset.traverse_errors(fn {message, _opts} -> message end)
    |> Enum.map_join(", ", fn {field, messages} ->
      "#{field} #{Enum.join(messages, ", ")}"
    end)
    |> then(&"Invalid recognition retention purge job args: #{&1}")
  end
end
