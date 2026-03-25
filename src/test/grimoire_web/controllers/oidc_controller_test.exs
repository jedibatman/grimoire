defmodule GrimoireWeb.OIDCControllerTest do
  use GrimoireWeb.ConnCase

  import Phoenix.ConnTest

  import Grimoire.AccountsFixtures
  import Grimoire.OauthFixtures, only: [redirect_query_params: 1]
  import Grimoire.OidcFixtures

  alias Grimoire.Accounts

  setup do
    provider = oidc_provider_fixture()
    previous_providers = Application.get_env(:grimoire, :oidc_providers, %{})

    Application.put_env(:grimoire, :oidc_providers, %{
      provider.slug => provider_config(provider)
    })

    on_exit(fn ->
      Application.put_env(:grimoire, :oidc_providers, previous_providers)
    end)

    {:ok, provider: provider}
  end

  test "starts a browser sign-in flow and stores the session payload", %{
    conn: conn,
    provider: provider
  } do
    conn = get(conn, ~p"/auth/#{provider.slug}")

    assert redirected_to(conn, 302)
           |> then(fn url ->
             assert String.starts_with?(url, provider.issuer <> "/authorize")

             query = redirect_query_params(url)
             assert query["client_id"] == provider.client_id
             assert query["scope"] == provider.scope
             assert query["state"]
             assert query["nonce"]
           end)

    payload = session_payload(conn, provider.slug)
    assert payload["intent"] == "login"
    assert is_nil(payload["current_user_id"])
    assert payload["return_to"] == "/"
    assert session_param(payload, "state")
    assert session_param(payload, "nonce")
  end

  test "starts an authenticated account-linking flow", %{conn: conn, provider: provider} do
    user = user_fixture()

    conn =
      conn
      |> log_in_user(user)
      |> post(~p"/users/settings/identities/#{provider.slug}/link")

    assert redirected_to(conn, 302) =~ provider.issuer <> "/authorize"

    payload = session_payload(conn, provider.slug)
    assert payload["intent"] == "link"
    assert payload["current_user_id"] == user.id
    assert payload["return_to"] == "/users/settings"
  end

  test "provisions a new user from a verified external identity", %{
    conn: conn,
    provider: provider
  } do
    conn = get(conn, ~p"/auth/#{provider.slug}")
    payload = session_payload(conn, provider.slug)
    code = "code-#{System.unique_integer([:positive])}"
    email = "new-identity#{System.unique_integer([:positive])}@example.com"
    subject = "subject-#{System.unique_integer([:positive])}"
    nonce = "nonce-#{System.unique_integer([:positive])}"

    queue_token_response(provider, code, %{
      "sub" => subject,
      "nonce" => nonce,
      "email" => email,
      "email_verified" => true
    })

    callback_payload = put_nonce(payload, nonce)

    callback_conn =
      build_conn()
      |> init_test_session(%{})
      |> put_session("oidc:#{provider.slug}", callback_payload)

    conn =
      callback_conn
      |> get(
        ~p"/auth/#{provider.slug}/callback?#{%{"code" => code, "state" => session_param(callback_payload, "state")}}"
      )

    assert redirected_to(conn, 302) == "/"
    assert Phoenix.Flash.get(conn.assigns.flash, :info) =~ "Signed in with"

    assert %{user: user} =
             Accounts.get_external_identity_by_issuer_and_subject(provider.issuer, subject)

    assert user.email == email
    assert get_session(conn, :user_token)
  end

  test "signs in an already-linked external identity", %{conn: conn, provider: provider} do
    user = user_fixture()
    scope = user_scope_fixture(user)
    subject = "subject-#{System.unique_integer([:positive])}"

    identity =
      external_identity_fixture(scope, %{
        provider: provider.slug,
        issuer: provider.issuer,
        subject: subject,
        email: "old@example.com"
      })

    conn = get(conn, ~p"/auth/#{provider.slug}")
    payload = session_payload(conn, provider.slug)
    code = "code-#{System.unique_integer([:positive])}"
    nonce = "nonce-#{System.unique_integer([:positive])}"

    queue_token_response(provider, code, %{
      "sub" => subject,
      "nonce" => nonce,
      "email" => user.email,
      "email_verified" => true
    })

    callback_payload = put_nonce(payload, nonce)

    callback_conn =
      build_conn()
      |> init_test_session(%{})
      |> put_session("oidc:#{provider.slug}", callback_payload)

    conn =
      callback_conn
      |> get(
        ~p"/auth/#{provider.slug}/callback?#{%{"code" => code, "state" => session_param(callback_payload, "state")}}"
      )

    assert redirected_to(conn, 302) == "/"
    assert get_session(conn, :user_token)

    assert {linked_user, _token_inserted_at} =
             Accounts.get_user_by_session_token(get_session(conn, :user_token))

    assert linked_user.id == user.id

    touched_identity =
      Accounts.get_external_identity_by_issuer_and_subject(provider.issuer, subject)

    assert touched_identity.id == identity.id
    assert touched_identity.email == user.email
  end

  test "refuses to auto-link by email when a local account already exists", %{
    conn: conn,
    provider: provider
  } do
    existing_user = user_fixture()
    subject = "subject-#{System.unique_integer([:positive])}"
    nonce = "nonce-#{System.unique_integer([:positive])}"

    conn = get(conn, ~p"/auth/#{provider.slug}")
    payload = session_payload(conn, provider.slug)
    code = "code-#{System.unique_integer([:positive])}"

    queue_token_response(provider, code, %{
      "sub" => subject,
      "nonce" => nonce,
      "email" => existing_user.email,
      "email_verified" => true
    })

    callback_payload = put_nonce(payload, nonce)

    callback_conn =
      build_conn()
      |> init_test_session(%{})
      |> put_session("oidc:#{provider.slug}", callback_payload)

    conn =
      callback_conn
      |> get(
        ~p"/auth/#{provider.slug}/callback?#{%{"code" => code, "state" => session_param(callback_payload, "state")}}"
      )

    assert redirected_to(conn, 302) == "/"
    assert Phoenix.Flash.get(conn.assigns.flash, :error) =~ "already uses that email address"
    refute get_session(conn, :user_token)
    assert is_nil(Accounts.get_external_identity_by_issuer_and_subject(provider.issuer, subject))
  end

  test "links a provider to the currently authenticated user", %{conn: conn, provider: provider} do
    user = user_fixture()

    conn =
      conn
      |> log_in_user(user)
      |> post(~p"/users/settings/identities/#{provider.slug}/link")

    payload = session_payload(conn, provider.slug)
    code = "code-#{System.unique_integer([:positive])}"
    subject = "subject-#{System.unique_integer([:positive])}"
    nonce = "nonce-#{System.unique_integer([:positive])}"

    queue_token_response(provider, code, %{
      "sub" => subject,
      "nonce" => nonce,
      "email" => user.email,
      "email_verified" => true
    })

    callback_payload = put_nonce(payload, nonce)

    callback_conn =
      build_conn()
      |> init_test_session(%{})
      |> put_session("oidc:#{provider.slug}", callback_payload)

    conn =
      callback_conn
      |> get(
        ~p"/auth/#{provider.slug}/callback?#{%{"code" => code, "state" => session_param(callback_payload, "state")}}"
      )

    assert redirected_to(conn, 302) == "/users/settings"
    assert Phoenix.Flash.get(conn.assigns.flash, :info) =~ "Linked"

    assert %{user: linked_user} =
             Accounts.get_external_identity_by_issuer_and_subject(provider.issuer, subject)

    assert linked_user.id == user.id
  end

  test "rejects linking an identity that belongs to another account", %{
    conn: conn,
    provider: provider
  } do
    current_user = user_fixture()
    other_user = user_fixture()
    subject = "subject-#{System.unique_integer([:positive])}"
    nonce = "nonce-#{System.unique_integer([:positive])}"

    external_identity_fixture(user_scope_fixture(other_user), %{
      provider: provider.slug,
      issuer: provider.issuer,
      subject: subject,
      email: other_user.email
    })

    conn =
      conn
      |> log_in_user(current_user)
      |> post(~p"/users/settings/identities/#{provider.slug}/link")

    payload = session_payload(conn, provider.slug)
    code = "code-#{System.unique_integer([:positive])}"

    queue_token_response(provider, code, %{
      "sub" => subject,
      "nonce" => nonce,
      "email" => other_user.email,
      "email_verified" => true
    })

    callback_payload = put_nonce(payload, nonce)

    callback_conn =
      build_conn()
      |> init_test_session(%{})
      |> put_session("oidc:#{provider.slug}", callback_payload)

    conn =
      callback_conn
      |> get(
        ~p"/auth/#{provider.slug}/callback?#{%{"code" => code, "state" => session_param(callback_payload, "state")}}"
      )

    assert redirected_to(conn, 302) == "/users/settings"
    assert Phoenix.Flash.get(conn.assigns.flash, :error) =~ "already linked to another account"

    assert %{user: linked_user} =
             Accounts.get_external_identity_by_issuer_and_subject(provider.issuer, subject)

    assert linked_user.id == other_user.id
  end

  test "fails closed when the callback does not have a valid session payload", %{
    conn: conn,
    provider: provider
  } do
    conn =
      get(
        conn,
        ~p"/auth/#{provider.slug}/callback?#{%{"code" => "missing-session", "state" => "state"}}"
      )

    assert redirected_to(conn, 302) == "/users/log-in"
    assert Phoenix.Flash.get(conn.assigns.flash, :error) =~ "could not be validated"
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
