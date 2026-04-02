defmodule GrimoireWeb.AnalyticsLiveTest.FailingAnalytics do
  def list_recent_history(_scope, _opts \\ []), do: []
  def compare_latest_positions(_scope, _opts \\ []), do: []
  def concentration_breakdown(_scope, _opts \\ []), do: []
  def capture_current_day(_scope, _opts \\ []), do: {:error, :forced_failure}
end

defmodule GrimoireWeb.AnalyticsLiveTest do
  use GrimoireWeb.ConnCase, async: false

  import Ecto.Query
  import ExUnit.CaptureLog
  import Grimoire.AccountsFixtures
  import Grimoire.CatalogFixtures
  import Grimoire.CollectionFixtures
  import Phoenix.LiveViewTest

  alias Decimal, as: D
  alias Grimoire.Analytics
  alias Grimoire.Analytics.Snapshot
  alias Grimoire.Collection
  alias Grimoire.Repo

  test "entitled users can open analytics and backfill today's snapshot on demand", %{conn: conn} do
    user = analytics_user_fixture()
    scope = user_scope_fixture(user)
    %{mover: mover, loser: loser} = seeded_history_fixture(scope)

    pricing_refresh_fixture(%{
      started_at: DateTime.add(DateTime.utc_now(), -1 * 60 * 60, :second),
      finished_at: DateTime.add(DateTime.utc_now(), -1 * 60 * 60, :second)
    })

    conn = log_in_user(conn, user)

    {:ok, _cards_live, cards_html} = live(conn, ~p"/cards")

    assert cards_html =~ "Premium analytics"
    assert cards_html =~ "Open analytics"
    assert cards_html =~ ~p"/analytics"
    assert cards_html =~ "Decks"
    assert cards_html =~ ~p"/decks"
    refute cards_html =~ "Locked for this account"

    log =
      capture_log(fn ->
        {:ok, _analytics_live, html} = live(conn, ~p"/analytics")

        assert html =~ "Premium analytics"
        assert html =~ "Recent daily value"
        assert html =~ "Top movers"
        assert html =~ "Top losers"
        assert html =~ "Concentration"
        assert html =~ "MTG prices refreshed"
        assert html =~ mover.name
        assert html =~ loser.name
        assert html =~ "+$20.00"
        assert html =~ "-$5.00"
      end)

    assert log =~ "analytics page snapshot status=missing"

    snapshot = Repo.get_by!(Snapshot, user_id: user.id, snapshot_date: Date.utc_today())

    assert snapshot.capture_source == :analytics_page
    assert D.eq?(snapshot.total_value_usd, D.new("35.00"))
  end

  test "free users do not see analytics navigation and are redirected from direct access", %{
    conn: conn
  } do
    user = user_fixture()
    conn = log_in_user(conn, user)

    {:ok, _cards_live, cards_html} = live(conn, ~p"/cards")

    assert cards_html =~ "Premium analytics"
    assert cards_html =~ "Locked for this account"
    assert cards_html =~ "Ask an operator to grant access"
    assert cards_html =~ "Decks"
    assert cards_html =~ ~p"/decks"
    refute cards_html =~ ~p"/analytics"
    refute cards_html =~ "Open analytics"

    log =
      capture_log(fn ->
        assert {:error, redirect} = live(conn, ~p"/analytics")
        assert {:redirect, %{to: path, flash: flash}} = redirect
        assert path == ~p"/cards"
        assert flash["error"] =~ "Premium analytics are not enabled"
      end)

    assert log =~ "product capability denied"
    assert log =~ "capability=analytics"
  end

  test "entitled users with empty priced history get stable empty-state analytics", %{conn: conn} do
    user = analytics_user_fixture()
    scope = user_scope_fixture(user)
    conn = log_in_user(conn, user)

    card_fixture(scope, %{name: "Binder Notes", quantity: 1})
    clear_snapshots(scope)

    log =
      capture_log(fn ->
        {:ok, _analytics_live, html} = live(conn, ~p"/analytics")

        assert html =~ "Premium analytics"
        assert html =~ "$0.00"
        assert html =~ "No priced groups were captured in that snapshot."
        assert html =~ "No successful pricing refresh has completed yet."
        assert html =~ "Need at least two daily snapshots before movers and losers can stabilize."

        assert html =~
                 "Add priced positions to see concentration share instead of an empty state."

        refute html =~ "+$"
        refute html =~ "-$"
      end)

    assert log =~ "analytics page snapshot status=missing"

    snapshot = Repo.get_by!(Snapshot, user_id: user.id, snapshot_date: Date.utc_today())

    assert snapshot.capture_source == :analytics_page
    assert D.eq?(snapshot.total_value_usd, D.new("0"))
    assert snapshot.missing_price_groups == 1
  end

  test "entitled users see stale pricing copy when the last successful refresh is outside the daily window",
       %{conn: conn} do
    user = analytics_user_fixture()
    scope = user_scope_fixture(user)
    seeded_history_fixture(scope)

    pricing_refresh_fixture(%{
      started_at: DateTime.add(DateTime.utc_now(), -25 * 60 * 60, :second),
      finished_at: DateTime.add(DateTime.utc_now(), -25 * 60 * 60, :second)
    })

    conn = log_in_user(conn, user)

    {:ok, _analytics_live, html} = live(conn, ~p"/analytics")

    assert html =~ "MTG prices last refreshed"
    assert html =~ "may be stale"
  end

  test "analytics load failures redirect back to the collection with a flash", %{conn: conn} do
    user = analytics_user_fixture()
    conn = log_in_user(conn, user)

    previous_config = Application.get_env(:grimoire, GrimoireWeb.AnalyticsLive.Index, [])

    Application.put_env(
      :grimoire,
      GrimoireWeb.AnalyticsLive.Index,
      analytics_module: GrimoireWeb.AnalyticsLiveTest.FailingAnalytics
    )

    on_exit(fn ->
      Application.put_env(:grimoire, GrimoireWeb.AnalyticsLive.Index, previous_config)
    end)

    log =
      capture_log(fn ->
        assert {:error, redirect} = live(conn, ~p"/analytics")
        assert {:redirect, %{to: path, flash: flash}} = redirect
        assert path == ~p"/cards"
        assert flash["error"] =~ "could not be loaded"
      end)

    assert log =~ "analytics page load failed"
  end

  defp seeded_history_fixture(scope) do
    yesterday = Date.add(Date.utc_today(), -1)

    mover_print =
      catalog_print_fixture(%{
        name: "Cyclonic Rift",
        set_code: "RTR",
        collector_number: "35",
        prices: %{
          "usd" => "10.00",
          "usd_foil" => "14.00",
          "usd_etched" => nil,
          "eur" => nil,
          "eur_foil" => nil,
          "tix" => nil
        }
      })

    loser_print =
      catalog_print_fixture(%{
        name: "Arcane Signet",
        set_code: "CMM",
        collector_number: "388",
        prices: %{
          "usd" => "5.00",
          "usd_foil" => "7.00",
          "usd_etched" => nil,
          "eur" => nil,
          "eur_foil" => nil,
          "tix" => nil
        }
      })

    mover = mtg_card_fixture(scope, %{catalog_print: mover_print, quantity: 1, notes: "mover"})
    loser = mtg_card_fixture(scope, %{catalog_print: loser_print, quantity: 2, notes: "loser"})

    clear_snapshots(scope)

    assert {:ok, %{outcome: :captured}} =
             Analytics.capture_current_day(scope, snapshot_date: yesterday, source: :system)

    assert {:ok, mover} = Collection.update_card(scope, mover, %{quantity: 3})
    assert {:ok, loser} = Collection.update_card(scope, loser, %{quantity: 1})

    delete_snapshot_on_date(scope, Date.utc_today())

    %{mover: mover, loser: loser}
  end

  defp clear_snapshots(scope) do
    from(snapshot in Snapshot, where: snapshot.user_id == ^scope.user.id)
    |> Repo.delete_all()
  end

  defp delete_snapshot_on_date(scope, snapshot_date) do
    from(snapshot in Snapshot,
      where: snapshot.user_id == ^scope.user.id and snapshot.snapshot_date == ^snapshot_date
    )
    |> Repo.delete_all()
  end
end
