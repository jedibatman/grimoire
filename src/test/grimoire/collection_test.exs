defmodule Grimoire.CollectionTest do
  use Grimoire.DataCase

  import Ecto.Query

  alias Decimal, as: D
  alias Grimoire.Analytics.{Snapshot, SnapshotPosition}
  alias Grimoire.Collection

  describe "cards" do
    alias Grimoire.Collection.{Card, CardSummary}

    import Grimoire.AccountsFixtures, only: [user_scope_fixture: 0]
    import Grimoire.CatalogFixtures
    import Grimoire.CollectionFixtures

    @invalid_attrs %{name: nil, game: nil, quantity: nil, condition: nil}

    test "list_cards/1 returns all scoped cards" do
      scope = user_scope_fixture()
      other_scope = user_scope_fixture()
      card = card_fixture(scope)
      other_card = card_fixture(other_scope)
      assert [%CardSummary{id: id}] = Collection.list_cards(scope)
      assert id == card.id
      assert [%CardSummary{id: other_id}] = Collection.list_cards(other_scope)
      assert other_id == other_card.id
    end

    test "list_cards/1 orders grouped summaries by name and print identity" do
      scope = user_scope_fixture()

      ancestral_vision_print =
        catalog_print_fixture(%{
          name: "Ancestral Vision",
          set_code: "10E",
          collector_number: "12"
        })

      other_print =
        catalog_print_fixture(%{
          name: "Wrath of God",
          set_code: "M11",
          collector_number: "39"
        })

      mtg_card_fixture(scope, %{
        catalog_print: ancestral_vision_print,
        finish: "nonfoil",
        condition: "near_mint",
        notes: "Alpha"
      })

      mtg_card_fixture(scope, %{
        catalog_print: ancestral_vision_print,
        finish: "nonfoil",
        condition: "near_mint",
        notes: "Zulu"
      })

      mtg_card_fixture(scope, %{
        catalog_print: other_print,
        finish: "foil",
        condition: "mint",
        notes: "Later"
      })

      Repo.update_all(
        from(card in Card,
          where:
            card.user_id == ^scope.user.id and
              card.catalog_print_id == ^ancestral_vision_print.id and
              card.notes == "Alpha"
        ),
        set: [inserted_at: ~U[2026-01-01 00:00:00Z], updated_at: ~U[2026-01-01 00:00:00Z]]
      )

      Repo.update_all(
        from(card in Card,
          where:
            card.user_id == ^scope.user.id and
              card.catalog_print_id == ^ancestral_vision_print.id and
              card.notes == "Zulu"
        ),
        set: [inserted_at: ~U[2026-02-01 00:00:00Z], updated_at: ~U[2026-02-01 00:00:00Z]]
      )

      Repo.update_all(
        from(card in Card,
          where:
            card.user_id == ^scope.user.id and
              card.catalog_print_id == ^other_print.id
        ),
        set: [inserted_at: ~U[2026-03-01 00:00:00Z], updated_at: ~U[2026-03-01 00:00:00Z]]
      )

      assert Enum.map(Collection.list_cards(scope), &group_identity/1) == [
               {"Ancestral Vision", "10E", "12", :nonfoil, :near_mint, "Alpha"},
               {"Ancestral Vision", "10E", "12", :nonfoil, :near_mint, "Zulu"},
               {"Wrath of God", "M11", "39", :foil, :mint, "Later"}
             ]
    end

    test "list_cards/2 sorts grouped summaries by highest estimated value first" do
      scope = user_scope_fixture()

      low_value_print =
        catalog_print_fixture(%{
          name: "Arcane Signet",
          set_code: "CMM",
          collector_number: "388",
          prices: %{
            "usd" => "1.00",
            "usd_foil" => "2.00",
            "usd_etched" => nil,
            "eur" => nil,
            "eur_foil" => nil,
            "tix" => nil
          }
        })

      high_value_print =
        catalog_print_fixture(%{
          name: "Cyclonic Rift",
          set_code: "RTR",
          collector_number: "35",
          prices: %{
            "usd" => "8.00",
            "usd_foil" => "12.00",
            "usd_etched" => nil,
            "eur" => nil,
            "eur_foil" => nil,
            "tix" => nil
          }
        })

      mtg_card_fixture(scope, %{
        catalog_print: low_value_print,
        quantity: 1,
        finish: "nonfoil",
        condition: "near_mint",
        notes: "low"
      })

      mtg_card_fixture(scope, %{
        catalog_print: high_value_print,
        quantity: 3,
        finish: "nonfoil",
        condition: "near_mint",
        notes: "high"
      })

      assert Enum.map(Collection.list_cards(scope, sort: :value_desc), & &1.name) == [
               "Cyclonic Rift",
               "Arcane Signet"
             ]
    end

    test "get_card!/2 returns the card with given id" do
      scope = user_scope_fixture()
      card = card_fixture(scope)
      other_scope = user_scope_fixture()
      assert %CardSummary{id: id, copy_count: 42} = Collection.get_card!(scope, card.id)
      assert id == card.id
      assert_raise Ecto.NoResultsError, fn -> Collection.get_card!(other_scope, card.id) end
    end

    test "create_card/2 with catalog-backed MTG data derives the print identity" do
      catalog_print =
        catalog_print_fixture(%{
          name: "Lightning Bolt",
          set_code: "M11",
          set_name: "Magic 2011",
          collector_number: "146"
        })

      valid_attrs = %{
        catalog_print_id: catalog_print.id,
        game: "pokemon",
        name: "ignored name",
        set_code: "ignored",
        collector_number: "ignored",
        quantity: 42,
        finish: "nonfoil",
        condition: "near_mint",
        notes: "some notes"
      }

      scope = user_scope_fixture()

      assert {:ok, %CardSummary{} = card} = Collection.create_card(scope, valid_attrs)
      assert card.catalog_print_id == catalog_print.id
      assert card.name == "Lightning Bolt"
      assert card.game == :mtg
      assert card.set_code == "M11"
      assert card.collector_number == "146"
      assert card.copy_count == 42
      assert card.quantity == 42
      assert card.finish == :nonfoil
      assert card.condition == :near_mint
      assert card.notes == "some notes"
      assert card.user_id == scope.user.id
      assert card.valuation_status == :priced
    end

    test "create_card/2 with missing MTG catalog reference returns an error changeset" do
      scope = user_scope_fixture()

      assert {:error, %Ecto.Changeset{} = changeset} =
               Collection.create_card(scope, %{
                 game: "mtg",
                 name: "Lightning Bolt",
                 quantity: 1,
                 finish: "nonfoil",
                 condition: "near_mint"
               })

      assert "must reference a catalog print for Magic entries" in errors_on(changeset).catalog_print_id
    end

    test "create_card/2 with manual non-MTG data creates a card" do
      scope = user_scope_fixture()

      assert {:ok, %CardSummary{} = card} =
               Collection.create_card(scope, %{
                 name: "Pikachu",
                 game: "pokemon",
                 set_code: "SVP",
                 collector_number: "27",
                 quantity: 3,
                 finish: "foil",
                 condition: "light_played",
                 notes: "binder"
               })

      assert is_nil(card.catalog_print_id)
      assert card.game == :pokemon
      assert card.name == "Pikachu"
      assert card.set_code == "SVP"
      assert card.collector_number == "27"
      assert card.copy_count == 3
      assert card.finish == :foil
    end

    test "create_card/2 with invalid data returns error changeset" do
      scope = user_scope_fixture()
      assert {:error, %Ecto.Changeset{}} = Collection.create_card(scope, @invalid_attrs)
    end

    test "update_card/3 with valid data updates the card" do
      scope = user_scope_fixture()
      card = card_fixture(scope)

      update_attrs = %{
        name: "some updated name",
        game: "pokemon",
        set_code: "base1",
        collector_number: "7",
        quantity: 43,
        finish: "foil",
        condition: "light_played",
        notes: "some updated notes"
      }

      assert {:ok, %CardSummary{} = card} = Collection.update_card(scope, card, update_attrs)
      assert card.name == "some updated name"
      assert card.game == :pokemon
      assert card.set_code == "BASE1"
      assert card.collector_number == "7"
      assert card.copy_count == 43
      assert card.quantity == 43
      assert card.finish == :foil
      assert card.condition == :light_played
      assert card.notes == "some updated notes"
    end

    test "update_card/3 with invalid scope raises" do
      scope = user_scope_fixture()
      other_scope = user_scope_fixture()
      card = card_fixture(scope)

      assert_raise MatchError, fn ->
        Collection.update_card(other_scope, card, %{})
      end
    end

    test "update_card/3 with invalid data returns error changeset" do
      scope = user_scope_fixture()
      card = card_fixture(scope)
      assert {:error, %Ecto.Changeset{}} = Collection.update_card(scope, card, @invalid_attrs)
      assert card == Collection.get_card!(scope, card.id)
    end

    test "update_card/3 rejects edits to an unlinked MTG card until it is catalog-backed" do
      scope = user_scope_fixture()

      card =
        card_fixture(scope, %{
          game: "pokemon",
          name: "Legacy card",
          quantity: 1
        })
        |> then(fn card ->
          Repo.get!(Card, card.id)
          |> Ecto.Changeset.change(
            game: :mtg,
            name: "Legacy card",
            set_code: "LEA",
            collector_number: "1"
          )
          |> Repo.update!()
        end)

      assert {:error, %Ecto.Changeset{} = changeset} =
               Collection.update_card(scope, card, %{
                 quantity: 9,
                 finish: "nonfoil",
                 condition: "mint"
               })

      assert "must reference a catalog print for Magic entries" in errors_on(changeset).catalog_print_id
    end

    test "collection_stats/1 totals priced and unpriced groups" do
      scope = user_scope_fixture()

      priced_print =
        catalog_print_fixture(%{
          name: "Counterspell",
          set_code: "ICE",
          collector_number: "64",
          prices: %{
            "usd" => "2.50",
            "usd_foil" => "4.00",
            "usd_etched" => nil,
            "eur" => nil,
            "eur_foil" => nil,
            "tix" => nil
          }
        })

      missing_finish_print =
        catalog_print_fixture(%{
          name: "Mystic Remora",
          set_code: "VIS",
          collector_number: "87"
        })

      missing_price_print =
        catalog_print_fixture(%{
          name: "Swords to Plowshares",
          set_code: "2ED",
          collector_number: "41",
          prices: %{
            "usd" => nil,
            "usd_foil" => nil,
            "usd_etched" => nil,
            "eur" => nil,
            "eur_foil" => nil,
            "tix" => nil
          },
          finishes: ["nonfoil"],
          foil: false,
          nonfoil: true
        })

      mtg_card_fixture(scope, %{
        catalog_print: priced_print,
        quantity: 2,
        finish: "nonfoil",
        condition: "near_mint",
        notes: "priced"
      })

      mtg_card_fixture(scope, %{
        catalog_print: missing_finish_print,
        quantity: 3,
        finish: "nonfoil",
        condition: "near_mint",
        notes: "needs finish"
      })

      mtg_card_fixture(scope, %{
        catalog_print: missing_price_print,
        quantity: 1,
        finish: "nonfoil",
        condition: "near_mint",
        notes: "missing price"
      })

      from(card in Card,
        where:
          card.user_id == ^scope.user.id and
            card.catalog_print_id == ^missing_finish_print.id
      )
      |> Repo.update_all(set: [finish: :unknown])

      stats = Collection.collection_stats(scope)

      assert D.eq?(stats.total_value_usd, D.new("5.00"))
      assert stats.total_copies == 6
      assert stats.unique_cards == 3
      assert stats.priced_groups == 1
      assert stats.missing_finish_groups == 1
      assert stats.missing_price_groups == 1
    end

    test "collection writes refresh the current-day analytics snapshot without duplicate rows" do
      scope = user_scope_fixture()

      print =
        catalog_print_fixture(%{
          name: "Path to Exile",
          set_code: "MMA",
          collector_number: "22",
          prices: %{
            "usd" => "4.00",
            "usd_foil" => "8.00",
            "usd_etched" => nil,
            "eur" => nil,
            "eur_foil" => nil,
            "tix" => nil
          }
        })

      today = Date.utc_today()

      assert {:ok, %CardSummary{} = card} =
               Collection.create_card(scope, %{
                 catalog_print_id: print.id,
                 quantity: 1,
                 finish: "nonfoil",
                 condition: "near_mint",
                 notes: "tracked"
               })

      snapshot = Repo.get_by!(Snapshot, user_id: scope.user.id, snapshot_date: today)
      assert snapshot.capture_source == :collection_create
      assert snapshot.total_copies == 1
      assert snapshot.unique_cards == 1
      assert D.eq?(snapshot.total_value_usd, D.new("4.00"))
      assert snapshot_count(scope) == 1

      assert [%SnapshotPosition{copy_count: 1, valuation_status: :priced}] =
               positions_for(snapshot)

      assert {:ok, %CardSummary{} = updated} = Collection.update_card(scope, card, %{quantity: 3})

      snapshot = Repo.get_by!(Snapshot, user_id: scope.user.id, snapshot_date: today)
      assert snapshot.capture_source == :collection_update
      assert snapshot.total_copies == 3
      assert snapshot.unique_cards == 1
      assert D.eq?(snapshot.total_value_usd, D.new("12.00"))
      assert snapshot_count(scope) == 1

      assert [%SnapshotPosition{copy_count: 3, valuation_status: :priced}] =
               positions_for(snapshot)

      assert {:ok, %CardSummary{}} = Collection.delete_card(scope, updated)

      snapshot = Repo.get_by!(Snapshot, user_id: scope.user.id, snapshot_date: today)
      assert snapshot.capture_source == :collection_delete
      assert snapshot.total_copies == 0
      assert snapshot.unique_cards == 0
      assert snapshot.priced_groups == 0
      assert D.eq?(snapshot.total_value_usd, D.new("0"))
      assert snapshot_count(scope) == 1
      assert positions_for(snapshot) == []
    end

    test "delete_card/2 deletes the card" do
      scope = user_scope_fixture()
      card = card_fixture(scope)
      assert {:ok, %CardSummary{}} = Collection.delete_card(scope, card)
      assert_raise Ecto.NoResultsError, fn -> Collection.get_card!(scope, card.id) end
    end

    test "delete_card/2 with invalid scope raises" do
      scope = user_scope_fixture()
      other_scope = user_scope_fixture()
      card = card_fixture(scope)
      assert_raise MatchError, fn -> Collection.delete_card(other_scope, card) end
    end

    test "change_card/2 returns a card changeset" do
      scope = user_scope_fixture()
      card = card_fixture(scope)
      assert %Ecto.Changeset{} = Collection.change_card(scope, card)
    end
  end

  defp snapshot_count(scope) do
    Repo.aggregate(
      from(snapshot in Snapshot, where: snapshot.user_id == ^scope.user.id),
      :count,
      :id
    )
  end

  defp positions_for(%Snapshot{} = snapshot) do
    SnapshotPosition
    |> where([position], position.snapshot_id == ^snapshot.id)
    |> order_by([position], asc: position.position_key)
    |> Repo.all()
  end

  defp group_identity(summary) do
    {
      summary.name,
      summary.set_code,
      summary.collector_number,
      summary.finish,
      summary.condition,
      summary.notes
    }
  end
end
