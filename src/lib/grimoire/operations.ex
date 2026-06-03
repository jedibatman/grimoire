defmodule Grimoire.Operations do
  @moduledoc """
  Persisted operational job helpers for admin-triggered maintenance work.
  """

  import Ecto.Changeset
  import Ecto.Query, warn: false

  alias Ecto.Multi
  alias Grimoire.Catalog
  alias Grimoire.Catalog.{Import, PricingRefresh, RefreshSignalEvaluation, RefreshSignals}

  alias Grimoire.Operations.{
    JobSummary,
    Workers.CatalogRefreshWorker,
    Workers.CatalogSignalWorker,
    Workers.PricingRefreshWorker
  }

  alias Grimoire.Repo
  alias Oban.Job

  require Logger

  @catalog_refresh_arg_types %{
    source_kind: :string,
    force: :boolean,
    from_file: :string,
    sets_from_file: :string
  }
  @pricing_refresh_arg_types %{force: :boolean, from_file: :string}
  @catalog_refresh_worker CatalogRefreshWorker |> Module.split() |> Enum.join(".")
  @pricing_refresh_worker PricingRefreshWorker |> Module.split() |> Enum.join(".")
  @default_recent_job_limit 8
  @default_recent_signal_evaluation_limit 8
  @default_refresh_failure_limit 2
  @signal_queue_decision "queue"
  @signal_reuse_decision "reuse"
  @signal_skip_decision "skip"
  @signal_failed_decision "failed"
  @active_job_states ~w(available scheduled executing)
  @retryable_job_states ~w(retryable discarded)
  @cancellable_job_states ~w(available scheduled)
  @open_failure_job_states @retryable_job_states
  @refresh_workers [@catalog_refresh_worker, @pricing_refresh_worker]
  @source_kinds ~w(seed snapshot)
  @stale_executing_refresh_after_seconds 2 * 60 * 60
  @stale_refresh_error_summary "Refresh job was marked stale after remaining in running state past its timeout."

  @doc """
  Enqueues a persisted MTG catalog refresh job.
  """
  def enqueue_mtg_catalog_refresh(source, opts \\ []) when is_list(opts) or is_map(opts) do
    with {:ok, args} <- normalize_mtg_catalog_refresh(source, opts) do
      args
      |> CatalogRefreshWorker.new()
      |> Oban.insert()
    end
  end

  @doc """
  Enqueues a persisted MTG pricing-only refresh job.
  """
  def enqueue_mtg_pricing_refresh(opts \\ []) when is_list(opts) or is_map(opts) do
    with {:ok, args} <- normalize_mtg_pricing_refresh(opts) do
      args
      |> PricingRefreshWorker.new()
      |> Oban.insert()
    end
  end

  @doc """
  Marks orphaned refresh jobs as discarded after they have been running longer than
  the refresh worker timeout window.

  This is intentionally scoped to Grimoire-owned refresh workers so a stale Oban
  `executing` row cannot keep the admin console or unique job constraints stuck
  after a crashed local VM.
  """
  def discard_stale_refresh_jobs(opts \\ []) do
    now = Keyword.get_lazy(opts, :now, fn -> DateTime.utc_now() end)
    cutoff = DateTime.add(now, -stale_executing_refresh_after_seconds(opts), :second)

    stale_jobs =
      Repo.all(
        from job in Job,
          where: job.worker in ^@refresh_workers and job.state == "executing",
          order_by: [asc: job.attempted_at, asc: job.inserted_at]
      )
      |> Enum.filter(&stale_executing_refresh_job?(&1, cutoff))

    discarded_jobs =
      stale_jobs
      |> Enum.map(&discard_stale_refresh_job(&1, now))
      |> Enum.filter(&match?({:ok, %Job{}}, &1))
      |> Enum.map(fn {:ok, job} -> job end)

    {:ok,
     %{discarded_count: Enum.count(discarded_jobs), job_ids: Enum.map(discarded_jobs, & &1.id)}}
  end

  @doc """
  Returns the configured cron expression used to enqueue the recurring MTG snapshot catalog refresh.
  """
  def mtg_catalog_snapshot_refresh_cron do
    catalog_snapshot_refresh_config()
    |> Keyword.get(:cron, "@weekly")
  end

  @doc """
  Returns the Oban crontab entries used to schedule the recurring MTG snapshot catalog refresh.
  """
  def mtg_catalog_snapshot_refresh_crontab do
    [
      {mtg_catalog_snapshot_refresh_cron(), CatalogRefreshWorker,
       args: %{source_kind: "snapshot"}}
    ]
  end

  @doc """
  Returns shared freshness metadata for the latest successful MTG snapshot catalog import.
  """
  def mtg_catalog_snapshot_freshness(opts \\ []) do
    Catalog.mtg_catalog_snapshot_freshness(opts)
  end

  @doc """
  Returns the configured cron expression used to enqueue the daily MTG catalog smart-signal evaluation.
  """
  def mtg_catalog_signal_cron do
    catalog_signal_config()
    |> Keyword.get(:cron, "@daily")
  end

  @doc """
  Returns the Oban crontab entries used to schedule the daily MTG catalog smart-signal evaluation.
  """
  def mtg_catalog_signal_crontab do
    [{mtg_catalog_signal_cron(), CatalogSignalWorker}]
  end

  @doc """
  Evaluates conservative MTG catalog smart signals, persists the bounded evidence row,
  and queues or reuses plain snapshot refresh work when needed.
  """
  def run_mtg_catalog_refresh_signals(opts \\ []) do
    evaluation_attrs = evaluate_mtg_catalog_refresh_signals(opts)

    Multi.new()
    |> maybe_insert_snapshot_job(evaluation_attrs)
    |> Multi.insert(:signal_evaluation, fn changes ->
      finalized_attrs =
        finalize_signal_evaluation_attrs(evaluation_attrs, Map.get(changes, :snapshot_job))

      RefreshSignalEvaluation.changeset(%RefreshSignalEvaluation{}, finalized_attrs)
    end)
    |> Repo.transaction()
    |> case do
      {:ok, %{signal_evaluation: evaluation}} -> {:ok, evaluation}
      {:error, _operation, reason, _changes_so_far} -> {:error, reason}
    end
  end

  @doc """
  Lists bounded operator-facing summaries for recent MTG catalog smart-signal evaluations.
  """
  def list_recent_catalog_signal_evaluation_summaries(opts \\ []) do
    limit = Keyword.get(opts, :limit, @default_recent_signal_evaluation_limit)

    evaluations =
      Repo.all(
        from evaluation in RefreshSignalEvaluation,
          order_by: [desc: evaluation.evaluated_at, desc: evaluation.inserted_at],
          limit: ^limit
      )

    snapshot_jobs_by_id = snapshot_jobs_by_id(evaluations)

    Enum.map(evaluations, fn evaluation ->
      summarize_catalog_signal_evaluation(
        evaluation,
        Map.get(snapshot_jobs_by_id, evaluation.snapshot_job_id)
      )
    end)
  end

  @doc """
  Returns the configured cron expression used to enqueue the daily MTG pricing refresh.
  """
  def mtg_pricing_refresh_cron do
    pricing_refresh_config()
    |> Keyword.get(:cron, "@daily")
  end

  @doc """
  Returns the Oban crontab entries used to schedule the daily MTG pricing refresh.
  """
  def mtg_pricing_refresh_crontab do
    [{mtg_pricing_refresh_cron(), PricingRefreshWorker}]
  end

  @doc false
  def normalize_mtg_catalog_refresh_job_args(args) when is_map(args) do
    args
    |> catalog_refresh_changeset()
    |> apply_job_action()
  end

  @doc false
  def normalize_mtg_catalog_signal_job_args(args) when is_map(args) do
    changeset =
      {%{}, %{}}
      |> cast(%{}, [])
      |> validate_catalog_signal_job_args(args)

    case apply_action(changeset, :validate) do
      {:ok, _normalized_args} -> {:ok, %{}}
      {:error, changeset} -> {:error, changeset}
    end
  end

  @doc false
  def normalize_mtg_pricing_refresh_job_args(args) when is_map(args) do
    args
    |> pricing_refresh_changeset()
    |> apply_job_action()
  end

  @doc """
  Returns a normalized operator-facing summary for a persisted catalog refresh job.
  """
  def summarize_job(%Job{} = job) do
    job
    |> imports_by_job_id()
    |> then(fn imports_by_job_id ->
      JobSummary.from_records(job, Map.get(imports_by_job_id, job.id))
    end)
  end

  @doc """
  Returns a normalized operator-facing summary for a persisted pricing refresh job.
  """
  def summarize_pricing_job(%Job{} = job) do
    job
    |> pricing_refreshes_by_job_id()
    |> then(fn refreshes_by_job_id ->
      JobSummary.from_records(job, Map.get(refreshes_by_job_id, job.id))
    end)
  end

  @doc """
  Lists recent persisted catalog refresh jobs in operator-facing summary form.
  """
  def list_recent_job_summaries(opts \\ []) do
    limit = Keyword.get(opts, :limit, @default_recent_job_limit)

    jobs =
      Repo.all(
        from job in Job,
          where: job.worker == ^@catalog_refresh_worker,
          order_by: [desc: job.inserted_at],
          limit: ^limit
      )

    imports_by_job_id = imports_by_job_id(jobs)

    Enum.map(jobs, fn job ->
      JobSummary.from_records(job, Map.get(imports_by_job_id, job.id))
    end)
  end

  @doc """
  Lists recent persisted pricing refresh jobs in operator-facing summary form.
  """
  def list_recent_pricing_job_summaries(opts \\ []) do
    limit = Keyword.get(opts, :limit, @default_recent_job_limit)

    jobs =
      Repo.all(
        from job in Job,
          where: job.worker == ^@pricing_refresh_worker,
          order_by: [desc: job.inserted_at],
          limit: ^limit
      )

    refreshes_by_job_id = pricing_refreshes_by_job_id(jobs)

    Enum.map(jobs, fn job ->
      JobSummary.from_records(job, Map.get(refreshes_by_job_id, job.id))
    end)
  end

  @doc """
  Lists bounded operator-facing refresh summaries for the pricing and card-data domains.
  """
  def list_refresh_domain_summaries(opts \\ []) do
    failure_limit = Keyword.get(opts, :failure_limit, @default_refresh_failure_limit)
    queue_counts_by_worker = active_queue_counts_by_worker()
    open_failure_counts_by_worker = open_failure_counts_by_worker()
    freshness_opts = Keyword.take(opts, [:now])

    Enum.map(refresh_domain_configs(freshness_opts), fn config ->
      freshness = config.freshness.()
      queue_counts = Map.get(queue_counts_by_worker, config.worker, %{})

      %{
        domain: config.domain,
        domain_label: config.domain_label,
        refresh_label: config.refresh_label,
        freshness_status: freshness.status,
        latest_success_at: freshness.last_refreshed_at,
        latest_success_source_updated_at: Map.get(freshness, :source_updated_at),
        latest_success_record_status: freshness_record_status(freshness),
        open_failure_count: Map.get(open_failure_counts_by_worker, config.worker, 0),
        open_failures: list_open_failure_summaries(config.worker, failure_limit),
        queue_state: %{
          queued_count: Map.get(queue_counts, "available", 0),
          scheduled_count: Map.get(queue_counts, "scheduled", 0),
          running_count: Map.get(queue_counts, "executing", 0),
          active_count:
            Enum.reduce(queue_counts, 0, fn {_state, count}, total -> total + count end)
        }
      }
    end)
  end

  @doc """
  Fetches one persisted refresh job summary by id across catalog and pricing domains.
  """
  def get_refresh_job_summary(job_id) do
    with {:ok, normalized_job_id} <- normalize_job_id(job_id),
         %Job{} = job <- Repo.get(Job, normalized_job_id),
         true <- refresh_worker?(job.worker) do
      {:ok, summarize_refresh_job(job)}
    else
      :error -> {:error, :invalid_job_id}
      nil -> {:error, :not_found}
      false -> {:error, :not_found}
    end
  end

  @doc """
  Retries a persisted refresh job only when the current state is retryable or discarded.
  """
  def retry_refresh_job(job_id) do
    perform_refresh_job_action(job_id, :retry)
  end

  @doc """
  Cancels a persisted refresh job only when the current state is available or scheduled.
  """
  def cancel_refresh_job(job_id) do
    perform_refresh_job_action(job_id, :cancel)
  end

  @doc """
  Fetches one persisted catalog refresh job summary by id.
  """
  def get_job_summary(job_id) do
    with {:ok, normalized_job_id} <- normalize_job_id(job_id),
         %Job{} = job <- Repo.get(Job, normalized_job_id),
         true <- job.worker == @catalog_refresh_worker do
      {:ok, summarize_job(job)}
    else
      :error -> {:error, :invalid_job_id}
      nil -> {:error, :not_found}
      false -> {:error, :not_found}
    end
  end

  @doc """
  Fetches one persisted pricing refresh job summary by id.
  """
  def get_pricing_job_summary(job_id) do
    with {:ok, normalized_job_id} <- normalize_job_id(job_id),
         %Job{} = job <- Repo.get(Job, normalized_job_id),
         true <- job.worker == @pricing_refresh_worker do
      {:ok, summarize_pricing_job(job)}
    else
      :error -> {:error, :invalid_job_id}
      nil -> {:error, :not_found}
      false -> {:error, :not_found}
    end
  end

  defp normalize_mtg_catalog_refresh(source, opts) do
    opts
    |> Map.new()
    |> Map.put(:source_kind, source)
    |> catalog_refresh_changeset()
    |> apply_job_action()
  end

  defp normalize_mtg_pricing_refresh(opts) do
    opts
    |> Map.new()
    |> pricing_refresh_changeset()
    |> apply_job_action()
  end

  defp apply_job_action(changeset) do
    case apply_action(changeset, :validate) do
      {:ok, args} -> {:ok, to_job_args(args)}
      {:error, changeset} -> {:error, changeset}
    end
  end

  defp evaluate_mtg_catalog_refresh_signals(opts) do
    now = signal_evaluation_now(opts)
    evaluator = signal_evaluator(opts)
    evaluator_opts = Keyword.drop(opts, [:signal_evaluator])

    case safe_evaluate_mtg_catalog_refresh_signals(evaluator, evaluator_opts) do
      {:ok, evaluation_attrs} ->
        normalize_signal_evaluation_result(evaluation_attrs, now)

      {:error, error_summary} ->
        failed_signal_evaluation_attrs(
          now,
          "Smart-signal evaluation raised unexpectedly.",
          error_summary
        )
    end
  end

  defp maybe_insert_snapshot_job(multi, %{decision: @signal_queue_decision}) do
    Oban.insert(multi, :snapshot_job, catalog_snapshot_refresh_job_changeset())
  end

  defp maybe_insert_snapshot_job(multi, _evaluation_attrs) do
    Multi.run(multi, :snapshot_job, fn _repo, _changes -> {:ok, nil} end)
  end

  defp finalize_signal_evaluation_attrs(
         %{decision: @signal_queue_decision} = evaluation_attrs,
         %Job{} = snapshot_job
       ) do
    evaluation_attrs
    |> Map.put(:decision, snapshot_job_decision(snapshot_job))
    |> Map.put(:snapshot_job_id, snapshot_job.id)
  end

  defp finalize_signal_evaluation_attrs(evaluation_attrs, _snapshot_job) do
    Map.put(evaluation_attrs, :snapshot_job_id, nil)
  end

  defp catalog_snapshot_refresh_job_changeset do
    {:ok, args} = normalize_mtg_catalog_refresh(:snapshot, [])
    CatalogRefreshWorker.new(args)
  end

  defp snapshot_job_decision(%Job{conflict?: true}), do: @signal_reuse_decision
  defp snapshot_job_decision(%Job{}), do: @signal_queue_decision

  defp normalize_signal_evaluation_result(evaluation_attrs, now) when is_map(evaluation_attrs) do
    normalized_attrs = %{
      decision: fetch_param(evaluation_attrs, :decision),
      signal_keys: fetch_param(evaluation_attrs, :signal_keys) || [],
      reason_summary: fetch_param(evaluation_attrs, :reason_summary),
      error_summary: fetch_param(evaluation_attrs, :error_summary),
      observed_bulk_updated_at: fetch_param(evaluation_attrs, :observed_bulk_updated_at),
      observed_bulk_size: fetch_param(evaluation_attrs, :observed_bulk_size),
      observed_sets_updated_at: fetch_param(evaluation_attrs, :observed_sets_updated_at),
      observed_set_codes: fetch_param(evaluation_attrs, :observed_set_codes) || [],
      evaluated_at: fetch_param(evaluation_attrs, :evaluated_at),
      snapshot_job_id: nil
    }

    case invalid_signal_evaluation_result_message(normalized_attrs) do
      nil ->
        normalized_attrs

      message ->
        failed_signal_evaluation_attrs(
          now,
          "Smart-signal evaluation returned an invalid result.",
          message
        )
    end
  end

  defp normalize_signal_evaluation_result(_evaluation_attrs, now) do
    failed_signal_evaluation_attrs(
      now,
      "Smart-signal evaluation returned an invalid result.",
      "result must be a map"
    )
  end

  defp invalid_signal_evaluation_result_message(evaluation_attrs) do
    [
      validate_signal_evaluation_decision(evaluation_attrs),
      validate_signal_evaluation_reason_summary(evaluation_attrs),
      validate_signal_evaluation_error_summary(evaluation_attrs),
      validate_signal_evaluation_signal_keys(evaluation_attrs),
      validate_signal_evaluation_bulk_updated_at(evaluation_attrs),
      validate_signal_evaluation_bulk_size(evaluation_attrs),
      validate_signal_evaluation_sets_updated_at(evaluation_attrs),
      validate_signal_evaluation_set_codes(evaluation_attrs),
      validate_signal_evaluation_evaluated_at(evaluation_attrs)
    ]
    |> Enum.find(& &1)
  end

  defp validate_signal_evaluation_decision(evaluation_attrs) do
    if evaluation_attrs.decision in [
         @signal_queue_decision,
         @signal_skip_decision,
         @signal_failed_decision
       ] do
      nil
    else
      "decision must be queue, skip, or failed"
    end
  end

  defp validate_signal_evaluation_reason_summary(evaluation_attrs) do
    if present_string?(evaluation_attrs.reason_summary) do
      nil
    else
      "reason_summary must be a non-empty string"
    end
  end

  defp validate_signal_evaluation_error_summary(evaluation_attrs) do
    if valid_optional_string?(evaluation_attrs.error_summary) do
      nil
    else
      "error_summary must be nil or a string"
    end
  end

  defp validate_signal_evaluation_signal_keys(evaluation_attrs) do
    if string_list?(evaluation_attrs.signal_keys) do
      nil
    else
      "signal_keys must be a list of strings"
    end
  end

  defp validate_signal_evaluation_bulk_updated_at(evaluation_attrs) do
    if valid_optional_datetime?(evaluation_attrs.observed_bulk_updated_at) do
      nil
    else
      "observed_bulk_updated_at must be nil or a DateTime"
    end
  end

  defp validate_signal_evaluation_bulk_size(evaluation_attrs) do
    if valid_optional_integer?(evaluation_attrs.observed_bulk_size) do
      nil
    else
      "observed_bulk_size must be nil or an integer"
    end
  end

  defp validate_signal_evaluation_sets_updated_at(evaluation_attrs) do
    if valid_optional_datetime?(evaluation_attrs.observed_sets_updated_at) do
      nil
    else
      "observed_sets_updated_at must be nil or a DateTime"
    end
  end

  defp validate_signal_evaluation_set_codes(evaluation_attrs) do
    if string_list?(evaluation_attrs.observed_set_codes) do
      nil
    else
      "observed_set_codes must be a list of strings"
    end
  end

  defp validate_signal_evaluation_evaluated_at(evaluation_attrs) do
    if is_struct(evaluation_attrs.evaluated_at, DateTime) do
      nil
    else
      "evaluated_at must be a DateTime"
    end
  end

  defp failed_signal_evaluation_attrs(now, reason_summary, error_summary) do
    %{
      decision: @signal_failed_decision,
      signal_keys: [],
      reason_summary: reason_summary,
      error_summary: error_summary,
      observed_bulk_updated_at: nil,
      observed_bulk_size: nil,
      observed_sets_updated_at: nil,
      observed_set_codes: [],
      evaluated_at: now,
      snapshot_job_id: nil
    }
  end

  defp signal_evaluator(opts) do
    Keyword.get_lazy(opts, :signal_evaluator, fn ->
      catalog_signal_config()
      |> Keyword.get(:evaluator, &RefreshSignals.evaluate/1)
    end)
  end

  defp signal_evaluation_now(opts) do
    opts
    |> Keyword.get_lazy(:now, fn -> DateTime.utc_now() end)
    |> DateTime.truncate(:second)
  rescue
    _error -> DateTime.utc_now() |> DateTime.truncate(:second)
  end

  defp safe_evaluate_mtg_catalog_refresh_signals(evaluator, opts)
       when is_function(evaluator, 1) do
    {:ok, evaluator.(opts)}
  rescue
    error -> {:error, Exception.message(error)}
  catch
    kind, reason -> {:error, "#{kind}: #{inspect(reason)}"}
  end

  defp safe_evaluate_mtg_catalog_refresh_signals(_evaluator, _opts) do
    {:error, "signal_evaluator must be a single-arity function"}
  end

  defp validate_catalog_signal_job_args(changeset, args) when map_size(args) == 0, do: changeset

  defp validate_catalog_signal_job_args(changeset, _args) do
    add_error(changeset, :base, "must be empty")
  end

  defp valid_optional_string?(value), do: is_nil(value) or is_binary(value)
  defp valid_optional_integer?(value), do: is_nil(value) or is_integer(value)
  defp valid_optional_datetime?(value), do: is_nil(value) or is_struct(value, DateTime)

  defp string_list?(values) when is_list(values), do: Enum.all?(values, &is_binary/1)
  defp string_list?(_values), do: false

  defp present_string?(value), do: is_binary(value) and String.trim(value) != ""

  defp catalog_refresh_changeset(params) do
    present_fields = present_fields(params, @catalog_refresh_arg_types)

    normalized_params = %{
      "source_kind" => normalize_source_kind(fetch_param(params, :source_kind)),
      "force" => fetch_param(params, :force),
      "from_file" => fetch_param(params, :from_file),
      "sets_from_file" => fetch_param(params, :sets_from_file)
    }

    {%{}, @catalog_refresh_arg_types}
    |> cast(normalized_params, Map.keys(@catalog_refresh_arg_types))
    |> put_force_default(MapSet.member?(present_fields, :force))
    |> validate_required([:source_kind])
    |> validate_inclusion(:source_kind, @source_kinds)
    |> validate_local_path(:from_file, MapSet.member?(present_fields, :from_file))
    |> validate_local_path(:sets_from_file, MapSet.member?(present_fields, :sets_from_file))
    |> validate_snapshot_only_paths()
  end

  defp pricing_refresh_changeset(params) do
    present_fields = present_fields(params, @pricing_refresh_arg_types)

    normalized_params = %{
      "force" => fetch_param(params, :force),
      "from_file" => fetch_param(params, :from_file)
    }

    {%{}, @pricing_refresh_arg_types}
    |> cast(normalized_params, Map.keys(@pricing_refresh_arg_types))
    |> put_force_default(MapSet.member?(present_fields, :force))
    |> validate_local_path(:from_file, MapSet.member?(present_fields, :from_file))
  end

  defp put_force_default(changeset, true), do: changeset

  defp put_force_default(changeset, false) do
    put_change(changeset, :force, false)
  end

  defp validate_local_path(changeset, _field, false), do: changeset

  defp validate_local_path(changeset, field, true) do
    case validate_local_path_value(changeset, field) do
      :skip -> changeset
      {:error, message} -> add_error(changeset, field, message)
      {:ok, path} -> put_change(changeset, field, path)
    end
  end

  defp validate_local_path_value(changeset, field) do
    cond do
      Keyword.has_key?(changeset.errors, field) ->
        :skip

      is_nil(get_field(changeset, field)) ->
        {:error, "can't be blank"}

      true ->
        normalize_local_path(get_field(changeset, field))
    end
  end

  defp normalize_local_path(value) when is_binary(value) do
    trimmed_path = String.trim(value)

    cond do
      trimmed_path == "" -> {:error, "can't be blank"}
      not File.exists?(trimmed_path) -> {:error, "must point to an existing file"}
      true -> {:ok, Path.expand(trimmed_path)}
    end
  end

  defp validate_snapshot_only_paths(changeset) do
    if get_field(changeset, :source_kind) == "seed" do
      changeset
      |> validate_snapshot_only_path(:from_file)
      |> validate_snapshot_only_path(:sets_from_file)
    else
      changeset
    end
  end

  defp validate_snapshot_only_path(changeset, field) do
    if get_field(changeset, field) do
      add_error(changeset, field, "is only supported for `snapshot` refreshes")
    else
      changeset
    end
  end

  defp to_job_args(args) do
    %{}
    |> maybe_put_job_arg("source_kind", Map.get(args, :source_kind))
    |> maybe_put_job_arg("force", Map.get(args, :force, false))
    |> maybe_put_job_arg("from_file", Map.get(args, :from_file))
    |> maybe_put_job_arg("sets_from_file", Map.get(args, :sets_from_file))
  end

  defp maybe_put_job_arg(args, _key, nil), do: args
  defp maybe_put_job_arg(args, key, value), do: Map.put(args, key, value)

  defp present_fields(params, arg_types) do
    allowed_fields = Map.keys(arg_types)
    allowed_string_fields = Map.new(allowed_fields, &{Atom.to_string(&1), &1})

    params
    |> Map.new()
    |> Enum.reduce(MapSet.new(), fn {key, _value}, fields ->
      normalized_key =
        cond do
          is_atom(key) and key in allowed_fields -> key
          is_binary(key) -> Map.get(allowed_string_fields, key)
          true -> nil
        end

      if normalized_key do
        MapSet.put(fields, normalized_key)
      else
        fields
      end
    end)
  end

  defp fetch_param(params, key) do
    cond do
      Map.has_key?(params, key) -> Map.get(params, key)
      Map.has_key?(params, Atom.to_string(key)) -> Map.get(params, Atom.to_string(key))
      true -> nil
    end
  end

  defp normalize_source_kind(nil), do: nil

  defp normalize_source_kind(source) when is_atom(source) do
    source
    |> Atom.to_string()
    |> normalize_source_kind()
  end

  defp normalize_source_kind(source) when is_binary(source) do
    source
    |> String.trim()
    |> String.downcase()
  end

  defp normalize_source_kind(source), do: source

  defp imports_by_job_id(%Job{} = job), do: imports_by_job_id([job])

  defp imports_by_job_id(jobs) when is_list(jobs) do
    job_ids = Enum.map(jobs, & &1.id)

    if job_ids == [] do
      %{}
    else
      Repo.all(
        from import in Import,
          where: import.oban_job_id in ^job_ids,
          order_by: [desc: import.inserted_at]
      )
      |> Enum.reduce(%{}, fn import, imports_by_job_id ->
        Map.put_new(imports_by_job_id, import.oban_job_id, import)
      end)
    end
  end

  defp pricing_refreshes_by_job_id(%Job{} = job), do: pricing_refreshes_by_job_id([job])

  defp pricing_refreshes_by_job_id(jobs) when is_list(jobs) do
    job_ids = Enum.map(jobs, & &1.id)

    if job_ids == [] do
      %{}
    else
      Repo.all(
        from refresh in PricingRefresh,
          where: refresh.oban_job_id in ^job_ids,
          order_by: [desc: refresh.inserted_at]
      )
      |> Enum.reduce(%{}, fn refresh, refreshes_by_job_id ->
        Map.put_new(refreshes_by_job_id, refresh.oban_job_id, refresh)
      end)
    end
  end

  defp snapshot_jobs_by_id(evaluations) when is_list(evaluations) do
    job_ids =
      evaluations
      |> Enum.map(& &1.snapshot_job_id)
      |> Enum.filter(&is_integer/1)
      |> Enum.uniq()

    if job_ids == [] do
      %{}
    else
      jobs =
        Repo.all(
          from job in Job,
            where: job.id in ^job_ids and job.worker == ^@catalog_refresh_worker
        )

      imports_by_job_id = imports_by_job_id(jobs)

      Map.new(jobs, fn job ->
        {job.id, JobSummary.from_records(job, Map.get(imports_by_job_id, job.id))}
      end)
    end
  end

  defp summarize_catalog_signal_evaluation(evaluation, snapshot_job_summary) do
    %{
      id: evaluation.id,
      decision: evaluation.decision,
      signal_keys: evaluation.signal_keys,
      reason_summary: evaluation.reason_summary,
      error_summary: evaluation.error_summary,
      observed_bulk_updated_at: evaluation.observed_bulk_updated_at,
      observed_bulk_size: evaluation.observed_bulk_size,
      observed_sets_updated_at: evaluation.observed_sets_updated_at,
      observed_set_codes: evaluation.observed_set_codes,
      snapshot_job_id: evaluation.snapshot_job_id,
      snapshot_job: snapshot_job_summary,
      evaluated_at: evaluation.evaluated_at,
      inserted_at: evaluation.inserted_at
    }
  end

  defp refresh_domain_configs(freshness_opts \\ []) do
    [
      %{
        domain: "card_data",
        domain_label: "Card Data",
        refresh_label: "Snapshot refresh",
        worker: @catalog_refresh_worker,
        freshness: fn -> mtg_catalog_snapshot_freshness(freshness_opts) end
      },
      %{
        domain: "pricing",
        domain_label: "Pricing",
        refresh_label: "Pricing refresh",
        worker: @pricing_refresh_worker,
        freshness: fn -> Catalog.mtg_pricing_freshness(freshness_opts) end
      }
    ]
  end

  defp active_queue_counts_by_worker do
    refresh_workers = Enum.map(refresh_domain_configs(), & &1.worker)

    Repo.all(
      from job in Job,
        where: job.worker in ^refresh_workers and job.state in ^@active_job_states,
        group_by: [job.worker, job.state],
        select: {job.worker, job.state, count(job.id)}
    )
    |> Enum.reduce(%{}, fn {worker, state, count}, counts_by_worker ->
      Map.update(counts_by_worker, worker, %{state => count}, &Map.put(&1, state, count))
    end)
  end

  defp open_failure_counts_by_worker do
    refresh_workers = Enum.map(refresh_domain_configs(), & &1.worker)

    Repo.all(
      from job in Job,
        where: job.worker in ^refresh_workers and job.state in ^@open_failure_job_states,
        group_by: job.worker,
        select: {job.worker, count(job.id)}
    )
    |> Map.new()
  end

  defp list_open_failure_summaries(worker, limit) do
    jobs =
      Repo.all(
        from job in Job,
          where: job.worker == ^worker and job.state in ^@open_failure_job_states,
          order_by: [desc: job.inserted_at],
          limit: ^limit
      )

    summarize_jobs(worker, jobs)
  end

  defp summarize_jobs(@catalog_refresh_worker, jobs) when is_list(jobs) do
    imports_by_job_id = imports_by_job_id(jobs)

    Enum.map(jobs, fn job ->
      JobSummary.from_records(job, Map.get(imports_by_job_id, job.id))
    end)
  end

  defp summarize_jobs(@pricing_refresh_worker, jobs) when is_list(jobs) do
    refreshes_by_job_id = pricing_refreshes_by_job_id(jobs)

    Enum.map(jobs, fn job ->
      JobSummary.from_records(job, Map.get(refreshes_by_job_id, job.id))
    end)
  end

  defp summarize_jobs(_worker, jobs), do: Enum.map(jobs, &JobSummary.from_records/1)

  defp stale_executing_refresh_after_seconds(opts) do
    Keyword.get(opts, :stale_after_seconds, @stale_executing_refresh_after_seconds)
  end

  defp stale_executing_refresh_job?(%Job{} = job, cutoff) do
    case job.attempted_at || job.scheduled_at || job.inserted_at do
      %DateTime{} = activity_at -> DateTime.compare(activity_at, cutoff) == :lt
      _other -> false
    end
  end

  defp discard_stale_refresh_job(%Job{} = job, now) do
    Repo.transaction(fn ->
      audit_now = DateTime.truncate(now, :second)
      message = stale_refresh_error_summary(job, now)
      errors = append_refresh_job_error(job.errors, job.attempt, message, now)

      {:ok, updated_job} =
        job
        |> change(state: "discarded", discarded_at: now, errors: errors)
        |> Repo.update()

      fail_started_refresh_record(updated_job, audit_now, message)

      Logger.warning(
        "discarded_stale_refresh_job: job_id=#{updated_job.id} worker=#{updated_job.worker}",
        job_id: updated_job.id
      )

      updated_job
    end)
  end

  defp stale_refresh_error_summary(%Job{} = job, now) do
    activity_at = job.attempted_at || job.scheduled_at || job.inserted_at

    if activity_at do
      "#{@stale_refresh_error_summary} Last activity: #{DateTime.to_iso8601(activity_at)}. Marked stale: #{DateTime.to_iso8601(now)}."
    else
      "#{@stale_refresh_error_summary} Marked stale: #{DateTime.to_iso8601(now)}."
    end
  end

  defp append_refresh_job_error(errors, attempt, message, now) when is_list(errors) do
    errors ++
      [
        %{
          "attempt" => attempt,
          "at" => DateTime.to_iso8601(now),
          "error" => message
        }
      ]
  end

  defp append_refresh_job_error(_errors, attempt, message, now) do
    append_refresh_job_error([], attempt, message, now)
  end

  defp fail_started_refresh_record(%Job{worker: @catalog_refresh_worker} = job, now, message) do
    Repo.update_all(
      from(import in Import,
        where: import.oban_job_id == ^job.id and import.status == "started"
      ),
      set: [status: "failed", finished_at: now, error_summary: message, updated_at: now]
    )
  end

  defp fail_started_refresh_record(%Job{worker: @pricing_refresh_worker} = job, now, message) do
    Repo.update_all(
      from(refresh in PricingRefresh,
        where: refresh.oban_job_id == ^job.id and refresh.status == "started"
      ),
      set: [status: "failed", finished_at: now, error_summary: message, updated_at: now]
    )
  end

  defp fail_started_refresh_record(%Job{}, _now, _message), do: {0, nil}

  defp summarize_refresh_job(%Job{worker: @catalog_refresh_worker} = job), do: summarize_job(job)

  defp summarize_refresh_job(%Job{worker: @pricing_refresh_worker} = job),
    do: summarize_pricing_job(job)

  defp perform_refresh_job_action(job_id, action) when action in [:retry, :cancel] do
    case normalize_job_id(job_id) do
      {:ok, normalized_job_id} -> run_refresh_job_action(normalized_job_id, action)
      :error -> {:error, :invalid_job_id}
    end
  end

  defp run_refresh_job_action(job_id, action) do
    case Repo.transaction(fn -> transact_refresh_job_action(job_id, action) end) do
      {:ok, %Job{} = job} -> {:ok, summarize_refresh_job(job)}
      {:error, reason} -> {:error, reason}
    end
  end

  defp transact_refresh_job_action(job_id, action) do
    with {:ok, %Job{} = job} <- locked_refresh_job(job_id),
         :ok <- ensure_refresh_job_action_allowed(job, action),
         {:ok, %Job{} = updated_job} <- apply_refresh_job_action(job, action) do
      updated_job
    else
      {:error, reason} -> Repo.rollback(reason)
    end
  end

  defp locked_refresh_job(job_id) do
    case Repo.one(
           from job in Job,
             where: job.id == ^job_id and job.worker in ^@refresh_workers,
             lock: "FOR UPDATE"
         ) do
      %Job{} = job -> {:ok, job}
      nil -> {:error, :not_found}
    end
  end

  defp ensure_refresh_job_action_allowed(%Job{} = job, :retry) do
    if job.state in @retryable_job_states do
      :ok
    else
      {:error, {:action_not_allowed, :retry, summarize_refresh_job(job)}}
    end
  end

  defp ensure_refresh_job_action_allowed(%Job{} = job, :cancel) do
    if job.state in @cancellable_job_states do
      :ok
    else
      {:error, {:action_not_allowed, :cancel, summarize_refresh_job(job)}}
    end
  end

  defp apply_refresh_job_action(%Job{} = job, :retry) do
    now = DateTime.utc_now()

    query =
      from current in Job,
        where: current.id == ^job.id and current.state in ^@retryable_job_states,
        update: [
          set: [
            state: "available",
            max_attempts: fragment("GREATEST(?, ? + 1)", current.max_attempts, current.attempt),
            scheduled_at: ^now,
            completed_at: nil,
            cancelled_at: nil,
            discarded_at: nil
          ]
        ]

    {updated_count, _updated_jobs} = Repo.update_all(query, [])

    fetch_updated_refresh_job(job.id, updated_count, :retry)
  end

  defp apply_refresh_job_action(%Job{} = job, :cancel) do
    now = DateTime.utc_now()

    query =
      from current in Job,
        where: current.id == ^job.id and current.state in ^@cancellable_job_states,
        update: [set: [state: "cancelled", cancelled_at: ^now]]

    {updated_count, _updated_jobs} = Repo.update_all(query, [])

    fetch_updated_refresh_job(job.id, updated_count, :cancel)
  end

  defp fetch_updated_refresh_job(job_id, 1, _action) do
    case Repo.get(Job, job_id) do
      %Job{} = job -> {:ok, job}
      nil -> {:error, :not_found}
    end
  end

  defp fetch_updated_refresh_job(job_id, 0, action) do
    case Repo.get(Job, job_id) do
      %Job{} = job ->
        if refresh_worker?(job.worker) do
          {:error, {:action_not_allowed, action, summarize_refresh_job(job)}}
        else
          {:error, :not_found}
        end

      _other ->
        {:error, :not_found}
    end
  end

  defp refresh_worker?(worker), do: worker in @refresh_workers

  defp freshness_record_status(freshness) do
    Map.get(freshness, :import_status) || Map.get(freshness, :refresh_status)
  end

  defp normalize_job_id(job_id) when is_integer(job_id) and job_id > 0, do: {:ok, job_id}

  defp normalize_job_id(job_id) when is_binary(job_id) do
    case Integer.parse(String.trim(job_id)) do
      {normalized_job_id, ""} when normalized_job_id > 0 -> {:ok, normalized_job_id}
      _ -> :error
    end
  end

  defp normalize_job_id(_job_id), do: :error

  defp catalog_snapshot_refresh_config do
    Application.get_env(:grimoire, :catalog_snapshot_refresh, [])
  end

  defp catalog_signal_config do
    Application.get_env(:grimoire, :catalog_signal, [])
  end

  defp pricing_refresh_config do
    Application.get_env(:grimoire, :pricing_refresh, [])
  end
end
