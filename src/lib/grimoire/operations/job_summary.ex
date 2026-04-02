# credo:disable-for-this-file Credo.Check.Warning.StructFieldAmount

defmodule Grimoire.Operations.JobSummary do
  @moduledoc """
  Stable operator-facing summary for a persisted maintenance job.
  """

  alias Grimoire.Catalog.{Import, PricingRefresh}
  alias Grimoire.Operations.Workers.{CatalogRefreshWorker, PricingRefreshWorker}
  alias Oban.Job

  @catalog_refresh_worker CatalogRefreshWorker |> Module.split() |> Enum.join(".")
  @pricing_refresh_worker PricingRefreshWorker |> Module.split() |> Enum.join(".")

  @type t :: %__MODULE__{
          id: integer(),
          domain: String.t(),
          domain_label: String.t(),
          operation: String.t(),
          operation_label: String.t(),
          queue: String.t(),
          worker: String.t(),
          state: String.t(),
          state_label: String.t(),
          source_kind: String.t() | nil,
          attempt: integer(),
          max_attempts: integer(),
          conflict: boolean(),
          inserted_at: DateTime.t() | nil,
          scheduled_at: DateTime.t() | nil,
          attempted_at: DateTime.t() | nil,
          cancelled_at: DateTime.t() | nil,
          completed_at: DateTime.t() | nil,
          discarded_at: DateTime.t() | nil,
          last_error: String.t() | nil,
          import_id: Ecto.UUID.t() | nil,
          import_status: String.t() | nil,
          import_started_at: DateTime.t() | nil,
          import_finished_at: DateTime.t() | nil,
          import_source_updated_at: DateTime.t() | nil,
          import_sets_updated_at: DateTime.t() | nil,
          import_error_summary: String.t() | nil,
          import_warning_summary: String.t() | nil,
          import_card_count: integer() | nil,
          import_oracle_count: integer() | nil,
          import_print_count: integer() | nil,
          import_set_count: integer() | nil,
          import_skipped_count: integer() | nil,
          pricing_refresh_id: Ecto.UUID.t() | nil,
          pricing_refresh_status: String.t() | nil,
          pricing_refresh_started_at: DateTime.t() | nil,
          pricing_refresh_finished_at: DateTime.t() | nil,
          pricing_refresh_error_summary: String.t() | nil,
          pricing_refresh_matched_print_count: integer() | nil,
          pricing_refresh_updated_print_count: integer() | nil,
          pricing_refresh_missing_print_count: integer() | nil
        }

  defstruct [
    :id,
    :domain,
    :domain_label,
    :operation,
    :operation_label,
    :queue,
    :worker,
    :state,
    :state_label,
    :source_kind,
    :attempt,
    :max_attempts,
    :conflict,
    :inserted_at,
    :scheduled_at,
    :attempted_at,
    :cancelled_at,
    :completed_at,
    :discarded_at,
    :last_error,
    :import_id,
    :import_status,
    :import_started_at,
    :import_finished_at,
    :import_source_updated_at,
    :import_sets_updated_at,
    :import_error_summary,
    :import_warning_summary,
    :import_card_count,
    :import_oracle_count,
    :import_print_count,
    :import_set_count,
    :import_skipped_count,
    :pricing_refresh_id,
    :pricing_refresh_status,
    :pricing_refresh_started_at,
    :pricing_refresh_finished_at,
    :pricing_refresh_error_summary,
    :pricing_refresh_matched_print_count,
    :pricing_refresh_updated_print_count,
    :pricing_refresh_missing_print_count
  ]

  @doc """
  Builds a normalized summary from an Oban job row and an optional linked audit record.
  """
  def from_records(%Job{} = job, record \\ nil) do
    source_kind = Map.get(job.args, "source_kind")

    __MODULE__
    |> struct(base_fields(job, source_kind, record))
    |> merge_record_fields(record)
  end

  @doc """
  Converts a summary into a JSON-friendly payload for API and compatibility surfaces.
  """
  def to_map(%__MODULE__{} = summary) do
    %{
      id: summary.id,
      domain: summary.domain,
      domain_label: summary.domain_label,
      operation: summary.operation,
      operation_label: summary.operation_label,
      queue: summary.queue,
      worker: summary.worker,
      state: summary.state,
      state_label: summary.state_label,
      source_kind: summary.source_kind,
      attempt: summary.attempt,
      max_attempts: summary.max_attempts,
      conflict: summary.conflict,
      inserted_at: summary.inserted_at,
      scheduled_at: summary.scheduled_at,
      attempted_at: summary.attempted_at,
      cancelled_at: summary.cancelled_at,
      completed_at: summary.completed_at,
      discarded_at: summary.discarded_at,
      last_error: summary.last_error,
      import_id: summary.import_id,
      import_status: summary.import_status,
      import_started_at: summary.import_started_at,
      import_finished_at: summary.import_finished_at,
      import_source_updated_at: summary.import_source_updated_at,
      import_sets_updated_at: summary.import_sets_updated_at,
      import_error_summary: summary.import_error_summary,
      import_warning_summary: summary.import_warning_summary,
      import_card_count: summary.import_card_count,
      import_oracle_count: summary.import_oracle_count,
      import_print_count: summary.import_print_count,
      import_set_count: summary.import_set_count,
      import_skipped_count: summary.import_skipped_count,
      pricing_refresh_id: summary.pricing_refresh_id,
      pricing_refresh_status: summary.pricing_refresh_status,
      pricing_refresh_started_at: summary.pricing_refresh_started_at,
      pricing_refresh_finished_at: summary.pricing_refresh_finished_at,
      pricing_refresh_error_summary: summary.pricing_refresh_error_summary,
      pricing_refresh_matched_print_count: summary.pricing_refresh_matched_print_count,
      pricing_refresh_updated_print_count: summary.pricing_refresh_updated_print_count,
      pricing_refresh_missing_print_count: summary.pricing_refresh_missing_print_count
    }
  end

  @doc """
  Returns the most relevant operator-facing activity timestamp for a job summary.
  """
  def activity_at(%__MODULE__{} = summary) do
    completed_activity_at(summary) || in_progress_activity_at(summary) || summary.inserted_at
  end

  @doc """
  Returns true when the job represents an open failure that still needs operator attention.
  """
  def open_failure?(%__MODULE__{state: state}) when state in ["retryable", "discarded"], do: true

  def open_failure?(%__MODULE__{import_status: "failed"}), do: true
  def open_failure?(%__MODULE__{pricing_refresh_status: "failed"}), do: true
  def open_failure?(_summary), do: false

  @doc """
  Returns the most relevant operator-facing error summary, if one exists.
  """
  def error_summary(%__MODULE__{last_error: last_error}) when is_binary(last_error) do
    case String.trim(last_error) do
      "" -> nil
      normalized_last_error -> normalized_last_error
    end
  end

  def error_summary(_summary), do: nil

  defp completed_activity_at(summary) do
    summary.pricing_refresh_finished_at || summary.import_finished_at || summary.completed_at ||
      summary.discarded_at || summary.cancelled_at
  end

  defp in_progress_activity_at(summary) do
    summary.pricing_refresh_started_at || summary.import_started_at || summary.attempted_at ||
      summary.scheduled_at
  end

  defp base_fields(job, source_kind, record) do
    %{
      domain: domain,
      domain_label: domain_label,
      operation: operation,
      operation_label: operation_label
    } =
      operation_metadata(job.worker, source_kind)

    %{
      id: job.id,
      domain: domain,
      domain_label: domain_label,
      operation: operation,
      operation_label: operation_label,
      queue: job.queue,
      worker: job.worker,
      state: job.state,
      state_label: state_label(job.state),
      source_kind: source_kind,
      attempt: job.attempt,
      max_attempts: job.max_attempts,
      conflict: Map.get(job, :conflict?, false),
      inserted_at: job.inserted_at,
      scheduled_at: job.scheduled_at,
      attempted_at: job.attempted_at,
      cancelled_at: job.cancelled_at,
      completed_at: job.completed_at,
      discarded_at: job.discarded_at,
      last_error: last_error(job, record)
    }
  end

  defp merge_record_fields(summary, %Import{} = import) do
    summary
    |> Map.put(:import_id, import.id)
    |> Map.put(:import_status, import.status)
    |> Map.put(:import_started_at, import.started_at)
    |> Map.put(:import_finished_at, import.finished_at)
    |> Map.put(:import_source_updated_at, import.source_updated_at)
    |> Map.put(:import_sets_updated_at, import.sets_updated_at)
    |> Map.put(:import_error_summary, import.error_summary)
    |> Map.put(:import_warning_summary, import.warning_summary)
    |> Map.put(:import_card_count, import.card_count)
    |> Map.put(:import_oracle_count, import.oracle_count)
    |> Map.put(:import_print_count, import.print_count)
    |> Map.put(:import_set_count, import.set_count)
    |> Map.put(:import_skipped_count, import.skipped_count)
  end

  defp merge_record_fields(summary, %PricingRefresh{} = refresh) do
    summary
    |> Map.put(:pricing_refresh_id, refresh.id)
    |> Map.put(:pricing_refresh_status, refresh.status)
    |> Map.put(:pricing_refresh_started_at, refresh.started_at)
    |> Map.put(:pricing_refresh_finished_at, refresh.finished_at)
    |> Map.put(:pricing_refresh_error_summary, refresh.error_summary)
    |> Map.put(:pricing_refresh_matched_print_count, refresh.matched_print_count)
    |> Map.put(:pricing_refresh_updated_print_count, refresh.updated_print_count)
    |> Map.put(:pricing_refresh_missing_print_count, refresh.missing_print_count)
  end

  defp merge_record_fields(summary, nil), do: summary

  defp operation_metadata(@catalog_refresh_worker, "seed") do
    %{
      domain: "card_data",
      domain_label: "Card Data",
      operation: "catalog_refresh",
      operation_label: "Seed refresh"
    }
  end

  defp operation_metadata(@catalog_refresh_worker, "snapshot") do
    %{
      domain: "card_data",
      domain_label: "Card Data",
      operation: "catalog_refresh",
      operation_label: "Snapshot refresh"
    }
  end

  defp operation_metadata(@catalog_refresh_worker, _source_kind) do
    %{
      domain: "card_data",
      domain_label: "Card Data",
      operation: "catalog_refresh",
      operation_label: "Catalog refresh"
    }
  end

  defp operation_metadata(@pricing_refresh_worker, _source_kind) do
    %{
      domain: "pricing",
      domain_label: "Pricing",
      operation: "pricing_refresh",
      operation_label: "Pricing refresh"
    }
  end

  defp operation_metadata(_worker, _source_kind) do
    %{
      domain: "operations",
      domain_label: "Operations",
      operation: "maintenance_job",
      operation_label: "Maintenance job"
    }
  end

  defp state_label("available"), do: "Queued"
  defp state_label("scheduled"), do: "Scheduled"
  defp state_label("executing"), do: "Running"
  defp state_label("retryable"), do: "Retryable"
  defp state_label("completed"), do: "Completed"
  defp state_label("cancelled"), do: "Cancelled"
  defp state_label("discarded"), do: "Discarded"
  defp state_label(state) when is_binary(state), do: String.capitalize(state)
  defp state_label(_state), do: "Unknown"

  defp last_error(%Job{errors: errors}, %Import{error_summary: error_summary})
       when is_list(errors) and is_binary(error_summary) and error_summary != "" do
    latest_job_error(errors) || error_summary
  end

  defp last_error(%Job{errors: errors}, %PricingRefresh{error_summary: error_summary})
       when is_list(errors) and is_binary(error_summary) and error_summary != "" do
    latest_job_error(errors) || error_summary
  end

  defp last_error(%Job{errors: errors}, _record) when is_list(errors),
    do: latest_job_error(errors)

  defp last_error(_job, %Import{error_summary: error_summary}) when is_binary(error_summary),
    do: error_summary

  defp last_error(_job, %PricingRefresh{error_summary: error_summary})
       when is_binary(error_summary),
       do: error_summary

  defp last_error(_job, _record), do: nil

  defp latest_job_error([]), do: nil

  defp latest_job_error(errors) do
    errors
    |> List.last()
    |> case do
      %{"error" => error} when is_binary(error) -> error
      %{error: error} when is_binary(error) -> error
      _ -> nil
    end
  end
end
