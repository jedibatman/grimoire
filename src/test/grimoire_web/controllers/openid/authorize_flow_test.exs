defmodule GrimoireWeb.Openid.AuthorizeFlowTest do
  use GrimoireWeb.ConnCase

  import Ecto.Query

  import Grimoire.AccountsFixtures
  import Grimoire.OauthFixtures
  import Grimoire.OidcFixtures

  alias Grimoire.Accounts.User
  alias Grimoire.OidcTokenVerifier
  alias Grimoire.Repo

  @redirect_uri "https://client.example.test/callback"

  setup do
    client = oauth_client_fixture(%{redirect_uris: [@redirect_uri]})
    verifier = pkce_verifier_fixture()

    {:ok, client: client, redirect_uri: @redirect_uri, verifier: verifier}
  end

  test "completes an authorization code plus PKCE round-trip", %{
    conn: conn,
    client: client,
    redirect_uri: redirect_uri,
    verifier: verifier
  } do
    user = user_fixture()
    nonce = "nonce-#{System.unique_integer([:positive])}"

    conn =
      conn
      |> log_in_user(user)
      |> get(
        ~p"/openid/authorize?#{authorize_params(client, redirect_uri, verifier, %{"nonce" => nonce})}"
      )

    payload =
      conn
      |> redirected_to(302)
      |> authorization_query()
      |> Map.fetch!("code")
      |> exchange_code(client, redirect_uri, verifier)

    assert String.downcase(payload["token_type"]) == "bearer"
    assert is_binary(payload["access_token"])
    assert is_binary(payload["refresh_token"])
    assert is_binary(payload["id_token"])

    %{"keys" => keys} =
      build_conn()
      |> get(~p"/openid/jwks")
      |> json_response(200)

    assert :ok =
             OidcTokenVerifier.verify_rs512(payload["id_token"], keys, %{
               issuer: Boruta.Config.issuer(),
               audience: client.id,
               nonce: nonce,
               access_token: payload["access_token"]
             })
  end

  test "rejects an authorization-code exchange with the wrong PKCE verifier", %{
    conn: conn,
    client: client,
    redirect_uri: redirect_uri,
    verifier: verifier
  } do
    code =
      conn
      |> log_in_user(user_fixture())
      |> get(~p"/openid/authorize?#{authorize_params(client, redirect_uri, verifier)}")
      |> redirected_to(302)
      |> authorization_query()
      |> Map.fetch!("code")

    conn =
      build_conn()
      |> post(~p"/oauth/token", %{
        "grant_type" => "authorization_code",
        "client_id" => client.id,
        "code" => code,
        "redirect_uri" => redirect_uri,
        "code_verifier" => String.duplicate("A", 43)
      })

    assert %{
             "error" => "invalid_request",
             "error_description" => "Code verifier is invalid."
           } = json_response(conn, 400)
  end

  test "anonymous authorize redirects to unified login and resumes after native magic-link login",
       %{
         conn: conn,
         client: client,
         redirect_uri: redirect_uri,
         verifier: verifier
       } do
    user = user_fixture()

    authorize_conn =
      get(conn, ~p"/openid/authorize?#{authorize_params(client, redirect_uri, verifier)}")

    assert redirected_to(authorize_conn, 302) == ~p"/users/log-in?continue=authorize"
    assert %{"path" => stored_path} = get_session(authorize_conn, :authorize_return_to)
    assert String.starts_with?(stored_path, "/openid/authorize?")

    {token, _hashed_token} = generate_user_magic_link_token(user)

    login_conn =
      build_conn()
      |> init_test_session(%{
        authorize_return_to: get_session(authorize_conn, :authorize_return_to)
      })
      |> post(~p"/users/log-in", %{"user" => %{"token" => token}})

    resume_path = redirected_to(login_conn, 302)
    assert String.starts_with?(resume_path, "/openid/authorize?")

    resumed_conn = get(login_conn |> recycle(), resume_path)

    assert redirected_to(resumed_conn, 302)
           |> authorization_query()
           |> Map.fetch!("code")
           |> exchange_code(client, redirect_uri, verifier)
           |> then(fn payload ->
             assert String.downcase(payload["token_type"]) == "bearer"
             assert is_binary(payload["access_token"])
           end)
  end

  test "anonymous authorize resumes after third-party sign-in", %{
    conn: conn,
    client: client,
    redirect_uri: redirect_uri,
    verifier: verifier
  } do
    provider = oidc_provider_fixture()
    previous_providers = Application.get_env(:grimoire, :oidc_providers, %{})

    Application.put_env(:grimoire, :oidc_providers, %{
      provider.slug => provider_config(provider)
    })

    on_exit(fn ->
      Application.put_env(:grimoire, :oidc_providers, previous_providers)
    end)

    authorize_conn =
      get(conn, ~p"/openid/authorize?#{authorize_params(client, redirect_uri, verifier)}")

    assert redirected_to(authorize_conn, 302) == ~p"/users/log-in?continue=authorize"

    provider_conn =
      authorize_conn
      |> recycle()
      |> get(~p"/auth/#{provider.slug}")

    payload = session_payload(provider_conn, provider.slug)
    code = "code-#{System.unique_integer([:positive])}"
    nonce = "nonce-#{System.unique_integer([:positive])}"
    email = unique_user_email()
    subject = "subject-#{System.unique_integer([:positive])}"

    queue_token_response(provider, code, %{
      "sub" => subject,
      "nonce" => nonce,
      "email" => email,
      "email_verified" => true
    })

    callback_conn =
      build_conn()
      |> init_test_session(%{
        authorize_return_to: get_session(authorize_conn, :authorize_return_to)
      })
      |> put_session("oidc:#{provider.slug}", put_nonce(payload, nonce))

    callback_conn =
      callback_conn
      |> get(
        ~p"/auth/#{provider.slug}/callback?#{%{"code" => code, "state" => session_param(payload, "state")}}"
      )

    resume_path = redirected_to(callback_conn, 302)
    assert String.starts_with?(resume_path, "/openid/authorize?")

    resumed_conn = get(callback_conn |> recycle(), resume_path)

    assert redirected_to(resumed_conn, 302)
           |> authorization_query()
           |> Map.fetch!("code")
           |> exchange_code(client, redirect_uri, verifier)
           |> then(fn payload ->
             assert String.downcase(payload["token_type"]) == "bearer"
             assert is_binary(payload["access_token"])
           end)
  end

  test "issues a new token pair from a refresh token", %{
    client: client,
    redirect_uri: redirect_uri,
    verifier: verifier
  } do
    user = user_fixture()

    refresh_token =
      build_conn()
      |> log_in_user(user)
      |> get(~p"/openid/authorize?#{authorize_params(client, redirect_uri, verifier)}")
      |> redirected_to(302)
      |> authorization_query()
      |> Map.fetch!("code")
      |> exchange_code(client, redirect_uri, verifier)
      |> Map.fetch!("refresh_token")

    conn =
      build_conn()
      |> post(~p"/oauth/token", %{
        "grant_type" => "refresh_token",
        "client_id" => client.id,
        "refresh_token" => refresh_token
      })

    assert %{
             "token_type" => token_type,
             "access_token" => access_token,
             "refresh_token" => rotated_refresh_token
           } = json_response(conn, 200)

    assert String.downcase(token_type) == "bearer"
    assert is_binary(access_token)
    assert is_binary(rotated_refresh_token)

    if rotated_refresh_token == refresh_token do
      flunk("refresh credential was not rotated")
    end
  end

  test "revokes a refresh token and prevents it from being reused", %{
    client: client,
    redirect_uri: redirect_uri,
    verifier: verifier
  } do
    user = user_fixture()

    refresh_token =
      build_conn()
      |> log_in_user(user)
      |> get(~p"/openid/authorize?#{authorize_params(client, redirect_uri, verifier)}")
      |> redirected_to(302)
      |> authorization_query()
      |> Map.fetch!("code")
      |> exchange_code(client, redirect_uri, verifier)
      |> Map.fetch!("refresh_token")

    conn =
      build_conn()
      |> post(~p"/oauth/revoke", %{
        "client_id" => client.id,
        "token" => refresh_token,
        "token_type_hint" => "refresh_token"
      })

    assert response(conn, 200) == ""

    conn =
      build_conn()
      |> post(~p"/oauth/token", %{
        "grant_type" => "refresh_token",
        "client_id" => client.id,
        "refresh_token" => refresh_token
      })

    assert %{
             "error" => "invalid_grant",
             "error_description" => error_description
           } = json_response(conn, 400)

    assert error_description =~ "refresh token"
  end

  test "returns login_required to the client when prompt=none and the browser is anonymous", %{
    conn: conn,
    client: client,
    redirect_uri: redirect_uri,
    verifier: verifier
  } do
    conn =
      get(
        conn,
        ~p"/openid/authorize?#{Map.put(authorize_params(client, redirect_uri, verifier), "prompt", "none")}"
      )

    assert %{"error" => "login_required", "state" => state} =
             redirected_to(conn, 302) |> authorization_query()

    assert state
    refute get_session(conn, :authorize_return_to)
  end

  test "forces a fresh browser login when prompt=login is requested", %{
    conn: conn,
    client: client,
    redirect_uri: redirect_uri,
    verifier: verifier
  } do
    user = user_fixture()

    conn =
      conn
      |> log_in_user(user)
      |> get(
        ~p"/openid/authorize?#{Map.put(authorize_params(client, redirect_uri, verifier), "prompt", "login")}"
      )

    assert redirected_to(conn, 302) == ~p"/users/log-in?continue=authorize"
    refute get_session(conn, :user_token)
    assert %{"path" => stored_path} = get_session(conn, :authorize_return_to)
    refute stored_path =~ "prompt=login"
  end

  test "forces a fresh browser login when max_age has expired", %{
    conn: conn,
    client: client,
    redirect_uri: redirect_uri,
    verifier: verifier
  } do
    user = user_fixture()

    stale_login_at =
      DateTime.utc_now() |> DateTime.add(-3600, :second) |> DateTime.truncate(:second)

    Repo.update_all(from(u in User, where: u.id == ^user.id),
      set: [last_login_at: stale_login_at]
    )

    conn =
      conn
      |> log_in_user(%{user | last_login_at: stale_login_at})
      |> get(
        ~p"/openid/authorize?#{Map.put(authorize_params(client, redirect_uri, verifier), "max_age", "60")}"
      )

    assert redirected_to(conn, 302) == ~p"/users/log-in?continue=authorize"
    refute get_session(conn, :user_token)
    assert %{"path" => stored_path} = get_session(conn, :authorize_return_to)
    refute stored_path =~ "max_age=60"
  end

  defp authorize_params(client, redirect_uri, verifier, extra_params \\ %{}) do
    Map.merge(
      %{
        "client_id" => client.id,
        "redirect_uri" => redirect_uri,
        "response_type" => "code",
        "scope" => "openid profile email cards:read cards:write",
        "state" => "state-#{System.unique_integer([:positive])}",
        "nonce" => "nonce-#{System.unique_integer([:positive])}",
        "code_challenge" => pkce_s256_challenge(verifier),
        "code_challenge_method" => "S256"
      },
      extra_params
    )
  end

  defp authorization_query(url), do: redirect_query_params(url)

  defp exchange_code(code, client, redirect_uri, verifier) do
    build_conn()
    |> post(~p"/oauth/token", %{
      "grant_type" => "authorization_code",
      "client_id" => client.id,
      "code" => code,
      "redirect_uri" => redirect_uri,
      "code_verifier" => verifier
    })
    |> json_response(200)
  end

  defp session_payload(conn, slug), do: get_session(conn, "oidc:#{slug}")

  defp session_param(payload, key) do
    session_params = payload["session_params"] || payload[:session_params] || %{}
    atom_key = maybe_existing_atom(key)

    Map.get(session_params, key) || (atom_key && Map.get(session_params, atom_key))
  end

  defp put_nonce(payload, nonce) do
    session_params = payload["session_params"] || payload[:session_params] || %{}
    updated_session_params = Map.put(Map.put(session_params, "nonce", nonce), :nonce, nonce)

    payload
    |> Map.put("session_params", updated_session_params)
    |> Map.put(:session_params, updated_session_params)
  end

  defp maybe_existing_atom(key) do
    String.to_existing_atom(key)
  rescue
    ArgumentError -> nil
  end
end
