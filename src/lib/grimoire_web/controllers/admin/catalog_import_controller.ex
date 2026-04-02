defmodule GrimoireWeb.Admin.CatalogImportController do
  @moduledoc """
  Privileged catalog import endpoints for admin-triggered MTG refresh operations.
  """

  use GrimoireWeb, :controller

  alias Ecto.Changeset
  alias Grimoire.Operations
  alias Grimoire.Operations.JobSummary

  plug GrimoireWeb.Plugs.RequireOauthScopes, ["catalog:admin"]
  plug GrimoireWeb.Plugs.RequireAdminUser

  def create(conn, params) do
    case Operations.enqueue_mtg_catalog_refresh(params["source"], import_opts(params)) do
      {:ok, job} ->
        summary = job |> Operations.summarize_job() |> JobSummary.to_map()

        conn
        |> put_status(:accepted)
        |> json(%{data: summary})

      {:error, %Changeset{} = changeset} ->
        conn
        |> put_status(:unprocessable_entity)
        |> json(%{errors: validation_errors(changeset)})
    end
  end

  defp import_opts(params) do
    [
      force: truthy?(params["force"]),
      from_file: normalize_optional_string(params["from_file"]),
      sets_from_file: normalize_optional_string(params["sets_from_file"])
    ]
    |> Enum.reject(fn {_key, value} -> is_nil(value) end)
  end

  defp validation_errors(changeset) do
    Changeset.traverse_errors(changeset, fn {message, _opts} -> message end)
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
