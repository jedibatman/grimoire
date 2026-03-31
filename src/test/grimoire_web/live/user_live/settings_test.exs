defmodule GrimoireWeb.UserLive.SettingsTest do
  use GrimoireWeb.ConnCase, async: false

  alias Grimoire.Accounts
  alias Grimoire.Accounts.Scope
  import Phoenix.LiveViewTest
  import Grimoire.AccountsFixtures

  describe "Settings page" do
    test "renders settings page", %{conn: conn} do
      {:ok, _lv, html} =
        conn
        |> log_in_user(user_fixture())
        |> live(~p"/users/settings")

      assert html =~ "Change Email"
      assert html =~ "Display locale"
      assert html =~ "Linked identities"
      refute html =~ "Save Password"
    end

    test "redirects if user is not logged in", %{conn: conn} do
      assert {:error, redirect} = live(conn, ~p"/users/settings")

      assert {:redirect, %{to: path, flash: flash}} = redirect
      assert path == ~p"/users/log-in"
      assert %{"error" => "You must log in to access this page."} = flash
    end

    test "redirects if user is not in sudo mode", %{conn: conn} do
      {:ok, conn} =
        conn
        |> log_in_user(user_fixture(),
          token_authenticated_at: DateTime.add(DateTime.utc_now(:second), -11, :minute)
        )
        |> live(~p"/users/settings")
        |> follow_redirect(conn, ~p"/users/log-in")

      assert conn.resp_body =~ "You must re-authenticate to access this page."
    end
  end

  describe "update email form" do
    setup %{conn: conn} do
      user = user_fixture()
      %{conn: log_in_user(conn, user), user: user}
    end

    test "updates the user email", %{conn: conn, user: user} do
      new_email = unique_user_email()

      {:ok, lv, _html} = live(conn, ~p"/users/settings")

      result =
        lv
        |> form("#email_form", %{
          "user" => %{"email" => new_email}
        })
        |> render_submit()

      assert result =~ "A link to confirm your email"
      assert Accounts.get_user_by_email(user.email)
    end

    test "renders errors with invalid data (phx-change)", %{conn: conn} do
      {:ok, lv, _html} = live(conn, ~p"/users/settings")

      result =
        lv
        |> element("#email_form")
        |> render_change(%{
          "action" => "update_email",
          "user" => %{"email" => "with spaces"}
        })

      assert result =~ "Change Email"
      assert result =~ "must have the @ sign and no spaces"
    end

    test "renders errors with invalid data (phx-submit)", %{conn: conn, user: user} do
      {:ok, lv, _html} = live(conn, ~p"/users/settings")

      result =
        lv
        |> form("#email_form", %{
          "user" => %{"email" => user.email}
        })
        |> render_submit()

      assert result =~ "Change Email"
      assert result =~ "did not change"
    end
  end

  describe "update locale form" do
    setup %{conn: conn} do
      user = user_fixture()
      %{conn: log_in_user(conn, user), user: user}
    end

    test "updates the user's preferred locale", %{conn: conn, user: user} do
      {:ok, lv, _html} = live(conn, ~p"/users/settings")

      result =
        lv
        |> form("#locale_form", %{"user" => %{"preferred_locale" => "en-GB"}})
        |> render_submit()

      assert result =~ "Locale updated successfully."
      assert Accounts.get_user!(user.id).preferred_locale == "en-GB"
    end

    test "renders locale validation errors", %{conn: conn} do
      {:ok, lv, _html} = live(conn, ~p"/users/settings")

      result =
        lv
        |> element("#locale_form")
        |> render_change(%{"user" => %{"preferred_locale" => "fr-FR"}})

      assert result =~ "is invalid"
    end
  end

  describe "linked identities" do
    setup %{conn: conn} do
      user = user_fixture()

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

      %{conn: log_in_user(conn, user), user: user}
    end

    test "renders available providers when none are linked", %{conn: conn} do
      {:ok, lv, _html} = live(conn, ~p"/users/settings")

      html = render(lv)
      assert html =~ "No external identities are linked yet."
      assert html =~ "Available providers"
      assert html =~ "Keycloak"
      assert html =~ "Link provider"
    end

    test "renders linked identities", %{conn: conn, user: user} do
      external_identity_fixture(Scope.for_user(user), %{provider: "grimoire"})

      {:ok, lv, _html} = live(conn, ~p"/users/settings")

      html = render(lv)
      assert html =~ "Grimoire"
      assert html =~ "Unlink"
    end

    test "formats linked identity timestamps with the user's locale", %{conn: conn} do
      user = user_fixture(%{preferred_locale: "en-GB"})
      external_identity_fixture(Scope.for_user(user), %{provider: "grimoire"})

      {:ok, lv, _html} =
        conn
        |> log_in_user(user)
        |> live(~p"/users/settings")

      html = render(lv)
      assert html =~ "24 Mar 2026 21:22 UTC"
    end
  end

  describe "confirm email" do
    setup %{conn: conn} do
      user = user_fixture()
      email = unique_user_email()

      token =
        extract_user_token(fn url ->
          Accounts.deliver_user_update_email_instructions(%{user | email: email}, user.email, url)
        end)

      %{conn: log_in_user(conn, user), token: token, email: email, user: user}
    end

    test "updates the user email once", %{conn: conn, user: user, token: token, email: email} do
      {:error, redirect} = live(conn, ~p"/users/settings/confirm-email/#{token}")

      assert {:live_redirect, %{to: path, flash: flash}} = redirect
      assert path == ~p"/users/settings"
      assert %{"info" => message} = flash
      assert message == "Email changed successfully."
      refute Accounts.get_user_by_email(user.email)
      assert Accounts.get_user_by_email(email)

      # use confirm token again
      {:error, redirect} = live(conn, ~p"/users/settings/confirm-email/#{token}")
      assert {:live_redirect, %{to: path, flash: flash}} = redirect
      assert path == ~p"/users/settings"
      assert %{"error" => message} = flash
      assert message == "Email change link is invalid or it has expired."
    end

    test "does not update email with invalid token", %{conn: conn, user: user} do
      {:error, redirect} = live(conn, ~p"/users/settings/confirm-email/oops")
      assert {:live_redirect, %{to: path, flash: flash}} = redirect
      assert path == ~p"/users/settings"
      assert %{"error" => message} = flash
      assert message == "Email change link is invalid or it has expired."
      assert Accounts.get_user_by_email(user.email)
    end

    test "redirects if user is not logged in", %{token: token} do
      conn = build_conn()
      {:error, redirect} = live(conn, ~p"/users/settings/confirm-email/#{token}")
      assert {:redirect, %{to: path, flash: flash}} = redirect
      assert path == ~p"/users/log-in"
      assert %{"error" => message} = flash
      assert message == "You must log in to access this page."
    end
  end
end
