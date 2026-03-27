defmodule GrimoireWeb.CatalogLiveTest do
  use GrimoireWeb.ConnCase

  import Phoenix.LiveViewTest

  import Grimoire.CatalogFixtures

  setup :register_and_log_in_user

  test "shows a not-synced state before any import has run", %{conn: conn} do
    {:ok, _live, html} = live(conn, ~p"/catalog/mtg/cards")

    assert html =~ "Catalog not ready yet"
    assert html =~ "mix catalog.bootstrap mtg"
    assert html =~ "mix catalog.sync mtg"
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
    assert html =~ "2 printings"
    assert html =~ "Instant"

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
    assert detail_html =~ "Featured gameplay print"
    assert detail_html =~ "Other printings"
    assert detail_html =~ "Jumpstart"

    assert {:ok, form_live, form_html} =
             detail_live
             |> element("a[href*='00000000-0000-0000-0000-000000000146']", "Add this print")
             |> render_click()
             |> follow_redirect(
               conn,
               ~p"/cards/new?#{%{catalog_print_id: "00000000-0000-0000-0000-000000000146"}}"
             )

    assert form_html =~ "Catalog print"

    assert {:ok, collection_live, collection_html} =
             form_live
             |> form("#card-form",
               card: %{
                 catalog_print_id: "00000000-0000-0000-0000-000000000146",
                 quantity: 3,
                 condition: "near_mint",
                 notes: "binder row 2"
               }
             )
             |> render_submit()
             |> follow_redirect(conn, ~p"/cards")

    assert collection_html =~ "Card created successfully"
    assert collection_html =~ "Lightning Bolt"
    assert has_element?(collection_live, "#cards")
  end

  test "updates search results as the query changes", %{conn: conn} do
    synced_catalog_fixture()

    {:ok, search_live, _html} = live(conn, ~p"/catalog/mtg/cards")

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
    assert html =~ "Standard-family printings"
    assert html =~ "Other printings"
    assert html =~ "Jumpstart"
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
end
