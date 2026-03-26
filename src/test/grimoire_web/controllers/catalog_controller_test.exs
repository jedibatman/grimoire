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

    test "renders paginated Oracle-card search results", %{conn: conn} do
      synced_catalog_fixture()

      conn = get(conn, ~p"/api/v1/catalog/mtg/cards?q=lightning bolt")
      body = json_response(conn, 200)

      assert %{
               "data" => [first | _rest],
               "meta" => %{"page" => 1, "total_entries" => total_entries}
             } = body

      assert total_entries >= 1
      assert first["name"] == "Lightning Bolt"
      assert first["print_count"] == 2
      assert first["standard_family_print_count"] == 1
    end

    test "filters by set code and collector number at the print level", %{conn: conn} do
      synced_catalog_fixture()

      conn =
        get(conn, ~p"/api/v1/catalog/mtg/cards?q=lightning&set_code=m11&collector_number=146")

      assert %{"data" => [%{"name" => "Lightning Bolt", "print_count" => 2}]} =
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
    test "renders a single Oracle card", %{conn: conn} do
      synced_catalog_fixture()

      conn = get(conn, ~p"/api/v1/catalog/mtg/cards/10000000-0000-0000-0000-000000000001")

      assert %{
               "data" => %{
                 "id" => "10000000-0000-0000-0000-000000000001",
                 "name" => "Lightning Bolt",
                 "print_count" => 2
               }
             } = json_response(conn, 200)
    end
  end

  describe "prints" do
    test "renders grouped printings for an Oracle card", %{conn: conn} do
      synced_catalog_fixture()

      conn =
        get(conn, ~p"/api/v1/catalog/mtg/cards/10000000-0000-0000-0000-000000000001/prints")

      assert %{
               "data" => %{
                 "oracle_card_id" => "10000000-0000-0000-0000-000000000001",
                 "standard_family_prints" => [
                   %{
                     "id" => "00000000-0000-0000-0000-000000000146",
                     "icon_svg_uri" => "https://svgs.scryfall.io/sets/m11.svg",
                     "is_standard_family_print" => true
                   }
                 ],
                 "other_prints" => [%{"id" => "00000000-0000-0000-0000-000000000152"}]
               }
             } = json_response(conn, 200)
    end
  end

  describe "print_show" do
    test "renders a single print", %{conn: conn} do
      synced_catalog_fixture()

      conn = get(conn, ~p"/api/v1/catalog/mtg/prints/00000000-0000-0000-0000-000000000146")

      assert %{
               "data" => %{
                 "id" => "00000000-0000-0000-0000-000000000146",
                 "oracle_card_id" => "10000000-0000-0000-0000-000000000001",
                 "set_code" => "M11"
               }
             } = json_response(conn, 200)
    end
  end
end
