defmodule GrimoireWeb.DeckLiveTest do
  use GrimoireWeb.ConnCase

  import Phoenix.LiveViewTest
  import Grimoire.AccountsFixtures
  import Grimoire.CatalogFixtures

  alias Grimoire.Decks
  alias Grimoire.Decks.Entry
  alias Grimoire.Repo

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

  setup :register_and_log_in_user

  describe "deck persistence" do
    test "enforces one oracle card per deck section", %{scope: scope} do
      deck = deck_fixture(scope)
      oracle_card = catalog_oracle_card_fixture()

      assert {:ok, _entry} =
               %Entry{}
               |> Entry.changeset(%{
                 deck_id: deck.id,
                 oracle_card_id: oracle_card.id,
                 section: "mainboard",
                 quantity: 1
               })
               |> Repo.insert()

      assert {:error, changeset} =
               %Entry{}
               |> Entry.changeset(%{
                 deck_id: deck.id,
                 oracle_card_id: oracle_card.id,
                 section: "mainboard",
                 quantity: 2
               })
               |> Repo.insert()

      assert {"has already been taken in that section", _opts} =
               Keyword.fetch!(changeset.errors, :oracle_card_id)
    end
  end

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

    test "creates a new deck and renders the empty shell", %{conn: conn} do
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
    test "renders an empty deck shell and supports rename flow", %{conn: conn, scope: scope} do
      deck = deck_fixture(scope)

      {:ok, show_live, html} = live(conn, ~p"/decks/#{deck.id}")

      assert html =~ deck.name
      assert html =~ "No cards added yet"
      assert html =~ scope.user.email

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
      assert show_html =~ "No cards added yet"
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

    test "redirects cross-user and malformed deck ids back to the scoped index", %{
      conn: conn
    } do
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

  defp deck_fixture(scope, attrs \\ %{}) do
    attrs =
      Enum.into(attrs, %{
        name: "Artifact Ramp",
        format: "commander",
        notes: "Ready for future mainboard and sideboard work."
      })

    {:ok, deck} = Decks.create_deck(scope, attrs)
    deck
  end
end
