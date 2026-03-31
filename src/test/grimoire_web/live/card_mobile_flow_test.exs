defmodule GrimoireWeb.CardMobileFlowTest do
  use GrimoireWeb.ConnCase

  import Phoenix.LiveViewTest

  alias Grimoire.Instrumentation
  alias Grimoire.Instrumentation.ProductEvent

  import Grimoire.CatalogFixtures
  import Grimoire.CollectionFixtures

  setup :register_and_log_in_user

  test "collection home exposes mobile add contexts and records pack selection", %{
    conn: conn,
    scope: scope
  } do
    synced_catalog_fixture()
    conn = mobile_conn(conn)

    {:ok, collection_live, html} = live(conn, ~p"/cards")

    assert html =~ "Single-card add"
    assert html =~ "Pack add"
    assert html =~ "Review highest value"

    assert {:ok, _catalog_live, catalog_html} =
             collection_live
             |> element("button[phx-click='choose_add_context']", "Pack add")
             |> render_click()
             |> follow_redirect(conn, ~p"/catalog/mtg/cards?#{%{acquisition_context: "pack"}}")

    assert catalog_html =~ "Pack add"
    assert catalog_html =~ "Opened set"

    assert %ProductEvent{} =
             event =
             hd(
               Instrumentation.list_product_events(
                 scope,
                 event_name: :collection_add_context_selected,
                 limit: 5
               )
             )

    assert event.event_name == :collection_add_context_selected
    assert event.acquisition_context == :pack
    assert event.device_class == :mobile
  end

  test "pack add narrows the catalog by set and still lands on the full collection form", %{
    conn: conn,
    scope: scope
  } do
    synced_catalog_fixture()
    conn = mobile_conn(conn)

    {:ok, pack_live, html} = live(conn, ~p"/catalog/mtg/cards?#{%{acquisition_context: "pack"}}")

    assert html =~ "Pack add"
    assert html =~ "Choose the opened set"
    refute has_element?(pack_live, "#catalog-results article")

    pack_live
    |> form("#pack-add-context-form", pack: %{set_code: "M11"})
    |> render_change()

    assert_patch(
      pack_live,
      ~p"/catalog/mtg/cards?#{%{acquisition_context: "pack", sets: ["M11"]}}"
    )

    pack_live
    |> form("#catalog-search-form", search: %{q: "lightning bolt"})
    |> render_change()

    assert_patch(
      pack_live,
      ~p"/catalog/mtg/cards?#{%{acquisition_context: "pack", sets: ["M11"], q: "lightning bolt"}}"
    )

    assert render(pack_live) =~ "Lightning Bolt"

    assert {:ok, detail_live, detail_html} =
             pack_live
             |> element("#catalog-0")
             |> render_click()
             |> follow_redirect(
               conn,
               ~p"/catalog/mtg/cards/10000000-0000-0000-0000-000000000001?#{%{acquisition_context: "pack", sets: ["M11"], q: "lightning bolt"}}"
             )

    assert detail_html =~ "Add this pack card"

    assert {:ok, _form_live, form_html} =
             detail_live
             |> element(
               "a[href*='catalog_print_id=00000000-0000-0000-0000-000000000146'][href*='acquisition_context=pack']",
               "Add this pack card"
             )
             |> render_click()
             |> follow_redirect(
               conn,
               ~p"/cards/new?#{%{catalog_print_id: "00000000-0000-0000-0000-000000000146", acquisition_context: "pack"}}"
             )

    assert form_html =~ "Pack add"
    assert form_html =~ "Catalog print"
    assert form_html =~ "Finish"
    assert form_html =~ "Condition"
    assert form_html =~ "Quantity"

    assert %ProductEvent{} =
             event =
             hd(
               Instrumentation.list_product_events(
                 scope,
                 event_name: :pack_set_selected,
                 limit: 5
               )
             )

    assert event.event_name == :pack_set_selected
    assert event.device_class == :mobile
    assert event.metadata["set_code"] == "M11"
  end

  test "mobile collection maintenance records value engagement and repeat maintenance saves", %{
    conn: conn,
    scope: scope
  } do
    catalog_print =
      catalog_print_fixture(%{
        id: "90000000-0000-0000-0000-000000000911",
        name: "Arcane Signet",
        set_code: "CMM",
        set_name: "Commander Masters",
        collector_number: "222",
        prices: %{
          "usd" => "1.50",
          "usd_foil" => nil,
          "usd_etched" => nil,
          "eur" => nil,
          "eur_foil" => nil,
          "tix" => nil
        }
      })

    card =
      mtg_card_fixture(scope, %{
        catalog_print: catalog_print,
        quantity: 2,
        finish: "nonfoil",
        condition: "near_mint",
        notes: "binder"
      })

    conn = mobile_conn(conn)

    {:ok, index_live, html} = live(conn, ~p"/cards")

    assert html =~ "Collection value"

    assert %ProductEvent{} =
             overview_event =
             hd(
               Instrumentation.list_product_events(
                 scope,
                 event_name: :value_surface_engaged,
                 limit: 5
               )
             )

    assert overview_event.event_name == :value_surface_engaged
    assert overview_event.value_intent == :collection_overview
    assert overview_event.device_class == :mobile

    index_live
    |> element("button[phx-click='sort'][phx-value-sort='value_desc']", "Highest value")
    |> render_click()

    assert_patch(index_live, ~p"/cards?#{%{sort: "value_desc"}}")

    assert %ProductEvent{} =
             sort_event =
             Instrumentation.list_product_events(scope,
               event_name: :value_surface_engaged,
               limit: 5
             )
             |> Enum.find(&(&1.value_intent == :highest_value_sort))

    assert sort_event.event_name == :value_surface_engaged
    assert sort_event.value_intent == :highest_value_sort
    assert sort_event.device_class == :mobile

    assert {:ok, form_live, _form_html} =
             index_live
             |> element("a", "Edit")
             |> render_click()
             |> follow_redirect(conn, ~p"/cards/#{card.id}/edit")

    assert {:ok, _index_live, index_html} =
             form_live
             |> form("#card-form",
               card: %{
                 catalog_print_id: catalog_print.id,
                 quantity: 3,
                 finish: "nonfoil",
                 condition: "light_played",
                 notes: "phone shelf"
               }
             )
             |> render_submit()
             |> follow_redirect(conn, ~p"/cards")

    assert index_html =~ "Card updated successfully"

    assert %ProductEvent{} =
             maintenance_event =
             hd(
               Instrumentation.list_product_events(
                 scope,
                 event_name: :repeat_maintenance_saved,
                 limit: 5
               )
             )

    assert maintenance_event.event_name == :repeat_maintenance_saved
    assert maintenance_event.device_class == :mobile
    assert is_binary(maintenance_event.metadata["card_id"])
    assert maintenance_event.metadata["catalog_print_id"] == catalog_print.id
    assert maintenance_event.metadata["quantity"] == 3
  end

  defp mobile_conn(conn) do
    put_connect_params(conn, %{"device_class" => "mobile", "viewport_width" => "390"})
  end
end
