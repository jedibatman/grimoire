defmodule GrimoireWeb.Plugs.AssignBorutaUser do
  @moduledoc """
  Mirrors the authenticated user into the assign expected by Boruta's generated controllers.
  """

  import Plug.Conn

  def init(opts), do: opts

  def call(conn, _opts) do
    assign(conn, :current_user, get_in(conn.assigns, [:current_scope, Access.key(:user)]))
  end
end
