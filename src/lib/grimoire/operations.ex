defmodule Grimoire.Operations do
  @moduledoc """
  Persisted operational job helpers for admin-triggered maintenance work.
  """

  import Ecto.Changeset
  import Ecto.Query, warn: false

  alias Grimoire.Catalog
  alias Grimoire.Catalog.{Import, PricingRefresh}

  alias Grimoire.Operations.{
    JobSummary,
    Workers.CatalogRefreshWorker,
    Workers.PricingRefreshWorker
  }

  alias Grimoire.Repo
  alias Oban.Job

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
  @source_kinds ~w(seed snapshot)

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

  defp pricing_refresh_config do
    Application.get_env(:grimoire, :pricing_refresh, [])
  end
end
