defmodule GrimoireWeb.CardControllerTest do
  use GrimoireWeb.ConnCase

  alias Grimoire.Accounts.Scope
  import Grimoire.AccountsFixtures
  import Grimoire.CatalogFixtures
  import Grimoire.CollectionFixtures
  import Grimoire.OauthFixtures
  alias Grimoire.Collection.CardSummary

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
  @invalid_attrs %{name: nil, game: nil, quantity: nil, condition: nil}

  setup %{conn: conn} do
    user = user_fixture()
    scope = Scope.for_user(user)
    token = access_token_fixture(user)

    conn =
      conn
      |> put_req_header("accept", "application/json")
      |> put_req_header("authorization", "Bearer #{token.value}")

    {:ok, conn: conn, scope: scope, user: user, oauth_token: token}
  end

  describe "index" do
    test "lists all cards", %{conn: conn} do
      conn = get(conn, ~p"/api/v1/cards")
      assert json_response(conn, 200)["data"] == []
    end

    test "returns unauthorized without a bearer token", %{conn: conn} do
      conn =
        conn
        |> delete_req_header("authorization")
        |> get(~p"/api/v1/cards")

      assert %{"errors" => %{"detail" => _detail}} = json_response(conn, 401)
    end

    test "returns forbidden without the read scope", %{conn: conn, user: user} do
      token = access_token_fixture(user, ["cards:write"])

      conn =
        conn
        |> put_req_header("authorization", "Bearer #{token.value}")
        |> get(~p"/api/v1/cards")

      assert %{"errors" => %{"detail" => _detail, "required_scopes" => ["cards:read"]}} =
               json_response(conn, 403)
    end
  end

  describe "create card" do
    test "renders card when data is valid", %{conn: conn} do
      catalog_print =
        catalog_print_fixture(%{
          name: "Lightning Bolt",
          set_code: "M11",
          set_name: "Magic 2011",
          collector_number: "146"
        })

      catalog_print_id = catalog_print.id

      conn =
        post(conn, ~p"/api/v1/cards",
          card: %{
            catalog_print_id: catalog_print_id,
            quantity: 42,
            finish: "nonfoil",
            condition: "near_mint",
            notes: "some notes"
          }
        )

      assert %{"id" => id} = json_response(conn, 201)["data"]

      conn = get(conn, ~p"/api/v1/cards/#{id}")

      assert %{
               "catalog_print_id" => ^catalog_print_id,
               "copy_count" => 42,
               "id" => ^id,
               "collector_number" => "146",
               "condition" => "near_mint",
               "finish" => "nonfoil",
               "game" => "mtg",
               "name" => "Lightning Bolt",
               "notes" => "some notes",
               "quantity" => 42,
               "set_code" => "M11",
               "unit_price_usd_display" => "$1.23",
               "estimated_value_usd_display" => "$51.66",
               "valuation_status" => "priced"
             } = json_response(conn, 200)["data"]
    end

    test "renders errors when data is invalid", %{conn: conn} do
      conn = post(conn, ~p"/api/v1/cards", card: @invalid_attrs)
      assert json_response(conn, 422)["errors"] != %{}
    end
  end

  describe "update card" do
    setup [:create_card]

    test "renders card when data is valid", %{conn: conn, card: %CardSummary{id: id} = card} do
      conn = patch(conn, ~p"/api/v1/cards/#{card.id}", card: @update_attrs)
      assert %{"id" => ^id} = json_response(conn, 200)["data"]

      conn = get(conn, ~p"/api/v1/cards/#{id}")

      assert %{
               "id" => ^id,
               "copy_count" => 43,
               "collector_number" => "7",
               "condition" => "light_played",
               "finish" => "foil",
               "game" => "pokemon",
               "name" => "some updated name",
               "notes" => "some updated notes",
               "quantity" => 43,
               "set_code" => "BASE1"
             } = json_response(conn, 200)["data"]
    end

    test "renders errors when data is invalid", %{conn: conn, card: card} do
      conn = patch(conn, ~p"/api/v1/cards/#{card.id}", card: @invalid_attrs)
      assert json_response(conn, 422)["errors"] != %{}
    end
  end

  describe "localized displays" do
    test "uses the saved user locale over Accept-Language headers", %{} do
      user = user_fixture(%{preferred_locale: "en-GB"})
      token = access_token_fixture(user)
      catalog_print = catalog_print_fixture(%{name: "Lightning Bolt"})

      conn =
        build_conn()
        |> put_req_header("accept", "application/json")
        |> put_req_header("authorization", "Bearer #{token.value}")
        |> put_req_header("accept-language", "en-US,en;q=0.9")

      conn =
        post(conn, ~p"/api/v1/cards",
          card: %{
            catalog_print_id: catalog_print.id,
            quantity: 1,
            finish: "nonfoil",
            condition: "near_mint"
          }
        )

      assert %{
               "unit_price_usd_display" => "US$1.23",
               "estimated_value_usd_display" => "US$1.23"
             } = json_response(conn, 201)["data"]
    end
  end

  describe "delete card" do
    setup [:create_card]

    test "deletes chosen card", %{conn: conn, card: card} do
      conn = delete(conn, ~p"/api/v1/cards/#{card.id}")
      assert response(conn, 204)

      assert_error_sent 404, fn ->
        get(conn, ~p"/api/v1/cards/#{card.id}")
      end
    end
  end

  defp create_card(%{scope: scope}) do
    card = card_fixture(scope)

    %{card: card}
  end
end
