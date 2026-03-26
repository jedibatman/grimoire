defmodule GrimoireWeb.UserLive.LoginTest do
  use GrimoireWeb.ConnCase, async: true

  import Phoenix.LiveViewTest
  import Grimoire.AccountsFixtures

  alias Grimoire.Accounts
  alias Grimoire.Accounts.UserToken
  alias Grimoire.Repo

  setup do
    previous_providers = Application.get_env(:grimoire, :oidc_providers, %{})

    Application.put_env(:grimoire, :oidc_providers, %{
      "keycloak" => %{
        "label" => "Keycloak",
        "base_url" => "https://issuer.example.test",
        "client_id" => "client-id",
        "client_secret" => "client-secret",
        "scope" => "openid profile email"
      }
    })

    on_exit(fn ->
      Application.put_env(:grimoire, :oidc_providers, previous_providers)
    end)

    :ok
  end

  describe "login page" do
    test "renders the unified login page with external providers and no self-provider", %{
      conn: conn
    } do
      {:ok, _lv, html} = live(conn, ~p"/users/log-in")

      assert html =~ "Sign in or create your account"
      assert html =~ "Email me a magic link"
      assert html =~ "Sign in with an external identity provider"
      assert html =~ "Keycloak"
      refute html =~ "Sign up"
      refute html =~ ">Grimoire<"
    end

    test "renders continuation copy for the internal OIDC authorize flow", %{conn: conn} do
      {:ok, _lv, html} = live(conn, ~p"/users/log-in?continue=authorize")

      assert html =~ "Continue authorization"
      assert html =~ "OpenID Connect authorization flow"
    end
  end

  describe "user login - magic link" do
    test "sends magic link email when the user exists", %{conn: conn} do
      user = user_fixture()

      {:ok, lv, _html} = live(conn, ~p"/users/log-in")

      {:ok, _lv, html} =
        form(lv, "#login_form_magic", user: %{email: user.email})
        |> render_submit()
        |> follow_redirect(conn, ~p"/users/log-in")

      assert html =~ "Check your email for a Grimoire sign-in link"

      assert Repo.get_by!(UserToken, user_id: user.id, context: "login")
    end

    test "creates a new user and sends login instructions", %{conn: conn} do
      email = unique_user_email()

      {:ok, lv, _html} = live(conn, ~p"/users/log-in")

      {:ok, _lv, html} =
        form(lv, "#login_form_magic", user: %{email: email})
        |> render_submit()
        |> follow_redirect(conn, ~p"/users/log-in")

      assert html =~ "Check your email for a Grimoire sign-in link"
      assert %Accounts.User{id: user_id} = Accounts.get_user_by_email(email)
      assert Repo.get_by!(UserToken, user_id: user_id, context: "login")
    end

    test "shows an error for invalid email input", %{conn: conn} do
      {:ok, lv, _html} = live(conn, ~p"/users/log-in")

      html =
        form(lv, "#login_form_magic", user: %{email: "not valid"})
        |> render_submit()

      assert html =~ "Enter a valid email address to continue."
    end
  end

  describe "re-authentication (sudo mode)" do
    setup %{conn: conn} do
      user = user_fixture()
      %{user: user, conn: log_in_user(conn, user)}
    end

    test "shows the reauthentication page with email filled in", %{conn: conn, user: user} do
      {:ok, _lv, html} = live(conn, ~p"/users/log-in")

      assert html =~ "Reauthenticate"
      assert html =~ "Use a fresh magic link"
      refute html =~ "Sign in with an external identity provider"

      assert html =~
               ~s(<input type="email" name="user[email]" id="login_form_magic_email" value="#{user.email}")
    end
  end
end
