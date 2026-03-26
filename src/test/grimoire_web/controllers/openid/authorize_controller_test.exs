defmodule GrimoireWeb.Openid.AuthorizeControllerTest do
  use GrimoireWeb.ConnCase, async: false

  import Grimoire.AccountsFixtures
  import Grimoire.OauthFixtures

  alias Ecto.Changeset
  alias Grimoire.Repo
  alias GrimoireWeb.Openid.AuthorizeController
  alias GrimoireWeb.Plugs.AssignBorutaUser
  alias GrimoireWeb.UserAuth

  setup do
    user = user_fixture()

    client =
      oauth_client_fixture(%{
        redirect_uris: ["https://client.example.test/callback"]
      })

    %{user: user, client: client, pkce: pkce_pair()}
  end

  test "prompt=none keeps the current session and completes the authorization request", %{
    conn: conn,
    user: user,
    client: client,
    pkce: pkce
  } do
    state = Ecto.UUID.generate()

    conn =
      signed_in_authorize_conn(
        conn,
        user,
        authorize_params(client, pkce, %{"prompt" => "none", "state" => state})
      )

    conn = AuthorizeController.authorize(conn, conn.params)

    assert_authorize_redirect(conn, client.redirect_uris |> hd(), state)
  end

  test "prompt=login forces a new login", %{conn: conn, user: user, client: client, pkce: pkce} do
    conn =
      signed_in_authorize_conn(conn, user, authorize_params(client, pkce, %{"prompt" => "login"}))

    result_conn = AuthorizeController.authorize(conn, conn.params)

    assert redirected_to(result_conn) == ~p"/users/log-in?continue=authorize"
    refute get_session(result_conn, :user_token)
    assert %{"path" => stored_path} = get_session(result_conn, :authorize_return_to)
    refute stored_path =~ "prompt=login"
  end

  test "max_age forces reauthentication when the login is too old", %{
    conn: conn,
    user: user,
    client: client,
    pkce: pkce
  } do
    old_login = DateTime.add(DateTime.utc_now(:second), -3_600, :second)

    Repo.update!(Changeset.change(user, last_login_at: old_login))

    conn =
      signed_in_authorize_conn(conn, user, authorize_params(client, pkce, %{"max_age" => "1"}))

    result_conn = AuthorizeController.authorize(conn, conn.params)

    assert redirected_to(result_conn) == ~p"/users/log-in?continue=authorize"
    refute get_session(result_conn, :user_token)
    assert %{"path" => stored_path} = get_session(result_conn, :authorize_return_to)
    refute stored_path =~ "max_age=1"
  end

  test "invalid clients fall back to the signed-in path with a flash error", %{
    conn: conn,
    user: user,
    pkce: pkce
  } do
    conn =
      signed_in_authorize_conn(conn, user, %{
        "client_id" => Ecto.UUID.generate(),
        "redirect_uri" => "http://localhost:4000/auth/grimoire/callback",
        "response_type" => "code",
        "scope" => "openid profile email",
        "code_challenge" => pkce.code_challenge,
        "code_challenge_method" => pkce.code_challenge_method
      })

    result_conn = AuthorizeController.authorize(conn, conn.params)

    assert redirected_to(result_conn) == ~p"/cards"

    assert Phoenix.Flash.get(result_conn.assigns.flash, :error) =~
             "OpenID Connect client is invalid"
  end

  test "authorization code + PKCE round-trips through /oauth/token", %{
    conn: conn,
    user: user,
    client: client,
    pkce: pkce
  } do
    {code, _state} = authorize_code(conn, user, client, pkce)
    user_id = user.id

    conn =
      conn
      |> json_conn()
      |> post(~p"/oauth/token", %{
        "grant_type" => "authorization_code",
        "client_id" => client.id,
        "code" => code,
        "redirect_uri" => hd(client.redirect_uris),
        "code_verifier" => pkce.code_verifier
      })

    assert %{
             "token_type" => "bearer",
             "access_token" => access_token,
             "refresh_token" => refresh_token,
             "id_token" => id_token
           } = json_response(conn, 200)

    assert is_binary(access_token) and access_token != ""
    assert is_binary(refresh_token) and refresh_token != ""
    assert is_binary(id_token) and id_token != ""

    userinfo_conn =
      conn
      |> recycle()
      |> json_conn()
      |> put_req_header("authorization", "Bearer #{access_token}")
      |> get(~p"/openid/userinfo")

    assert %{
             "sub" => ^user_id
           } = json_response(userinfo_conn, 200)
  end

  test "refresh token grants a new access token and rotates the refresh token", %{
    conn: conn,
    user: user,
    client: client,
    pkce: pkce
  } do
    {code, _state} = authorize_code(conn, user, client, pkce)

    token_payload =
      conn
      |> json_conn()
      |> post(~p"/oauth/token", %{
        "grant_type" => "authorization_code",
        "client_id" => client.id,
        "code" => code,
        "redirect_uri" => hd(client.redirect_uris),
        "code_verifier" => pkce.code_verifier
      })
      |> json_response(200)

    refresh_conn =
      conn
      |> recycle()
      |> json_conn()
      |> post(~p"/oauth/token", %{
        "grant_type" => "refresh_token",
        "client_id" => client.id,
        "refresh_token" => token_payload["refresh_token"]
      })

    assert %{
             "token_type" => "bearer",
             "access_token" => new_access_token,
             "refresh_token" => new_refresh_token
           } = json_response(refresh_conn, 200)

    assert is_binary(new_access_token) and new_access_token != ""
    assert is_binary(new_refresh_token) and new_refresh_token != ""
    refute new_refresh_token == token_payload["refresh_token"]
  end

  test "revoking a refresh token makes later refresh attempts fail", %{
    conn: conn,
    user: user,
    client: client,
    pkce: pkce
  } do
    {code, _state} = authorize_code(conn, user, client, pkce)

    token_payload =
      conn
      |> json_conn()
      |> post(~p"/oauth/token", %{
        "grant_type" => "authorization_code",
        "client_id" => client.id,
        "code" => code,
        "redirect_uri" => hd(client.redirect_uris),
        "code_verifier" => pkce.code_verifier
      })
      |> json_response(200)

    revoke_conn =
      conn
      |> recycle()
      |> json_conn()
      |> post(~p"/oauth/revoke", %{
        "client_id" => client.id,
        "token" => token_payload["refresh_token"],
        "token_type_hint" => "refresh_token"
      })

    assert response(revoke_conn, 200) == ""

    refresh_conn =
      conn
      |> recycle()
      |> json_conn()
      |> post(~p"/oauth/token", %{
        "grant_type" => "refresh_token",
        "client_id" => client.id,
        "refresh_token" => token_payload["refresh_token"]
      })

    assert %{
             "error" => "invalid_grant",
             "error_description" => "Given refresh token is invalid, revoked, or expired."
           } = json_response(refresh_conn, 400)
  end

  defp authorize_code(conn, user, client, pkce) do
    state = Ecto.UUID.generate()

    conn =
      conn
      |> log_in_user(user)
      |> get(~p"/openid/authorize", authorize_params(client, pkce, %{"state" => state}))

    assert_authorize_redirect(conn, hd(client.redirect_uris), state)

    redirect_uri = redirected_to(conn)
    query = redirect_uri |> URI.parse() |> Map.get(:query, "") |> URI.decode_query()

    {query["code"], state}
  end

  defp authorize_params(client, pkce, extra_params) do
    %{
      "client_id" => client.id,
      "redirect_uri" => hd(client.redirect_uris),
      "response_type" => "code",
      "scope" => "openid profile email",
      "code_challenge" => pkce.code_challenge,
      "code_challenge_method" => pkce.code_challenge_method
    }
    |> Map.merge(extra_params)
  end

  defp assert_authorize_redirect(conn, expected_redirect_uri, expected_state) do
    assert_authorize_redirect_query(expected_state, conn)

    redirect_uri = redirected_to(conn)
    assert String.starts_with?(redirect_uri, expected_redirect_uri)
  end

  defp assert_authorize_redirect_query(expected_state, conn) do
    redirect_uri = redirected_to(conn)
    uri = URI.parse(redirect_uri)
    query = URI.decode_query(uri.query || "")

    assert uri.path == "/callback"
    assert query["state"] == expected_state
    assert is_binary(query["code"])
    assert query["code"] != ""
  end

  defp json_conn(conn) do
    put_req_header(conn, "accept", "application/json")
  end

  defp signed_in_authorize_conn(conn, user, query_params) do
    conn
    |> log_in_user(user)
    |> Phoenix.Controller.fetch_flash([])
    |> UserAuth.fetch_current_scope_for_user([])
    |> AssignBorutaUser.call([])
    |> Map.put(:request_path, "/openid/authorize")
    |> Map.put(:path_info, ["openid", "authorize"])
    |> Map.put(:query_params, query_params)
    |> Map.put(:params, query_params)
    |> Map.put(:query_string, URI.encode_query(query_params))
  end
end
