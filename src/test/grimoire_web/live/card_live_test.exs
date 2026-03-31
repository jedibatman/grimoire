defmodule GrimoireWeb.CardLiveTest do
  use GrimoireWeb.ConnCase

  import Ecto.Query
  import Phoenix.LiveViewTest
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

      assert html =~ "Collection"
      assert html =~ card.name
      assert html =~ "Nonfoil"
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
