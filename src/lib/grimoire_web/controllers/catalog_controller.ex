defmodule GrimoireWeb.CatalogController do
  @moduledoc """
  Versioned MTG catalog endpoints backed by the local Scryfall import.
  """

  use GrimoireWeb, :controller

  alias Grimoire.Catalog

  action_fallback GrimoireWeb.FallbackController

  plug GrimoireWeb.Plugs.RequireOauthScopes, ["catalog:read"]

  def index(conn, params) do
    query = params["q"] |> normalize_query()

    if is_nil(query) do
      conn
      |> put_status(:unprocessable_entity)
      |> json(%{errors: %{q: ["can't be blank"]}})
    else
      with {:ok, result} <- Catalog.search_mtg_oracle_cards(Map.put(params, "q", query)) do
        render(conn, :index, result: result)
      end
    end
  end

  def show(conn, %{"id" => id}) do
    with true <- Catalog.catalog_ready?() || {:error, :catalog_not_synced},
         {:ok, oracle_card} <- Catalog.fetch_mtg_oracle_card(id) do
      render(conn, :show, oracle_card: oracle_card)
    end
  end

  def prints(conn, %{"id" => id}) do
    with true <- Catalog.catalog_ready?() || {:error, :catalog_not_synced},
         {:ok, oracle_card} <- Catalog.fetch_mtg_oracle_card(id) do
      grouped_prints = Catalog.list_grouped_mtg_prints(oracle_card)
      render(conn, :prints, oracle_card: oracle_card, grouped_prints: grouped_prints)
    end
  end

  def print_show(conn, %{"id" => id}) do
    with true <- Catalog.catalog_ready?() || {:error, :catalog_not_synced},
         {:ok, print} <- Catalog.fetch_mtg_print(id) do
      render(conn, :print_show, print: print)
    end
  end

  defp normalize_query(nil), do: nil

  defp normalize_query(query) when is_binary(query) do
    case String.trim(query) do
      "" -> nil
      normalized -> normalized
    end
  end
end
