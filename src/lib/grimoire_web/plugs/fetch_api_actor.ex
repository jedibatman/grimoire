defmodule GrimoireWeb.Plugs.FetchApiActor do
  @moduledoc """
  Resolves an authenticated API caller from a Boruta-issued bearer access token.
  """

  import Plug.Conn

  alias Boruta.Oauth.Authorization.AccessToken
  alias Boruta.Oauth.BearerToken
  alias Boruta.Oauth.Scope, as: OauthScope
  alias Grimoire.Accounts
  alias Grimoire.Accounts.Scope

  def init(opts), do: opts

  def call(conn, _opts) do
    case fetch_actor(conn) do
      {:ok, user, token} ->
        conn
        |> assign(:current_scope, Scope.for_user(user))
        |> assign(:current_oauth_token, token)
        |> assign(:current_oauth_scopes, MapSet.new(OauthScope.split(token.scope)))

      {:error, error} ->
        conn
        |> assign(:current_scope, nil)
        |> assign(:current_oauth_token, nil)
        |> assign(:current_oauth_scopes, MapSet.new())
        |> assign(:api_auth_error, error)

      :missing ->
        conn
        |> assign(:current_scope, nil)
        |> assign(:current_oauth_token, nil)
        |> assign(:current_oauth_scopes, MapSet.new())
    end
  end

  defp fetch_actor(conn) do
    with {:ok, bearer} <- extract_bearer(conn),
         {:ok, token} <- AccessToken.authorize(value: bearer),
         {:ok, user} <- fetch_user(token.sub) do
      {:ok, user, token}
    else
      :missing -> :missing
      {:error, error} -> {:error, error}
    end
  end

  defp extract_bearer(conn) do
    case get_req_header(conn, "authorization") do
      [] -> :missing
      _headers -> BearerToken.extract_token(conn)
    end
  end

  defp fetch_user(sub) when is_binary(sub) do
    case Accounts.get_user(sub) do
      nil -> {:error, :unknown_subject}
      user -> {:ok, user}
    end
  end

  defp fetch_user(_sub), do: {:error, :unknown_subject}
end
