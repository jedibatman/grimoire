defmodule GrimoireWeb.Admin.CatalogImportController do
  @moduledoc """
  Privileged catalog import endpoints for admin-triggered MTG refresh operations.
  """

  use GrimoireWeb, :controller

  alias Grimoire.Catalog

  plug GrimoireWeb.Plugs.RequireOauthScopes, ["catalog:admin"]
  plug GrimoireWeb.Plugs.RequireAdminUser

  def create(conn, params) do
    with {:ok, source} <- import_source(params["source"]),
         {:ok, opts} <- import_opts(params),
         {:ok, result} <- Catalog.import_mtg(source, opts) do
      json(conn, %{data: import_response(result)})
    else
      {:error, :invalid_source} ->
        conn
        |> put_status(:unprocessable_entity)
        |> json(%{errors: %{source: ["must be either `seed` or `snapshot`"]}})

      {:error, :seed_from_file_not_supported} ->
        conn
        |> put_status(:unprocessable_entity)
        |> json(%{errors: %{from_file: ["is only supported for `snapshot` imports"]}})

      {:error, error} ->
        conn
        |> put_status(:unprocessable_entity)
        |> json(%{errors: %{detail: Exception.message(error)}})
    end
  end

  defp import_source("seed"), do: {:ok, :seed}
  defp import_source("snapshot"), do: {:ok, :snapshot}
  defp import_source(_value), do: {:error, :invalid_source}

  defp import_opts(params) do
    {:ok,
     [
       force: truthy?(params["force"]),
       from_file: normalize_optional_string(params["from_file"])
     ]
     |> Enum.reject(fn {_key, value} -> is_nil(value) end)}
  end

  defp import_response(:noop) do
    %{
      status: "noop",
      detail: "The local catalog is already populated, so the committed seed was not imported."
    }
  end

  defp import_response(%Grimoire.Catalog.Import{} = import) do
    %{
      id: import.id,
      dataset_type: import.dataset_type,
      source_kind: import.source_kind,
      status: import.status,
      download_uri: import.download_uri,
      source_updated_at: import.source_updated_at,
      card_count: import.card_count,
      oracle_count: import.oracle_count,
      print_count: import.print_count,
      standard_family_print_count: import.standard_family_print_count,
      set_count: import.set_count,
      sets_source_uri: import.sets_source_uri,
      sets_updated_at: import.sets_updated_at,
      skipped_count: import.skipped_count,
      warning_summary: import.warning_summary,
      error_summary: import.error_summary,
      started_at: import.started_at,
      finished_at: import.finished_at
    }
  end

  defp truthy?(value) when value in [true, "true", "1", 1], do: true
  defp truthy?(_value), do: false

  defp normalize_optional_string(value) when is_binary(value) do
    case String.trim(value) do
      "" -> nil
      normalized -> normalized
    end
  end

  defp normalize_optional_string(_value), do: nil
end
