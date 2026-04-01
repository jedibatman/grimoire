defmodule Grimoire.Operations do
  @moduledoc """
  Persisted operational job helpers for admin-triggered maintenance work.
  """

  import Ecto.Changeset

  alias Grimoire.Operations.Workers.CatalogRefreshWorker

  @catalog_refresh_arg_types %{
    source_kind: :string,
    force: :boolean,
    from_file: :string,
    sets_from_file: :string
  }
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

  @doc false
  def normalize_mtg_catalog_refresh_job_args(args) when is_map(args) do
    args
    |> catalog_refresh_changeset()
    |> apply_catalog_refresh_action()
  end

  defp normalize_mtg_catalog_refresh(source, opts) do
    opts
    |> Map.new()
    |> Map.put(:source_kind, source)
    |> catalog_refresh_changeset()
    |> apply_catalog_refresh_action()
  end

  defp apply_catalog_refresh_action(changeset) do
    case apply_action(changeset, :validate) do
      {:ok, args} -> {:ok, to_job_args(args)}
      {:error, changeset} -> {:error, changeset}
    end
  end

  defp catalog_refresh_changeset(params) do
    present_fields = present_fields(params)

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
    %{
      "source_kind" => Map.fetch!(args, :source_kind),
      "force" => Map.get(args, :force, false)
    }
    |> maybe_put_job_arg("from_file", Map.get(args, :from_file))
    |> maybe_put_job_arg("sets_from_file", Map.get(args, :sets_from_file))
  end

  defp maybe_put_job_arg(args, _key, nil), do: args
  defp maybe_put_job_arg(args, key, value), do: Map.put(args, key, value)

  defp present_fields(params) do
    allowed_string_fields = %{
      "source_kind" => :source_kind,
      "force" => :force,
      "from_file" => :from_file,
      "sets_from_file" => :sets_from_file
    }

    params
    |> Map.new()
    |> Enum.reduce(MapSet.new(), fn {key, _value}, fields ->
      normalized_key =
        cond do
          is_atom(key) and key in Map.keys(@catalog_refresh_arg_types) -> key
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
end
