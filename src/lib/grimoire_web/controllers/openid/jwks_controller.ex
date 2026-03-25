defmodule GrimoireWeb.Openid.JwksController do
  @behaviour Boruta.Openid.JwksApplication

  use GrimoireWeb, :controller

  def openid_module, do: Application.get_env(:grimoire, :openid_module, Boruta.Openid)

  def jwks_index(conn, _params) do
    openid_module().jwks(conn, __MODULE__)
  end

  @impl Boruta.Openid.JwksApplication
  def jwk_list(conn, jwk_keys) do
    json(conn, %{keys: jwk_keys})
  end
end
