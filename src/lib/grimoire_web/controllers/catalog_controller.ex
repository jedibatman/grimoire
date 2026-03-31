defmodule GrimoireWeb.CatalogController do
  @moduledoc """
  Versioned MTG catalog endpoints backed by the local Scryfall import.
  """

  use GrimoireWeb, :controller

  alias Grimoire.Catalog

  action_fallback GrimoireWeb.FallbackController

  plug GrimoireWeb.Plugs.RequireOauthScopes, ["catalog:read"]

  def index(conn, params) do
    with {:ok, result} <- Catalog.search_mtg_oracle_cards(params) do
      render(conn, :index, result: result, current_locale: conn.assigns.current_locale)
    end
  end

  def show(conn, %{"id" => id}) do
    with true <- Catalog.catalog_ready?() || {:error, :catalog_not_synced},
         {:ok, oracle_card} <- Catalog.fetch_mtg_oracle_card(id) do
      render(conn, :show, oracle_card: oracle_card, current_locale: conn.assigns.current_locale)
    end
  end

  def prints(conn, %{"id" => id}) do
    with true <- Catalog.catalog_ready?() || {:error, :catalog_not_synced},
         {:ok, oracle_card} <- Catalog.fetch_mtg_oracle_card(id) do
      grouped_prints = Catalog.list_grouped_mtg_prints(oracle_card)

      render(conn, :prints,
        oracle_card: oracle_card,
        grouped_prints: grouped_prints,
        current_locale: conn.assigns.current_locale
      )
    end
  end

  def print_show(conn, %{"id" => id}) do
    with true <- Catalog.catalog_ready?() || {:error, :catalog_not_synced},
         {:ok, print} <- Catalog.fetch_mtg_print(id) do
      render(conn, :print_show, print: print, current_locale: conn.assigns.current_locale)
    end
  end
end
