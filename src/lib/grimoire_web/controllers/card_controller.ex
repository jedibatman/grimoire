defmodule GrimoireWeb.CardController do
  use GrimoireWeb, :controller

  alias Grimoire.Collection
  alias Grimoire.Collection.Card

  action_fallback GrimoireWeb.FallbackController

  plug GrimoireWeb.Plugs.RequireOauthScopes, ["cards:read"] when action in [:index, :show]

  plug GrimoireWeb.Plugs.RequireOauthScopes,
       ["cards:write"] when action in [:create, :update, :delete]

  def index(conn, _params) do
    cards = Collection.list_cards(conn.assigns.current_scope)
    render(conn, :index, cards: cards)
  end

  def create(conn, %{"card" => card_params}) do
    with {:ok, %Card{} = card} <- Collection.create_card(conn.assigns.current_scope, card_params) do
      conn
      |> put_status(:created)
      |> put_resp_header("location", ~p"/api/v1/cards/#{card}")
      |> render(:show, card: card)
    end
  end

  def show(conn, %{"id" => id}) do
    card = Collection.get_card!(conn.assigns.current_scope, id)
    render(conn, :show, card: card)
  end

  def update(conn, %{"id" => id, "card" => card_params}) do
    card = Collection.get_card!(conn.assigns.current_scope, id)

    with {:ok, %Card{} = card} <-
           Collection.update_card(conn.assigns.current_scope, card, card_params) do
      render(conn, :show, card: card)
    end
  end

  def delete(conn, %{"id" => id}) do
    card = Collection.get_card!(conn.assigns.current_scope, id)

    with {:ok, %Card{}} <- Collection.delete_card(conn.assigns.current_scope, card) do
      send_resp(conn, :no_content, "")
    end
  end
end
