defmodule GrimoireWeb.CatalogLiveTest do
  use GrimoireWeb.ConnCase

  import Grimoire.AccountsFixtures
  import Phoenix.LiveViewTest

  alias Grimoire.Catalog
  alias Grimoire.Catalog.{CatalogSet, Import, OracleCard, Print}
  alias Grimoire.Repo

  import Grimoire.CatalogFixtures

  setup do
    previous_catalog_live_config =
      Application.get_env(:grimoire, GrimoireWeb.CatalogLive.Index, [])

    Repo.delete_all(Print)
    Repo.delete_all(OracleCard)
    Repo.delete_all(CatalogSet)
    Repo.delete_all(Import)

    on_exit(fn ->
      Application.put_env(:grimoire, GrimoireWeb.CatalogLive.Index, previous_catalog_live_config)
    end)

    :ok
  end

  setup :register_and_log_in_user

  test "shows a not-synced state before any import has run", %{conn: conn} do
    {:ok, _live, html} = live(conn, ~p"/catalog/mtg/cards")

    assert html =~ "Catalog not ready yet"
    assert html =~ "docker compose --profile catalog run --rm catalog-bootstrap"
    assert html =~ "docker compose --profile catalog run --rm catalog-sync"
    assert html =~ "mix catalog.bootstrap mtg"
  end

  test "browses Oracle cards immediately when the catalog is ready", %{conn: conn} do
    synced_catalog_fixture()

    {:ok, _live, html} = live(conn, ~p"/catalog/mtg/cards")

    assert html =~ "Browse cards"
    assert html =~ "Lightning Strike"
    assert html =~ "Lightning Bolt"
  end

  test "searches Oracle cards and adds a catalog-backed MTG card from a selected print", %{
    conn: conn
  } do
    synced_catalog_fixture()

    {:ok, search_live, _html} = live(conn, ~p"/catalog/mtg/cards")

    search_live
    |> form("#catalog-search-form", search: %{q: "lightning bolt"})
    |> render_submit()

    assert_patch(search_live, ~p"/catalog/mtg/cards?#{%{q: "lightning bolt"}}")

    html = render(search_live)
    assert html =~ "Lightning Bolt"
    assert html =~ "2 total"
    assert html =~ "Colors"
    assert html =~ "Prints"

    assert {:ok, detail_live, detail_html} =
             search_live
             |> element("#catalog-0")
             |> render_click()
             |> follow_redirect(
               conn,
               ~p"/catalog/mtg/cards/10000000-0000-0000-0000-000000000001?#{%{q: "lightning bolt"}}"
             )

    assert detail_html =~ "Oracle text"
    assert detail_html =~ "Lightning Bolt deals 3 damage to any target."
    assert detail_html =~ "Legality"
    assert detail_html =~ "Pioneer"
    assert detail_html =~ "Prints"
    assert detail_html =~ "Colors"
    assert detail_html =~ "Jumpstart"
    refute detail_html =~ "Featured gameplay print"
    refute detail_html =~ "Oracle card"
    refute detail_html =~ "Review this printing and add it to your collection."

    assert {:ok, print_live, print_html} =
             detail_live
             |> element("a.catalog-print-row", "Magic 2011")
             |> render_click()
             |> follow_redirect(
               conn,
               ~p"/catalog/mtg/prints/00000000-0000-0000-0000-000000000146?#{%{q: "lightning bolt"}}"
             )

    assert print_html =~ "Magic 2011"
    assert print_html =~ "Add this print"
    refute print_html =~ "Print image"

    print_live
    |> element(
      "a[data-phx-link='patch'][href*='add_print=true'][href*='catalog_print_id=00000000-0000-0000-0000-000000000146']",
      "Add this print"
    )
    |> render_click()

    assert_patch(
      print_live,
      ~p"/catalog/mtg/prints/00000000-0000-0000-0000-000000000146?#{%{q: "lightning bolt", add_print: "true", catalog_print_id: "00000000-0000-0000-0000-000000000146"}}"
    )

    form_html = render(print_live)
    assert form_html =~ "Catalog print"
    assert has_element?(print_live, "#add-print-modal")

    print_live
    |> form("#card-form",
      card: %{
        catalog_print_id: "00000000-0000-0000-0000-000000000146",
        quantity: 3,
        finish: "nonfoil",
        condition: "near_mint",
        notes: "binder row 2"
      }
    )
    |> render_submit()

    assert_patch(
      print_live,
      ~p"/catalog/mtg/prints/00000000-0000-0000-0000-000000000146?#{%{q: "lightning bolt"}}"
    )

    collection_html = render(print_live)
    assert collection_html =~ "Card created successfully"
    assert collection_html =~ "Lightning Bolt"
    refute has_element?(print_live, "#add-print-modal")
  end

  test "updates search results as the query changes", %{conn: conn} do
    synced_catalog_fixture()

    {:ok, search_live, html} = live(conn, ~p"/catalog/mtg/cards")

    assert html =~ ~s(phx-debounce="650")

    search_live
    |> form("#catalog-search-form", search: %{q: "lighning bolt"})
    |> render_change()

    assert_patch(search_live, ~p"/catalog/mtg/cards?#{%{q: "lighning bolt"}}")
    assert render(search_live) =~ "Lightning Bolt"
  end

  test "search results hide art-series Oracle concepts and keep the gameplay card", %{conn: conn} do
    import = synced_catalog_fixture()

    catalog_oracle_card_fixture(%{
      catalog_import: import,
      id: "10000000-0000-0000-0000-000000000099",
      name: "Lightning Bolt",
      face_names: ["Lightning Bolt"],
      featured_print_id: "00000000-0000-0000-0000-000000000199",
      print_count: 1,
      standard_family_print_count: 1,
      payload: %{
        "name" => "Lightning Bolt",
        "layout" => "art_series",
        "set_type" => "art_series",
        "type_line" => "Card // Card"
      }
    })

    {:ok, search_live, _html} = live(conn, ~p"/catalog/mtg/cards")

    search_live
    |> form("#catalog-search-form", search: %{q: "lightning bolt"})
    |> render_change()

    assert_patch(search_live, ~p"/catalog/mtg/cards?#{%{q: "lightning bolt"}}")

    html = render(search_live)
    assert html =~ "Lightning Bolt"
    refute html =~ "Card // Card"
  end

  test "renders an Oracle-card detail page with grouped printings", %{conn: conn} do
    synced_catalog_fixture()

    {:ok, _live, html} = live(conn, ~p"/catalog/mtg/cards/10000000-0000-0000-0000-000000000001")

    assert html =~ "Lightning Bolt"
    assert html =~ "Oracle text"
    assert html =~ "Instant"
    assert html =~ "Prints"
    assert html =~ "Jumpstart"
    assert html =~ "Colors"
    refute html =~ "Standard-family"
    refute html =~ "Other printings"
  end

  test "concept detail offers add this print when the current print is already confirmed", %{
    conn: conn
  } do
    synced_catalog_fixture()

    oracle_card = Catalog.get_mtg_oracle_card!("10000000-0000-0000-0000-000000000001")

    {:ok, _live, html} = live(conn, ~p"/catalog/mtg/cards/#{oracle_card.id}")

    assert html =~ "Add this print"
    assert html =~ "Jumpstart"

    assert html =~
             ~s(href="/catalog/mtg/cards/#{oracle_card.id}?add_print=true&amp;catalog_print_id=#{oracle_card.featured_print_id}")
  end

  test "multi-face Oracle-card detail supports switching faces", %{conn: conn} do
    synced_catalog_fixture()

    {:ok, live_view, html} =
      live(conn, ~p"/catalog/mtg/cards/10000000-0000-0000-0000-000000000003")

    assert html =~ "Delver of Secrets"
    assert html =~ "Insectile Aberration"

    html =
      live_view
      |> element("#oracle-face-selector button", "Insectile Aberration")
      |> render_click()

    assert html =~ "Flying"
    assert html =~ "Creature — Human Insect"
  end

  test "rarity filters toggle cleanly when clicked twice", %{conn: conn} do
    synced_catalog_fixture()

    {:ok, live_view, _html} = live(conn, ~p"/catalog/mtg/cards")

    live_view
    |> element("button[phx-click='toggle_filters']")
    |> render_click()

    assert has_element?(live_view, "#catalog-filter-panel")

    live_view
    |> element("button[phx-click='toggle_rarity']", "Common")
    |> render_click()

    assert_patch(live_view, ~p"/catalog/mtg/cards?#{%{rarities: ["common"]}}")

    live_view
    |> element("button[phx-click='toggle_rarity']", "Common")
    |> render_click()

    assert_patch(live_view, ~p"/catalog/mtg/cards")
  end

  test "filter chips can be removed and clear filters resets the active filter state", %{
    conn: conn
  } do
    synced_catalog_fixture()

    {:ok, live_view, _html} =
      live(conn, ~p"/catalog/mtg/cards?#{%{sets: ["M11"], rarities: ["common"]}}")

    assert has_element?(live_view, "a", "Magic 2011")
    assert has_element?(live_view, "a", "Common")

    live_view
    |> element("a[data-phx-link='patch']", "Magic 2011")
    |> render_click()

    assert_patch(live_view, ~p"/catalog/mtg/cards?#{%{rarities: ["common"]}}")

    live_view
    |> element("a[data-phx-link='patch']", "Clear filters")
    |> render_click()

    assert_patch(live_view, ~p"/catalog/mtg/cards")
  end

  test "print rows navigate to the dedicated print detail page", %{conn: conn} do
    synced_catalog_fixture()

    {:ok, detail_live, _html} =
      live(conn, ~p"/catalog/mtg/cards/10000000-0000-0000-0000-000000000001")

    assert {:ok, _print_live, print_html} =
             detail_live
             |> element("a.catalog-print-row", "Magic 2011")
             |> render_click()
             |> follow_redirect(
               conn,
               ~p"/catalog/mtg/prints/00000000-0000-0000-0000-000000000146"
             )

    assert print_html =~ "Magic 2011"
    refute print_html =~ "Print image"
  end

  test "print detail keeps add this print copy and market prices visible during reidentification",
       %{
         conn: conn
       } do
    import = catalog_import_fixture(%{set_count: 1})

    oracle_card =
      catalog_oracle_card_fixture(%{
        catalog_import: import,
        id: "50000000-0000-0000-0000-000000000501",
        name: "Lightning Bolt",
        featured_print_id: "50000000-0000-0000-0000-000000000511"
      })

    catalog_set =
      catalog_set_fixture(%{
        catalog_import: import,
        code: "M11",
        name: "Magic 2011",
        set_type: "core",
        released_at: ~D[2010-07-16]
      })

    catalog_print =
      catalog_print_fixture(%{
        catalog_import: import,
        catalog_set: catalog_set,
        oracle_card: oracle_card,
        id: "50000000-0000-0000-0000-000000000511",
        set_code: "M11",
        set_name: "Magic 2011",
        collector_number: "146",
        released_at: ~D[2010-07-16],
        prices: %{
          "usd" => "1.23",
          "usd_foil" => "2.34",
          "usd_etched" => nil,
          "eur" => "1.10",
          "eur_foil" => "2.05",
          "tix" => "0.12"
        }
      })

    catalog_print_id = catalog_print.id
    return_to_card_id = Ecto.UUID.generate()

    {:ok, _live, html} =
      live(
        conn,
        ~p"/catalog/mtg/prints/#{catalog_print_id}?#{%{return_to: "show", return_to_card_id: return_to_card_id}}"
      )

    assert html =~ "Add this print"
    refute html =~ "Use this print"
    assert html =~ "Magic 2011"
    assert html =~ "Market prices"

    assert html =~
             ~s(href="/cards/#{return_to_card_id}/edit?catalog_print_id=#{catalog_print_id}&amp;return_to=show")
  end

  test "pack print detail forwards normalized return state into the add-card form", %{conn: conn} do
    synced_catalog_fixture()

    {:ok, detail_live, detail_html} =
      live(
        conn,
        ~p"/catalog/mtg/prints/00000000-0000-0000-0000-000000000146?#{%{acquisition_context: "pack", sets: ["", "m11", "M11"], q: " lightning bolt "}}"
      )

    assert detail_html =~ "Add this pack card"

    detail_live
    |> element("a", "Add this pack card")
    |> render_click()

    assert_patch(
      detail_live,
      ~p"/catalog/mtg/prints/00000000-0000-0000-0000-000000000146?#{%{acquisition_context: "pack", sets: ["M11"], q: "lightning bolt", add_print: "true", catalog_print_id: "00000000-0000-0000-0000-000000000146"}}"
    )

    form_html = render(detail_live)
    assert form_html =~ "Catalog print"
    assert has_element?(detail_live, "#add-print-modal")
  end

  test "print detail shows a flavor-name line when the active print uses one", %{conn: conn} do
    import = catalog_import_fixture(%{set_count: 1})

    oracle_card =
      catalog_oracle_card_fixture(%{
        catalog_import: import,
        id: "30000000-0000-0000-0000-000000000451",
        name: "Acidic Slime",
        featured_print_id: "30000000-0000-0000-0000-000000000461"
      })

    catalog_set =
      catalog_set_fixture(%{
        catalog_import: import,
        code: "TMC",
        name: "Teenage Mutant Ninja Turtles x Magic",
        set_type: "memorabilia",
        released_at: ~D[2026-03-06]
      })

    catalog_print_fixture(%{
      catalog_import: import,
      catalog_set: catalog_set,
      oracle_card: oracle_card,
      id: "30000000-0000-0000-0000-000000000461",
      set_code: "TMC",
      set_name: "Teenage Mutant Ninja Turtles x Magic",
      collector_number: "48",
      rarity: "uncommon",
      released_at: ~D[2026-03-06],
      flavor_name: "Marauding Mutagen"
    })

    {:ok, _live, html} =
      live(conn, ~p"/catalog/mtg/prints/30000000-0000-0000-0000-000000000461")

    assert html =~ "Printed as Marauding Mutagen"
  end

  test "print detail localizes release dates and shows only the locale-selected market currency",
       %{
         conn: conn
       } do
    user = user_fixture(%{preferred_locale: "en-GB"})

    import = catalog_import_fixture(%{set_count: 1})

    oracle_card =
      catalog_oracle_card_fixture(%{
        catalog_import: import,
        id: "50000000-0000-0000-0000-000000000501",
        name: "Lightning Bolt",
        featured_print_id: "50000000-0000-0000-0000-000000000511"
      })

    catalog_set =
      catalog_set_fixture(%{
        catalog_import: import,
        code: "M11",
        name: "Magic 2011",
        set_type: "core",
        released_at: ~D[2010-07-16]
      })

    catalog_print_fixture(%{
      catalog_import: import,
      catalog_set: catalog_set,
      oracle_card: oracle_card,
      id: "50000000-0000-0000-0000-000000000511",
      set_code: "M11",
      set_name: "Magic 2011",
      collector_number: "146",
      released_at: ~D[2010-07-16],
      prices: %{
        "usd" => "1.23",
        "usd_foil" => "2.34",
        "usd_etched" => nil,
        "eur" => "1.10",
        "eur_foil" => "2.05",
        "tix" => "0.12"
      }
    })

    {:ok, _live, html} =
      conn
      |> log_in_user(user)
      |> live(~p"/catalog/mtg/prints/50000000-0000-0000-0000-000000000511")

    assert html =~ "16 Jul 2010"
    assert html =~ "€1.10"
    assert html =~ "Market prices"
    assert html =~ "border-t border-base-300"
    refute html =~ "US$1.23"
    refute html =~ "TIX"
  end

  test "detail pages group local print variations under a base print and note the variant detail",
       %{
         conn: conn
       } do
    import = catalog_import_fixture(%{set_count: 1})

    oracle_card =
      catalog_oracle_card_fixture(%{
        catalog_import: import,
        id: "30000000-0000-0000-0000-000000000401",
        name: "Diplomatic Relations",
        featured_print_id: "30000000-0000-0000-0000-000000000411"
      })

    catalog_set =
      catalog_set_fixture(%{
        catalog_import: import,
        code: "EOE",
        name: "Edge of Eternities",
        set_type: "expansion",
        released_at: ~D[2025-08-01]
      })

    base_print =
      catalog_print_fixture(%{
        catalog_import: import,
        catalog_set: catalog_set,
        oracle_card: oracle_card,
        id: "30000000-0000-0000-0000-000000000411",
        set_code: "EOE",
        set_name: "Edge of Eternities",
        collector_number: "177",
        rarity: "common",
        released_at: ~D[2025-08-01]
      })

    catalog_print_fixture(%{
      catalog_import: import,
      catalog_set: catalog_set,
      oracle_card: oracle_card,
      id: "30000000-0000-0000-0000-000000000412",
      set_code: "EOE",
      set_name: "Edge of Eternities",
      collector_number: "177†",
      rarity: "common",
      released_at: ~D[2026-03-21],
      is_variation: true,
      variation_of_print_id: base_print.id,
      variation_root_print_id: base_print.id
    })

    {:ok, _oracle_live, oracle_html} =
      live(conn, ~p"/catalog/mtg/cards/30000000-0000-0000-0000-000000000401")

    assert oracle_html =~ "Prints"
    assert oracle_html =~ "Variant"
    assert oracle_html =~ "177†"

    {:ok, _print_live, print_html} =
      live(conn, ~p"/catalog/mtg/prints/30000000-0000-0000-0000-000000000412")

    assert print_html =~ "This print is a variant of another local print."
    assert print_html =~ "177†"
    assert print_html =~ "Variant"
    assert print_html =~ "data-related=\"true\""
    assert print_html =~ "data-selected=\"true\""
  end
end
