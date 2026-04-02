defmodule GrimoireWeb.AdminLiveTest do
  use GrimoireWeb.ConnCase, async: false
  use Oban.Testing, repo: Grimoire.Repo

  import Grimoire.AccountsFixtures
  import Grimoire.CatalogFixtures
  import Phoenix.LiveViewTest

  alias Grimoire.Operations

  test "admin users see the Admin navigation entry and can open the operator console", %{
    conn: conn
  } do
    admin_user = user_fixture(%{is_admin: true})
    conn = log_in_user(conn, admin_user)

    {:ok, _cards_live, cards_html} = live(conn, ~p"/cards")

    assert cards_html =~ ~p"/admin"
    assert cards_html =~ "Admin"

    {:ok, _admin_live, admin_html} = live(conn, ~p"/admin")

    assert admin_html =~ "Operator console"
    assert admin_html =~ "Price freshness"
    assert admin_html =~ "Catalog refresh jobs"
    assert admin_html =~ "Capabilities and tiers"
    assert admin_html =~ "Operator visibility"
    assert admin_html =~ "No persisted catalog refresh jobs have been recorded yet."
  end

  test "non-admin users do not see the Admin nav entry and are redirected away from /admin", %{
    conn: conn
  } do
    user = user_fixture()
    conn = log_in_user(conn, user)

    {:ok, _cards_live, cards_html} = live(conn, ~p"/cards")

    refute cards_html =~ ~p"/admin"

    assert {:error, redirect} = live(conn, ~p"/admin")

    case redirect do
      {:redirect, %{to: path, flash: flash}} ->
        assert path == ~p"/cards"
        assert flash["error"] =~ "internal admin"

      {:live_redirect, %{to: path, flash: flash}} ->
        assert path == ~p"/cards"
        assert flash["error"] =~ "internal admin"
    end
  end

  test "anonymous users are redirected to login when they try to open /admin", %{conn: conn} do
    assert {:error, redirect} = live(conn, ~p"/admin")

    case redirect do
      {:redirect, %{to: path, flash: flash}} ->
        assert path == ~p"/users/log-in"
        assert flash["error"] == "You must log in to access this page."

      {:live_redirect, %{to: path, flash: flash}} ->
        assert path == ~p"/users/log-in"
        assert flash["error"] == "You must log in to access this page."
    end
  end

  test "admins can inspect a real persisted catalog refresh job", %{conn: conn} do
    admin_user = user_fixture(%{is_admin: true})
    conn = log_in_user(conn, admin_user)

    assert {:ok, job} =
             Operations.enqueue_mtg_catalog_refresh(:snapshot,
               from_file: default_cards_fixture_path(),
               sets_from_file: sets_fixture_path(),
               force: true
             )

    assert %{success: 1} = Oban.drain_queue(queue: :catalog_refresh)

    {:ok, _index_live, index_html} = live(conn, ~p"/admin")
    assert index_html =~ "Snapshot refresh"
    assert index_html =~ "Completed"
    assert index_html =~ ~p"/admin/jobs/#{job.id}"

    {:ok, _show_live, show_html} = live(conn, ~p"/admin/jobs/#{job.id}")

    assert show_html =~ "Snapshot refresh"
    assert show_html =~ "admin-job-show-#{job.id}"
    assert show_html =~ "Queue, state, attempts, timestamps"
    assert show_html =~ "catalog_refresh"
    assert show_html =~ "Completed"
    assert show_html =~ "Linked catalog import"
    assert show_html =~ "Oracle cards"
    assert show_html =~ "Prints"
    assert show_html =~ "Sets"
  end

  test "missing job ids fail closed with redirect and flash", %{conn: conn} do
    admin_user = user_fixture(%{is_admin: true})
    conn = log_in_user(conn, admin_user)

    assert {:error, redirect} = live(conn, ~p"/admin/jobs/999999")

    case redirect do
      {:redirect, %{to: path, flash: flash}} ->
        assert path == ~p"/admin"
        assert flash["error"] == "Refresh job not found."

      {:live_redirect, %{to: path, flash: flash}} ->
        assert path == ~p"/admin"
        assert flash["error"] == "Refresh job not found."
    end
  end
end
