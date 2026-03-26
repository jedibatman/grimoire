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
      with {:ok, result} <- Catalog.search_mtg_cards(Map.put(params, "q", query)) do
        render(conn, :index, result: result)
      end
    end
  end

  def show(conn, %{"id" => id}) do
    with true <- Catalog.catalog_ready?() || {:error, :catalog_not_synced},
         {:ok, card} <- Catalog.fetch_mtg_card(id) do
      related_printings = Catalog.list_related_mtg_printings(card)
      render(conn, :show, card: card, related_printings: related_printings)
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
