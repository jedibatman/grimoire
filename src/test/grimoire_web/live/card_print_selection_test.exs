defmodule GrimoireWeb.CardPrintSelectionTest do
  use GrimoireWeb.ConnCase

  import Ecto.Query
  import Phoenix.LiveViewTest
  import Grimoire.CatalogFixtures
  import Grimoire.CollectionFixtures

  alias Grimoire.Repo

  setup :register_and_log_in_user

  test "changing the selected print while creating restarts the form from the new print defaults",
       %{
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
        finishes: ["nonfoil"],
        nonfoil: true,
        foil: false,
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
        finishes: ["foil"],
        nonfoil: false,
        foil: true,
        prices: %{
          "usd" => nil,
          "usd_foil" => "0.77",
          "usd_etched" => nil,
          "eur" => nil,
          "eur_foil" => nil,
          "tix" => nil
        }
      })

    set_finish_availability(first_print, nonfoil: true, foil: false, etched: false)
    set_finish_availability(second_print, nonfoil: false, foil: true, etched: false)

    {:ok, live_view, _html} = live(conn, ~p"/cards/new?catalog_print_id=#{first_print.id}")

    assert_quantity_value(live_view, 1)
    assert_selected_finish(live_view, "nonfoil", "Nonfoil")
    assert_selected_condition(live_view, "near_mint", "Near Mint")

    live_view
    |> form("#card-form",
      card: %{
        catalog_print_id: first_print.id,
        quantity: 3,
        finish: "nonfoil",
        condition: "light_played",
        notes: "binder row 2"
      }
    )
    |> render_change()

    html = render(live_view)
    assert html =~ "binder row 2"
    assert html =~ "Magic 2011"
    assert_quantity_value(live_view, 3)
    assert_selected_condition(live_view, "light_played", "Light Played")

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
    assert_quantity_value(restarted_live, 1)
    assert_selected_finish(restarted_live, "foil", "Foil")
    assert_selected_condition(restarted_live, "near_mint", "Near Mint")
  end

  test "changing the selected print while creating clears staged condition-assist state",
       %{conn: conn} do
    import = catalog_import_fixture(%{set_count: 1})

    oracle_card =
      catalog_oracle_card_fixture(%{
        catalog_import: import,
        id: "70000000-0000-0000-0000-000000000721",
        name: "Lightning Bolt",
        featured_print_id: "70000000-0000-0000-0000-000000000731"
      })

    first_print =
      catalog_print_fixture(%{
        id: "70000000-0000-0000-0000-000000000731",
        oracle_card: oracle_card,
        set_code: "M11",
        set_name: "Magic 2011",
        collector_number: "146",
        finishes: ["nonfoil"],
        nonfoil: true,
        foil: false
      })

    second_print =
      catalog_print_fixture(%{
        id: "70000000-0000-0000-0000-000000000732",
        oracle_card: oracle_card,
        set_code: "JMP",
        set_name: "Jumpstart",
        collector_number: "152",
        finishes: ["foil"],
        nonfoil: false,
        foil: true
      })

    set_finish_availability(first_print, nonfoil: true, foil: false, etched: false)
    set_finish_availability(second_print, nonfoil: false, foil: true, etched: false)

    {:ok, live_view, _html} = live(conn, ~p"/cards/new?catalog_print_id=#{first_print.id}")

    upload =
      file_input(live_view, "#card-form", :condition_assist, [
        upload_fixture("condition_assist_card.jpg", "image/jpeg")
      ])

    assert render_upload(upload, "condition_assist_card.jpg") =~ "Research photo staged"

    live_view
    |> render_change("validate", %{
      "card" => %{
        "catalog_print_id" => second_print.id,
        "quantity" => 3,
        "finish" => "nonfoil",
        "condition" => "light_played",
        "notes" => "stale note"
      }
    })

    reset_html = render(live_view)
    assert reset_html =~ "Jumpstart"
    refute reset_html =~ "stale note"
    refute reset_html =~ "Research photo staged"
    refute reset_html =~ "Upload progress: 100%"
    assert_quantity_value(live_view, 1)
    assert_selected_finish(live_view, "foil", "Foil")
    assert_selected_condition(live_view, "near_mint", "Near Mint")
  end

  test "changing the selected print while editing restarts the form from the new print defaults",
       %{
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
        finishes: ["nonfoil"],
        nonfoil: true,
        foil: false,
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
        finishes: ["foil"],
        nonfoil: false,
        foil: true,
        prices: %{
          "usd" => nil,
          "usd_foil" => "0.77",
          "usd_etched" => nil,
          "eur" => nil,
          "eur_foil" => nil,
          "tix" => nil
        }
      })

    set_finish_availability(first_print, nonfoil: true, foil: false, etched: false)
    set_finish_availability(second_print, nonfoil: false, foil: true, etched: false)

    card =
      mtg_card_fixture(scope, %{
        catalog_print: first_print,
        quantity: 2,
        finish: "nonfoil",
        condition: "near_mint",
        notes: "binder row 2"
      })

    {:ok, live_view, _html} = live(conn, ~p"/cards/#{card.id}/edit")

    assert_quantity_value(live_view, 2)
    assert_selected_finish(live_view, "nonfoil", "Nonfoil")
    assert_selected_condition(live_view, "near_mint", "Near Mint")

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
    assert_quantity_value(live_view, 4)
    assert_selected_condition(live_view, "light_played", "Light Played")

    {:ok, _reset_live, _html} =
      live_view
      |> element("a", "Change printing")
      |> render_click()
      |> follow_redirect(conn)

    {:ok, restarted_live, restarted_html} =
      live(conn, ~p"/cards/#{card.id}/edit?catalog_print_id=#{second_print.id}")

    assert restarted_html =~ "Jumpstart"
    refute restarted_html =~ "desk pile"
    refute restarted_html =~ "binder row 2"
    assert has_element?(restarted_live, "textarea[name='card[notes]']")
    refute has_element?(restarted_live, "textarea[name='card[notes]']", "desk pile")
    refute has_element?(restarted_live, "textarea[name='card[notes]']", "binder row 2")
    assert_quantity_value(restarted_live, 1)
    assert_selected_finish(restarted_live, "foil", "Foil")
    assert_selected_condition(restarted_live, "near_mint", "Near Mint")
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

  defp set_finish_availability(print, opts) do
    from(catalog_print in Grimoire.Catalog.Print, where: catalog_print.id == ^print.id)
    |> Repo.update_all(
      set: [
        is_nonfoil_available: Keyword.fetch!(opts, :nonfoil),
        is_foil_available: Keyword.fetch!(opts, :foil),
        is_etched_available: Keyword.fetch!(opts, :etched)
      ]
    )

    print
  end
end
