defmodule Grimoire.DecksTest do
  use Grimoire.DataCase

  import Grimoire.AccountsFixtures, only: [user_scope_fixture: 0]
  import Grimoire.CatalogFixtures
  import Grimoire.CollectionFixtures
  import Grimoire.DeckFixtures

  alias Decimal, as: D
  alias Grimoire.Decks
  alias Grimoire.Decks.Entry
  alias Grimoire.Repo

  describe "deck entries" do
    test "add_or_update_entry/3 inserts the first Oracle-card row for a deck" do
      scope = user_scope_fixture()
      deck = deck_fixture(scope)
      oracle_card = catalog_oracle_card_fixture(%{name: "Lightning Bolt"})

      assert {:ok, %Entry{} = entry} =
               Decks.add_or_update_entry(scope, deck, %{
                 oracle_card_id: oracle_card.id,
                 section: "mainboard",
                 quantity: 2
               })

      assert entry.deck_id == deck.id
      assert entry.oracle_card_id == oracle_card.id
      assert entry.section == :mainboard
      assert entry.quantity == 2

      assert {:ok, loaded_deck} = Decks.fetch_deck_with_entries(scope, deck.id)

      assert [loaded_entry] = loaded_deck.entries
      assert loaded_entry.id == entry.id
      assert loaded_entry.oracle_card.id == oracle_card.id
      assert loaded_entry.oracle_card.name == "Lightning Bolt"
      assert loaded_entry.section == :mainboard
      assert loaded_entry.quantity == 2
    end

    test "add_or_update_entry/3 normalizes duplicate adds into quantity updates" do
      scope = user_scope_fixture()
      deck = deck_fixture(scope)
      oracle_card = catalog_oracle_card_fixture(%{name: "Arcane Signet"})

      assert {:ok, %Entry{} = entry} =
               Decks.add_or_update_entry(scope, deck, %{
                 oracle_card_id: oracle_card.id,
                 section: "mainboard",
                 quantity: 1
               })

      assert {:ok, %Entry{} = updated_entry} =
               Decks.add_or_update_entry(scope, deck, %{
                 oracle_card_id: oracle_card.id,
                 section: "mainboard",
                 quantity: 3
               })

      assert updated_entry.id == entry.id
      assert updated_entry.quantity == 3

      assert Repo.aggregate(
               Ecto.assoc(deck, :entries)
               |> where(
                 [entry],
                 entry.section == ^:mainboard and entry.oracle_card_id == ^oracle_card.id
               ),
               :count,
               :id
             ) == 1
    end

    test "add_or_update_entry/3 allows the same Oracle card in multiple sections" do
      scope = user_scope_fixture()
      deck = deck_fixture(scope)
      oracle_card = catalog_oracle_card_fixture(%{name: "Swords to Plowshares"})

      assert {:ok, _entry} =
               Decks.add_or_update_entry(scope, deck, %{
                 oracle_card_id: oracle_card.id,
                 section: "mainboard",
                 quantity: 1
               })

      assert {:ok, _entry} =
               Decks.add_or_update_entry(scope, deck, %{
                 oracle_card_id: oracle_card.id,
                 section: "sideboard",
                 quantity: 2
               })

      assert {:ok, loaded_deck} = Decks.fetch_deck_with_entries(scope, deck.id)

      assert Enum.sort(Enum.map(loaded_deck.entries, &{&1.section, &1.quantity})) == [
               {:mainboard, 1},
               {:sideboard, 2}
             ]
    end

    test "add_or_update_entry/3 rejects invalid sections, non-positive quantities, and forged oracle ids" do
      scope = user_scope_fixture()
      deck = deck_fixture(scope)
      oracle_card = catalog_oracle_card_fixture(%{name: "Counterspell"})

      assert {:error, invalid_section_changeset} =
               Decks.add_or_update_entry(scope, deck, %{
                 oracle_card_id: oracle_card.id,
                 section: "command_zone",
                 quantity: 1
               })

      assert "is invalid" in errors_on(invalid_section_changeset).section

      assert {:error, zero_quantity_changeset} =
               Decks.add_or_update_entry(scope, deck, %{
                 oracle_card_id: oracle_card.id,
                 section: "mainboard",
                 quantity: 0
               })

      assert "must be greater than 0" in errors_on(zero_quantity_changeset).quantity

      assert {:error, missing_oracle_changeset} =
               Decks.add_or_update_entry(scope, deck, %{
                 oracle_card_id: Ecto.UUID.generate(),
                 section: "mainboard",
                 quantity: 1
               })

      assert "does not exist" in errors_on(missing_oracle_changeset).oracle_card_id
    end

    test "update_entry_quantity/4 updates rows and removes them when quantity reaches zero" do
      scope = user_scope_fixture()
      deck = deck_fixture(scope)

      entry =
        deck_entry_fixture(scope,
          deck: deck,
          name: "Prismatic Ending",
          section: "mainboard",
          quantity: 2
        )

      assert {:ok, %Entry{} = updated_entry} =
               Decks.update_entry_quantity(scope, deck, entry.id, "5")

      assert updated_entry.quantity == 5

      assert {:error, negative_changeset} =
               Decks.update_entry_quantity(scope, deck, entry.id, "-1")

      assert "must be greater than 0" in errors_on(negative_changeset).quantity

      assert {:ok, %Entry{id: removed_id}} =
               Decks.update_entry_quantity(scope, deck, entry.id, "0")

      assert removed_id == entry.id

      assert {:ok, loaded_deck} = Decks.fetch_deck_with_entries(scope, deck.id)
      assert loaded_deck.entries == []
    end

    test "entry helpers stay scoped to the owning user" do
      scope = user_scope_fixture()
      other_scope = user_scope_fixture()
      oracle_card = catalog_oracle_card_fixture(%{name: "Farewell"})
      other_deck = deck_fixture(other_scope, name: "Private Control")

      existing_entry =
        deck_entry_fixture(other_scope,
          deck: other_deck,
          oracle_card: oracle_card,
          section: "mainboard",
          quantity: 2
        )

      assert {:error, :not_found} =
               Decks.add_or_update_entry(scope, other_deck, %{
                 oracle_card_id: oracle_card.id,
                 section: "mainboard",
                 quantity: 4
               })

      assert {:error, :not_found} =
               Decks.update_entry_quantity(scope, other_deck, existing_entry.id, "7")

      assert {:error, :not_found} =
               Decks.remove_entry(scope, other_deck, existing_entry.id)

      assert {:ok, loaded_deck} = Decks.fetch_deck_with_entries(other_scope, other_deck.id)
      assert [%Entry{id: id, quantity: 2}] = loaded_deck.entries
      assert id == existing_entry.id
    end
  end

  describe "deck reports" do
    test "fetch_deck_report/2 matches mixed owned prints by Oracle card and allocates coverage once" do
      scope = user_scope_fixture()
      deck = deck_fixture(scope, format: "modern")

      oracle_card =
        catalog_oracle_card_fixture(%{
          name: "Lightning Bolt",
          payload: %{
            "name" => "Lightning Bolt",
            "cmc" => 1,
            "type_line" => "Instant",
            "oracle_text" => "Lightning Bolt deals 3 damage to any target.",
            "color_identity" => ["R"],
            "legalities" => %{"modern" => "legal"}
          }
        })

      display_print =
        catalog_print_fixture(%{
          oracle_card: oracle_card,
          name: "Lightning Bolt",
          set_code: "M11",
          set_name: "Magic 2011",
          collector_number: "146",
          prices: %{
            "usd" => "2.50",
            "usd_foil" => "4.50",
            "usd_etched" => nil,
            "eur" => nil,
            "eur_foil" => nil,
            "tix" => nil
          }
        })

      alternate_print =
        catalog_print_fixture(%{
          oracle_card: oracle_card,
          update_oracle: false,
          name: "Lightning Bolt",
          set_code: "SLD",
          set_name: "Secret Lair",
          collector_number: "7",
          prices: %{
            "usd" => "9.99",
            "usd_foil" => "12.99",
            "usd_etched" => nil,
            "eur" => nil,
            "eur_foil" => nil,
            "tix" => nil
          }
        })

      oracle_card
      |> Ecto.Changeset.change(featured_print_id: display_print.id)
      |> Repo.update!()

      mtg_card_fixture(scope, %{catalog_print: display_print, quantity: 2, notes: "display print"})

      mtg_card_fixture(scope, %{
        catalog_print: alternate_print,
        quantity: 3,
        notes: "alternate print"
      })

      deck_entry_fixture(scope,
        deck: deck,
        oracle_card: oracle_card,
        section: "mainboard",
        quantity: 4
      )

      deck_entry_fixture(scope,
        deck: deck,
        oracle_card: oracle_card,
        section: "sideboard",
        quantity: 2
      )

      assert {:ok, report} = Decks.fetch_deck_report(scope, deck.id)

      assert report.total_required_quantity == 6
      assert report.total_owned_quantity == 5
      assert report.total_missing_quantity == 1
      assert D.eq?(report.current_value_usd, D.new("12.50"))
      assert D.eq?(report.missing_value_usd, D.new("2.50"))

      mainboard_report = Enum.find(report.entries, &(&1.entry.section == :mainboard))
      sideboard_report = Enum.find(report.entries, &(&1.entry.section == :sideboard))

      assert mainboard_report.owned_quantity == 4
      assert mainboard_report.missing_quantity == 0
      assert D.eq?(mainboard_report.unit_price_usd, D.new("2.50"))

      assert sideboard_report.owned_quantity == 1
      assert sideboard_report.missing_quantity == 1
      assert D.eq?(sideboard_report.unit_price_usd, D.new("2.50"))

      assert Enum.find(report.curve_buckets, &(&1.label == "1")).quantity == 6
      assert Enum.find(report.color_totals, &(&1.symbol == "R")).quantity == 6
      assert Enum.find(report.legality.statuses, &(&1.status == "legal")).quantity == 6
    end

    test "fetch_deck_report/2 keeps missing prices, nil mana values, and sparse legalities explicit" do
      scope = user_scope_fixture()
      deck = deck_fixture(scope, format: "modern")

      mystery_oracle =
        catalog_oracle_card_fixture(%{
          name: "Mystery Threat",
          payload: %{
            "name" => "Mystery Threat",
            "type_line" => "Creature — Illusion",
            "oracle_text" => "This should stay renderable.",
            "cmc" => nil,
            "color_identity" => ["G", "U"],
            "legalities" => %{"commander" => "legal"}
          }
        })

      catalog_print_fixture(%{
        oracle_card: mystery_oracle,
        name: "Mystery Threat",
        set_code: "TST",
        set_name: "Test Set",
        collector_number: "11",
        prices: %{
          "usd" => nil,
          "usd_foil" => "5.00",
          "usd_etched" => nil,
          "eur" => nil,
          "eur_foil" => nil,
          "tix" => nil
        }
      })

      expensive_oracle =
        catalog_oracle_card_fixture(%{
          name: "Expensive Finisher",
          payload: %{
            "name" => "Expensive Finisher",
            "type_line" => "Creature — Dragon",
            "oracle_text" => "Flying",
            "cmc" => 7,
            "color_identity" => [],
            "legalities" => %{"modern" => "banned"}
          }
        })

      catalog_print_fixture(%{
        oracle_card: expensive_oracle,
        name: "Expensive Finisher",
        set_code: "BIG",
        set_name: "Big Mana",
        collector_number: "90",
        prices: %{
          "usd" => "1.00",
          "usd_foil" => nil,
          "usd_etched" => nil,
          "eur" => nil,
          "eur_foil" => nil,
          "tix" => nil
        }
      })

      deck_entry_fixture(scope,
        deck: deck,
        oracle_card: mystery_oracle,
        section: "mainboard",
        quantity: 2
      )

      deck_entry_fixture(scope,
        deck: deck,
        oracle_card: expensive_oracle,
        section: "maybeboard",
        quantity: 1
      )

      assert {:ok, report} = Decks.fetch_deck_report(scope, deck.id)

      mystery_report = Enum.find(report.entries, &(&1.entry.oracle_card_id == mystery_oracle.id))

      expensive_report =
        Enum.find(report.entries, &(&1.entry.oracle_card_id == expensive_oracle.id))

      assert mystery_report.owned_quantity == 0
      assert mystery_report.missing_quantity == 2
      assert is_nil(mystery_report.unit_price_usd)
      assert mystery_report.mana_value == nil
      assert mystery_report.format_legality_status == "unavailable"

      assert expensive_report.curve_bucket == "6+"
      assert expensive_report.format_legality_status == "banned"
      assert D.eq?(expensive_report.missing_value_usd, D.new("1.00"))

      assert report.total_owned_quantity == 0
      assert report.total_missing_quantity == 3
      assert report.price_anchor_unavailable_entry_count == 1
      assert report.owned_quantity_without_price == 0
      assert report.missing_quantity_without_price == 2
      assert D.eq?(report.current_value_usd, D.new("0"))
      assert D.eq?(report.missing_value_usd, D.new("1.00"))
      assert report.curve_unavailable_quantity == 2
      assert Enum.find(report.curve_buckets, &(&1.label == "6+")).quantity == 1
      assert Enum.find(report.color_totals, &(&1.symbol == "G")).quantity == 2
      assert Enum.find(report.color_totals, &(&1.symbol == "U")).quantity == 2
      assert Enum.find(report.color_totals, &(&1.symbol == "C")).quantity == 1
      assert Enum.find(report.legality.statuses, &(&1.status == "banned")).quantity == 1
      assert Enum.find(report.legality.statuses, &(&1.status == "unavailable")).quantity == 2
    end
  end
end
