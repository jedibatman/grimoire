defmodule Grimoire.AnalyticsTest do
  use Grimoire.DataCase

  import Ecto.Query
  import Grimoire.AccountsFixtures
  import Grimoire.CatalogFixtures, except: [pricing_refresh_fixture: 1]

  alias Decimal, as: D
  alias Grimoire.Analytics
  alias Grimoire.Analytics.{Snapshot, SnapshotPosition}
  alias Grimoire.Catalog
  alias Grimoire.Catalog.PricingRefresh
  alias Grimoire.Collection

  describe "capture_current_day/2" do
    test "persists one snapshot per day, refreshes same-day rows, and emits telemetry" do
      scope = user_scope_fixture()
      snapshot_date = ~D[2026-03-29]

      print =
        priced_print_fixture(%{
          name: "Swords to Plowshares",
          set_code: "2XM",
          collector_number: "34",
          prices: %{
            "usd" => "3.00",
            "usd_foil" => "6.00",
            "usd_etched" => nil,
            "eur" => nil,
            "eur_foil" => nil,
            "tix" => nil
          }
        })

      assert {:ok, card} = Collection.create_card(scope, priced_card_attrs(print, quantity: 1))
      clear_snapshots(scope)

      handler_id = attach_snapshot_telemetry(self(), snapshot_date, "system")
      on_exit(fn -> :telemetry.detach(handler_id) end)

      assert {:ok, %{outcome: :captured, snapshot: snapshot}} =
               Analytics.capture_current_day(scope, snapshot_date: snapshot_date, source: :system)

      summary = Collection.get_card!(scope, card.id)
      assert {:ok, _updated} = Collection.update_card(scope, summary, %{quantity: 3})
      delete_snapshot_on_date(scope, Date.utc_today())

      assert {:ok, %{outcome: :deduped, snapshot: refreshed}} =
               Analytics.capture_current_day(scope, snapshot_date: snapshot_date, source: :system)

      assert snapshot.id == refreshed.id
      assert snapshot_count(scope) == 1

      refreshed = snapshot_on_date(scope, snapshot_date)
      assert refreshed.capture_source == :system
      assert refreshed.total_copies == 3
      assert refreshed.unique_cards == 1
      assert D.eq?(refreshed.total_value_usd, D.new("9.00"))

      assert [%SnapshotPosition{copy_count: 3, valuation_status: :priced}] =
               positions_for(refreshed)

      assert_receive {[:grimoire, :analytics, :snapshot], %{count: 1}, %{result: "captured"}}
      assert_receive {[:grimoire, :analytics, :snapshot], %{count: 1}, %{result: "deduped"}}
    end

    test "matches latest positions by stable keys instead of grouped summary ids" do
      scope = user_scope_fixture()
      day_one = ~D[2026-03-29]
      day_two = ~D[2026-03-30]

      print =
        priced_print_fixture(%{
          name: "Lightning Bolt",
          set_code: "M11",
          collector_number: "146",
          prices: %{
            "usd" => "10.00",
            "usd_foil" => "15.00",
            "usd_etched" => nil,
            "eur" => nil,
            "eur_foil" => nil,
            "tix" => nil
          }
        })

      assert {:ok, first_summary} =
               Collection.create_card(
                 scope,
                 priced_card_attrs(print, quantity: 1, notes: "stable")
               )

      clear_snapshots(scope)

      assert {:ok, %{outcome: :captured}} =
               Analytics.capture_current_day(scope, snapshot_date: day_one, source: :system)

      first_representative_id = first_summary.id

      assert {:ok, _deleted} = Collection.delete_card(scope, first_summary)
      delete_snapshot_on_date(scope, Date.utc_today())

      assert {:ok, replacement_summary} =
               Collection.create_card(
                 scope,
                 priced_card_attrs(print, quantity: 3, notes: "stable")
               )

      delete_snapshot_on_date(scope, Date.utc_today())

      refute replacement_summary.id == first_representative_id

      assert {:ok, %{outcome: :captured}} =
               Analytics.capture_current_day(scope, snapshot_date: day_two, source: :system)

      [day_one_position] = positions_for(snapshot_on_date(scope, day_one))
      [day_two_position] = positions_for(snapshot_on_date(scope, day_two))

      assert day_one_position.position_key == day_two_position.position_key

      assert [comparison] = Analytics.compare_latest_positions(scope, sort: :desc, limit: 5)
      assert comparison.previous_snapshot_date == day_one
      assert D.eq?(comparison.previous_value_usd, D.new("10.00"))
      assert D.eq?(comparison.current_value_usd, D.new("30.00"))
      assert D.eq?(comparison.delta_value_usd, D.new("20.00"))
    end

    test "keeps zero-value history while excluding unpriced positions from rankings" do
      scope = user_scope_fixture()
      day_one = ~D[2026-03-29]
      day_two = ~D[2026-03-30]

      print =
        priced_print_fixture(%{
          name: "Counterspell",
          set_code: "ICE",
          collector_number: "64",
          prices: %{
            "usd" => "5.00",
            "usd_foil" => "8.00",
            "usd_etched" => nil,
            "eur" => nil,
            "eur_foil" => nil,
            "tix" => nil
          }
        })

      assert {:ok, _priced_card} =
               Collection.create_card(
                 scope,
                 priced_card_attrs(print, quantity: 2, notes: "priced")
               )

      assert {:ok, _manual_card} =
               Collection.create_card(
                 scope,
                 manual_card_attrs(%{name: "Pikachu", quantity: 1, notes: "binder"})
               )

      clear_snapshots(scope)

      assert {:ok, %{outcome: :captured}} =
               Analytics.capture_current_day(scope, snapshot_date: day_one, source: :system)

      day_one_snapshot = snapshot_on_date(scope, day_one)
      day_one_positions = positions_for(day_one_snapshot)

      assert day_one_snapshot.total_copies == 3
      assert day_one_snapshot.unique_cards == 2
      assert day_one_snapshot.missing_price_groups == 1
      assert D.eq?(day_one_snapshot.total_value_usd, D.new("10.00"))
      assert Enum.count(day_one_positions) == 2
      assert Enum.any?(day_one_positions, &(&1.valuation_status == :priced))
      assert Enum.any?(day_one_positions, &(&1.valuation_status == :missing_price))

      assert [%{name: "Counterspell", share_of_total: share}] =
               Analytics.concentration_breakdown(scope, limit: 5)

      assert D.eq?(share, D.new("1"))

      priced_summary = Enum.find(Collection.list_cards(scope), &(&1.notes == "priced"))

      assert {:ok, _deleted} = Collection.delete_card(scope, priced_summary)
      delete_snapshot_on_date(scope, Date.utc_today())

      assert {:ok, %{outcome: :captured}} =
               Analytics.capture_current_day(scope, snapshot_date: day_two, source: :system)

      day_two_snapshot = snapshot_on_date(scope, day_two)

      assert day_two_snapshot.total_copies == 1
      assert day_two_snapshot.unique_cards == 1
      assert day_two_snapshot.missing_price_groups == 1
      assert D.eq?(day_two_snapshot.total_value_usd, D.new("0"))

      assert Enum.map(Analytics.list_recent_history(scope, limit: 5), & &1.snapshot_date) == [
               day_one,
               day_two
             ]

      assert Analytics.compare_latest_positions(scope, limit: 5) == []
      assert Analytics.concentration_breakdown(scope, limit: 5) == []
    end

    test "treats the first snapshot as movement from zero without crashing" do
      scope = user_scope_fixture()
      snapshot_date = ~D[2026-03-29]

      print =
        priced_print_fixture(%{
          name: "Arcane Signet",
          set_code: "CMM",
          collector_number: "388",
          prices: %{
            "usd" => "4.00",
            "usd_foil" => "7.00",
            "usd_etched" => nil,
            "eur" => nil,
            "eur_foil" => nil,
            "tix" => nil
          }
        })

      assert {:ok, _card} = Collection.create_card(scope, priced_card_attrs(print, quantity: 2))
      clear_snapshots(scope)

      assert {:ok, %{outcome: :captured}} =
               Analytics.capture_current_day(scope, snapshot_date: snapshot_date, source: :system)

      assert [comparison] = Analytics.compare_latest_positions(scope, limit: 5)
      assert is_nil(comparison.previous_snapshot_date)
      assert is_nil(comparison.previous_value_usd)
      assert D.eq?(comparison.current_value_usd, D.new("8.00"))
      assert D.eq?(comparison.delta_value_usd, D.new("8.00"))
    end

    test "operator_usage_summary returns bounded snapshot visibility from persisted rows" do
      now = ~U[2026-04-02 18:00:00Z]
      outside_window_at = DateTime.add(now, -10 * 24 * 60 * 60, :second)
      within_window_at = DateTime.add(now, -3 * 60 * 60, :second)
      latest_at = DateTime.add(now, -15 * 60, :second)

      scope = user_scope_fixture()
      other_scope = user_scope_fixture()

      print =
        priced_print_fixture(%{
          name: "Brainstorm",
          set_code: "STA",
          collector_number: "13",
          prices: %{
            "usd" => "2.50",
            "usd_foil" => "4.00",
            "usd_etched" => nil,
            "eur" => nil,
            "eur_foil" => nil,
            "tix" => nil
          }
        })

      assert {:ok, _priced_card} =
               Collection.create_card(
                 scope,
                 priced_card_attrs(print, quantity: 2, notes: "usage")
               )

      assert {:ok, _manual_card} =
               Collection.create_card(
                 other_scope,
                 manual_card_attrs(%{name: "Bulbasaur", quantity: 1, notes: "usage"})
               )

      clear_snapshots(scope)
      clear_snapshots(other_scope)

      assert {:ok, %{snapshot: outside_window_snapshot}} =
               Analytics.capture_current_day(scope,
                 snapshot_date: ~D[2026-03-20],
                 source: :system
               )

      assert {:ok, %{snapshot: within_window_snapshot}} =
               Analytics.capture_current_day(scope,
                 snapshot_date: ~D[2026-04-01],
                 source: :analytics_page
               )

      assert {:ok, %{snapshot: latest_snapshot}} =
               Analytics.capture_current_day(other_scope,
                 snapshot_date: ~D[2026-04-02],
                 source: :collection_update
               )

      set_snapshot_updated_at(outside_window_snapshot, outside_window_at)
      set_snapshot_updated_at(within_window_snapshot, within_window_at)
      set_snapshot_updated_at(latest_snapshot, latest_at)

      summary = Analytics.operator_usage_summary(now: now, window_days: 7, recent_limit: 2)

      assert summary.window_days == 7
      assert summary.total_count == 2
      assert summary.active_user_count == 2
      assert summary.last_seen_at == latest_at

      assert Enum.map(summary.recent_activity, & &1.id) == [
               latest_snapshot.id,
               within_window_snapshot.id
             ]

      assert [latest_activity, within_window_activity] = summary.recent_activity

      assert latest_activity.source == :analytics_snapshot
      assert latest_activity.capture_source == :collection_update
      assert latest_activity.snapshot_date == ~D[2026-04-02]
      assert latest_activity.unique_cards == 1
      assert latest_activity.priced_groups == 0
      assert latest_activity.missing_price_groups == 1
      assert latest_activity.occurred_at == latest_at

      assert within_window_activity.source == :analytics_snapshot
      assert within_window_activity.capture_source == :analytics_page
      assert within_window_activity.snapshot_date == ~D[2026-04-01]
      assert within_window_activity.unique_cards == 1
      assert within_window_activity.priced_groups == 1
      assert D.eq?(within_window_activity.total_value_usd, D.new("5.00"))
      assert within_window_activity.occurred_at == within_window_at
    end
  end

  describe "pricing freshness" do
    test "uses the latest successful refresh and fails closed when only failed refreshes exist" do
      now = ~U[2026-04-02 12:00:00Z]

      pricing_refresh_fixture(%{
        status: "failed",
        started_at: DateTime.add(now, -1 * 60 * 60, :second),
        finished_at: DateTime.add(now, -1 * 60 * 60, :second)
      })

      assert %{status: :missing, last_refreshed_at: nil, stale_at: nil} =
               Catalog.mtg_pricing_freshness(now: now)

      completed_refresh =
        pricing_refresh_fixture(%{
          status: "completed",
          started_at: DateTime.add(now, -2 * 60 * 60, :second),
          finished_at: DateTime.add(now, -2 * 60 * 60, :second)
        })

      pricing_refresh_fixture(%{
        status: "failed",
        started_at: DateTime.add(now, -30 * 60, :second),
        finished_at: DateTime.add(now, -30 * 60, :second)
      })

      assert %{status: :fresh, last_refreshed_at: last_refreshed_at, refresh_id: refresh_id} =
               Catalog.mtg_pricing_freshness(now: now)

      assert last_refreshed_at == completed_refresh.finished_at
      assert refresh_id == completed_refresh.id
    end

    test "classifies completed refresh rows at the daily stale boundary without waiting" do
      now = ~U[2026-04-02 12:00:00Z]

      refresh =
        pricing_refresh_fixture(%{
          status: "completed",
          started_at: DateTime.add(now, -24 * 60 * 60, :second),
          finished_at: DateTime.add(now, -24 * 60 * 60, :second)
        })

      stale_after_seconds = 24 * 60 * 60

      assert %{status: :fresh, stale_at: ^now, stale_after_seconds: ^stale_after_seconds} =
               Catalog.pricing_refresh_freshness(refresh, now: now)

      assert %{status: :stale} =
               Catalog.pricing_refresh_freshness(refresh,
                 now: DateTime.add(now, 1, :second)
               )
    end
  end

  defp attach_snapshot_telemetry(test_pid, snapshot_date, source) do
    handler_id = "analytics-snapshot-test-#{System.unique_integer([:positive])}"

    :telemetry.attach(
      handler_id,
      [:grimoire, :analytics, :snapshot],
      fn event, measurements, metadata, config ->
        if metadata.source == config.source and metadata.snapshot_date == config.snapshot_date do
          send(config.test_pid, {event, measurements, metadata})
        end
      end,
      %{test_pid: test_pid, snapshot_date: Date.to_iso8601(snapshot_date), source: source}
    )

    handler_id
  end

  defp priced_print_fixture(attrs) do
    catalog_print_fixture(attrs)
  end

  defp priced_card_attrs(print, attrs) do
    Enum.into(attrs, %{
      catalog_print_id: print.id,
      quantity: 1,
      finish: "nonfoil",
      condition: "near_mint",
      notes: "analytics"
    })
  end

  defp manual_card_attrs(attrs) do
    Enum.into(attrs, %{
      game: "pokemon",
      name: "Manual Card",
      set_code: "SVP",
      collector_number: "27",
      quantity: 1,
      finish: "foil",
      condition: "near_mint",
      notes: "manual"
    })
  end

  defp pricing_refresh_fixture(attrs) do
    attrs =
      Enum.into(attrs, %{
        game: "mtg",
        provider: "scryfall",
        dataset_type: "default_cards",
        status: "completed",
        started_at: ~U[2026-04-01 00:00:00Z],
        finished_at: ~U[2026-04-01 00:00:00Z]
      })

    %PricingRefresh{}
    |> PricingRefresh.changeset(attrs)
    |> Repo.insert!()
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

  defp snapshot_on_date(scope, snapshot_date) do
    Repo.get_by!(Snapshot, user_id: scope.user.id, snapshot_date: snapshot_date)
  end

  defp snapshot_count(scope) do
    Repo.aggregate(
      from(snapshot in Snapshot, where: snapshot.user_id == ^scope.user.id),
      :count,
      :id
    )
  end

  defp set_snapshot_updated_at(%Snapshot{} = snapshot, updated_at) do
    from(snapshot_row in Snapshot, where: snapshot_row.id == ^snapshot.id)
    |> Repo.update_all(set: [updated_at: updated_at])
  end

  defp positions_for(%Snapshot{} = snapshot) do
    SnapshotPosition
    |> where([position], position.snapshot_id == ^snapshot.id)
    |> order_by([position], asc: position.name, asc: position.position_key)
    |> Repo.all()
  end
end
