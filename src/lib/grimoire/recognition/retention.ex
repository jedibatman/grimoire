defmodule Grimoire.Recognition.Retention do
  @moduledoc """
  Bounded retention seam for recognition uploads.

  Recognition remains ephemeral by default. When the persisted singleton policy
  explicitly enables the bounded retention exception, this module copies upload
  bytes into an app-owned storage root, persists only bounded metadata, and
  schedules asynchronous purge work through Oban.
  """

  import Ecto.Changeset
  import Ecto.Query, warn: false

  alias Ecto.Multi
  alias Grimoire.Recognition
  alias Grimoire.Recognition.{Result, RetainedArtifact, RetentionPolicy}
  alias Grimoire.Recognition.Workers.ArtifactPurgeWorker
  alias Grimoire.Repo

  @retain_upload_types %{
    uploader_id: :binary_id,
    source_path: :string,
    filename: :string,
    content_type: :string
  }
  @purge_job_arg_types %{artifact_id: :binary_id}
  @default_policy_mode "ephemeral_only"
  @retained_policy_mode "retain_for_24_hours"
  @default_retention_window_seconds 24 * 60 * 60
  @default_list_limit 25
  @max_list_limit 100

  @typedoc """
  Bounded operator-facing summary of the effective recognition retention policy.
  """
  @type policy_summary :: %{
          mode: String.t(),
          configured?: boolean(),
          retention_enabled?: boolean(),
          degraded?: boolean()
        }

  @typedoc """
  Bounded operator-facing metadata for an inspectable retained-artifact row.
  """
  @type retained_artifact_summary :: %{
          id: Ecto.UUID.t() | nil,
          uploader_email: String.t() | nil,
          filename: String.t() | nil,
          content_type: String.t() | nil,
          byte_size: integer() | nil,
          retained_at: DateTime.t() | nil,
          expires_at: DateTime.t() | nil,
          purged_at: DateTime.t() | nil,
          outcome_summary: String.t() | nil,
          purge_error_summary: String.t() | nil,
          status: :retained | :expired | :purged | :purge_failed
        }

  @typedoc """
  Bounded operator-facing retention state for the admin console.
  """
  @type admin_summary :: %{
          policy_summary: policy_summary(),
          recent_artifacts: [retained_artifact_summary()]
        }

  @doc """
  Returns the supported persisted policy modes.
  """
  @spec supported_policy_modes() :: [String.t()]
  def supported_policy_modes do
    RetentionPolicy.mode_values()
  end

  @doc """
  Returns the effective recognition retention policy and fails closed to the
  ephemeral default when policy reads are unavailable.
  """
  @spec effective_policy() :: policy_summary()
  def effective_policy do
    case fetch_policy_summary() do
      {:ok, summary} -> normalize_policy_summary(summary)
      {:error, _reason} -> default_policy_summary(degraded?: true)
    end
  end

  @doc """
  Normalizes arbitrary policy-summary-shaped input into a bounded collector-safe
  summary.

  Unknown or malformed values fail closed to the ephemeral default so
  collector-facing copy never overstates retention.
  """
  @spec normalize_policy_summary(term()) :: policy_summary()
  def normalize_policy_summary(%RetentionPolicy{} = policy), do: policy_summary(policy)

  def normalize_policy_summary(summary) when is_map(summary) do
    with mode when mode in [@default_policy_mode, @retained_policy_mode] <-
           normalize_policy_mode(fetch_summary_value(summary, :mode)),
         configured? when is_boolean(configured?) <-
           fetch_summary_value(summary, :configured?),
         degraded? when is_boolean(degraded?) <-
           fetch_summary_value(summary, :degraded?) do
      %{
        mode: mode,
        configured?: configured?,
        retention_enabled?: mode == @retained_policy_mode,
        degraded?: degraded?
      }
    else
      _other -> default_policy_summary()
    end
  end

  def normalize_policy_summary(_summary), do: default_policy_summary()

  @doc """
  Returns the operator-facing policy summary, or an error when the policy row
  cannot be read.
  """
  @spec fetch_policy_summary() :: {:ok, policy_summary()} | {:error, :unavailable}
  def fetch_policy_summary do
    case safe_repo(fn -> Repo.one(from policy in RetentionPolicy, limit: 1) end) do
      {:ok, %RetentionPolicy{} = policy} -> {:ok, policy_summary(policy)}
      {:ok, nil} -> {:ok, default_policy_summary()}
      {:error, _reason} -> {:error, :unavailable}
    end
  end

  @doc """
  Builds a changeset for the singleton recognition retention policy row.
  """
  @spec change_policy(map()) :: Ecto.Changeset.t()
  def change_policy(attrs \\ %{}) when is_map(attrs) do
    current_policy()
    |> RetentionPolicy.changeset(normalize_policy_attrs(attrs))
  end

  @doc """
  Upserts the singleton recognition retention policy row.
  """
  @spec update_policy(map() | keyword()) ::
          {:ok, RetentionPolicy.t()} | {:error, Ecto.Changeset.t()}
  def update_policy(attrs) when is_list(attrs) do
    attrs
    |> Enum.into(%{})
    |> update_policy()
  end

  def update_policy(attrs) when is_map(attrs) do
    attrs = normalize_policy_attrs(attrs)
    now = DateTime.utc_now(:second)
    changeset = RetentionPolicy.changeset(%RetentionPolicy{}, attrs)

    on_conflict = [set: [mode: get_field(changeset, :mode), updated_at: now]]

    Repo.insert(changeset,
      on_conflict: on_conflict,
      conflict_target: [:singleton],
      returning: true
    )
  end

  @doc """
  Returns a bounded, most-recent-first list of retained-artifact rows.
  """
  @spec list_retained_artifacts(keyword()) ::
          {:ok, [RetainedArtifact.t()]} | {:error, :unavailable}
  def list_retained_artifacts(opts \\ []) do
    limit = normalize_list_limit(Keyword.get(opts, :limit, @default_list_limit))

    safe_repo(fn ->
      Repo.all(
        from artifact in RetainedArtifact,
          order_by: [desc: artifact.retained_at, desc: artifact.id],
          limit: ^limit,
          preload: [:uploader]
      )
    end)
  end

  @doc """
  Returns bounded operator-facing retained-artifact summaries for admin
  inspectability.
  """
  @spec list_retained_artifact_summaries(keyword()) ::
          {:ok, [retained_artifact_summary()]} | {:error, :unavailable}
  def list_retained_artifact_summaries(opts \\ []) do
    case list_retained_artifacts(opts) do
      {:ok, artifacts} when is_list(artifacts) ->
        {:ok, Enum.map(artifacts, &artifact_summary/1)}

      {:ok, _other} ->
        {:error, :unavailable}

      {:error, _reason} ->
        {:error, :unavailable}
    end
  end

  @doc """
  Returns the bounded operator-facing retention state used by the admin console.
  """
  @spec fetch_admin_summary(keyword()) :: {:ok, admin_summary()} | {:error, :unavailable}
  def fetch_admin_summary(opts \\ []) do
    with {:ok, policy_summary} <- fetch_policy_summary(),
         {:ok, recent_artifacts} <- list_retained_artifact_summaries(opts) do
      {:ok,
       %{
         policy_summary: normalize_policy_summary(policy_summary),
         recent_artifacts: recent_artifacts
       }}
    else
      {:error, _reason} -> {:error, :unavailable}
    end
  end

  @doc """
  Copies an upload into the configured retention root when the persisted policy
  enables temporary retention. Otherwise it returns `{:ok, :ephemeral}`.
  """
  @spec retain_upload(map() | keyword()) ::
          {:ok, :ephemeral | RetainedArtifact.t()}
          | {:error, Ecto.Changeset.t()}
          | {:error, {:copy_failed, String.t()} | {:persistence_failed, String.t()}}
  def retain_upload(attrs) when is_list(attrs) do
    attrs
    |> Enum.into(%{})
    |> retain_upload()
  end

  def retain_upload(attrs) when is_map(attrs) do
    case effective_policy() do
      %{mode: @retained_policy_mode} -> create_retained_artifact(attrs)
      _policy -> {:ok, :ephemeral}
    end
  end

  @doc """
  Records a bounded recognition outcome summary for a retained artifact.
  """
  @spec record_artifact_outcome(RetainedArtifact.t(), term()) ::
          {:ok, RetainedArtifact.t()} | {:error, Ecto.Changeset.t()}
  def record_artifact_outcome(%RetainedArtifact{} = artifact, outcome) do
    case build_outcome_summary(outcome) do
      {:ok, outcome_summary} ->
        artifact
        |> RetainedArtifact.outcome_changeset(%{outcome_summary: outcome_summary})
        |> Repo.update()

      {:error, :invalid_outcome} ->
        {:error,
         artifact
         |> RetainedArtifact.outcome_changeset(%{})
         |> add_error(:outcome_summary, "must describe a bounded recognition outcome")}
    end
  end

  @doc """
  Resolves the absolute on-disk path for a retained artifact.
  """
  @spec artifact_path(RetainedArtifact.t()) ::
          {:ok, String.t()} | {:error, :invalid_root | :invalid_storage_key}
  def artifact_path(%RetainedArtifact{storage_key: storage_key}) do
    case configured_retention_root() do
      {:ok, root} -> storage_path(root, storage_key)
      {:error, _reason} -> {:error, :invalid_root}
    end
  end

  @doc """
  Validates and normalizes retained-artifact purge job args.
  """
  @spec normalize_purge_job_args(map()) :: {:ok, map()} | {:error, Ecto.Changeset.t()}
  def normalize_purge_job_args(args) when is_map(args) do
    {%{}, @purge_job_arg_types}
    |> cast(args, Map.keys(@purge_job_arg_types))
    |> validate_required([:artifact_id])
    |> validate_uuid_field(:artifact_id)
    |> apply_action(:validate)
  end

  @doc """
  Purges a retained artifact's bytes while preserving the inspectable metadata
  row and any bounded purge failure summary.
  """
  @spec purge_artifact(Ecto.UUID.t() | RetainedArtifact.t()) ::
          {:ok, RetainedArtifact.t()} | {:error, :not_found | {:purge_failed, String.t()}}
  def purge_artifact(%RetainedArtifact{id: artifact_id}), do: purge_artifact(artifact_id)

  def purge_artifact(artifact_id) when is_binary(artifact_id) do
    case Repo.transaction(fn -> purge_artifact_transaction(artifact_id) end) do
      {:ok, {:ok, %RetainedArtifact{} = artifact}} -> {:ok, artifact}
      {:ok, {:error, {:purge_failed, _summary}} = error} -> error
      {:error, :not_found} -> {:error, :not_found}
    end
  end

  defp create_retained_artifact(attrs) do
    with {:ok, request} <- apply_retain_upload_action(attrs),
         {:ok, root} <- configured_retention_root(),
         {:ok, source_stat} <- source_file_stat(request.source_path),
         now <- DateTime.utc_now(:second),
         expires_at <- DateTime.add(now, retention_window_seconds(), :second),
         storage_key <- build_storage_key(request.content_type, now),
         {:ok, destination_path} <- storage_path(root, storage_key),
         :ok <- copy_into_retention_root(request.source_path, destination_path) do
      artifact_attrs = %{
        uploader_id: request.uploader_id,
        storage_key: storage_key,
        filename: request.filename,
        content_type: request.content_type,
        byte_size: source_stat.size,
        retained_at: now,
        expires_at: expires_at
      }

      case persist_retained_artifact(artifact_attrs) do
        {:ok, %RetainedArtifact{} = artifact} ->
          {:ok, artifact}

        {:error, reason} ->
          _ = cleanup_retained_file(destination_path)
          {:error, reason}
      end
    end
  end

  defp persist_retained_artifact(artifact_attrs) do
    multi =
      Multi.new()
      |> Multi.insert(
        :artifact,
        RetainedArtifact.create_changeset(%RetainedArtifact{}, artifact_attrs)
      )
      |> Oban.insert(:purge_job, fn %{artifact: artifact} ->
        ArtifactPurgeWorker.new(%{artifact_id: artifact.id}, scheduled_at: artifact.expires_at)
      end)

    case Repo.transaction(multi) do
      {:ok, %{artifact: artifact}} ->
        {:ok, artifact}

      {:error, :artifact, %Ecto.Changeset{} = changeset, _changes_so_far} ->
        {:error, changeset}

      {:error, _operation, _failed_value, _changes_so_far} ->
        {:error, {:persistence_failed, "retention metadata could not be persisted"}}
    end
  end

  defp purge_artifact_transaction(artifact_id) do
    case Repo.one(
           from artifact in RetainedArtifact,
             where: artifact.id == ^artifact_id,
             lock: "FOR UPDATE"
         ) do
      nil ->
        Repo.rollback(:not_found)

      %RetainedArtifact{purged_at: %DateTime{}} = artifact ->
        {:ok, artifact}

      %RetainedArtifact{} = artifact ->
        case purge_retained_file(artifact) do
          :ok ->
            artifact
            |> RetainedArtifact.purge_changeset(%{
              purged_at: DateTime.utc_now(:second),
              purge_error_summary: nil
            })
            |> Repo.update()

          {:error, {:purge_failed, summary}} ->
            artifact
            |> RetainedArtifact.purge_changeset(%{purged_at: nil, purge_error_summary: summary})
            |> Repo.update!()

            {:error, {:purge_failed, summary}}
        end
    end
  end

  defp purge_retained_file(%RetainedArtifact{} = artifact) do
    with {:ok, root} <- configured_retention_root_for_purge(),
         {:ok, path} <- storage_path(root, artifact.storage_key) do
      case File.rm(path) do
        :ok -> :ok
        {:error, :enoent} -> :ok
        {:error, reason} -> {:error, {:purge_failed, file_error_summary("purge failed", reason)}}
      end
    end
  end

  defp purge_retained_file(_artifact),
    do: {:error, {:purge_failed, "retained artifact is invalid"}}

  defp configured_retention_root do
    case retention_config()[:retention_root] do
      nil -> {:error, {:copy_failed, "recognition retention root is unavailable"}}
      value -> normalize_retention_root(value, :copy)
    end
  end

  defp configured_retention_root_for_purge do
    case retention_config()[:retention_root] do
      nil -> {:error, {:purge_failed, "recognition retention root is unavailable"}}
      value -> normalize_retention_root(value, :purge)
    end
  end

  defp normalize_retention_root(value, action) when is_binary(value) do
    root = String.trim(value)

    if root == "" do
      {:error, retention_root_error(action)}
    else
      expanded_root = Path.expand(root)

      if expanded_root == "/" do
        {:error, retention_root_error(action)}
      else
        {:ok, expanded_root}
      end
    end
  end

  defp normalize_retention_root(_value, action), do: {:error, retention_root_error(action)}

  defp retention_root_error(:copy),
    do: {:copy_failed, "recognition retention root is unavailable"}

  defp retention_root_error(:purge),
    do: {:purge_failed, "recognition retention root is unavailable"}

  defp apply_retain_upload_action(attrs) do
    changeset = retain_upload_changeset(attrs)

    case apply_action(changeset, :validate) do
      {:ok, request} -> {:ok, request}
      {:error, changeset} -> {:error, changeset}
    end
  end

  defp retain_upload_changeset(attrs) do
    {%{}, @retain_upload_types}
    |> cast(attrs, Map.keys(@retain_upload_types))
    |> validate_required([:uploader_id, :source_path, :filename, :content_type])
    |> validate_uuid_field(:uploader_id)
    |> validate_length(:filename, min: 1, max: 255)
    |> validate_inclusion(:content_type, RetainedArtifact.supported_content_types())
    |> normalize_source_path()
  end

  defp normalize_source_path(changeset) do
    case get_field(changeset, :source_path) do
      nil ->
        changeset

      source_path when is_binary(source_path) ->
        expanded_path = Path.expand(source_path)

        cond do
          String.trim(source_path) == "" ->
            add_error(changeset, :source_path, "can't be blank")

          not File.regular?(expanded_path) ->
            add_error(changeset, :source_path, "is unavailable")

          true ->
            put_change(changeset, :source_path, expanded_path)
        end

      _other ->
        add_error(changeset, :source_path, "is invalid")
    end
  end

  defp source_file_stat(source_path) do
    case File.stat(source_path) do
      {:ok, stat} -> {:ok, stat}
      {:error, _reason} -> {:error, {:copy_failed, "source file is unavailable"}}
    end
  end

  defp copy_into_retention_root(source_path, destination_path) do
    destination_dir = Path.dirname(destination_path)
    temp_path = destination_path <> ".part"

    with :ok <- mkdir_p(destination_dir),
         :ok <- remove_path(temp_path),
         :ok <- copy_file(source_path, temp_path),
         :ok <- rename_file(temp_path, destination_path) do
      :ok
    else
      {:error, {:copy_failed, _summary} = error} ->
        _ = cleanup_retained_file(temp_path)
        {:error, error}
    end
  end

  defp mkdir_p(path) do
    case File.mkdir_p(path) do
      :ok -> :ok
      {:error, reason} -> {:error, {:copy_failed, file_error_summary("copy failed", reason)}}
    end
  end

  defp remove_path(path) do
    case File.rm_rf(path) do
      {:ok, _removed_paths} ->
        :ok

      {:error, reason, _path} ->
        {:error, {:copy_failed, file_error_summary("copy failed", reason)}}
    end
  end

  defp copy_file(source_path, destination_path) do
    case File.cp(source_path, destination_path) do
      :ok -> :ok
      {:error, reason} -> {:error, {:copy_failed, file_error_summary("copy failed", reason)}}
    end
  end

  defp rename_file(source_path, destination_path) do
    case File.rename(source_path, destination_path) do
      :ok -> :ok
      {:error, reason} -> {:error, {:copy_failed, file_error_summary("copy failed", reason)}}
    end
  end

  defp cleanup_retained_file(path) when is_binary(path) do
    case File.rm_rf(path) do
      {:ok, _removed_paths} -> :ok
      {:error, _reason, _path} -> :ok
    end
  end

  defp storage_path(root, storage_key) when is_binary(root) and is_binary(storage_key) do
    if safe_relative_storage_key?(storage_key) do
      expanded_root = Path.expand(root)
      expanded_path = Path.expand(Path.join(expanded_root, storage_key))
      root_prefix = Path.join(expanded_root, "")

      if expanded_path == expanded_root or String.starts_with?(expanded_path, root_prefix) do
        {:ok, expanded_path}
      else
        {:error, :invalid_storage_key}
      end
    else
      {:error, :invalid_storage_key}
    end
  end

  defp safe_relative_storage_key?(storage_key) do
    is_binary(storage_key) and storage_key != "" and Path.type(storage_key) == :relative and
      not String.starts_with?(storage_key, "../") and not String.contains?(storage_key, "/../") and
      not String.contains?(storage_key, "\\")
  end

  defp build_storage_key(content_type, now) do
    date = DateTime.to_date(now)
    extension = storage_extension(content_type)

    Path.join([
      Integer.to_string(date.year),
      zero_pad(date.month),
      zero_pad(date.day),
      Ecto.UUID.generate() <> extension
    ])
  end

  defp storage_extension("image/jpeg"), do: ".jpg"
  defp storage_extension("image/png"), do: ".png"
  defp storage_extension("image/gif"), do: ".gif"
  defp storage_extension("image/webp"), do: ".webp"
  defp storage_extension(_content_type), do: ".bin"

  defp zero_pad(value) when value < 10, do: "0#{value}"
  defp zero_pad(value), do: Integer.to_string(value)

  defp build_outcome_summary({:match, attrs}) when is_map(attrs) do
    {:ok,
     bounded_summary([
       "match",
       maybe_segment("oracle_card_id", fetch_value(attrs, :oracle_card_id)),
       maybe_segment("confidence", format_confidence(fetch_value(attrs, :confidence)))
     ])}
  end

  defp build_outcome_summary({:no_match, %Result{} = result}) do
    {:ok,
     bounded_summary([
       "no_match",
       maybe_segment("failure_reason", result.failure_reason),
       maybe_segment("oracle_card_id", result.oracle_card_id),
       maybe_segment("confidence", format_confidence(result.confidence))
     ])}
  end

  defp build_outcome_summary({:error, %Recognition.Error{} = error}) do
    {:ok,
     bounded_summary([
       "error",
       maybe_segment("reason", error.reason),
       maybe_segment("detail_reason", extract_detail_reason(error.details)),
       maybe_segment("exit_code", extract_exit_code(error.details))
     ])}
  end

  defp build_outcome_summary(_outcome), do: {:error, :invalid_outcome}

  defp maybe_segment(_key, nil), do: nil
  defp maybe_segment(_key, ""), do: nil
  defp maybe_segment(key, value), do: "#{key}=#{value}"

  defp bounded_summary(parts) do
    parts
    |> Enum.reject(&is_nil/1)
    |> Enum.join(" ")
    |> String.slice(0, RetainedArtifact.max_summary_length())
    |> String.trim()
  end

  defp fetch_value(map, key) when is_map(map) do
    Map.get(map, key) || Map.get(map, Atom.to_string(key))
  end

  defp extract_detail_reason(details) when is_map(details) do
    Map.get(details, :reason) || Map.get(details, "reason")
  end

  defp extract_detail_reason(_details), do: nil

  defp extract_exit_code(details) when is_map(details) do
    Map.get(details, :exit_code) || Map.get(details, "exit_code")
  end

  defp extract_exit_code(_details), do: nil

  defp format_confidence(value) when is_integer(value) do
    format_confidence(value / 1)
  end

  defp format_confidence(value) when is_float(value) do
    value
    |> Float.round(4)
    |> :erlang.float_to_binary(decimals: 4)
    |> String.trim_trailing("0")
    |> String.trim_trailing(".")
  end

  defp format_confidence(_value), do: nil

  defp file_error_summary(prefix, reason) do
    message = reason |> :file.format_error() |> IO.iodata_to_binary()
    bounded_summary([prefix <> ":", message])
  end

  defp normalize_list_limit(limit) when is_integer(limit) and limit > 0 do
    min(limit, @max_list_limit)
  end

  defp normalize_list_limit(_limit), do: @default_list_limit

  defp artifact_summary(%RetainedArtifact{} = artifact) do
    now = DateTime.utc_now(:second)
    uploader = maybe_loaded_uploader(artifact.uploader)

    %{
      id: artifact.id,
      uploader_email: uploader && uploader.email,
      filename: normalize_optional_string(artifact.filename),
      content_type: normalize_optional_string(artifact.content_type),
      byte_size: normalize_byte_size(artifact.byte_size),
      retained_at: normalize_datetime(artifact.retained_at),
      expires_at: normalize_datetime(artifact.expires_at),
      purged_at: normalize_datetime(artifact.purged_at),
      outcome_summary: normalize_optional_summary(artifact.outcome_summary),
      purge_error_summary: normalize_optional_summary(artifact.purge_error_summary),
      status: artifact_status(artifact, now)
    }
  end

  defp maybe_loaded_uploader(%Ecto.Association.NotLoaded{}), do: nil
  defp maybe_loaded_uploader(%{email: email} = uploader) when is_binary(email), do: uploader
  defp maybe_loaded_uploader(_uploader), do: nil

  defp normalize_optional_string(value) when is_binary(value) do
    value
    |> String.trim()
    |> case do
      "" -> nil
      normalized -> normalized
    end
  end

  defp normalize_optional_string(_value), do: nil

  defp normalize_optional_summary(value), do: normalize_optional_string(value)

  defp normalize_byte_size(value) when is_integer(value) and value > 0, do: value
  defp normalize_byte_size(_value), do: nil

  defp normalize_datetime(%DateTime{} = value), do: value
  defp normalize_datetime(_value), do: nil

  defp artifact_status(%RetainedArtifact{purged_at: %DateTime{}}, _now), do: :purged

  defp artifact_status(%RetainedArtifact{purge_error_summary: summary}, _now)
       when is_binary(summary) do
    if String.trim(summary) == "" do
      :retained
    else
      :purge_failed
    end
  end

  defp artifact_status(%RetainedArtifact{expires_at: %DateTime{} = expires_at}, %DateTime{} = now) do
    if DateTime.compare(expires_at, now) == :lt do
      :expired
    else
      :retained
    end
  end

  defp artifact_status(_artifact, _now), do: :retained

  defp validate_uuid_field(changeset, field) do
    validate_change(changeset, field, fn ^field, value ->
      case Ecto.UUID.cast(value) do
        {:ok, _uuid} -> []
        :error -> [{field, "must be a valid UUID"}]
      end
    end)
  end

  defp retention_window_seconds do
    retention_config()[:retention_window_seconds] || @default_retention_window_seconds
  end

  defp normalize_policy_attrs(attrs) when is_map(attrs) do
    attrs
    |> Enum.reduce(%{}, fn
      {key, value}, acc when is_atom(key) -> Map.put(acc, Atom.to_string(key), value)
      {key, value}, acc when is_binary(key) -> Map.put(acc, key, value)
      {_key, _value}, acc -> acc
    end)
    |> Map.put("singleton", true)
  end

  defp current_policy do
    case fetch_policy_summary() do
      {:ok, %{configured?: true}} -> Repo.one!(from policy in RetentionPolicy, limit: 1)
      _other -> %RetentionPolicy{singleton: true, mode: :ephemeral_only}
    end
  end

  defp policy_summary(%RetentionPolicy{mode: mode}) do
    %{
      mode: mode_to_string(mode),
      configured?: true,
      retention_enabled?: mode_to_string(mode) == @retained_policy_mode,
      degraded?: false
    }
  end

  defp default_policy_summary(opts \\ []) do
    degraded? = Keyword.get(opts, :degraded?, false)

    %{
      mode: @default_policy_mode,
      configured?: false,
      retention_enabled?: false,
      degraded?: degraded?
    }
  end

  defp mode_to_string(mode) when is_atom(mode), do: Atom.to_string(mode)
  defp mode_to_string(mode) when is_binary(mode), do: mode
  defp mode_to_string(_mode), do: @default_policy_mode

  defp fetch_summary_value(summary, key) when is_map(summary) do
    cond do
      Map.has_key?(summary, key) -> Map.get(summary, key)
      Map.has_key?(summary, Atom.to_string(key)) -> Map.get(summary, Atom.to_string(key))
      true -> nil
    end
  end

  defp normalize_policy_mode(mode) when is_atom(mode),
    do: normalize_policy_mode(Atom.to_string(mode))

  defp normalize_policy_mode(mode) when is_binary(mode) do
    normalized_mode = String.trim(mode)

    if normalized_mode in [@default_policy_mode, @retained_policy_mode] do
      normalized_mode
    else
      nil
    end
  end

  defp normalize_policy_mode(_mode), do: nil

  defp retention_config do
    Application.get_env(:grimoire, __MODULE__, [])
  end

  defp safe_repo(fun) when is_function(fun, 0) do
    {:ok, fun.()}
  rescue
    _error -> {:error, :unavailable}
  catch
    :exit, _reason -> {:error, :unavailable}
  end
end
