defmodule GrimoireWeb.DeckLiveTest do
  use GrimoireWeb.ConnCase

  import Phoenix.LiveViewTest
  import Grimoire.AccountsFixtures
  import Grimoire.CatalogFixtures
  import Grimoire.CollectionFixtures
  import Grimoire.DeckFixtures

  alias Grimoire.Catalog
  alias Grimoire.Decks
  alias Grimoire.Mtg
  alias Grimoire.Repo
  alias GrimoireWeb.DeckLive.PlaytesterPanel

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
  @playtest_rules_fixture """
  100. General
  100.1. These synthetic rules exist only for LiveView playtester tests.
  903. Commander
  903.1. A synthetic Commander rule keeps format coverage traceable.
  """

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

    test "creates a new deck with a pasted import list", %{conn: conn, scope: scope} do
      import = catalog_import_fixture(%{set_count: 1})
      bolt = catalog_oracle_card_fixture(%{catalog_import: import, name: "Lightning Bolt"})
      island = catalog_oracle_card_fixture(%{catalog_import: import, name: "Island"})

      {:ok, index_live, _html} = live(conn, ~p"/decks")

      assert {:ok, form_live, form_html} =
               index_live
               |> element("a", "New deck")
               |> render_click()
               |> follow_redirect(conn, ~p"/decks/new")

      assert form_html =~ "Import deck list"
      assert has_element?(form_live, "#deck-create-import-panel")

      submit_result =
        form_live
        |> form("#deck-form",
          deck: %{name: "Imported Tempo", format: "modern", notes: "Created with import."},
          deck_import: %{text: "4 Lightning Bolt\n2 Island\n"}
        )
        |> render_submit()

      assert {:error, {:live_redirect, %{to: path}}} = submit_result
      assert path =~ "/decks/"

      assert {:ok, _show_live, show_html} = follow_redirect(submit_result, conn, path)

      assert show_html =~ "Deck created and import saved."
      assert show_html =~ "Imported Tempo"
      assert show_html =~ "2 cards • 6 copies"
      assert show_html =~ "Lightning Bolt"
      assert show_html =~ "Island"

      [created_deck] = Decks.list_decks(scope)
      assert created_deck.name == "Imported Tempo"
      assert {:ok, loaded_deck} = Decks.fetch_deck_with_entries(scope, created_deck.id)

      assert Map.new(loaded_deck.entries, &{&1.oracle_card_id, &1.quantity}) == %{
               bolt.id => 4,
               island.id => 2
             }
    end

    test "blocks deck creation when the pasted create-time import has issues", %{
      conn: conn,
      scope: scope
    } do
      import = catalog_import_fixture(%{set_count: 1})
      catalog_oracle_card_fixture(%{catalog_import: import, name: "Lightning Bolt"})

      {:ok, form_live, _html} = live(conn, ~p"/decks/new")

      html =
        form_live
        |> form("#deck-form",
          deck: %{name: "Bad Import", format: "modern", notes: "Should not be created."},
          deck_import: %{text: "1 Missing Catalog Card\n"}
        )
        |> render_submit()

      assert html =~ "Resolve import issues before creating the deck."
      assert html =~ "Import needs attention"
      assert html =~ "Missing Catalog Card"
      assert Decks.list_decks(scope) == []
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
      assert html =~ "Commander table setup"
      assert html =~ "0 / 3 opponents selected"
      assert html =~ "No opponent decks available"
      assert html =~ "0 cards • 0 copies"
      assert has_element?(show_live, "#deck-analytics")
      assert has_element?(show_live, "#deck-analytics-empty")
      assert has_element?(show_live, "#deck-playtester")
      assert has_element?(show_live, "#playtest-no-opponents")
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

    test "renders a card-first deck canvas with view modes and context-menu quantity actions", %{
      conn: conn,
      scope: scope
    } do
      oracle_card =
        catalog_oracle_card_fixture(%{
          name: "Sol Ring",
          payload: %{
            "name" => "Sol Ring",
            "type_line" => "Artifact",
            "oracle_text" => "{T}: Add {C}{C}.",
            "cmc" => 1,
            "color_identity" => []
          }
        })

      deck = deck_fixture(scope, format: "commander")

      entry =
        deck_entry_fixture(scope,
          deck: deck,
          oracle_card: oracle_card,
          section: "mainboard",
          quantity: 1
        )

      {:ok, show_live, html} = live(conn, ~p"/decks/#{deck.id}")

      assert html =~ "Deck canvas"
      assert has_element?(show_live, "#deck-stack-board")
      assert has_element?(show_live, "#deck-commander-slot")
      assert has_element?(show_live, "#deck-stack-group-role-ramp")
      assert has_element?(show_live, "#deck-card-#{entry.id}")

      type_group_html =
        show_live
        |> element("#deck-canvas-group-form")
        |> render_change(%{"group_mode" => "type"})

      assert type_group_html =~ "Card type"
      assert has_element?(show_live, "#deck-stack-group-type-artifact")

      grid_html =
        show_live
        |> element("#deck-canvas button", "Grid")
        |> render_click()

      assert grid_html =~ "Sol Ring"
      assert has_element?(show_live, "#deck-canvas-grid")

      menu_html =
        show_live
        |> element("#deck-canvas")
        |> render_hook("open_card_context_menu", %{"entry_id" => entry.id, "x" => 120, "y" => 160})

      assert menu_html =~ "Add one copy"
      assert has_element?(show_live, "#deck-card-context-menu")

      increment_html =
        show_live
        |> element("#deck-card-context-menu button", "Add one copy")
        |> render_click()

      assert increment_html =~ "Added one copy."

      assert {:ok, loaded_deck} = Decks.fetch_deck_with_entries(scope, deck.id)
      assert [%{quantity: 2}] = loaded_deck.entries
    end

    test "suppresses derived Commander color errors until a commander is selected", %{
      conn: conn,
      scope: scope
    } do
      red_card =
        catalog_oracle_card_fixture(%{
          name: "Lightning Bolt",
          payload: %{
            "name" => "Lightning Bolt",
            "type_line" => "Instant",
            "cmc" => 1,
            "color_identity" => ["R"],
            "legalities" => %{"commander" => "legal"}
          }
        })

      deck = deck_fixture(scope, format: "commander")

      deck_entry_fixture(scope,
        deck: deck,
        oracle_card: red_card,
        section: "mainboard",
        quantity: 1
      )

      {:ok, _show_live, html} = live(conn, ~p"/decks/#{deck.id}")

      assert html =~ "Commander table setup"
      refute html =~ "Commander missing"
      refute html =~ "Lightning Bolt is outside the commanders"
      refute html =~ "derived issue"
    end

    test "imports pasted deck lists as pending changes and saves them from the deck page", %{
      conn: conn,
      scope: scope
    } do
      deck = deck_fixture(scope, format: "modern")
      import = catalog_import_fixture(%{set_count: 1})
      bolt = catalog_oracle_card_fixture(%{catalog_import: import, name: "Lightning Bolt"})
      island = catalog_oracle_card_fixture(%{catalog_import: import, name: "Island"})

      {:ok, show_live, html} = live(conn, ~p"/decks/#{deck.id}")
      assert html =~ "Import and bulk edit"

      import_html =
        show_live
        |> form("#deck-import-paste-form",
          deck_import: %{
            text: "4 Lightning Bolt\n2 Island\n",
            mode: "merge_add"
          }
        )
        |> render_submit()

      assert import_html =~ "Pending import ready"
      assert import_html =~ "Nothing has been saved yet"
      assert import_html =~ "2 entries to add"
      assert import_html =~ "Matched Lightning Bolt"

      assert {:ok, unchanged_deck} = Decks.fetch_deck_with_entries(scope, deck.id)
      assert unchanged_deck.entries == []

      save_html =
        show_live
        |> element("#deck-import-preview button", "Save changes")
        |> render_click()

      assert save_html =~ "Deck import saved."
      assert save_html =~ "2 cards • 6 copies"
      assert save_html =~ "Lightning Bolt"
      assert save_html =~ "Island"

      assert {:ok, loaded_deck} = Decks.fetch_deck_with_entries(scope, deck.id)

      assert Map.new(loaded_deck.entries, &{&1.oracle_card_id, &1.quantity}) == %{
               bolt.id => 4,
               island.id => 2
             }
    end

    test "imports uploaded deck lists as pending changes and saves them from the deck page", %{
      conn: conn,
      scope: scope
    } do
      deck = deck_fixture(scope, format: "modern")
      import = catalog_import_fixture(%{set_count: 1})
      opt = catalog_oracle_card_fixture(%{catalog_import: import, name: "Opt"})

      {:ok, show_live, _html} = live(conn, ~p"/decks/#{deck.id}")

      upload =
        file_input(show_live, "#deck-import-upload-form", :deck_import_file, [
          %{name: "deck.txt", content: "3 Opt\n", type: "text/plain"}
        ])

      render_upload(upload, "deck.txt")

      import_html =
        show_live
        |> form("#deck-import-upload-form", deck_import_upload: %{mode: "replace_all"})
        |> render_submit()

      assert import_html =~ "Pending import ready"
      assert import_html =~ "Nothing has been saved yet"
      assert import_html =~ "1 entry to add"

      assert {:ok, unchanged_deck} = Decks.fetch_deck_with_entries(scope, deck.id)
      assert unchanged_deck.entries == []

      save_html =
        show_live
        |> element("#deck-import-preview button", "Save changes")
        |> render_click()

      assert save_html =~ "Deck import saved."

      assert {:ok, loaded_deck} = Decks.fetch_deck_with_entries(scope, deck.id)
      assert [%{oracle_card_id: oracle_card_id, quantity: 3}] = loaded_deck.entries
      assert oracle_card_id == opt.id
    end

    test "surfaces unsupported and invalid deck import uploads", %{
      conn: conn,
      scope: scope
    } do
      deck = deck_fixture(scope, format: "modern")
      import = catalog_import_fixture(%{set_count: 1})
      catalog_oracle_card_fixture(%{catalog_import: import, name: "Opt"})

      assert_upload_rejected(conn, deck, "deck.csv", "Quantity,Name\n1,Opt\n", "Upload a .txt")
      assert_upload_rejected(conn, deck, "deck.dek", "<Deck></Deck>", "Upload a .txt")
      assert_upload_rejected(conn, deck, "deck", "1 Opt\n", "Upload a .txt")
      assert_upload_rejected(conn, deck, "deck.txt", <<255, 254, 253>>, "must be UTF-8")

      assert_upload_rejected(
        conn,
        deck,
        "deck.txt",
        String.duplicate("1 Opt\n", 30_000),
        "128 KB"
      )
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

      refute has_element?(show_live, "#deck-commanders")
      assert has_element?(show_live, "#deck-commander-slot")
      assert html =~ "No commander selected"
      refute has_element?(show_live, "#commander-validation-errors")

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
      refute commander_html =~ "is not currently recognized as commander-eligible"
      assert has_element?(show_live, "[id^='deck-commander-card-']")

      assert {:ok, loaded_deck} = Decks.fetch_deck_with_entries(scope, deck.id)
      assert [commander] = loaded_deck.commanders
      assert commander.oracle_card_id == lightning_bolt.id
      assert loaded_deck.entries == []

      remove_html =
        show_live
        |> element("#deck-commander-card-#{commander.id} button", "Remove commander")
        |> render_click()

      assert remove_html =~ "Commander removed."
      assert remove_html =~ "No commander selected"
    end

    test "renders playtester opponent selection and grouped readiness blockers", %{
      conn: conn,
      scope: scope
    } do
      human_deck = deck_fixture(scope, name: "Human Empty", format: "commander")
      opponent_a = deck_fixture(scope, name: "Opponent Empty A", format: "commander")
      opponent_b = deck_fixture(scope, name: "Opponent Empty B", format: "commander")
      opponent_c = deck_fixture(scope, name: "Opponent Empty C", format: "commander")

      {:ok, show_live, html} = live(conn, ~p"/decks/#{human_deck.id}")

      assert html =~ "Commander table setup"
      assert html =~ "0 / 3 opponents selected"
      assert has_element?(show_live, "#playtest-opponent-#{opponent_a.id}")
      assert has_element?(show_live, "#playtest-opponent-#{opponent_b.id}")
      assert has_element?(show_live, "#playtest-opponent-#{opponent_c.id}")

      for opponent <- [opponent_a, opponent_b, opponent_c] do
        show_live
        |> element("#playtest-opponent-#{opponent.id}")
        |> render_click()
      end

      selected_html = render(show_live)

      assert selected_html =~ "3 / 3 opponents selected"
      assert selected_html =~ "Selected table is blocked"
      assert selected_html =~ "Ruleset missing"
      assert selected_html =~ "Banlist missing"
      assert selected_html =~ "Catalog insufficient"
      assert selected_html =~ "Commander missing"
      assert selected_html =~ "Deck size"
      assert has_element?(show_live, "#playtest-readiness-blocker-table-ruleset-missing")

      assert has_element?(
               show_live,
               "#playtest-readiness-blocker-deck-#{human_deck.id}-commander-missing"
             )

      assert has_element?(show_live, "#deck-playtester button[disabled]", "Start playtest")
    end

    test "renders non-Commander decks as outside the current playtester target", %{
      conn: conn,
      scope: scope
    } do
      deck = deck_fixture(scope, format: "modern")

      {:ok, show_live, html} = live(conn, ~p"/decks/#{deck.id}")

      assert has_element?(show_live, "#deck-playtester")
      assert has_element?(show_live, "#deck-playtester-format-blocked")
      assert html =~ "Commander decks only"
      refute has_element?(show_live, "#playtest-opponent-candidates")
    end

    test "starts a playtest when the selected table is ready", %{
      conn: conn,
      scope: scope
    } do
      catalog_import = playtest_runtime_inputs_fixture()

      %{human_deck: human_deck, opponents: opponents} =
        ready_playtest_table_fixture(scope, catalog_import)

      {:ok, show_live, _html} = live(conn, ~p"/decks/#{human_deck.id}")

      for opponent <- opponents do
        show_live
        |> element("#playtest-opponent-#{opponent.id}")
        |> render_click()
      end

      ready_html = render(show_live)

      assert ready_html =~ "All selected decks are ready"
      assert ready_html =~ "Unsupported cards:"
      assert ready_html =~ "0"
      refute has_element?(show_live, "#deck-playtester button[disabled]", "Start playtest")

      start_html =
        show_live
        |> element("#deck-playtester button", "Start playtest")
        |> render_click()

      assert start_html =~ "Playtest session started."
      assert has_element?(show_live, "#playtest-session-started")
      assert has_element?(show_live, "#playtest-session-board")
      assert has_element?(show_live, "#playtest-human-zones")
      assert has_element?(show_live, "#playtest-human-command")
      assert has_element?(show_live, "#playtest-human-hand")
      assert has_element?(show_live, "#playtest-human-battlefield")
      assert has_element?(show_live, "#playtest-opponent-zones")
      assert has_element?(show_live, "#playtest-legal-actions")
      assert has_element?(show_live, "#playtest-stack")
      assert start_html =~ "Grizzly Bears"
      assert start_html =~ "Hand"
      assert start_html =~ "Hand 7 hidden"
      assert start_html =~ "Keep hand"
      assert start_html =~ "Take mulligan"

      action_html =
        show_live
        |> element("#playtest-action-keep-hand")
        |> render_click()

      assert action_html =~ "Playtest action applied."
      assert has_element?(show_live, "#playtest-action-log")
      assert render(show_live) =~ "p1 Keep hand - Applied"
    end

    test "rejects forged playtest actions that need browser input", %{
      conn: conn,
      scope: scope
    } do
      catalog_import = playtest_runtime_inputs_fixture()

      %{human_deck: human_deck, opponents: opponents} =
        ready_playtest_table_fixture(scope, catalog_import)

      {:ok, show_live, _html} = live(conn, ~p"/decks/#{human_deck.id}")

      for opponent <- opponents do
        show_live
        |> element("#playtest-opponent-#{opponent.id}")
        |> render_click()
      end

      show_live
      |> element("#deck-playtester button", "Start playtest")
      |> render_click()

      show_live
      |> element("#playtest-action-mulligan")
      |> render_click()

      assert has_element?(show_live, "#playtest-action-mulligan")

      show_live
      |> element("#playtest-action-mulligan")
      |> render_click()

      assert has_element?(show_live, "#playtest-action-bottom-hand[disabled]")

      blocked_html =
        render_click(show_live, "apply_playtest_action", %{"action-id" => "bottom_hand"})

      assert blocked_html =~ "That action needs an additional choice before it can be applied."
      assert has_element?(show_live, "#playtest-action-bottom-hand[disabled]")
      refute render(show_live) =~ "p1 Bottom hand - Applied"
    end

    test "clears active playtest sessions after deck mutations", %{
      conn: conn,
      scope: scope
    } do
      catalog_import = playtest_runtime_inputs_fixture()

      %{human_deck: human_deck, opponents: opponents} =
        ready_playtest_table_fixture(scope, catalog_import)

      {:ok, show_live, _html} = live(conn, ~p"/decks/#{human_deck.id}")

      for opponent <- opponents do
        show_live
        |> element("#playtest-opponent-#{opponent.id}")
        |> render_click()
      end

      show_live
      |> element("#deck-playtester button", "Start playtest")
      |> render_click()

      assert has_element?(show_live, "#playtest-session-board")

      assert {:ok, loaded_deck} = Decks.fetch_deck_with_entries(scope, human_deck.id)
      [mainboard_entry] = loaded_deck.entries

      mutation_html =
        show_live
        |> form("#deck-entry-#{mainboard_entry.id}-form",
          entry_update: %{id: mainboard_entry.id, quantity: "98"}
        )
        |> render_submit()

      assert mutation_html =~ "Deck entry updated."
      refute has_element?(show_live, "#playtest-session-board")
    end

    test "clears active playtest sessions after commander mutations", %{
      conn: conn,
      scope: scope
    } do
      catalog_import = playtest_runtime_inputs_fixture()

      %{human_deck: human_deck, opponents: opponents} =
        ready_playtest_table_fixture(scope, catalog_import)

      {:ok, show_live, _html} = live(conn, ~p"/decks/#{human_deck.id}")

      for opponent <- opponents do
        show_live
        |> element("#playtest-opponent-#{opponent.id}")
        |> render_click()
      end

      show_live
      |> element("#deck-playtester button", "Start playtest")
      |> render_click()

      assert has_element?(show_live, "#playtest-session-board")

      assert {:ok, loaded_deck} = Decks.fetch_deck_with_entries(scope, human_deck.id)
      assert [commander] = loaded_deck.commanders

      mutation_html =
        show_live
        |> element("#deck-commander-card-#{commander.id} button", "Remove commander")
        |> render_click()

      assert mutation_html =~ "Commander removed."
      refute has_element?(show_live, "#playtest-session-board")
    end

    test "clears stale playtest sessions after selected opponent deck changes", %{
      conn: conn,
      scope: scope
    } do
      catalog_import = playtest_runtime_inputs_fixture()

      %{human_deck: human_deck, opponents: opponents} =
        ready_playtest_table_fixture(scope, catalog_import)

      {:ok, show_live, _html} = live(conn, ~p"/decks/#{human_deck.id}")

      for opponent <- opponents do
        show_live
        |> element("#playtest-opponent-#{opponent.id}")
        |> render_click()
      end

      show_live
      |> element("#deck-playtester button", "Start playtest")
      |> render_click()

      assert has_element?(show_live, "#playtest-session-board")
      assert has_element?(show_live, "#playtest-action-keep-hand")

      stale_opponent = hd(opponents)
      assert {:ok, loaded_opponent} = Decks.fetch_deck_with_entries(scope, stale_opponent.id)
      [opponent_entry | _] = loaded_opponent.entries

      assert {:ok, _entry} =
               Decks.update_entry_quantity(scope, loaded_opponent, opponent_entry.id, "2")

      stale_html =
        show_live
        |> element("#playtest-action-keep-hand")
        |> render_click()

      assert stale_html =~ "This playtest is stale. Restart it before taking more actions."
      refute has_element?(show_live, "#playtest-session-board")
    end

    test "does not persist playtest sessions across deck page remounts", %{
      conn: conn,
      scope: scope
    } do
      catalog_import = playtest_runtime_inputs_fixture()

      %{human_deck: human_deck, opponents: opponents} =
        ready_playtest_table_fixture(scope, catalog_import)

      {:ok, show_live, _html} = live(conn, ~p"/decks/#{human_deck.id}")

      for opponent <- opponents do
        show_live
        |> element("#playtest-opponent-#{opponent.id}")
        |> render_click()
      end

      show_live
      |> element("#deck-playtester button", "Start playtest")
      |> render_click()

      assert has_element?(show_live, "#playtest-session-board")

      {:ok, remounted_live, remounted_html} = live(conn, ~p"/decks/#{human_deck.id}")

      refute remounted_html =~ ~s(id="playtest-session-board")
      refute has_element?(remounted_live, "#playtest-session-board")
    end

    test "keeps opponent hidden-zone card names out of the playtester HTML", %{
      conn: conn,
      scope: scope
    } do
      catalog_import = playtest_runtime_inputs_fixture()

      %{human_deck: human_deck, opponents: opponents} =
        hidden_opponent_table_fixture(scope, catalog_import)

      {:ok, show_live, _html} = live(conn, ~p"/decks/#{human_deck.id}")

      for opponent <- opponents do
        show_live
        |> element("#playtest-opponent-#{opponent.id}")
        |> render_click()
      end

      start_html =
        show_live
        |> element("#deck-playtester button", "Start playtest")
        |> render_click()

      assert start_html =~ "Hand 7 hidden"
      refute start_html =~ "Swamp"
    end

    test "renders engine-bound target choices and ignores forged browser target params", %{
      conn: conn,
      scope: scope
    } do
      catalog_import = playtest_runtime_inputs_fixture()

      %{human_deck: human_deck, opponents: opponents} =
        targeted_playtest_table_fixture(scope, catalog_import)

      {:ok, show_live, _html} = live(conn, ~p"/decks/#{human_deck.id}")

      for opponent <- opponents do
        show_live
        |> element("#playtest-opponent-#{opponent.id}")
        |> render_click()
      end

      render_click(show_live, "start_playtest", %{"seed" => "target-seed-26"})
      assert has_element?(show_live, "#playtest-human-hand #playtest-object-p1-library-0")

      show_live
      |> element("#playtest-action-keep-hand")
      |> render_click()

      show_live
      |> element("#playtest-action-pass-priority")
      |> render_click()

      show_live
      |> element("#playtest-action-draw")
      |> render_click()

      show_live
      |> element("#playtest-action-pass-priority")
      |> render_click()

      show_live
      |> element("#playtest-action-play-land-p1-library-11")
      |> render_click()

      show_live
      |> element("#playtest-action-activate-mana-p1-library-11-0")
      |> render_click()

      action_html = render(show_live)
      assert has_element?(show_live, "#playtest-action-cast-p1-library-0-target-p2")
      assert action_html =~ "Cast Lightning Bolt"
      assert action_html =~ "Target player Seat 2 (p2)"

      forged_html =
        render_click(show_live, "apply_playtest_action", %{
          "action-id" => "cast:p1:library:0:target:p2",
          "targets" => [%{"id" => "p3", "type" => "player"}]
        })

      assert forged_html =~ "Playtest action applied."
      assert forged_html =~ "Lightning Bolt"
      assert forged_html =~ "Target player Seat 2 (p2)"
      refute forged_html =~ "Target player Seat 3 (p3)"
    end

    test "renders and submits optional scry choices from the browser", %{conn: conn, scope: scope} do
      catalog_import = playtest_runtime_inputs_fixture()

      %{human_deck: human_deck, opponents: opponents} =
        scry_playtest_table_fixture(scope, catalog_import)

      seed = seed_with_opening_hand_card!(scope, human_deck, opponents, "Temple of Mystery")
      {:ok, show_live, _html} = live(conn, ~p"/decks/#{human_deck.id}")

      for opponent <- opponents do
        show_live
        |> element("#playtest-opponent-#{opponent.id}")
        |> render_click()
      end

      render_click(show_live, "start_playtest", %{"seed" => seed})

      show_live
      |> element("#playtest-action-keep-hand")
      |> render_click()

      show_live
      |> element("#playtest-action-pass-priority")
      |> render_click()

      show_live
      |> element("#playtest-action-draw")
      |> render_click()

      show_live
      |> element("#playtest-action-pass-priority")
      |> render_click()

      show_live
      |> element("#playtest-legal-actions button", "Play Temple of Mystery")
      |> render_click()

      assert has_element?(show_live, "#playtest-action-pass-priority-keep-on-top", "Keep on top")

      assert has_element?(
               show_live,
               "#playtest-action-pass-priority-put-on-bottom",
               "Put on bottom"
             )

      forged_html =
        render_click(show_live, "apply_playtest_action", %{
          "action-id" => "pass_priority",
          "scry-bottom" => "false",
          "target-player-id" => "p2"
        })

      assert forged_html =~ "That action rejected an unexpected input."

      scry_html =
        show_live
        |> element("#playtest-action-pass-priority-put-on-bottom")
        |> render_click()

      assert scry_html =~ "Playtest action applied."
      refute scry_html =~ "The playtest action could not be applied."
    end

    test "renders and submits optional shock-land pay-life choices from the browser", %{
      conn: conn,
      scope: scope
    } do
      catalog_import = playtest_runtime_inputs_fixture()

      %{human_deck: human_deck, opponents: opponents} =
        shock_land_playtest_table_fixture(scope, catalog_import)

      seed = seed_with_opening_hand_card!(scope, human_deck, opponents, "Hallowed Fountain")
      {:ok, show_live, _html} = live(conn, ~p"/decks/#{human_deck.id}")

      for opponent <- opponents do
        show_live
        |> element("#playtest-opponent-#{opponent.id}")
        |> render_click()
      end

      render_click(show_live, "start_playtest", %{"seed" => seed})

      show_live
      |> element("#playtest-action-keep-hand")
      |> render_click()

      show_live
      |> element("#playtest-action-pass-priority")
      |> render_click()

      show_live
      |> element("#playtest-action-draw")
      |> render_click()

      show_live
      |> element("#playtest-action-pass-priority")
      |> render_click()

      action_html = render(show_live)
      assert has_element?(show_live, "#playtest-legal-actions button", "Enter tapped")
      assert has_element?(show_live, "#playtest-legal-actions button", "Pay 2 life")

      assert [_, action_id] =
               Regex.run(
                 ~r/phx-value-action-id="([^"]+)"[^>]*phx-value-pay-life="true"/s,
                 action_html
               )

      invalid_html =
        render_click(show_live, "apply_playtest_action", %{
          "action-id" => action_id,
          "pay-life" => "maybe"
        })

      assert invalid_html =~ "Choose whether to pay life for that action."

      forged_html =
        render_click(show_live, "apply_playtest_action", %{
          "action-id" => action_id,
          "pay-life" => "true",
          "scry-bottom" => "false"
        })

      assert forged_html =~ "That action rejected an unexpected input."

      paid_html =
        show_live
        |> element("#playtest-legal-actions button", "Pay 2 life")
        |> render_click()

      assert paid_html =~ "Playtest action applied."
      refute paid_html =~ "The playtest action could not be applied."

      assert has_element?(
               show_live,
               "#playtest-legal-actions button",
               "Activate Hallowed Fountain"
             )
    end

    test "renders and submits required target-permanent choices from the browser", %{
      conn: conn,
      scope: scope
    } do
      catalog_import = playtest_runtime_inputs_fixture()

      %{human_deck: human_deck, opponents: opponents} =
        voltaic_key_playtest_table_fixture(scope, catalog_import)

      seed =
        seed_with_opening_hand_cards!(scope, human_deck, opponents, ["Sol Ring", "Voltaic Key"])

      {:ok, show_live, _html} = live(conn, ~p"/decks/#{human_deck.id}")

      for opponent <- opponents do
        show_live
        |> element("#playtest-opponent-#{opponent.id}")
        |> render_click()
      end

      render_click(show_live, "start_playtest", %{"seed" => seed})

      show_live
      |> element("#playtest-action-keep-hand")
      |> render_click()

      show_live
      |> element("#playtest-action-pass-priority")
      |> render_click()

      show_live
      |> element("#playtest-action-draw")
      |> render_click()

      show_live
      |> element("#playtest-action-pass-priority")
      |> render_click()

      play_island_action_id = first_playtest_action_id!(show_live, "Play Island")
      render_click(show_live, "apply_playtest_action", %{"action-id" => play_island_action_id})

      show_live
      |> element("#playtest-legal-actions button", "Activate Island")
      |> render_click()

      show_live
      |> element("#playtest-legal-actions button", "Cast Sol Ring")
      |> render_click()

      show_live
      |> element("#playtest-action-pass-priority")
      |> render_click()

      show_live
      |> element("#playtest-legal-actions button", "Activate Sol Ring")
      |> render_click()

      show_live
      |> element("#playtest-legal-actions button", "Cast Voltaic Key")
      |> render_click()

      show_live
      |> element("#playtest-action-pass-priority")
      |> render_click()

      action_html = render(show_live)
      assert has_element?(show_live, "#playtest-legal-actions button", "Target Sol Ring - tapped")

      assert [_, action_id] =
               Regex.run(
                 ~r/phx-value-action-id="([^"]+)"[^>]*phx-value-target-object-id="[^"]+"[^>]*>\s*Target Sol Ring - tapped/s,
                 action_html
               )

      missing_html = render_click(show_live, "apply_playtest_action", %{"action-id" => action_id})
      assert missing_html =~ "Choose a target permanent before applying that action."

      invalid_html =
        render_click(show_live, "apply_playtest_action", %{
          "action-id" => action_id,
          "target-object-id" => "p1:battlefield:not-legal"
        })

      assert invalid_html =~ "Choose one of the legal target permanents for that action."

      forged_html =
        render_click(show_live, "apply_playtest_action", %{
          "action-id" => action_id,
          "target-object-id" => "p1:battlefield:not-legal",
          "pay-life" => "true"
        })

      assert forged_html =~ "That action rejected an unexpected input."

      target_html =
        show_live
        |> element("#playtest-legal-actions button", "Target Sol Ring - tapped")
        |> render_click()

      assert target_html =~ "Playtest action applied."
      refute target_html =~ "The playtest action could not be applied."
      assert has_element?(show_live, "#playtest-stack", "Target Sol Ring")
    end

    test "renders X value cast choices in the playtester panel" do
      html =
        render_component(&PlaytesterPanel.panel/1, %{
          deck: %{format: :commander},
          opponent_candidates: [],
          selected_opponent_ids: [],
          readiness: nil,
          selection_error: nil,
          session_view: %{
            status: :waiting,
            player_id: "p1",
            action_log: [],
            legal_actions: [
              %{
                id: "cast:p1:hand:0:target:p1",
                player_id: "p1",
                type: :cast_spell,
                object_name: "Stroke of Genius",
                args: %{
                  object_id: "p1:hand:0",
                  targets: [%{type: :player, id: "p1"}]
                },
                input_keys: [:x_value],
                inputs: [
                  %{
                    key: :x_value,
                    kind: :integer,
                    required?: true,
                    options: [
                      %{value: 0, label: "X = 0"},
                      %{value: 3, label: "X = 3"}
                    ]
                  }
                ],
                costs: []
              }
            ],
            table: %{
              priority_player_id: "p1",
              stack: [],
              turn: %{number: 1, phase: :precombat_main, step: nil},
              players: %{
                "p1" => %{
                  id: "p1",
                  seat_index: 0,
                  life: 40,
                  zones: %{
                    command: [],
                    hand: [%{id: "p1:hand:0", name: "Stroke of Genius"}],
                    battlefield: [],
                    graveyard: [],
                    exile: [],
                    library_count: 92
                  }
                },
                "p2" => %{id: "p2", seat_index: 1, life: 40, zones: %{}},
                "p3" => %{id: "p3", seat_index: 2, life: 40, zones: %{}},
                "p4" => %{id: "p4", seat_index: 3, life: 40, zones: %{}}
              }
            }
          }
        })

      assert html =~ "Cast Stroke of Genius"
      assert html =~ "X = 0"
      assert html =~ "X = 3"
      assert html =~ ~s(phx-value-x-value="3")
      assert html =~ "Choose how to apply this action."
    end

    test "renders and submits required target-player choices from the browser", %{
      conn: conn,
      scope: scope
    } do
      catalog_import = playtest_runtime_inputs_fixture()

      %{human_deck: human_deck, opponents: opponents} =
        bojuka_playtest_table_fixture(scope, catalog_import)

      seed = seed_with_opening_hand_card!(scope, human_deck, opponents, "Bojuka Bog")
      {:ok, show_live, _html} = live(conn, ~p"/decks/#{human_deck.id}")

      for opponent <- opponents do
        show_live
        |> element("#playtest-opponent-#{opponent.id}")
        |> render_click()
      end

      render_click(show_live, "start_playtest", %{"seed" => seed})

      show_live
      |> element("#playtest-action-keep-hand")
      |> render_click()

      show_live
      |> element("#playtest-action-pass-priority")
      |> render_click()

      show_live
      |> element("#playtest-action-draw")
      |> render_click()

      show_live
      |> element("#playtest-action-pass-priority")
      |> render_click()

      show_live
      |> element("#playtest-legal-actions button", "Play Bojuka Bog")
      |> render_click()

      assert has_element?(
               show_live,
               "#playtest-action-pass-priority-target-p2-graveyard-0",
               "Target p2 - graveyard 0"
             )

      forged_html =
        render_click(show_live, "apply_playtest_action", %{
          "action-id" => "pass_priority",
          "target-player-id" => "p2",
          "scry-bottom" => "true"
        })

      assert forged_html =~ "That action rejected an unexpected input."

      target_html =
        show_live
        |> element("#playtest-action-pass-priority-target-p2-graveyard-0")
        |> render_click()

      assert target_html =~ "Playtest action applied."
      refute target_html =~ "The playtest action could not be applied."
    end

    test "surfaces unsupported playtester cards as grouped selected-deck blockers", %{
      conn: conn,
      scope: scope
    } do
      catalog_import = playtest_runtime_inputs_fixture()

      %{human_deck: human_deck, opponents: opponents} =
        ready_playtest_table_fixture(scope, catalog_import,
          commander_name: "Unsupported Commander",
          commander_attrs: [oracle_text: "Whenever Unsupported Commander attacks, draw a card."]
        )

      {:ok, show_live, _html} = live(conn, ~p"/decks/#{human_deck.id}")

      for opponent <- opponents do
        show_live
        |> element("#playtest-opponent-#{opponent.id}")
        |> render_click()
      end

      blocked_html = render(show_live)

      assert blocked_html =~ "Selected table is blocked"
      assert blocked_html =~ "Unsupported cards"
      assert blocked_html =~ "Unsupported Commander"

      assert has_element?(
               show_live,
               "#playtest-readiness-blocker-deck-#{human_deck.id}-unsupported-card-capabilities"
             )

      assert has_element?(show_live, "#deck-playtester button[disabled]", "Start playtest")
      refute blocked_html =~ "Catalog insufficient"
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

  defp playtest_runtime_inputs_fixture do
    catalog_import =
      catalog_import_fixture(set_count: 1, selection: Catalog.full_catalog_selection())

    suffix = System.unique_integer([:positive])

    assert {:ok, _ruleset} =
             Mtg.ingest_ruleset_body(
               %{
                 rules_version: "liveview-playtest-rules-#{suffix}",
                 effective_date: ~D[2026-04-17],
                 source_kind: "file",
                 source_uri: "fixture://liveview-playtest-rules"
               },
               @playtest_rules_fixture
             )

    assert {:ok, _banlist_snapshot} =
             Mtg.ingest_banlist_snapshot(
               [
                 format: "commander",
                 source_kind: "manual",
                 source_uri: "fixture://liveview-playtest-banlist",
                 source_version: "liveview-playtest-banlist-#{suffix}",
                 effective_date: ~D[2026-06-02]
               ],
               []
             )

    catalog_import
  end

  defp ready_playtest_table_fixture(scope, catalog_import, opts \\ []) do
    commander_name = Keyword.get(opts, :commander_name, "Grizzly Bears")
    commander_attrs = Keyword.get(opts, :commander_attrs, [])

    commander =
      playtest_oracle_card_fixture(
        catalog_import,
        commander_name,
        "Legendary Creature - Bear",
        Keyword.merge(
          [
            mana_cost: "{1}{U}",
            cmc: 2,
            color_identity: ["U"],
            power: "2",
            toughness: "2"
          ],
          commander_attrs
        )
      )

    island =
      playtest_oracle_card_fixture(catalog_import, "Island", "Basic Land - Island",
        cmc: 0,
        color_identity: []
      )

    human_deck = deck_with_playtest_cards(scope, "Human Ready", commander, [{island, 99}])

    opponents = [
      deck_with_playtest_cards(scope, "Opponent Ready A", commander, [{island, 99}]),
      deck_with_playtest_cards(scope, "Opponent Ready B", commander, [{island, 99}]),
      deck_with_playtest_cards(scope, "Opponent Ready C", commander, [{island, 99}])
    ]

    %{human_deck: human_deck, opponents: opponents}
  end

  defp hidden_opponent_table_fixture(scope, catalog_import) do
    commander =
      playtest_oracle_card_fixture(catalog_import, "Grizzly Bears", "Legendary Creature - Bear",
        mana_cost: "{1}{U}",
        cmc: 2,
        color_identity: ["U", "B"],
        power: "2",
        toughness: "2"
      )

    island =
      playtest_oracle_card_fixture(catalog_import, "Island", "Basic Land - Island",
        cmc: 0,
        color_identity: []
      )

    swamp =
      playtest_oracle_card_fixture(catalog_import, "Swamp", "Basic Land - Swamp",
        cmc: 0,
        color_identity: []
      )

    human_deck = deck_with_playtest_cards(scope, "Human Hidden Probe", commander, [{island, 99}])

    opponents = [
      deck_with_playtest_cards(scope, "Opponent Hidden A", commander, [{swamp, 99}]),
      deck_with_playtest_cards(scope, "Opponent Hidden B", commander, [{swamp, 99}]),
      deck_with_playtest_cards(scope, "Opponent Hidden C", commander, [{swamp, 99}])
    ]

    %{human_deck: human_deck, opponents: opponents}
  end

  defp targeted_playtest_table_fixture(scope, catalog_import) do
    commander =
      playtest_oracle_card_fixture(catalog_import, "Grizzly Bears", "Legendary Creature - Bear",
        mana_cost: "{1}{R}",
        cmc: 2,
        color_identity: ["R"],
        power: "2",
        toughness: "2"
      )

    mountain =
      playtest_oracle_card_fixture(catalog_import, "Mountain", "Basic Land - Mountain",
        cmc: 0,
        color_identity: []
      )

    bolt =
      playtest_oracle_card_fixture(catalog_import, "Lightning Bolt", "Instant",
        mana_cost: "{R}",
        cmc: 1,
        oracle_text: "Lightning Bolt deals 3 damage to any target.",
        color_identity: ["R"]
      )

    human_deck =
      deck_with_playtest_cards(scope, "Human Targeted", commander, [
        {bolt, 1},
        {mountain, 98}
      ])

    opponents = [
      deck_with_playtest_cards(scope, "Opponent Target A", commander, [{mountain, 99}]),
      deck_with_playtest_cards(scope, "Opponent Target B", commander, [{mountain, 99}]),
      deck_with_playtest_cards(scope, "Opponent Target C", commander, [{mountain, 99}])
    ]

    %{human_deck: human_deck, opponents: opponents}
  end

  defp scry_playtest_table_fixture(scope, catalog_import) do
    commander =
      playtest_oracle_card_fixture(catalog_import, "Grizzly Bears", "Legendary Creature - Bear",
        mana_cost: "{1}{G}{U}",
        cmc: 3,
        color_identity: ["G", "U"],
        power: "2",
        toughness: "2"
      )

    island =
      playtest_oracle_card_fixture(catalog_import, "Island", "Basic Land - Island",
        cmc: 0,
        color_identity: []
      )

    temple =
      playtest_oracle_card_fixture(catalog_import, "Temple of Mystery", "Land",
        cmc: 0,
        color_identity: ["G", "U"],
        keywords: ["Scry"],
        layout: "normal",
        oracle_text:
          "This land enters tapped.\nWhen this land enters, scry 1. (Look at the top card of your library. You may put that card on the bottom.)\n{T}: Add {G} or {U}."
      )

    human_deck =
      deck_with_playtest_cards(scope, "Human Scry", commander, [
        {temple, 1},
        {island, 98}
      ])

    opponents = [
      deck_with_playtest_cards(scope, "Opponent Scry A", commander, [{island, 99}]),
      deck_with_playtest_cards(scope, "Opponent Scry B", commander, [{island, 99}]),
      deck_with_playtest_cards(scope, "Opponent Scry C", commander, [{island, 99}])
    ]

    %{human_deck: human_deck, opponents: opponents}
  end

  defp shock_land_playtest_table_fixture(scope, catalog_import) do
    commander =
      playtest_oracle_card_fixture(catalog_import, "Grizzly Bears", "Legendary Creature - Bear",
        mana_cost: "{1}{W}{U}",
        cmc: 3,
        color_identity: ["W", "U"],
        power: "2",
        toughness: "2"
      )

    island =
      playtest_oracle_card_fixture(catalog_import, "Island", "Basic Land - Island",
        cmc: 0,
        color_identity: []
      )

    hallowed_fountain =
      playtest_oracle_card_fixture(catalog_import, "Hallowed Fountain", "Land — Plains Island",
        cmc: 0,
        color_identity: ["W", "U"],
        layout: "normal",
        oracle_text:
          "({T}: Add {W} or {U}.)\nAs this land enters, you may pay 2 life. If you don't, it enters tapped."
      )

    human_deck =
      deck_with_playtest_cards(scope, "Human Shock Land", commander, [
        {hallowed_fountain, 1},
        {island, 98}
      ])

    opponents = [
      deck_with_playtest_cards(scope, "Opponent Shock A", commander, [{island, 99}]),
      deck_with_playtest_cards(scope, "Opponent Shock B", commander, [{island, 99}]),
      deck_with_playtest_cards(scope, "Opponent Shock C", commander, [{island, 99}])
    ]

    %{human_deck: human_deck, opponents: opponents}
  end

  defp bojuka_playtest_table_fixture(scope, catalog_import) do
    commander =
      playtest_oracle_card_fixture(catalog_import, "Grizzly Bears", "Legendary Creature - Bear",
        mana_cost: "{1}{B}",
        cmc: 2,
        color_identity: ["B"],
        power: "2",
        toughness: "2"
      )

    swamp =
      playtest_oracle_card_fixture(catalog_import, "Swamp", "Basic Land - Swamp",
        cmc: 0,
        color_identity: []
      )

    bojuka =
      playtest_oracle_card_fixture(catalog_import, "Bojuka Bog", "Land",
        cmc: 0,
        color_identity: ["B"],
        layout: "normal",
        oracle_text:
          "This land enters tapped.\nWhen this land enters, exile target player's graveyard.\n{T}: Add {B}."
      )

    human_deck =
      deck_with_playtest_cards(scope, "Human Bojuka", commander, [
        {bojuka, 1},
        {swamp, 98}
      ])

    opponents = [
      deck_with_playtest_cards(scope, "Opponent Bojuka A", commander, [{swamp, 99}]),
      deck_with_playtest_cards(scope, "Opponent Bojuka B", commander, [{swamp, 99}]),
      deck_with_playtest_cards(scope, "Opponent Bojuka C", commander, [{swamp, 99}])
    ]

    %{human_deck: human_deck, opponents: opponents}
  end

  defp voltaic_key_playtest_table_fixture(scope, catalog_import) do
    commander =
      playtest_oracle_card_fixture(catalog_import, "Grizzly Bears", "Legendary Creature - Bear",
        mana_cost: "{1}{U}",
        cmc: 2,
        color_identity: ["U"],
        power: "2",
        toughness: "2"
      )

    island =
      playtest_oracle_card_fixture(catalog_import, "Island", "Basic Land - Island",
        cmc: 0,
        color_identity: []
      )

    sol_ring =
      playtest_oracle_card_fixture(catalog_import, "Sol Ring", "Artifact",
        mana_cost: "{1}",
        cmc: 1,
        color_identity: [],
        oracle_text: "{T}: Add {C}{C}."
      )

    voltaic_key =
      playtest_oracle_card_fixture(catalog_import, "Voltaic Key", "Artifact",
        mana_cost: "{1}",
        cmc: 1,
        color_identity: [],
        layout: "normal",
        oracle_text: "{1}, {T}: Untap target artifact."
      )

    human_deck =
      deck_with_playtest_cards(scope, "Human Voltaic Key", commander, [
        {voltaic_key, 1},
        {sol_ring, 1},
        {island, 97}
      ])

    opponents = [
      deck_with_playtest_cards(scope, "Opponent Voltaic A", commander, [{island, 99}]),
      deck_with_playtest_cards(scope, "Opponent Voltaic B", commander, [{island, 99}]),
      deck_with_playtest_cards(scope, "Opponent Voltaic C", commander, [{island, 99}])
    ]

    %{human_deck: human_deck, opponents: opponents}
  end

  defp seed_with_opening_hand_card!(scope, human_deck, opponents, card_name) do
    seed_with_opening_hand_cards!(scope, human_deck, opponents, [card_name], 500)
  end

  defp seed_with_opening_hand_cards!(scope, human_deck, opponents, card_names, max_index \\ 2_000) do
    opponent_ids = Enum.map(opponents, & &1.id)

    Enum.find_value(0..max_index, fn index ->
      seed = "liveview-scry-seed-#{index}"

      if opening_hand_contains_cards?(scope, human_deck.id, opponent_ids, seed, card_names),
        do: seed
    end) || flunk("expected to find an opening-hand seed for #{Enum.join(card_names, ", ")}")
  end

  defp opening_hand_contains_cards?(scope, human_deck_id, opponent_ids, seed, card_names) do
    with {:ok, request} <-
           Decks.build_playtest_request(scope, human_deck_id, opponent_ids, seed: seed),
         {:ok, state} <- Decks.start_playtest_session(scope, request) do
      hand_names =
        state.game.players["p1"].zones.hand
        |> Enum.map(& &1.name)
        |> MapSet.new()

      Enum.all?(card_names, &MapSet.member?(hand_names, &1))
    else
      _result -> false
    end
  end

  defp first_playtest_action_id!(live, label) do
    pattern =
      Regex.compile!(
        "<button[^>]*phx-value-action-id=\"([^\"]+)\"[^>]*>.*?#{Regex.escape(label)}.*?</button>",
        "s"
      )

    case Regex.run(pattern, render(live)) do
      [_, action_id] -> action_id
      _missing -> flunk("expected to find a playtest action button for #{label}")
    end
  end

  defp playtest_oracle_card_fixture(catalog_import, name, type_line, opts) do
    catalog_oracle_card_fixture(%{
      catalog_import: catalog_import,
      name: name,
      payload: %{
        "name" => name,
        "type_line" => type_line,
        "mana_cost" => Keyword.get(opts, :mana_cost),
        "cmc" => Keyword.get(opts, :cmc, 0),
        "oracle_text" => Keyword.get(opts, :oracle_text, ""),
        "keywords" => Keyword.get(opts, :keywords, []),
        "layout" => Keyword.get(opts, :layout, "normal"),
        "color_identity" => Keyword.get(opts, :color_identity, []),
        "legalities" => %{"commander" => "legal"},
        "power" => Keyword.get(opts, :power),
        "toughness" => Keyword.get(opts, :toughness)
      }
    })
  end

  defp deck_with_playtest_cards(scope, name, commander, entries) do
    deck = deck_fixture(scope, name: name, format: "commander")
    assert {:ok, _commander} = Decks.add_commander(scope, deck, %{oracle_card_id: commander.id})

    Enum.each(entries, fn {oracle_card, quantity} ->
      deck_entry_fixture(scope,
        deck: deck,
        oracle_card: oracle_card,
        section: "mainboard",
        quantity: quantity
      )
    end)

    deck
  end

  defp assert_upload_rejected(conn, deck, name, content, expected_text) do
    {:ok, show_live, _html} = live(conn, ~p"/decks/#{deck.id}")

    upload =
      file_input(show_live, "#deck-import-upload-form", :deck_import_file, [
        %{name: name, content: content, type: "text/plain"}
      ])

    upload_result =
      try do
        render_upload(upload, name)
      rescue
        _error -> render(show_live)
      end

    submit_html =
      show_live
      |> form("#deck-import-upload-form", deck_import_upload: %{mode: "merge_add"})
      |> render_submit()

    assert upload_result_text(upload_result) =~ expected_text or submit_html =~ expected_text
  end

  defp upload_result_text({:error, errors}) do
    errors
    |> List.flatten()
    |> Enum.map_join(" ", fn
      :too_large -> "Deck import files must be 128 KB or smaller."
      :not_accepted -> "Upload a .txt, .dec, .deck, or .list deck-list file."
      value -> inspect(value)
    end)
  end

  defp upload_result_text(value) when is_binary(value), do: value
  defp upload_result_text(value), do: inspect(value)
end
