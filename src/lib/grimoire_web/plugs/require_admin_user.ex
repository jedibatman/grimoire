defmodule GrimoireWeb.Plugs.RequireAdminUser do
  @moduledoc """
  Enforces that the authenticated API actor is an internal admin user.
  """

  import Plug.Conn
  import Phoenix.Controller, only: [json: 2]

  def init(opts), do: opts

  def call(conn, _opts) do
    case get_in(conn.assigns, [:current_scope, Access.key(:user), Access.key(:is_admin)]) do
      true ->
        conn

      _ ->
        conn
        |> put_status(:forbidden)
        |> json(%{errors: %{detail: "This endpoint requires an internal admin user."}})
        |> halt()
    end
  end
end
