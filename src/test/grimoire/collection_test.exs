defmodule Grimoire.CollectionTest do
  use Grimoire.DataCase

  alias Grimoire.Collection

  describe "cards" do
    alias Grimoire.Collection.Card

    import Grimoire.AccountsFixtures, only: [user_scope_fixture: 0]
    import Grimoire.CatalogFixtures
    import Grimoire.CollectionFixtures

    @invalid_attrs %{name: nil, game: nil, quantity: nil, condition: nil}

    test "list_cards/1 returns all scoped cards" do
      scope = user_scope_fixture()
      other_scope = user_scope_fixture()
      card = card_fixture(scope)
      other_card = card_fixture(other_scope)
      assert Collection.list_cards(scope) == [card]
      assert Collection.list_cards(other_scope) == [other_card]
    end

    test "get_card!/2 returns the card with given id" do
      scope = user_scope_fixture()
      card = card_fixture(scope)
      other_scope = user_scope_fixture()
      assert Collection.get_card!(scope, card.id) == card
      assert_raise Ecto.NoResultsError, fn -> Collection.get_card!(other_scope, card.id) end
    end

    test "create_card/2 with catalog-backed MTG data derives the print identity" do
      catalog_print =
        catalog_print_fixture(%{
          name: "Lightning Bolt",
          set_code: "M11",
          set_name: "Magic 2011",
          collector_number: "146"
        })

      valid_attrs = %{
        catalog_print_id: catalog_print.id,
        game: "pokemon",
        name: "ignored name",
        set_code: "ignored",
        collector_number: "ignored",
        quantity: 42,
        condition: "near_mint",
        notes: "some notes"
      }

      scope = user_scope_fixture()

      assert {:ok, %Card{} = card} = Collection.create_card(scope, valid_attrs)
      assert card.catalog_print_id == catalog_print.id
      assert card.name == "Lightning Bolt"
      assert card.game == :mtg
      assert card.set_code == "M11"
      assert card.collector_number == "146"
      assert card.quantity == 42
      assert card.condition == :near_mint
      assert card.notes == "some notes"
      assert card.user_id == scope.user.id
    end

    test "create_card/2 with missing MTG catalog reference returns an error changeset" do
      scope = user_scope_fixture()

      assert {:error, %Ecto.Changeset{} = changeset} =
               Collection.create_card(scope, %{
                 game: "mtg",
                 name: "Lightning Bolt",
                 quantity: 1,
                 condition: "near_mint"
               })

      assert "must reference a catalog print for Magic entries" in errors_on(changeset).catalog_print_id
    end

    test "create_card/2 with manual non-MTG data creates a card" do
      scope = user_scope_fixture()

      assert {:ok, %Card{} = card} =
               Collection.create_card(scope, %{
                 name: "Pikachu",
                 game: "pokemon",
                 set_code: "SVP",
                 collector_number: "27",
                 quantity: 3,
                 condition: "light_played",
                 notes: "binder"
               })

      assert is_nil(card.catalog_print_id)
      assert card.game == :pokemon
      assert card.name == "Pikachu"
      assert card.set_code == "SVP"
      assert card.collector_number == "27"
    end

    test "create_card/2 with invalid data returns error changeset" do
      scope = user_scope_fixture()
      assert {:error, %Ecto.Changeset{}} = Collection.create_card(scope, @invalid_attrs)
    end

    test "update_card/3 with valid data updates the card" do
      scope = user_scope_fixture()
      card = card_fixture(scope)

      update_attrs = %{
        name: "some updated name",
        game: "pokemon",
        set_code: "base1",
        collector_number: "7",
        quantity: 43,
        condition: "light_played",
        notes: "some updated notes"
      }

      assert {:ok, %Card{} = card} = Collection.update_card(scope, card, update_attrs)
      assert card.name == "some updated name"
      assert card.game == :pokemon
      assert card.set_code == "BASE1"
      assert card.collector_number == "7"
      assert card.quantity == 43
      assert card.condition == :light_played
      assert card.notes == "some updated notes"
    end

    test "update_card/3 with invalid scope raises" do
      scope = user_scope_fixture()
      other_scope = user_scope_fixture()
      card = card_fixture(scope)

      assert_raise MatchError, fn ->
        Collection.update_card(other_scope, card, %{})
      end
    end

    test "update_card/3 with invalid data returns error changeset" do
      scope = user_scope_fixture()
      card = card_fixture(scope)
      assert {:error, %Ecto.Changeset{}} = Collection.update_card(scope, card, @invalid_attrs)
      assert card == Collection.get_card!(scope, card.id)
    end

    test "update_card/3 rejects edits to an unlinked MTG card until it is catalog-backed" do
      scope = user_scope_fixture()

      card =
        card_fixture(scope, %{
          game: "pokemon",
          name: "Legacy card"
        })
        |> then(fn card ->
          card
          |> Ecto.Changeset.change(
            game: :mtg,
            name: "Legacy card",
            set_code: "LEA",
            collector_number: "1"
          )
          |> Repo.update!()
        end)

      assert {:error, %Ecto.Changeset{} = changeset} =
               Collection.update_card(scope, card, %{
                 quantity: 9,
                 condition: "mint"
               })

      assert "must reference a catalog print for Magic entries" in errors_on(changeset).catalog_print_id
    end

    test "delete_card/2 deletes the card" do
      scope = user_scope_fixture()
      card = card_fixture(scope)
      assert {:ok, %Card{}} = Collection.delete_card(scope, card)
      assert_raise Ecto.NoResultsError, fn -> Collection.get_card!(scope, card.id) end
    end

    test "delete_card/2 with invalid scope raises" do
      scope = user_scope_fixture()
      other_scope = user_scope_fixture()
      card = card_fixture(scope)
      assert_raise MatchError, fn -> Collection.delete_card(other_scope, card) end
    end

    test "change_card/2 returns a card changeset" do
      scope = user_scope_fixture()
      card = card_fixture(scope)
      assert %Ecto.Changeset{} = Collection.change_card(scope, card)
    end
  end
end
