defmodule GrimoireWeb.CardLiveTest do
  use GrimoireWeb.ConnCase

  import Phoenix.LiveViewTest
  import Grimoire.CollectionFixtures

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
               |> element("a", "Manual add")
               |> render_click()
               |> follow_redirect(conn, ~p"/cards/new?#{%{game: "other"}}")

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

      assert index_live |> element("#cards-#{card.id} a", "Delete") |> render_click()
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
end
