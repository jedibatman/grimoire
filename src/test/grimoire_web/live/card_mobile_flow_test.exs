defmodule GrimoireWeb.CardMobileFlowTest do
  use GrimoireWeb.ConnCase

  import Phoenix.LiveViewTest

  alias Grimoire.Analytics.Snapshot
  alias Grimoire.Instrumentation
  alias Grimoire.Instrumentation.ProductEvent
  alias Grimoire.Repo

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

  test "pack add keeps set-scoped return state on the full collection form", %{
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

    detail_live
    |> element("a", "Add this pack card")
    |> render_click()

    assert_patch(
      detail_live,
      ~p"/catalog/mtg/cards/10000000-0000-0000-0000-000000000001?#{%{acquisition_context: "pack", sets: ["M11"], q: "lightning bolt", add_print: "true", catalog_print_id: "00000000-0000-0000-0000-000000000146"}}"
    )

    form_html = render(detail_live)
    assert form_html =~ "Pack add"
    assert form_html =~ "Catalog print"
    assert form_html =~ "Finish"
    assert form_html =~ "Condition"
    assert form_html =~ "Quantity"
    assert form_html =~ "Save and add another"
    assert has_element?(detail_live, "#add-print-modal")
    assert_quantity_value(detail_live, 1)
    assert_selected_finish(detail_live, "nonfoil", "Nonfoil")
    assert_selected_condition(detail_live, "near_mint", "Near Mint")

    assert has_element?(
             detail_live,
             "a[data-phx-link='patch']",
             "Cancel"
           )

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

  test "save and add another returns to the opened set, clears q, and refreshes diagnostics", %{
    conn: conn,
    scope: scope
  } do
    synced_catalog_fixture()
    conn = mobile_conn(conn)

    {:ok, form_live, _form_html} =
      conn
      |> live(
        ~p"/cards/new?#{%{catalog_print_id: "00000000-0000-0000-0000-000000000146", acquisition_context: "pack", sets: ["M11"], q: "lightning bolt"}}"
      )

    upload =
      file_input(form_live, "#card-form", :condition_assist, [
        upload_fixture("condition_assist_card.jpg", "image/jpeg")
      ])

    assert render_upload(upload, "condition_assist_card.jpg") =~ "Research photo staged"

    submit_result =
      form_live
      |> form("#card-form",
        card: %{
          catalog_print_id: "00000000-0000-0000-0000-000000000146",
          quantity: 2,
          finish: "nonfoil",
          condition: "near_mint",
          notes: "pack lane"
        }
      )
      |> render_submit(%{"save_mode" => "save_and_add_another"})

    assert {:error, {:live_redirect, %{to: path}}} = submit_result
    assert path == ~p"/catalog/mtg/cards?#{%{acquisition_context: "pack", sets: ["M11"]}}"

    assert {:ok, _catalog_live, catalog_html} =
             follow_redirect(
               submit_result,
               conn,
               ~p"/catalog/mtg/cards?#{%{acquisition_context: "pack", sets: ["M11"]}}"
             )

    assert catalog_html =~ "Card created successfully"
    assert catalog_html =~ "Pack add"
    refute catalog_html =~ "value=\"lightning bolt\""

    assert %ProductEvent{} =
             save_event =
             hd(
               Instrumentation.list_product_events(
                 scope,
                 event_name: :collection_card_created,
                 limit: 5
               )
             )

    assert save_event.event_name == :collection_card_created
    assert save_event.device_class == :mobile
    assert save_event.acquisition_context == :pack
    assert save_event.metadata["catalog_print_id"] == "00000000-0000-0000-0000-000000000146"
    assert save_event.metadata["quantity"] == 2
    assert save_event.metadata["save_mode"] == "save_and_add_another"
    assert save_event.metadata["condition_assist_used"] == true

    {:ok, reopened_live, reopened_html} =
      live(
        conn,
        ~p"/cards/new?#{%{catalog_print_id: "00000000-0000-0000-0000-000000000146", acquisition_context: "pack", sets: ["M11"]}}"
      )

    refute reopened_html =~ "Research photo staged"
    refute reopened_html =~ "Upload progress: 100%"
    refute has_element?(reopened_live, "button[phx-click='remove-condition-assist']")

    snapshot = Repo.get_by!(Snapshot, user_id: scope.user.id, snapshot_date: Date.utc_today())
    assert snapshot.capture_source == :collection_create
    assert snapshot.total_copies == 2
    assert snapshot.unique_cards == 1
  end

  test "pack continuation hides without a valid set return state and forged save modes fall back safely",
       %{
         conn: conn,
         scope: scope
       } do
    synced_catalog_fixture()
    conn = mobile_conn(conn)

    {:ok, form_live, form_html} =
      live(
        conn,
        ~p"/cards/new?#{%{catalog_print_id: "00000000-0000-0000-0000-000000000146", acquisition_context: "pack", sets: ["", "   "]}}"
      )

    refute form_html =~ "Save and add another"

    assert has_element?(
             form_live,
             "a[href='#{~p"/catalog/mtg/cards?#{%{acquisition_context: "pack"}}"}']",
             "Change printing"
           )

    assert has_element?(
             form_live,
             "a[href='#{~p"/catalog/mtg/cards?#{%{acquisition_context: "pack"}}"}']",
             "Cancel"
           )

    invalid_html =
      form_live
      |> form("#card-form",
        card: %{
          catalog_print_id: "00000000-0000-0000-0000-000000000146",
          quantity: 0,
          finish: "nonfoil",
          condition: "near_mint",
          notes: "still here"
        }
      )
      |> render_submit(%{"save_mode" => "save_and_add_another"})

    assert invalid_html =~ "must be greater than"
    assert invalid_html =~ "still here"

    submit_result =
      form_live
      |> form("#card-form",
        card: %{
          catalog_print_id: "00000000-0000-0000-0000-000000000146",
          quantity: 1,
          finish: "nonfoil",
          condition: "near_mint",
          notes: "fallback"
        }
      )
      |> render_submit(%{"save_mode" => "forged-mode"})

    assert {:error, {:live_redirect, %{to: path}}} = submit_result

    assert path == ~p"/catalog/mtg/cards?#{%{acquisition_context: "pack"}}"

    assert {:ok, _detail_live, index_html} =
             follow_redirect(
               submit_result,
               conn,
               ~p"/catalog/mtg/cards?#{%{acquisition_context: "pack"}}"
             )

    assert index_html =~ "Card created successfully"

    assert %ProductEvent{} =
             save_event =
             hd(
               Instrumentation.list_product_events(
                 scope,
                 event_name: :collection_card_created,
                 limit: 5
               )
             )

    assert save_event.metadata["save_mode"] == "save"
  end

  test "non-pack flows ignore attached pack return params", %{conn: conn} do
    synced_catalog_fixture()
    conn = mobile_conn(conn)

    {:ok, form_live, form_html} =
      live(
        conn,
        ~p"/cards/new?#{%{catalog_print_id: "00000000-0000-0000-0000-000000000146", acquisition_context: "single_card", sets: ["M11"], q: "lightning bolt"}}"
      )

    refute form_html =~ "Save and add another"

    assert has_element?(
             form_live,
             "a[href='#{~p"/catalog/mtg/cards?#{%{acquisition_context: "single_card"}}"}']",
             "Change printing"
           )

    assert has_element?(
             form_live,
             "a[href='#{~p"/catalog/mtg/prints/00000000-0000-0000-0000-000000000146?#{%{acquisition_context: "single_card"}}"}']",
             "Cancel"
           )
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

    upload =
      file_input(form_live, "#card-form", :condition_assist, [
        upload_fixture("condition_assist_card.jpg", "image/jpeg")
      ])

    assert render_upload(upload, "condition_assist_card.jpg") =~ "Research photo staged"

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
    assert maintenance_event.metadata["condition_assist_used"] == true

    assert %Grimoire.Collection.CardSummary{} =
             updated_card =
             Grimoire.Collection.get_card!(scope, maintenance_event.metadata["card_id"])

    assert updated_card.quantity == 3
    assert updated_card.condition == :light_played
    assert updated_card.notes == "phone shelf"
  end

  defp upload_fixture(filename, type) do
    path = Path.expand("../../support/fixtures/files/#{filename}", __DIR__)

    %{
      last_modified: 1_726_000_000_000,
      name: filename,
      content: File.read!(path),
      size: File.stat!(path).size,
      type: type
    }
  end

  defp assert_quantity_value(live_view, quantity) do
    assert render(live_view) =~ ~s(id="card_quantity" value="#{quantity}")
  end

  defp assert_selected_finish(live_view, value, label) do
    html = render(live_view)

    assert has_element?(live_view, ~s(option[selected][value="#{value}"])) or
             has_element?(
               live_view,
               ~s(input[name="card[finish]"][value="#{value}"][type="hidden"])
             ) or
             has_element?(live_view, ~s(input[name="card[finish]"][value="#{value}"][checked]))

    assert html =~ label
  end

  defp assert_selected_condition(live_view, value, label) do
    assert render(live_view) =~ ~s(<option selected="" value="#{value}">#{label}</option>)
  end

  defp mobile_conn(conn) do
    put_connect_params(conn, %{"device_class" => "mobile", "viewport_width" => "390"})
  end
end
