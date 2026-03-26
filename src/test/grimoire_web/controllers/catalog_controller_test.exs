defmodule GrimoireWeb.CatalogControllerTest do
  use GrimoireWeb.ConnCase

  import Grimoire.AccountsFixtures
  import Grimoire.CatalogFixtures
  import Grimoire.OauthFixtures

  setup %{conn: conn} do
    user = user_fixture()
    token = access_token_fixture(user, ["catalog:read"])

    conn =
      conn
      |> put_req_header("accept", "application/json")
      |> put_req_header("authorization", "Bearer #{token.value}")

    {:ok, conn: conn, user: user}
  end

  describe "index" do
    test "returns service unavailable before the catalog is synced", %{conn: conn} do
      conn = get(conn, ~p"/api/v1/catalog/mtg/cards?q=lightning")

      assert %{"errors" => %{"detail" => detail}} = json_response(conn, 503)
      assert detail =~ "catalog has not been bootstrapped"
    end

    test "requires the catalog:read scope", %{conn: conn, user: user} do
      token = access_token_fixture(user, ["cards:read"])

      conn =
        conn
        |> put_req_header("authorization", "Bearer #{token.value}")
        |> get(~p"/api/v1/catalog/mtg/cards?q=lightning")

      assert %{"errors" => %{"required_scopes" => ["catalog:read"]}} = json_response(conn, 403)
    end

    test "renders paginated local search results", %{conn: conn} do
      synced_catalog_fixture()

      conn = get(conn, ~p"/api/v1/catalog/mtg/cards?q=lightning bolt")
      body = json_response(conn, 200)

      assert %{
               "data" => [first | _rest],
               "meta" => %{"page" => 1, "total_entries" => total_entries}
             } = body

      assert total_entries >= 2
      assert first["name"] == "Lightning Bolt"
      assert first["set_code"] == "JMP"
    end

    test "filters by set code and collector number", %{conn: conn} do
      synced_catalog_fixture()

      conn =
        get(conn, ~p"/api/v1/catalog/mtg/cards?q=lightning&set_code=m11&collector_number=146")

      assert %{"data" => [%{"set_code" => "M11", "collector_number" => "146"}]} =
               json_response(conn, 200)
    end

    test "returns fuzzy matches for near-miss spellings", %{conn: conn} do
      synced_catalog_fixture()

      conn = get(conn, ~p"/api/v1/catalog/mtg/cards?q=lighning bolt")
      body = json_response(conn, 200)

      assert %{"data" => [%{"name" => "Lightning Bolt"} | _rest]} = body
    end

    test "rejects a blank query", %{conn: conn} do
      synced_catalog_fixture()
      conn = get(conn, ~p"/api/v1/catalog/mtg/cards?q=   ")
      assert %{"errors" => %{"q" => [_message]}} = json_response(conn, 422)
    end
  end

  describe "show" do
    test "renders a single catalog printing and related printings", %{conn: conn} do
      synced_catalog_fixture()

      conn = get(conn, ~p"/api/v1/catalog/mtg/cards/00000000-0000-0000-0000-000000000146")

      assert %{
               "data" => %{
                 "id" => "00000000-0000-0000-0000-000000000146",
                 "name" => "Lightning Bolt",
                 "related_printings" => [
                   %{"id" => "00000000-0000-0000-0000-000000000152", "set_code" => "JMP"}
                 ]
               }
             } = json_response(conn, 200)
    end
  end
end
