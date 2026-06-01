defmodule Grimoire.DecksTest do
  use Grimoire.DataCase

  import Grimoire.AccountsFixtures, only: [user_scope_fixture: 0]
  import Grimoire.CatalogFixtures
  import Grimoire.CollectionFixtures
  import Grimoire.DeckFixtures

  alias Decimal, as: D
  alias Grimoire.Catalog
  alias Grimoire.Decks
  alias Grimoire.Decks.{Commander, CommanderValidationReport, Entry}
  alias Grimoire.Mtg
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

  describe "deck commanders" do
    test "add_commander/3 stores commander cards outside deck entries" do
      scope = user_scope_fixture()
      deck = deck_fixture(scope)

      commander =
        catalog_oracle_card_fixture(%{
          name: "Niv-Mizzet, Parun",
          payload: %{
            "name" => "Niv-Mizzet, Parun",
            "type_line" => "Legendary Creature — Dragon Wizard",
            "color_identity" => ["U", "R"]
          }
        })

      deck_entry_fixture(scope,
        deck: deck,
        oracle_card: commander,
        section: "mainboard",
        quantity: 1
      )

      assert {:ok, %Commander{} = deck_commander} =
               Decks.add_commander(scope, deck, %{oracle_card_id: commander.id})

      assert deck_commander.deck_id == deck.id
      assert deck_commander.oracle_card_id == commander.id
      assert deck_commander.position == 0
      assert deck_commander.role == "commander"
      assert is_binary(deck_commander.commander_designation_id)

      assert {:ok, loaded_deck} = Decks.fetch_deck_with_entries(scope, deck.id)
      assert loaded_deck.entries == []
      assert [loaded_commander] = loaded_deck.commanders
      assert loaded_commander.oracle_card.name == "Niv-Mizzet, Parun"

      assert {:error, duplicate_entry_changeset} =
               Decks.add_or_update_entry(scope, loaded_deck, %{
                 oracle_card_id: commander.id,
                 section: "mainboard",
                 quantity: 1
               })

      assert "is already selected as a commander" in errors_on(duplicate_entry_changeset).oracle_card_id
    end

    test "commander helpers stay scoped to the owning user" do
      scope = user_scope_fixture()
      other_scope = user_scope_fixture()
      other_deck = deck_fixture(other_scope, name: "Private Commander")
      oracle_card = catalog_oracle_card_fixture(%{name: "Atraxa, Praetors' Voice"})

      assert {:ok, commander} =
               Decks.add_commander(other_scope, other_deck, %{oracle_card_id: oracle_card.id})

      assert {:error, :not_found} =
               Decks.add_commander(scope, other_deck, %{oracle_card_id: oracle_card.id})

      assert {:error, :not_found} = Decks.remove_commander(scope, other_deck, commander.id)
      assert {:ok, _removed} = Decks.remove_commander(other_scope, other_deck, commander.id)
    end

    test "validate_commander_deck/2 accepts a basic-land-heavy commander shell" do
      scope = user_scope_fixture()
      deck = deck_fixture(scope)

      commander =
        catalog_oracle_card_fixture(%{
          name: "Niv-Mizzet, Parun",
          payload: %{
            "name" => "Niv-Mizzet, Parun",
            "type_line" => "Legendary Creature — Dragon Wizard",
            "color_identity" => ["U", "R"],
            "legalities" => %{"commander" => "legal"}
          }
        })

      island =
        catalog_oracle_card_fixture(%{
          name: "Island",
          payload: %{
            "name" => "Island",
            "type_line" => "Basic Land — Island",
            "color_identity" => [],
            "legalities" => %{"commander" => "legal"}
          }
        })

      mountain =
        catalog_oracle_card_fixture(%{
          name: "Mountain",
          payload: %{
            "name" => "Mountain",
            "type_line" => "Basic Land — Mountain",
            "color_identity" => [],
            "legalities" => %{"commander" => "legal"}
          }
        })

      assert {:ok, _commander} = Decks.add_commander(scope, deck, %{oracle_card_id: commander.id})

      deck_entry_fixture(scope,
        deck: deck,
        oracle_card: island,
        section: "mainboard",
        quantity: 50
      )

      deck_entry_fixture(scope,
        deck: deck,
        oracle_card: mountain,
        section: "mainboard",
        quantity: 49
      )

      assert {:ok, %CommanderValidationReport{} = report} =
               Decks.validate_commander_deck(scope, deck.id)

      assert report.status == :valid
      assert report.errors == []
      assert report.facts.total_playable_quantity == 100
      assert report.facts.commander_count == 1
      assert report.facts.mainboard_quantity == 99
      assert report.facts.combined_color_identity == ["U", "R"]
      assert Enum.any?(report.warnings, &(&1.code == :banlist_snapshot_missing))
    end

    test "validate_commander_deck/2 uses authored capabilities for readiness warnings" do
      scope = user_scope_fixture()
      deck = deck_fixture(scope)

      catalog_import =
        catalog_import_fixture(set_count: 1, selection: Catalog.full_catalog_selection())

      commander =
        catalog_oracle_card_fixture(%{
          catalog_import: catalog_import,
          name: "Kefnet the Mindful",
          payload: %{
            "name" => "Kefnet the Mindful",
            "type_line" => "Legendary Creature — God",
            "color_identity" => ["U"],
            "legalities" => %{"commander" => "legal"}
          }
        })

      island =
        catalog_oracle_card_fixture(%{
          catalog_import: catalog_import,
          name: "Island",
          payload: %{
            "name" => "Island",
            "type_line" => "Basic Land — Island",
            "color_identity" => [],
            "legalities" => %{"commander" => "legal"}
          }
        })

      sol_ring =
        catalog_oracle_card_fixture(%{
          catalog_import: catalog_import,
          name: "Sol Ring",
          payload: %{
            "name" => "Sol Ring",
            "type_line" => "Artifact",
            "color_identity" => [],
            "legalities" => %{"commander" => "legal"}
          }
        })

      counterspell =
        catalog_oracle_card_fixture(%{
          catalog_import: catalog_import,
          name: "Counterspell",
          payload: %{
            "name" => "Counterspell",
            "type_line" => "Instant",
            "color_identity" => ["U"],
            "legalities" => %{"commander" => "legal"}
          }
        })

      assert {:ok, _commander} = Decks.add_commander(scope, deck, %{oracle_card_id: commander.id})
      deck_entry_fixture(scope, deck: deck, oracle_card: island, quantity: 97)
      deck_entry_fixture(scope, deck: deck, oracle_card: sol_ring, quantity: 1)
      deck_entry_fixture(scope, deck: deck, oracle_card: counterspell, quantity: 1)

      assert {:ok, report} = Decks.validate_commander_deck(scope, deck.id)

      unsupported_warnings =
        Enum.filter(report.warnings, &(&1.code == :unsupported_card_capabilities))

      refute Enum.any?(unsupported_warnings, &(&1.oracle_card_id == sol_ring.id))
      assert Enum.any?(unsupported_warnings, &(&1.oracle_card_id == counterspell.id))
      assert Enum.any?(unsupported_warnings, &(&1.oracle_card_id == commander.id))
      assert report.facts.capability_bundle_version == "initial-capabilities-v1"
      assert report.facts.catalog_ready?
      refute Enum.any?(report.warnings, &(&1.code == :catalog_readiness_unverified))
    end

    test "validate_commander_deck/2 requires full-catalog import selection for Commander readiness" do
      scope = user_scope_fixture()
      deck = deck_fixture(scope)
      catalog_import = catalog_import_fixture(set_count: 1)

      commander =
        catalog_oracle_card_fixture(%{
          catalog_import: catalog_import,
          name: "Kefnet the Mindful",
          payload: %{
            "name" => "Kefnet the Mindful",
            "type_line" => "Legendary Creature — God",
            "color_identity" => ["U"],
            "legalities" => %{"commander" => "legal"}
          }
        })

      island =
        catalog_oracle_card_fixture(%{
          catalog_import: catalog_import,
          name: "Island",
          payload: %{
            "name" => "Island",
            "type_line" => "Basic Land — Island",
            "color_identity" => [],
            "legalities" => %{"commander" => "legal"}
          }
        })

      assert {:ok, _commander} = Decks.add_commander(scope, deck, %{oracle_card_id: commander.id})
      deck_entry_fixture(scope, deck: deck, oracle_card: island, quantity: 99)

      assert {:ok, report} = Decks.validate_commander_deck(scope, deck.id)

      refute report.facts.catalog_ready?
      assert Enum.any?(report.warnings, &(&1.code == :catalog_readiness_unverified))
    end

    test "validate_commander_deck/2 surfaces construction errors and banlist matches" do
      scope = user_scope_fixture()
      deck = deck_fixture(scope)

      commander =
        catalog_oracle_card_fixture(%{
          name: "Karn, Silver Golem",
          payload: %{
            "name" => "Karn, Silver Golem",
            "type_line" => "Legendary Artifact Creature — Golem",
            "color_identity" => [],
            "legalities" => %{"commander" => "legal"}
          }
        })

      island =
        catalog_oracle_card_fixture(%{
          name: "Island",
          payload: %{
            "name" => "Island",
            "type_line" => "Basic Land — Island",
            "color_identity" => [],
            "legalities" => %{"commander" => "legal"}
          }
        })

      flash =
        catalog_oracle_card_fixture(%{
          name: "Flash",
          payload: %{
            "name" => "Flash",
            "type_line" => "Instant",
            "color_identity" => ["U"],
            "legalities" => %{"commander" => "legal"}
          }
        })

      assert {:ok, _snapshot} =
               Mtg.ingest_banlist_snapshot(
                 [
                   format: "commander",
                   source_kind: "manual",
                   source_uri: "fixture://commander-banlist",
                   source_version: "synthetic"
                 ],
                 [%{source_name: "Flash", restriction_kind: "banned"}]
               )

      assert {:ok, _commander} = Decks.add_commander(scope, deck, %{oracle_card_id: commander.id})

      deck_entry_fixture(scope,
        deck: deck,
        oracle_card: island,
        section: "mainboard",
        quantity: 98
      )

      deck_entry_fixture(scope,
        deck: deck,
        oracle_card: flash,
        section: "mainboard",
        quantity: 2
      )

      deck_entry_fixture(scope,
        deck: deck,
        oracle_card: flash,
        section: "sideboard",
        quantity: 1
      )

      assert {:ok, %CommanderValidationReport{} = report} =
               Decks.validate_commander_deck(scope, deck.id)

      assert report.status == :invalid

      assert [
               :invalid_deck_size,
               :sideboard_not_allowed,
               :singleton_violation,
               :color_identity_violation,
               :basic_land_color_violation,
               :banlist_violation
             ] -- Enum.map(report.errors, & &1.code) == []
    end

    test "validate_commander_deck/2 rejects unsupported two-commander pairs" do
      scope = user_scope_fixture()
      deck = deck_fixture(scope)

      first_commander =
        catalog_oracle_card_fixture(%{
          name: "Adrix and Nev, Twincasters",
          payload: %{
            "name" => "Adrix and Nev, Twincasters",
            "type_line" => "Legendary Creature — Merfolk Wizard",
            "color_identity" => ["G", "U"],
            "legalities" => %{"commander" => "legal"}
          }
        })

      second_commander =
        catalog_oracle_card_fixture(%{
          name: "Esix, Fractal Bloom",
          payload: %{
            "name" => "Esix, Fractal Bloom",
            "type_line" => "Legendary Creature — Fractal",
            "color_identity" => ["G", "U"],
            "legalities" => %{"commander" => "legal"}
          }
        })

      island =
        catalog_oracle_card_fixture(%{
          name: "Island",
          payload: %{
            "name" => "Island",
            "type_line" => "Basic Land — Island",
            "color_identity" => [],
            "legalities" => %{"commander" => "legal"}
          }
        })

      forest =
        catalog_oracle_card_fixture(%{
          name: "Forest",
          payload: %{
            "name" => "Forest",
            "type_line" => "Basic Land — Forest",
            "color_identity" => [],
            "legalities" => %{"commander" => "legal"}
          }
        })

      assert {:ok, _commander} =
               Decks.add_commander(scope, deck, %{oracle_card_id: first_commander.id})

      assert {:ok, _commander} =
               Decks.add_commander(scope, deck, %{oracle_card_id: second_commander.id})

      deck_entry_fixture(scope, deck: deck, oracle_card: island, quantity: 49)
      deck_entry_fixture(scope, deck: deck, oracle_card: forest, quantity: 49)

      assert {:ok, report} = Decks.validate_commander_deck(scope, deck.id)
      assert report.status == :invalid
      assert :commander_pair_not_supported in Enum.map(report.errors, & &1.code)
    end

    test "validate_commander_deck/2 allows explicitly supported two-commander roles" do
      scope = user_scope_fixture()
      deck = deck_fixture(scope)

      first_commander =
        catalog_oracle_card_fixture(%{
          name: "Tymna the Weaver",
          payload: %{
            "name" => "Tymna the Weaver",
            "type_line" => "Legendary Creature — Human Cleric",
            "oracle_text" => "Partner (You can have two commanders if both have partner.)",
            "color_identity" => ["W", "B"],
            "legalities" => %{"commander" => "legal"}
          }
        })

      second_commander =
        catalog_oracle_card_fixture(%{
          name: "Thrasios, Triton Hero",
          payload: %{
            "name" => "Thrasios, Triton Hero",
            "type_line" => "Legendary Creature — Merfolk Wizard",
            "oracle_text" => "Partner (You can have two commanders if both have partner.)",
            "color_identity" => ["G", "U"],
            "legalities" => %{"commander" => "legal"}
          }
        })

      plains =
        catalog_oracle_card_fixture(%{
          name: "Plains",
          payload: %{
            "name" => "Plains",
            "type_line" => "Basic Land — Plains",
            "color_identity" => [],
            "legalities" => %{"commander" => "legal"}
          }
        })

      island =
        catalog_oracle_card_fixture(%{
          name: "Island",
          payload: %{
            "name" => "Island",
            "type_line" => "Basic Land — Island",
            "color_identity" => [],
            "legalities" => %{"commander" => "legal"}
          }
        })

      assert {:ok, _commander} =
               Decks.add_commander(scope, deck, %{
                 oracle_card_id: first_commander.id,
                 role: "partner"
               })

      assert {:ok, _commander} =
               Decks.add_commander(scope, deck, %{
                 oracle_card_id: second_commander.id,
                 role: "partner"
               })

      deck_entry_fixture(scope, deck: deck, oracle_card: plains, quantity: 49)
      deck_entry_fixture(scope, deck: deck, oracle_card: island, quantity: 49)

      assert {:ok, report} = Decks.validate_commander_deck(scope, deck.id)
      refute :commander_pair_not_supported in Enum.map(report.errors, & &1.code)
    end

    test "validate_commander_deck/2 rejects unsupported cards marked with partner roles" do
      scope = user_scope_fixture()
      deck = deck_fixture(scope)

      first_commander =
        catalog_oracle_card_fixture(%{
          name: "Adrix and Nev, Twincasters",
          payload: %{
            "name" => "Adrix and Nev, Twincasters",
            "type_line" => "Legendary Creature — Merfolk Wizard",
            "oracle_text" => "Ward 2",
            "color_identity" => ["G", "U"],
            "legalities" => %{"commander" => "legal"}
          }
        })

      second_commander =
        catalog_oracle_card_fixture(%{
          name: "Esix, Fractal Bloom",
          payload: %{
            "name" => "Esix, Fractal Bloom",
            "type_line" => "Legendary Creature — Fractal",
            "oracle_text" => "Flying",
            "color_identity" => ["G", "U"],
            "legalities" => %{"commander" => "legal"}
          }
        })

      island =
        catalog_oracle_card_fixture(%{
          name: "Island",
          payload: %{
            "name" => "Island",
            "type_line" => "Basic Land — Island",
            "color_identity" => [],
            "legalities" => %{"commander" => "legal"}
          }
        })

      forest =
        catalog_oracle_card_fixture(%{
          name: "Forest",
          payload: %{
            "name" => "Forest",
            "type_line" => "Basic Land — Forest",
            "color_identity" => [],
            "legalities" => %{"commander" => "legal"}
          }
        })

      assert {:ok, _commander} =
               Decks.add_commander(scope, deck, %{
                 oracle_card_id: first_commander.id,
                 role: "partner"
               })

      assert {:ok, _commander} =
               Decks.add_commander(scope, deck, %{
                 oracle_card_id: second_commander.id,
                 role: "partner"
               })

      deck_entry_fixture(scope, deck: deck, oracle_card: island, quantity: 49)
      deck_entry_fixture(scope, deck: deck, oracle_card: forest, quantity: 49)

      assert {:ok, report} = Decks.validate_commander_deck(scope, deck.id)
      assert :commander_pair_not_supported in Enum.map(report.errors, & &1.code)
    end

    test "validate_commander_deck/2 rejects named partner mechanics until pair compatibility is modeled" do
      scope = user_scope_fixture()
      deck = deck_fixture(scope)

      first_commander =
        catalog_oracle_card_fixture(%{
          name: "Proud Mentor",
          payload: %{
            "name" => "Proud Mentor",
            "type_line" => "Legendary Creature — Human",
            "oracle_text" => "Partner with Specific Student",
            "color_identity" => ["W"],
            "legalities" => %{"commander" => "legal"}
          }
        })

      second_commander =
        catalog_oracle_card_fixture(%{
          name: "Wrong Student",
          payload: %{
            "name" => "Wrong Student",
            "type_line" => "Legendary Creature — Human",
            "oracle_text" => "Partner with Other Mentor",
            "color_identity" => ["W"],
            "legalities" => %{"commander" => "legal"}
          }
        })

      plains =
        catalog_oracle_card_fixture(%{
          name: "Plains",
          payload: %{
            "name" => "Plains",
            "type_line" => "Basic Land — Plains",
            "color_identity" => [],
            "legalities" => %{"commander" => "legal"}
          }
        })

      assert {:ok, _commander} =
               Decks.add_commander(scope, deck, %{
                 oracle_card_id: first_commander.id,
                 role: "partner"
               })

      assert {:ok, _commander} =
               Decks.add_commander(scope, deck, %{
                 oracle_card_id: second_commander.id,
                 role: "partner"
               })

      deck_entry_fixture(scope, deck: deck, oracle_card: plains, quantity: 98)

      assert {:ok, report} = Decks.validate_commander_deck(scope, deck.id)
      assert :commander_pair_not_supported in Enum.map(report.errors, & &1.code)
    end

    test "validate_commander_deck/2 does not treat companion-only banlist entries as normal bans" do
      scope = user_scope_fixture()
      deck = deck_fixture(scope)

      commander =
        catalog_oracle_card_fixture(%{
          name: "Kinnan, Bonder Prodigy",
          payload: %{
            "name" => "Kinnan, Bonder Prodigy",
            "type_line" => "Legendary Creature — Human Druid",
            "color_identity" => ["G", "U"],
            "legalities" => %{"commander" => "legal"}
          }
        })

      lutri =
        catalog_oracle_card_fixture(%{
          name: "Lutri, the Spellchaser",
          payload: %{
            "name" => "Lutri, the Spellchaser",
            "type_line" => "Legendary Creature — Elemental Otter",
            "color_identity" => ["U", "R"],
            "legalities" => %{"commander" => "legal"}
          }
        })

      forest =
        catalog_oracle_card_fixture(%{
          name: "Forest",
          payload: %{
            "name" => "Forest",
            "type_line" => "Basic Land — Forest",
            "color_identity" => [],
            "legalities" => %{"commander" => "legal"}
          }
        })

      assert {:ok, _snapshot} =
               Mtg.ingest_banlist_snapshot(
                 [
                   format: "commander",
                   source_kind: "manual",
                   source_uri: "fixture://companion-banlist",
                   source_version: "synthetic-companion"
                 ],
                 [
                   %{
                     source_name: "Lutri, the Spellchaser",
                     restriction_kind: "companion_only",
                     condition_text: "Banned as companion."
                   }
                 ]
               )

      assert {:ok, _commander} = Decks.add_commander(scope, deck, %{oracle_card_id: commander.id})

      deck_entry_fixture(scope, deck: deck, oracle_card: lutri, quantity: 1)
      deck_entry_fixture(scope, deck: deck, oracle_card: forest, quantity: 98)

      assert {:ok, report} = Decks.validate_commander_deck(scope, deck.id)
      refute :banlist_violation in Enum.map(report.errors, & &1.code)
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

  describe "deck simulations" do
    test "fetch_deck_simulation/2 keeps the deck contract scoped" do
      scope = user_scope_fixture()
      other_scope = user_scope_fixture()
      other_deck = deck_fixture(other_scope, name: "Private Reanimator")

      assert {:error, :not_found} = Decks.fetch_deck_simulation(scope, "not-a-uuid")
      assert {:error, :not_found} = Decks.fetch_deck_simulation(scope, other_deck.id)
    end

    test "fetch_deck_simulation/2 filters to mainboard and computes deterministic heuristics" do
      scope = user_scope_fixture()
      deck = deck_fixture(scope, format: "modern")

      land_oracle =
        catalog_oracle_card_fixture(%{
          name: "Plains",
          payload: %{
            "name" => "Plains",
            "type_line" => "Basic Land — Plains",
            "cmc" => 0,
            "color_identity" => []
          }
        })

      one_drop_oracle =
        catalog_oracle_card_fixture(%{
          name: "Consider",
          payload: %{
            "name" => "Consider",
            "type_line" => "Instant",
            "cmc" => 1,
            "color_identity" => ["U"]
          }
        })

      two_drop_oracle =
        catalog_oracle_card_fixture(%{
          name: "Mana Leak",
          payload: %{
            "name" => "Mana Leak",
            "type_line" => "Instant",
            "cmc" => 2,
            "color_identity" => ["U"]
          }
        })

      finisher_oracle =
        catalog_oracle_card_fixture(%{
          name: "Dream Trawler",
          payload: %{
            "name" => "Dream Trawler",
            "type_line" => "Creature — Sphinx",
            "cmc" => 6,
            "color_identity" => ["W", "U"]
          }
        })

      deck_entry_fixture(scope,
        deck: deck,
        oracle_card: land_oracle,
        section: "mainboard",
        quantity: 24
      )

      deck_entry_fixture(scope,
        deck: deck,
        oracle_card: one_drop_oracle,
        section: "mainboard",
        quantity: 12
      )

      deck_entry_fixture(scope,
        deck: deck,
        oracle_card: two_drop_oracle,
        section: "mainboard",
        quantity: 8
      )

      deck_entry_fixture(scope,
        deck: deck,
        oracle_card: finisher_oracle,
        section: "mainboard",
        quantity: 16
      )

      deck_entry_fixture(scope,
        deck: deck,
        oracle_card: two_drop_oracle,
        section: "sideboard",
        quantity: 3
      )

      deck_entry_fixture(scope,
        deck: deck,
        oracle_card: finisher_oracle,
        section: "maybeboard",
        quantity: 2
      )

      assert {:ok, simulation} = Decks.fetch_deck_simulation(scope, deck.id)

      assert simulation.library_size == 60
      assert simulation.expected_library_size == 60
      assert simulation.library_gap == 0
      assert simulation.opening_hand_sample_size == 7
      assert simulation.land_count == 24
      assert simulation.nonland_count == 36
      assert simulation.type_line_unavailable_quantity == 0
      assert simulation.mana_value_unavailable_quantity == 0
      assert simulation.excluded_section_quantity == 5
      assert simulation.commander_rules_not_modeled == false

      assert simulation.assumptions.included_sections == [:mainboard]

      assert simulation.assumptions.excluded_sections == [
               %{section: :sideboard, quantity: 3},
               %{section: :maybeboard, quantity: 2}
             ]

      assert Enum.map(simulation.library_entries, &{&1.name, &1.quantity}) == [
               {"Consider", 12},
               {"Dream Trawler", 16},
               {"Mana Leak", 8},
               {"Plains", 24}
             ]

      assert warning_codes(simulation) == [:excluded_sections]

      assert D.eq?(opening_hand_row(simulation, 0).probability, D.new("0.021615"))
      assert D.eq?(opening_hand_row(simulation, 3).probability, D.new("0.308704"))
      assert opening_hand_row(simulation, 0).cards_seen == 7

      assert D.eq?(land_drop_row(simulation, 2).probability, D.new("0.909871"))
      assert D.eq?(land_drop_row(simulation, 4).probability, D.new("0.631785"))
      assert land_drop_row(simulation, 4).cards_seen == 10

      assert D.eq?(mana_value_row(simulation, "1").opening_hand_probability, D.new("0.809353"))
      assert mana_value_row(simulation, "1").opening_hand_cards_seen == 7
      assert D.eq?(mana_value_row(simulation, "2").opening_hand_probability, D.new("0.653594"))
      assert D.eq?(mana_value_row(simulation, "6+").turn_four_probability, D.new("0.967089"))
      assert mana_value_row(simulation, "6+").turn_four_cards_seen == 10
    end

    test "fetch_deck_simulation/2 keeps missing catalog data inspectable" do
      scope = user_scope_fixture()
      deck = deck_fixture(scope, format: "modern")

      land_oracle =
        catalog_oracle_card_fixture(%{
          name: "Swamp",
          payload: %{
            "name" => "Swamp",
            "type_line" => "Basic Land — Swamp",
            "cmc" => 0,
            "color_identity" => []
          }
        })

      missing_type_line_oracle =
        catalog_oracle_card_fixture(%{
          name: "Lost Notes",
          payload: %{
            "name" => "Lost Notes",
            "cmc" => 3,
            "color_identity" => ["B"]
          }
        })

      missing_mana_value_oracle =
        catalog_oracle_card_fixture(%{
          name: "Shadow Bargain",
          payload: %{
            "name" => "Shadow Bargain",
            "type_line" => "Sorcery",
            "cmc" => nil,
            "color_identity" => ["B"]
          }
        })

      known_spell_oracle =
        catalog_oracle_card_fixture(%{
          name: "Infernal Grasp",
          payload: %{
            "name" => "Infernal Grasp",
            "type_line" => "Instant",
            "cmc" => 2,
            "color_identity" => ["B"]
          }
        })

      deck_entry_fixture(scope,
        deck: deck,
        oracle_card: land_oracle,
        section: "mainboard",
        quantity: 4
      )

      deck_entry_fixture(scope,
        deck: deck,
        oracle_card: missing_type_line_oracle,
        section: "mainboard",
        quantity: 2
      )

      deck_entry_fixture(scope,
        deck: deck,
        oracle_card: missing_mana_value_oracle,
        section: "mainboard",
        quantity: 3
      )

      deck_entry_fixture(scope,
        deck: deck,
        oracle_card: known_spell_oracle,
        section: "mainboard",
        quantity: 5
      )

      assert {:ok, simulation} = Decks.fetch_deck_simulation(scope, deck.id)

      assert simulation.library_size == 14
      assert simulation.expected_library_size == 60
      assert simulation.library_gap == 46
      assert simulation.land_count == 4
      assert simulation.nonland_count == 8
      assert simulation.type_line_unavailable_quantity == 2
      assert simulation.mana_value_unavailable_quantity == 3
      assert simulation.opening_hand_land_distribution == []
      assert simulation.early_land_drop_odds == []

      assert Enum.map(simulation.mana_value_access, &{&1.mana_value_bucket, &1.quantity}) == [
               {"2", 5}
             ]

      assert D.eq?(mana_value_row(simulation, "2").opening_hand_probability, D.new("0.989510"))
      assert D.eq?(mana_value_row(simulation, "2").turn_four_probability, D.new("1.000000"))

      assert warning_codes(simulation) == [
               :undersized_library,
               :type_line_unavailable,
               :mana_value_unavailable
             ]
    end

    test "fetch_deck_simulation/2 keeps sideboard-only commander decks explicit" do
      scope = user_scope_fixture()
      deck = deck_fixture(scope)

      sideboard_oracle =
        catalog_oracle_card_fixture(%{
          name: "Generous Gift",
          payload: %{
            "name" => "Generous Gift",
            "type_line" => "Instant",
            "cmc" => 3,
            "color_identity" => ["W"]
          }
        })

      maybeboard_oracle =
        catalog_oracle_card_fixture(%{
          name: "Arcane Signet",
          payload: %{
            "name" => "Arcane Signet",
            "type_line" => "Artifact",
            "cmc" => 2,
            "color_identity" => []
          }
        })

      deck_entry_fixture(scope,
        deck: deck,
        oracle_card: sideboard_oracle,
        section: "sideboard",
        quantity: 10
      )

      deck_entry_fixture(scope,
        deck: deck,
        oracle_card: maybeboard_oracle,
        section: "maybeboard",
        quantity: 2
      )

      assert {:ok, simulation} = Decks.fetch_deck_simulation(scope, deck.id)

      assert simulation.library_size == 0
      assert simulation.expected_library_size == 100
      assert simulation.library_gap == 100
      assert simulation.land_count == 0
      assert simulation.nonland_count == 0
      assert simulation.excluded_section_quantity == 12
      assert simulation.commander_rules_not_modeled
      assert simulation.assumptions.included_sections == [:mainboard]

      assert simulation.assumptions.excluded_sections == [
               %{section: :sideboard, quantity: 10},
               %{section: :maybeboard, quantity: 2}
             ]

      assert simulation.opening_hand_land_distribution == []
      assert simulation.early_land_drop_odds == []
      assert simulation.mana_value_access == []

      assert warning_codes(simulation) == [
               :excluded_sections,
               :commander_rules_not_modeled,
               :undersized_library,
               :empty_library
             ]
    end
  end

  defp warning_codes(simulation), do: Enum.map(simulation.warnings, & &1.code)

  defp opening_hand_row(simulation, lands) do
    Enum.find(simulation.opening_hand_land_distribution, &(&1.lands == lands))
  end

  defp land_drop_row(simulation, turn) do
    Enum.find(simulation.early_land_drop_odds, &(&1.turn == turn))
  end

  defp mana_value_row(simulation, mana_value_bucket) do
    Enum.find(simulation.mana_value_access, &(&1.mana_value_bucket == mana_value_bucket))
  end
end
