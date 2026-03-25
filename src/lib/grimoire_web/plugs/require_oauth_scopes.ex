defmodule GrimoireWeb.Plugs.RequireOauthScopes do
  @moduledoc """
  Enforces authenticated bearer access and required OAuth scopes for API endpoints.
  """

  import Plug.Conn
  import Phoenix.Controller, only: [json: 2]

  def init(scopes) when is_binary(scopes), do: [scopes]
  def init(scopes) when is_list(scopes), do: scopes

  def call(conn, required_scopes) do
    cond do
      conn.assigns[:current_scope] && authorized_scopes?(conn, required_scopes) ->
        conn

      conn.assigns[:current_scope] ->
        conn
        |> put_status(:forbidden)
        |> put_resp_header("www-authenticate", ~s(Bearer error="insufficient_scope"))
        |> json(%{
          errors: %{
            detail: "The access token does not grant the required scopes.",
            required_scopes: required_scopes
          }
        })
        |> halt()

      true ->
        conn
        |> put_status(:unauthorized)
        |> put_resp_header("www-authenticate", ~s(Bearer error="invalid_token"))
        |> json(%{errors: %{detail: "A valid bearer access token is required."}})
        |> halt()
    end
  end

  defp authorized_scopes?(conn, required_scopes) do
    current_scopes = conn.assigns[:current_oauth_scopes] || MapSet.new()
    Enum.all?(required_scopes, &MapSet.member?(current_scopes, &1))
  end
end
