defmodule GrimoireWeb.CardPrintSelectionTest do
  use GrimoireWeb.ConnCase

  import Phoenix.LiveViewTest
  import Grimoire.CatalogFixtures
  import Grimoire.CollectionFixtures

  setup :register_and_log_in_user

  test "changing the selected print while creating restarts the form from the new print", %{
    conn: conn
  } do
    import = catalog_import_fixture(%{set_count: 1})

    oracle_card =
      catalog_oracle_card_fixture(%{
        catalog_import: import,
        id: "70000000-0000-0000-0000-000000000701",
        name: "Lightning Bolt",
        featured_print_id: "70000000-0000-0000-0000-000000000711"
      })

    first_print =
      catalog_print_fixture(%{
        id: "70000000-0000-0000-0000-000000000711",
        oracle_card: oracle_card,
        set_code: "M11",
        set_name: "Magic 2011",
        collector_number: "146",
        prices: %{
          "usd" => "1.23",
          "usd_foil" => nil,
          "usd_etched" => nil,
          "eur" => nil,
          "eur_foil" => nil,
          "tix" => nil
        }
      })

    second_print =
      catalog_print_fixture(%{
        id: "70000000-0000-0000-0000-000000000712",
        oracle_card: oracle_card,
        set_code: "JMP",
        set_name: "Jumpstart",
        collector_number: "152",
        prices: %{
          "usd" => "0.77",
          "usd_foil" => nil,
          "usd_etched" => nil,
          "eur" => nil,
          "eur_foil" => nil,
          "tix" => nil
        }
      })

    {:ok, live_view, _html} = live(conn, ~p"/cards/new?catalog_print_id=#{first_print.id}")

    live_view
    |> form("#card-form",
      card: %{
        catalog_print_id: first_print.id,
        quantity: 3,
        finish: "nonfoil",
        condition: "near_mint",
        notes: "binder row 2"
      }
    )
    |> render_change()

    html = render(live_view)
    assert html =~ "binder row 2"
    assert html =~ "Magic 2011"

    {:ok, _reset_live, reset_html} =
      live_view
      |> element("a", "Change printing")
      |> render_click()
      |> follow_redirect(conn)

    assert reset_html =~ "MTG catalog"

    {:ok, restarted_live, restarted_html} =
      live(conn, ~p"/cards/new?catalog_print_id=#{second_print.id}")

    assert restarted_html =~ "Jumpstart"
    refute restarted_html =~ "binder row 2"
    assert has_element?(restarted_live, "textarea[name='card[notes]']")
    refute has_element?(restarted_live, "textarea[name='card[notes]']", "binder row 2")
  end

  test "changing the selected print while editing restarts the form from the new print", %{
    conn: conn,
    scope: scope
  } do
    first_print =
      catalog_print_fixture(%{
        id: "71000000-0000-0000-0000-000000000711",
        name: "Lightning Bolt",
        set_code: "M11",
        set_name: "Magic 2011",
        collector_number: "146",
        prices: %{
          "usd" => "1.23",
          "usd_foil" => nil,
          "usd_etched" => nil,
          "eur" => nil,
          "eur_foil" => nil,
          "tix" => nil
        }
      })

    second_print =
      catalog_print_fixture(%{
        id: "71000000-0000-0000-0000-000000000712",
        name: "Lightning Bolt",
        set_code: "JMP",
        set_name: "Jumpstart",
        collector_number: "152",
        prices: %{
          "usd" => "0.77",
          "usd_foil" => nil,
          "usd_etched" => nil,
          "eur" => nil,
          "eur_foil" => nil,
          "tix" => nil
        }
      })

    card =
      mtg_card_fixture(scope, %{
        catalog_print: first_print,
        quantity: 2,
        finish: "nonfoil",
        condition: "near_mint",
        notes: "binder row 2"
      })

    {:ok, live_view, _html} = live(conn, ~p"/cards/#{card.id}/edit")

    live_view
    |> form("#card-form",
      card: %{
        catalog_print_id: first_print.id,
        quantity: 4,
        finish: "nonfoil",
        condition: "light_played",
        notes: "desk pile"
      }
    )
    |> render_change()

    html = render(live_view)
    assert html =~ "desk pile"
    assert html =~ "Magic 2011"

    {:ok, _reset_live, _html} =
      live_view
      |> element("a", "Change printing")
      |> render_click()
      |> follow_redirect(conn)

    {:ok, restarted_live, restarted_html} =
      live(conn, ~p"/cards/#{card.id}/edit?catalog_print_id=#{second_print.id}")

    assert restarted_html =~ "Jumpstart"
    refute restarted_html =~ "desk pile"
    assert has_element?(restarted_live, "textarea[name='card[notes]']")
    refute has_element?(restarted_live, "textarea[name='card[notes]']", "desk pile")
  end
end
