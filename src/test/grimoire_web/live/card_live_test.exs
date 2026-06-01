defmodule GrimoireWeb.CardLiveTest do
  use GrimoireWeb.ConnCase

  import Ecto.Query
  import Phoenix.LiveViewTest
  import Grimoire.AccountsFixtures
  import Grimoire.CatalogFixtures
  import Grimoire.CollectionFixtures

  alias Grimoire.Collection.Card
  alias Grimoire.Repo

  @create_attrs %{
    name: "some name",
    game: "pokemon",
    set_code: "svp",
    collector_number: "123",
    quantity: 42,
    finish: "nonfoil",
    condition: "near_mint",
    notes: "some notes"
  }
  @update_attrs %{
    name: "some updated name",
    game: "pokemon",
    set_code: "base1",
    collector_number: "7",
    quantity: 43,
    finish: "foil",
    condition: "light_played",
    notes: "some updated notes"
  }
  @invalid_attrs %{name: nil, game: "pokemon", quantity: nil, condition: "near_mint"}

  setup :register_and_log_in_user

  defp create_card(%{scope: scope}) do
    card = card_fixture(scope)

    %{card: card}
  end

  describe "Index" do
    setup [:create_card]

    test "lists all cards", %{conn: conn, card: card} do
      {:ok, _index_live, html} = live(conn, ~p"/cards")

      assert html =~ "Catalog"
      assert html =~ "Collection"
      assert html =~ card.name
      assert html =~ "Nonfoil"
    end

    test "analytics entry stays locked for free-tier users", %{conn: conn} do
      {:ok, _index_live, html} = live(conn, ~p"/cards")

      assert html =~ "Premium analytics"
      assert html =~ "Locked for this account"
      assert html =~ "Ask an operator to grant access"
      refute html =~ "Open analytics"
    end

    test "analytics entry opens for premium-tier users" do
      user = analytics_user_fixture()
      conn = build_conn() |> log_in_user(user)

      {:ok, _index_live, html} = live(conn, ~p"/cards")

      assert html =~ "Premium analytics"
      assert html =~ "Open analytics"
      assert html =~ ~p"/analytics"
      refute html =~ "Locked for this account"
    end

    test "manual new form defaults quantity to 1 and keeps finish explicit", %{conn: conn} do
      {:ok, form_live, _html} =
        live(conn, ~p"/cards/new?#{%{game: "other", acquisition_context: "manual"}}")

      assert_quantity_value(form_live, 1)
      assert_selected_finish(form_live, "unknown", "Select a finish")
    end

    test "catalog-backed new forms auto-select only safe single-finish defaults", %{conn: conn} do
      nonfoil_only_print =
        catalog_print_fixture(%{
          id: "82000000-0000-0000-0000-000000000811",
          set_code: "N11",
          set_name: "Nonfoil Set",
          finishes: ["nonfoil"],
          nonfoil: true,
          foil: false
        })

      foil_only_print =
        catalog_print_fixture(%{
          id: "82000000-0000-0000-0000-000000000812",
          set_code: "F11",
          set_name: "Foil Set",
          finishes: ["foil"],
          nonfoil: false,
          foil: true
        })

      set_finish_availability(nonfoil_only_print, nonfoil: true, foil: false, etched: false)
      set_finish_availability(foil_only_print, nonfoil: false, foil: true, etched: false)

      {:ok, nonfoil_live, _html} =
        live(conn, ~p"/cards/new?catalog_print_id=#{nonfoil_only_print.id}")

      assert_quantity_value(nonfoil_live, 1)
      assert_selected_finish(nonfoil_live, "nonfoil", "Nonfoil")

      {:ok, foil_live, _html} = live(conn, ~p"/cards/new?catalog_print_id=#{foil_only_print.id}")
      assert_quantity_value(foil_live, 1)
      assert_selected_finish(foil_live, "foil", "Foil")
    end

    test "catalog-backed new forms default to nonfoil for multi-finish and unknown-finish prints",
         %{
           conn: conn
         } do
      multi_finish_print =
        catalog_print_fixture(%{
          id: "83000000-0000-0000-0000-000000000811",
          set_code: "MF1",
          set_name: "Multi Finish Set",
          finishes: ["nonfoil", "foil"],
          nonfoil: true,
          foil: true
        })

      unknown_finish_print =
        catalog_print_fixture(%{
          id: "83000000-0000-0000-0000-000000000812",
          name: "Mystery Bolt",
          set_code: "UF1",
          set_name: "Unknown Finish Set",
          collector_number: "147",
          finishes: [],
          nonfoil: false,
          foil: false
        })

      set_finish_availability(multi_finish_print, nonfoil: true, foil: true, etched: false)
      set_finish_availability(unknown_finish_print, nonfoil: false, foil: false, etched: false)

      {:ok, multi_finish_live, _html} =
        live(conn, ~p"/cards/new?catalog_print_id=#{multi_finish_print.id}")

      assert_quantity_value(multi_finish_live, 1)
      assert_selected_finish(multi_finish_live, "nonfoil", "Nonfoil")

      {:ok, unknown_finish_live, _html} =
        live(conn, ~p"/cards/new?catalog_print_id=#{unknown_finish_print.id}")

      assert_quantity_value(unknown_finish_live, 1)
      assert_selected_finish(unknown_finish_live, "nonfoil", "Nonfoil")
    end

    test "edit forms keep saved quantity and finish selections", %{conn: conn, scope: scope} do
      catalog_print =
        catalog_print_fixture(%{
          id: "84000000-0000-0000-0000-000000000811",
          set_code: "EDT",
          set_name: "Edit Set",
          finishes: ["nonfoil", "foil"],
          nonfoil: true,
          foil: true
        })

      set_finish_availability(catalog_print, nonfoil: true, foil: true, etched: false)

      card =
        mtg_card_fixture(scope, %{
          catalog_print: catalog_print,
          quantity: 3,
          finish: "foil",
          condition: "light_played",
          notes: "binder"
        })

      {:ok, form_live, _html} = live(conn, ~p"/cards/#{card.id}/edit")

      assert_quantity_value(form_live, 3)
      assert_selected_finish(form_live, "foil", "Foil")
    end

    test "saves new card", %{conn: conn} do
      {:ok, index_live, _html} = live(conn, ~p"/cards")

      assert {:ok, form_live, _} =
               index_live
               |> element("a.btn", "Manual add")
               |> render_click()
               |> follow_redirect(
                 conn,
                 ~p"/cards/new?#{%{game: "other", acquisition_context: "manual"}}"
               )

      assert render(form_live) =~ "New Card"

      assert form_live
             |> form("#card-form", card: @invalid_attrs)
             |> render_change() =~ "can&#39;t be blank"

      assert {:ok, index_live, _html} =
               form_live
               |> form("#card-form", card: @create_attrs)
               |> render_submit()
               |> follow_redirect(conn, ~p"/cards")

      html = render(index_live)
      assert html =~ "Card created successfully"
      assert html =~ @create_attrs.name
    end

    test "collection home shows summary cards and name-first sorting", %{conn: conn, scope: scope} do
      alpha_print =
        catalog_print_fixture(%{
          name: "Arcane Signet",
          set_code: "CMM",
          collector_number: "388",
          prices: %{
            "usd" => "1.00",
            "usd_foil" => "2.00",
            "usd_etched" => nil,
            "eur" => nil,
            "eur_foil" => nil,
            "tix" => nil
          }
        })

      high_value_print =
        catalog_print_fixture(%{
          name: "Cyclonic Rift",
          set_code: "RTR",
          collector_number: "35",
          prices: %{
            "usd" => "8.00",
            "usd_foil" => "12.00",
            "usd_etched" => nil,
            "eur" => nil,
            "eur_foil" => nil,
            "tix" => nil
          }
        })

      missing_finish_print =
        catalog_print_fixture(%{
          name: "Mystic Remora",
          set_code: "VIS",
          collector_number: "87"
        })

      missing_price_print =
        catalog_print_fixture(%{
          name: "Swords to Plowshares",
          set_code: "2ED",
          collector_number: "41",
          prices: %{
            "usd" => nil,
            "usd_foil" => nil,
            "usd_etched" => nil,
            "eur" => nil,
            "eur_foil" => nil,
            "tix" => nil
          },
          finishes: ["nonfoil"],
          foil: false,
          nonfoil: true
        })

      mtg_card_fixture(scope, %{
        catalog_print: high_value_print,
        quantity: 3,
        finish: "nonfoil",
        condition: "near_mint",
        notes: "high value"
      })

      mtg_card_fixture(scope, %{
        catalog_print: alpha_print,
        quantity: 1,
        finish: "nonfoil",
        condition: "near_mint",
        notes: "alphabetical first"
      })

      mtg_card_fixture(scope, %{
        catalog_print: missing_finish_print,
        quantity: 2,
        finish: "nonfoil",
        condition: "near_mint",
        notes: "needs finish"
      })

      mtg_card_fixture(scope, %{
        catalog_print: missing_price_print,
        quantity: 1,
        finish: "nonfoil",
        condition: "near_mint",
        notes: "no market price"
      })

      Repo.update_all(
        from(card in Card,
          where:
            card.user_id == ^scope.user.id and
              card.catalog_print_id == ^missing_finish_print.id
        ),
        set: [finish: :unknown]
      )

      {:ok, index_live, html} = live(conn, ~p"/cards")

      assert html =~ "Collection value"
      assert html =~ "Total copies"
      assert html =~ "Unique cards"
      assert html =~ "Name / identity"
      assert html =~ "Highest value"
      assert html =~ "Need finish"
      assert html =~ "Unavailable"
      assert html =~ "No successful pricing refresh has completed yet."

      assert appears_in_order(html, [
               "Collection value",
               "Total copies",
               "Unique cards"
             ])

      assert appears_in_order(html, [
               "Arcane Signet",
               "Cyclonic Rift",
               "Mystic Remora",
               "Swords to Plowshares"
             ])

      index_live
      |> element("button[phx-click='sort'][phx-value-sort='value_desc']", "Highest value")
      |> render_click()

      value_sorted_html = render(index_live)

      assert appears_in_order(value_sorted_html, [
               "Cyclonic Rift",
               "Arcane Signet"
             ])
    end

    test "collection value shows fresh pricing copy when the latest successful refresh is current",
         %{conn: conn, scope: scope} do
      print =
        catalog_print_fixture(%{
          name: "Smothering Tithe",
          set_code: "RNA",
          collector_number: "22",
          prices: %{
            "usd" => "25.00",
            "usd_foil" => "40.00",
            "usd_etched" => nil,
            "eur" => nil,
            "eur_foil" => nil,
            "tix" => nil
          }
        })

      mtg_card_fixture(scope, %{
        catalog_print: print,
        quantity: 1,
        finish: "nonfoil",
        condition: "near_mint",
        notes: "fresh value"
      })

      pricing_refresh_fixture(%{
        started_at: DateTime.add(DateTime.utc_now(), -1 * 60 * 60, :second),
        finished_at: DateTime.add(DateTime.utc_now(), -1 * 60 * 60, :second)
      })

      {:ok, _index_live, html} = live(conn, ~p"/cards")

      assert html =~ "Based on MTG prices refreshed"
      refute html =~ "may be stale"
    end

    test "collection value warns when the latest successful pricing refresh is stale", %{
      conn: conn,
      scope: scope
    } do
      print =
        catalog_print_fixture(%{
          name: "Dockside Extortionist",
          set_code: "C19",
          collector_number: "24",
          prices: %{
            "usd" => "50.00",
            "usd_foil" => "75.00",
            "usd_etched" => nil,
            "eur" => nil,
            "eur_foil" => nil,
            "tix" => nil
          }
        })

      mtg_card_fixture(scope, %{
        catalog_print: print,
        quantity: 1,
        finish: "nonfoil",
        condition: "near_mint",
        notes: "stale value"
      })

      pricing_refresh_fixture(%{
        started_at: DateTime.add(DateTime.utc_now(), -25 * 60 * 60, :second),
        finished_at: DateTime.add(DateTime.utc_now(), -25 * 60 * 60, :second)
      })

      {:ok, _index_live, html} = live(conn, ~p"/cards")

      assert html =~ "Based on MTG prices last refreshed"
      assert html =~ "may be stale"
    end

    test "updates card in listing", %{conn: conn, card: card} do
      {:ok, index_live, _html} = live(conn, ~p"/cards")

      assert {:ok, form_live, _html} =
               index_live
               |> element("#cards-#{card.id} a", "Edit")
               |> render_click()
               |> follow_redirect(conn, ~p"/cards/#{card.id}/edit")

      assert render(form_live) =~ "Edit Card"

      assert form_live
             |> form("#card-form", card: @invalid_attrs)
             |> render_change() =~ "can&#39;t be blank"

      assert {:ok, index_live, _html} =
               form_live
               |> form("#card-form", card: @update_attrs)
               |> render_submit()
               |> follow_redirect(conn, ~p"/cards")

      html = render(index_live)
      assert html =~ "Card updated successfully"
      assert html =~ @update_attrs.name
    end

    test "deletes card in listing", %{conn: conn, card: card} do
      {:ok, index_live, _html} = live(conn, ~p"/cards")

      assert index_live |> element("#cards-#{card.id} button", "Delete") |> render_click()
      refute has_element?(index_live, "#cards-#{card.id}")
    end
  end

  describe "Show" do
    setup [:create_card]

    test "displays card", %{conn: conn, card: card} do
      {:ok, _show_live, html} = live(conn, ~p"/cards/#{card.id}")

      assert html =~ "Show Card"
      assert html =~ card.name
      assert html =~ "Copies"
    end

    test "updates card and returns to show", %{conn: conn, card: card} do
      {:ok, show_live, _html} = live(conn, ~p"/cards/#{card.id}")

      assert {:ok, form_live, _} =
               show_live
               |> element("a", "Edit")
               |> render_click()
               |> follow_redirect(conn, ~p"/cards/#{card.id}/edit?return_to=show")

      assert render(form_live) =~ "Edit Card"

      assert form_live
             |> form("#card-form", card: @invalid_attrs)
             |> render_change() =~ "can&#39;t be blank"

      submit_result =
        form_live
        |> form("#card-form", card: @update_attrs)
        |> render_submit()

      assert {:error, {:live_redirect, %{to: path}}} = submit_result
      assert path =~ "/cards/"

      assert {:ok, show_live, _html} =
               follow_redirect(submit_result, conn, path)

      html = render(show_live)
      assert html =~ "Card updated successfully"
      assert html =~ @update_attrs.name
    end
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

  defp appears_in_order(html, snippets) do
    snippets
    |> Enum.map(&snippet_index(html, &1))
    |> Enum.chunk_every(2, 1, :discard)
    |> Enum.all?(fn [left, right] ->
      is_integer(left) and is_integer(right) and left < right
    end)
  end

  defp snippet_index(html, snippet) do
    case :binary.match(html, snippet) do
      {index, _length} -> index
      :nomatch -> nil
    end
  end
end
