defmodule GrimoireWeb.FallbackController do
  @moduledoc """
  Translates controller action results into valid `Plug.Conn` responses.

  See `Phoenix.Controller.action_fallback/1` for more details.
  """
  use GrimoireWeb, :controller

  def call(conn, {:error, %Ecto.Changeset{} = changeset}) do
    conn
    |> put_status(:unprocessable_entity)
    |> put_view(json: GrimoireWeb.ChangesetJSON)
    |> render(:error, changeset: changeset)
  end

  # This clause is an example of how to handle resources that cannot be found.
  def call(conn, {:error, :not_found}) do
    conn
    |> put_status(:not_found)
    |> put_view(html: GrimoireWeb.ErrorHTML, json: GrimoireWeb.ErrorJSON)
    |> render(:"404")
  end

  def call(conn, {:error, :catalog_not_synced}) do
    conn
    |> put_status(:service_unavailable)
    |> json(%{
      errors: %{
        detail:
          "The MTG catalog has not been bootstrapped yet. In Docker, run `docker compose --profile catalog run --rm catalog-bootstrap` for the committed seed or `docker compose --profile catalog run --rm catalog-sync` for the full snapshot. In native Elixir, run `mix catalog.bootstrap mtg` or `mix catalog.sync mtg`."
      }
    })
  end
end
