defmodule GrimoireWeb.DeckLiveTest do
  use GrimoireWeb.ConnCase

  import Phoenix.LiveViewTest
  import Grimoire.AccountsFixtures
  import Grimoire.CatalogFixtures
  import Grimoire.CollectionFixtures
  import Grimoire.DeckFixtures

  alias Grimoire.Catalog
  alias Grimoire.Decks
  alias Grimoire.Repo

  @create_attrs %{
    name: "Jeskai Spells",
    format: "commander",
    notes: "Spellslinger shell waiting for the next pass."
  }
  @update_attrs %{
    name: "Jeskai Tempo",
    format: "modern",
    notes: "Trimmed curve and cleaner interaction package."
  }
  @invalid_attrs %{
    name: "   ",
    format: "unsupported",
    notes: String.duplicate("x", 1_001)
  }

  setup :register_and_log_in_user

  describe "Index" do
    test "renders an empty state for a user with no decks", %{conn: conn} do
      {:ok, _index_live, html} = live(conn, ~p"/decks")

      assert html =~ "Decks"
      assert html =~ "No decks yet"
      assert html =~ "Create your first deck"
    end

    test "lists only the signed-in user's decks", %{conn: conn, scope: scope} do
      my_deck = deck_fixture(scope, name: "Artifact Station")
      other_scope = user_scope_fixture()
      _other_deck = deck_fixture(other_scope, name: "Hidden Combo")

      {:ok, _index_live, html} = live(conn, ~p"/decks")

      assert html =~ my_deck.name
      refute html =~ "Hidden Combo"
    end

    test "creates a new deck and renders the deck editor shell", %{conn: conn} do
      {:ok, index_live, html} = live(conn, ~p"/decks")
      assert html =~ "No decks yet"

      assert {:ok, form_live, _form_html} =
               index_live
               |> element("a", "New deck")
               |> render_click()
               |> follow_redirect(conn, ~p"/decks/new")

      invalid_html =
        render_submit(form_live, "save", %{"deck" => @invalid_attrs})

      assert invalid_html =~ "can&#39;t be blank"
      assert invalid_html =~ "is invalid"
      assert invalid_html =~ "should be at most 1000 character(s)"

      submit_result =
        form_live
        |> form("#deck-form", deck: @create_attrs)
        |> render_submit()

      assert {:error, {:live_redirect, %{to: path}}} = submit_result
      assert path =~ "/decks/"

      assert {:ok, show_live, show_html} = follow_redirect(submit_result, conn, path)

      assert show_html =~ "Deck created successfully"
      assert show_html =~ @create_attrs.name
      assert show_html =~ "Commander"
      assert show_html =~ "No cards added yet"
      assert has_element?(show_live, "#deck-empty-shell")
      assert has_element?(show_live, "#deck-entry-editor")
      assert has_element?(show_live, "#deck-section-mainboard")
      assert has_element?(show_live, "#deck-section-sideboard")
      assert has_element?(show_live, "#deck-section-maybeboard")
    end

    test "deletes a deck from the listing", %{conn: conn, scope: scope} do
      deck = deck_fixture(scope)

      {:ok, index_live, _html} = live(conn, ~p"/decks")
      assert has_element?(index_live, "#decks-#{deck.id}")

      index_live
      |> element("#decks-#{deck.id} button", "Delete")
      |> render_click()

      refute has_element?(index_live, "#decks-#{deck.id}")
      assert render(index_live) =~ "Deck deleted successfully"
      assert {:error, :not_found} = Decks.fetch_deck(scope, deck.id)
    end
  end

  describe "Show" do
    test "renders editable deck sections and supports rename flow", %{conn: conn, scope: scope} do
      deck = deck_fixture(scope)

      {:ok, show_live, html} = live(conn, ~p"/decks/#{deck.id}")

      assert html =~ deck.name
      assert html =~ "No cards added yet"
      assert html =~ "Add cards to unlock deck analytics"
      assert html =~ "Playtest deck lab"
      assert html =~ "Mainboard only"
      assert html =~ "No mulligans"
      assert html =~ "Mana-value proxy only"
      assert html =~ "Rules engine boundary"
      assert html =~ "Commander scenario blocked"
      assert html =~ "Catalog readiness"
      assert html =~ "No mainboard copies are available to playtest"
      assert html =~ scope.user.email
      assert html =~ "0 cards • 0 copies"
      assert has_element?(show_live, "#deck-analytics")
      assert has_element?(show_live, "#deck-analytics-empty")
      assert has_element?(show_live, "#deck-lab")
      assert has_element?(show_live, "#deck-lab-assumptions")
      assert has_element?(show_live, "#rules-engine-readiness")
      assert has_element?(show_live, "#rules-engine-readiness-commander_missing-1")
      assert has_element?(show_live, "#rules-engine-readiness-catalog_readiness_unverified-1")
      assert has_element?(show_live, "#deck-lab-overview")
      assert has_element?(show_live, "#deck-lab-warning-commander_rules_not_modeled")
      assert has_element?(show_live, "#deck-lab-warning-empty_library")
      assert has_element?(show_live, "#deck-lab-empty")
      assert has_element?(show_live, "#deck-entry-editor")
      assert has_element?(show_live, "#deck-section-mainboard")
      assert has_element?(show_live, "#deck-section-sideboard")
      assert has_element?(show_live, "#deck-section-maybeboard")

      assert {:ok, form_live, _form_html} =
               show_live
               |> element("a", "Edit deck")
               |> render_click()
               |> follow_redirect(conn, ~p"/decks/#{deck.id}/edit")

      validate_html =
        form_live
        |> form("#deck-form",
          deck: %{name: "", format: "commander", notes: "still here"}
        )
        |> render_change()

      assert validate_html =~ "can&#39;t be blank"
      assert validate_html =~ "still here"

      submit_result =
        form_live
        |> form("#deck-form", deck: @update_attrs)
        |> render_submit()

      assert {:error, {:live_redirect, %{to: path}}} = submit_result
      assert path == ~p"/decks/#{deck.id}"

      assert {:ok, _show_live, show_html} =
               follow_redirect(submit_result, conn, ~p"/decks/#{deck.id}")

      assert show_html =~ "Deck updated successfully"
      assert show_html =~ @update_attrs.name
      assert show_html =~ "Modern"
      assert show_html =~ "Add Oracle-card entries"
    end

    test "searches Oracle cards and manages section entries from the deck page", %{
      conn: conn,
      scope: scope
    } do
      synced_catalog_fixture()
      deck = deck_fixture(scope)
      {:ok, show_live, _html} = live(conn, ~p"/decks/#{deck.id}")

      assert {:ok, %{entries: [lightning_bolt | _]}} =
               Catalog.search_mtg_oracle_cards(%{"q" => "lightning bolt"})

      search_html =
        render_change(show_live, "search_cards", %{
          "search" => %{"q" => "lightning bolt", "section" => "mainboard", "quantity" => "2"}
        })

      assert search_html =~ "1 Oracle card ready to add."
      assert search_html =~ "Lightning Bolt"
      assert has_element?(show_live, "#search-result-#{lightning_bolt.id}")

      add_html =
        render_submit(show_live, "add_entry", %{
          "search" => %{
            "q" => "lightning bolt",
            "section" => "mainboard",
            "quantity" => "2",
            "oracle_card_id" => lightning_bolt.id
          }
        })

      assert add_html =~ "Deck entry saved."
      assert add_html =~ "Lightning Bolt"
      assert add_html =~ "1 card • 2 copies"
      refute has_element?(show_live, "#deck-empty-shell")
      refute has_element?(show_live, "#search-result-#{lightning_bolt.id}")

      assert {:ok, loaded_deck} = Decks.fetch_deck_with_entries(scope, deck.id)
      mainboard_entry = Enum.find(loaded_deck.entries, &(&1.section == :mainboard))
      assert mainboard_entry.quantity == 2

      update_html =
        show_live
        |> form("#deck-entry-#{mainboard_entry.id}-form",
          entry_update: %{id: mainboard_entry.id, quantity: "4"}
        )
        |> render_submit()

      assert update_html =~ "Deck entry updated."
      assert update_html =~ "1 card • 4 copies"

      sideboard_html =
        render_submit(show_live, "add_entry", %{
          "search" => %{
            "q" => "lightning bolt",
            "section" => "sideboard",
            "quantity" => "1",
            "oracle_card_id" => lightning_bolt.id
          }
        })

      assert sideboard_html =~ "Deck entry saved."
      assert sideboard_html =~ "1 card • 1 copy"

      assert {:ok, reloaded_deck} = Decks.fetch_deck_with_entries(scope, deck.id)
      sideboard_entry = Enum.find(reloaded_deck.entries, &(&1.section == :sideboard))
      assert sideboard_entry.quantity == 1

      remove_html =
        show_live
        |> form("#deck-entry-#{sideboard_entry.id}-form",
          entry_update: %{id: sideboard_entry.id, quantity: "0"}
        )
        |> render_submit()

      assert remove_html =~ "Deck entry removed."
      refute has_element?(show_live, "#deck-entry-#{sideboard_entry.id}")
    end

    test "keeps duplicate adds deterministic and surfaces invalid deck-entry input", %{
      conn: conn,
      scope: scope
    } do
      synced_catalog_fixture()
      deck = deck_fixture(scope)
      {:ok, show_live, _html} = live(conn, ~p"/decks/#{deck.id}")

      assert {:ok, %{entries: [lightning_bolt | _]}} =
               Catalog.search_mtg_oracle_cards(%{"q" => "lightning bolt"})

      render_submit(show_live, "add_entry", %{
        "search" => %{
          "q" => "lightning bolt",
          "section" => "mainboard",
          "quantity" => "1",
          "oracle_card_id" => lightning_bolt.id
        }
      })

      duplicate_html =
        render_submit(show_live, "add_entry", %{
          "search" => %{
            "q" => "lightning bolt",
            "section" => "mainboard",
            "quantity" => "3",
            "oracle_card_id" => lightning_bolt.id
          }
        })

      assert duplicate_html =~ "Deck entry saved."
      assert duplicate_html =~ "1 card • 3 copies"

      assert {:ok, loaded_deck} = Decks.fetch_deck_with_entries(scope, deck.id)
      assert Enum.count(loaded_deck.entries, &(&1.section == :mainboard)) == 1
      assert Enum.find(loaded_deck.entries, &(&1.section == :mainboard)).quantity == 3

      invalid_search_html =
        render_change(show_live, "search_cards", %{
          "search" => %{"q" => "   ", "section" => "mainboard", "quantity" => "1"}
        })

      assert invalid_search_html =~ "Type a card name to search the local MTG catalog."

      invalid_entry_html =
        render_submit(show_live, "add_entry", %{
          "search" => %{
            "q" => "lightning bolt",
            "section" => "command_zone",
            "quantity" => "-1",
            "oracle_card_id" => Ecto.UUID.generate()
          }
        })

      assert invalid_entry_html =~ "is invalid"
      assert invalid_entry_html =~ "must be greater than 0"

      forged_oracle_html =
        render_submit(show_live, "add_entry", %{
          "search" => %{
            "q" => "lightning bolt",
            "section" => "mainboard",
            "quantity" => "1",
            "oracle_card_id" => Ecto.UUID.generate()
          }
        })

      assert forged_oracle_html =~ "does not exist"
    end

    test "sets and removes an explicit commander from catalog search results", %{
      conn: conn,
      scope: scope
    } do
      synced_catalog_fixture()
      deck = deck_fixture(scope)
      {:ok, show_live, html} = live(conn, ~p"/decks/#{deck.id}")

      assert html =~ "Command zone choices"
      assert html =~ "No commander selected"
      assert has_element?(show_live, "#commander-validation-errors")

      assert {:ok, %{entries: [lightning_bolt | _]}} =
               Catalog.search_mtg_oracle_cards(%{"q" => "lightning bolt"})

      render_change(show_live, "search_cards", %{
        "search" => %{"q" => "lightning bolt", "section" => "mainboard", "quantity" => "1"}
      })

      commander_html =
        show_live
        |> element("#search-result-#{lightning_bolt.id} button", "Set as commander")
        |> render_click()

      assert commander_html =~ "Commander saved."
      assert commander_html =~ "Lightning Bolt"
      assert commander_html =~ "is not currently recognized as commander-eligible"
      assert has_element?(show_live, "[id^='deck-commander-']")

      assert {:ok, loaded_deck} = Decks.fetch_deck_with_entries(scope, deck.id)
      assert [commander] = loaded_deck.commanders
      assert commander.oracle_card_id == lightning_bolt.id
      assert loaded_deck.entries == []

      remove_html =
        show_live
        |> element("#deck-commander-#{commander.id} button", "Remove")
        |> render_click()

      assert remove_html =~ "Commander removed."
      assert remove_html =~ "No commander selected"
    end

    test "renders playtest deck lab heuristics alongside the existing analytics surface", %{
      conn: conn,
      scope: scope
    } do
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

      {:ok, show_live, html} = live(conn, ~p"/decks/#{deck.id}")

      assert has_element?(show_live, "#deck-analytics-overview")
      assert has_element?(show_live, "#deck-lab")
      assert has_element?(show_live, "#rules-engine-readiness")
      assert has_element?(show_live, "#deck-lab-overview")
      assert has_element?(show_live, "#deck-lab-opening-hand")
      assert has_element?(show_live, "#deck-lab-land-drops")
      assert has_element?(show_live, "#deck-lab-mana-value-access")
      assert has_element?(show_live, "#deck-lab-warning-excluded_sections")

      assert html =~ "Playtest deck lab"
      assert html =~ "Rules engine target not selected"
      assert html =~ "60 / 60"
      assert html =~ "24 lands • 36 nonlands"
      assert html =~ "Mainboard matches the expected 60-card library for this format."

      assert html =~
               "Excluded 5 copies from Sideboard, Maybeboard because deck playtesting stays mainboard only."

      assert html =~ "3 lands"
      assert html =~ "30.9%"
      assert html =~ "Turn 4"
      assert html =~ "63.2%"
      assert html =~ "Mana value 1"
      assert html =~ "Opening hand 80.9%"
      assert html =~ "Mana value 6+"
      assert html =~ "By turn four 96.7%"
    end

    test "renders deck-lab warnings when catalog inputs are incomplete", %{
      conn: conn,
      scope: scope
    } do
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

      {:ok, show_live, html} = live(conn, ~p"/decks/#{deck.id}")

      assert has_element?(show_live, "#deck-lab-warning-undersized_library")
      assert has_element?(show_live, "#deck-lab-warning-type_line_unavailable")
      assert has_element?(show_live, "#deck-lab-warning-mana_value_unavailable")
      assert has_element?(show_live, "#deck-lab-opening-hand-empty")
      assert has_element?(show_live, "#deck-lab-land-drops-empty")
      assert has_element?(show_live, "#deck-lab-mana-value-access")

      assert html =~ "14 / 60"

      assert html =~
               "Mainboard has 14 copies, leaving a 46-card gap against the expected 60-card library."

      assert html =~ "2 copies have no usable type line in the current catalog payload"
      assert html =~ "3 copies have no mana value in the current catalog payload"
      assert html =~ "Land mix is unavailable until every mainboard copy has a usable type line."

      assert html =~
               "Early land-drop odds stay unavailable until every mainboard copy has a usable type line."

      assert html =~ "Mana value 2"
      assert html =~ "Opening hand 99.0%"
      assert html =~ "By turn four 100.0%"
    end

    test "renders a sideboard-only commander deck as explicit playtest empty state", %{
      conn: conn,
      scope: scope
    } do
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

      {:ok, show_live, html} = live(conn, ~p"/decks/#{deck.id}")

      assert has_element?(show_live, "#deck-analytics-overview")
      assert has_element?(show_live, "#deck-lab")
      assert has_element?(show_live, "#rules-engine-readiness")
      assert has_element?(show_live, "#deck-lab-warning-excluded_sections")
      assert has_element?(show_live, "#deck-lab-warning-commander_rules_not_modeled")
      assert has_element?(show_live, "#rules-engine-readiness-catalog_readiness_unverified-1")
      assert has_element?(show_live, "#deck-lab-warning-undersized_library")
      assert has_element?(show_live, "#deck-lab-warning-empty_library")
      assert has_element?(show_live, "#deck-lab-empty")

      assert html =~ "0 / 100"

      assert html =~
               "Excluded 12 copies from Sideboard, Maybeboard because deck playtesting stays mainboard only."

      assert html =~
               "Commander rules-engine runs require construction validation, catalog readiness, banlist provenance, and explicit card capabilities before this deck can be simulated."

      assert html =~
               "Mainboard has 0 copies, leaving a 100-card gap against the expected 100-card library."

      assert html =~ "No mainboard copies are available to playtest"
    end

    test "renders unsupported rules-engine card blockers with unique readiness ids", %{
      conn: conn,
      scope: scope
    } do
      deck = deck_fixture(scope)

      catalog_import =
        catalog_import_fixture(set_count: 1, selection: Catalog.full_catalog_selection())

      commander =
        catalog_oracle_card_fixture(%{
          catalog_import: catalog_import,
          name: "Talrand, Sky Summoner",
          payload: %{
            "name" => "Talrand, Sky Summoner",
            "type_line" => "Legendary Creature — Merfolk Wizard",
            "color_identity" => ["U"],
            "legalities" => %{"commander" => "legal"},
            "power" => "2",
            "toughness" => "2"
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

      brainstorm =
        catalog_oracle_card_fixture(%{
          catalog_import: catalog_import,
          name: "Brainstorm",
          payload: %{
            "name" => "Brainstorm",
            "type_line" => "Instant",
            "cmc" => 1,
            "color_identity" => ["U"],
            "legalities" => %{"commander" => "legal"}
          }
        })

      ponder =
        catalog_oracle_card_fixture(%{
          catalog_import: catalog_import,
          name: "Ponder",
          payload: %{
            "name" => "Ponder",
            "type_line" => "Sorcery",
            "cmc" => 1,
            "color_identity" => ["U"],
            "legalities" => %{"commander" => "legal"}
          }
        })

      assert {:ok, _commander} = Decks.add_commander(scope, deck, %{oracle_card_id: commander.id})

      deck_entry_fixture(scope, deck: deck, oracle_card: island, quantity: 97)
      deck_entry_fixture(scope, deck: deck, oracle_card: brainstorm, quantity: 1)
      deck_entry_fixture(scope, deck: deck, oracle_card: ponder, quantity: 1)

      {:ok, show_live, html} = live(conn, ~p"/decks/#{deck.id}")

      assert has_element?(show_live, "#rules-engine-readiness")
      assert has_element?(show_live, "#rules-engine-readiness-unsupported_card_capabilities-1")
      assert has_element?(show_live, "#rules-engine-readiness-unsupported_card_capabilities-2")
      assert has_element?(show_live, "#rules-engine-readiness-unsupported_card_capabilities-3")
      assert html =~ "Commander scenario blocked"
      assert html =~ "Passed"
      assert html =~ "Ready"
      assert html =~ "3 unsupported cards"
      refute html =~ "Catalog insufficient"
    end

    test "renders ownership coverage, explicit price anchors, and legality analytics", %{
      conn: conn,
      scope: scope
    } do
      deck = deck_fixture(scope, format: "modern")

      lightning_bolt =
        catalog_oracle_card_fixture(%{
          name: "Lightning Bolt",
          payload: %{
            "name" => "Lightning Bolt",
            "type_line" => "Instant",
            "oracle_text" => "Lightning Bolt deals 3 damage to any target.",
            "cmc" => 1,
            "color_identity" => ["R"],
            "legalities" => %{"modern" => "legal"}
          }
        })

      display_print =
        catalog_print_fixture(%{
          oracle_card: lightning_bolt,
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
          oracle_card: lightning_bolt,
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

      lightning_bolt
      |> Ecto.Changeset.change(featured_print_id: display_print.id)
      |> Repo.update!()

      mystery_oracle =
        catalog_oracle_card_fixture(%{
          name: "Mystery Threat",
          payload: %{
            "name" => "Mystery Threat",
            "type_line" => "Creature — Illusion",
            "oracle_text" => "Catalog gaps stay visible.",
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

      finisher_oracle =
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
        oracle_card: finisher_oracle,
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

      mtg_card_fixture(scope, %{catalog_print: display_print, quantity: 2, notes: "display print"})

      mtg_card_fixture(scope, %{
        catalog_print: alternate_print,
        quantity: 3,
        notes: "alternate print"
      })

      deck_entry_fixture(scope,
        deck: deck,
        oracle_card: lightning_bolt,
        section: "mainboard",
        quantity: 4
      )

      deck_entry_fixture(scope,
        deck: deck,
        oracle_card: lightning_bolt,
        section: "sideboard",
        quantity: 2
      )

      deck_entry_fixture(scope,
        deck: deck,
        oracle_card: mystery_oracle,
        section: "mainboard",
        quantity: 2
      )

      deck_entry_fixture(scope,
        deck: deck,
        oracle_card: finisher_oracle,
        section: "maybeboard",
        quantity: 1
      )

      {:ok, show_live, html} = live(conn, ~p"/decks/#{deck.id}")

      assert has_element?(show_live, "#deck-analytics-overview")
      assert has_element?(show_live, "#deck-analytics-curve")
      assert has_element?(show_live, "#deck-analytics-colors")
      assert has_element?(show_live, "#deck-analytics-legality")

      assert html =~ "Owned copies"
      assert html =~ "5 / 9"
      assert html =~ "Missing copies"
      assert html =~ "4 copies"
      assert html =~ "Current deck value"
      assert html =~ "$12.50"
      assert html =~ "Uses current display-print USD anchors only."
      assert html =~ "Missing value"
      assert html =~ "Unavailable"
      assert html =~ "missing copies have no USD price anchor"
      assert html =~ "Display print Magic 2011 • M11"
      assert html =~ "Display print Test Set • TST • USD anchor unavailable"
      assert html =~ "Mana curve"
      assert html =~ "6+"
      assert html =~ "2 copies have no mana value in the current catalog payload"
      assert html =~ "Color distribution"
      assert html =~ "Red"
      assert html =~ "Green"
      assert html =~ "Blue"
      assert html =~ "Colorless"
      assert html =~ "Modern legality"
      assert html =~ "Legal"
      assert html =~ "Banned"
      assert html =~ "Unavailable"
      assert html =~ "4 / 4 owned"
      assert html =~ "1 / 2 owned"
      assert html =~ "0 / 2 owned"
      assert html =~ "0 / 1 owned"
      assert html =~ "$1.00"
    end
  end

  describe "route protection" do
    test "redirects anonymous users from authenticated deck routes" do
      anon_conn = build_conn()
      owner_scope = user_scope_fixture()
      deck = deck_fixture(owner_scope)

      for path <- [
            ~p"/decks",
            ~p"/decks/new",
            ~p"/decks/#{deck.id}",
            ~p"/decks/#{deck.id}/edit"
          ] do
        assert {:error, {:redirect, %{to: redirect_path, flash: flash}}} = live(anon_conn, path)
        assert redirect_path == ~p"/users/log-in"
        assert %{"error" => "You must log in to access this page."} = flash
      end
    end

    test "redirects cross-user and malformed deck ids back to the scoped index", %{conn: conn} do
      other_scope = user_scope_fixture()
      other_deck = deck_fixture(other_scope, name: "Private Brew")

      assert {:error, {:live_redirect, %{to: path, flash: flash}}} =
               live(conn, ~p"/decks/#{other_deck.id}")

      assert path == ~p"/decks"
      assert %{"error" => "Deck not found."} = flash

      assert {:error, {:live_redirect, %{to: edit_path, flash: edit_flash}}} =
               live(conn, ~p"/decks/#{other_deck.id}/edit")

      assert edit_path == ~p"/decks"
      assert %{"error" => "Deck not found."} = edit_flash

      assert {:error, {:live_redirect, %{to: invalid_path, flash: invalid_flash}}} =
               live(conn, "/decks/not-a-uuid")

      assert invalid_path == ~p"/decks"
      assert %{"error" => "Deck not found."} = invalid_flash
    end
  end
end
