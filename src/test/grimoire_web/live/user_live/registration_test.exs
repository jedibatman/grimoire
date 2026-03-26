defmodule GrimoireWeb.UserLive.RegistrationTest do
  use GrimoireWeb.ConnCase, async: true

  import Phoenix.LiveViewTest
  import Grimoire.AccountsFixtures

  describe "legacy registration page" do
    test "redirects anonymous users to the unified login page", %{conn: conn} do
      {:ok, _lv, html} =
        live(conn, ~p"/users/register")
        |> follow_redirect(conn, ~p"/users/log-in")

      assert html =~ "Sign in or create your account"
    end

    test "redirects authenticated users to the unified login page", %{conn: conn} do
      conn = log_in_user(conn, user_fixture())

      {:ok, _lv, html} =
        conn
        |> live(~p"/users/register")
        |> follow_redirect(conn, ~p"/users/log-in")

      assert html =~ "Reauthenticate"
    end
  end
end
