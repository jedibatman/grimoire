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
      conn = get(conn, ~p"/api/v1/catalog/mtg/cards")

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

    test "renders Oracle-card search results with infinite-scroll metadata", %{conn: conn} do
      synced_catalog_fixture()

      conn = get(conn, ~p"/api/v1/catalog/mtg/cards?q=lightning bolt")
      body = json_response(conn, 200)

      assert %{
               "data" => [first | _rest],
               "meta" => %{
                 "page" => 1,
                 "total_entries" => total_entries,
                 "has_more" => false,
                 "next_page" => nil,
                 "mode" => "search"
               }
             } = body

      assert total_entries >= 1
      assert first["name"] == "Lightning Bolt"
      assert first["print_count"] == 2
      assert first["standard_family_print_count"] == 1
      assert first["mana_cost"] == "{R}"
      assert first["type_line"] == "Instant"

      assert [%{"symbol" => "{R}"}] =
               Enum.map(first["color_identity_symbols"], &Map.take(&1, ["symbol"]))

      assert first["is_released"] == true
      assert first["release_status"] == "released"
    end

    test "supports browse mode for an empty query", %{conn: conn} do
      synced_catalog_fixture()

      conn = get(conn, ~p"/api/v1/catalog/mtg/cards")

      assert %{
               "data" => [%{"name" => "Lightning Strike"} | _rest],
               "meta" => %{"mode" => "browse"}
             } = json_response(conn, 200)
    end

    test "filters by sets, colors, and card types", %{conn: conn} do
      synced_catalog_fixture()

      conn =
        get(conn, "/api/v1/catalog/mtg/cards",
          q: "lightning",
          sets: ["M11"],
          colors: ["R"],
          types: ["instant"]
        )

      assert %{"data" => [%{"name" => "Lightning Bolt", "print_count" => 2}]} =
               json_response(conn, 200)
    end

    test "requires one matching print to satisfy combined set and rarity filters", %{conn: conn} do
      import = synced_catalog_fixture()

      non_matching_oracle =
        catalog_oracle_card_fixture(%{
          catalog_import: import,
          id: "20000000-0000-0000-0000-000000000001",
          name: "Filter Drake"
        })

      amonkhet_set =
        catalog_set_fixture(%{
          catalog_import: import,
          code: "TST",
          name: "Test Set",
          set_type: "expansion"
        })

      catalog_print_fixture(%{
        catalog_import: import,
        catalog_set: amonkhet_set,
        oracle_card: non_matching_oracle,
        id: "20000000-0000-0000-0000-000000000101",
        set_code: "TST",
        set_name: "Test Set",
        set_type: "expansion",
        collector_number: "12",
        rarity: "common"
      })

      catalog_print_fixture(%{
        catalog_import: import,
        oracle_card: non_matching_oracle,
        id: "20000000-0000-0000-0000-000000000102",
        set_code: "MOM",
        set_name: "March of the Machine",
        set_type: "expansion",
        collector_number: "214",
        rarity: "mythic"
      })

      matching_oracle =
        catalog_oracle_card_fixture(%{
          catalog_import: import,
          id: "20000000-0000-0000-0000-000000000002",
          name: "Filter Angel"
        })

      catalog_print_fixture(%{
        catalog_import: import,
        catalog_set: amonkhet_set,
        oracle_card: matching_oracle,
        id: "20000000-0000-0000-0000-000000000201",
        set_code: "TST",
        set_name: "Test Set",
        set_type: "expansion",
        collector_number: "99",
        rarity: "mythic"
      })

      conn = get(conn, "/api/v1/catalog/mtg/cards", sets: ["TST"], rarities: ["mythic"])

      assert %{
               "data" => [
                 %{
                   "id" => "20000000-0000-0000-0000-000000000002",
                   "display_print" => %{"id" => "20000000-0000-0000-0000-000000000201"}
                 }
               ]
             } = json_response(conn, 200)
    end

    test "returns fuzzy matches for near-miss spellings", %{conn: conn} do
      synced_catalog_fixture()

      conn = get(conn, ~p"/api/v1/catalog/mtg/cards?q=lighning bolt")
      body = json_response(conn, 200)

      assert %{"data" => [%{"name" => "Lightning Bolt"} | _rest]} = body
    end

    test "hides art-series Oracle concepts from normal search results", %{conn: conn} do
      import = synced_catalog_fixture()

      catalog_oracle_card_fixture(%{
        catalog_import: import,
        id: "10000000-0000-0000-0000-000000000099",
        name: "Lightning Bolt",
        face_names: ["Lightning Bolt"],
        featured_print_id: "00000000-0000-0000-0000-000000000199",
        print_count: 1,
        standard_family_print_count: 1,
        payload: %{
          "name" => "Lightning Bolt",
          "layout" => "art_series",
          "set_type" => "art_series",
          "type_line" => "Card // Card"
        }
      })

      conn = get(conn, ~p"/api/v1/catalog/mtg/cards?q=lightning bolt")
      body = json_response(conn, 200)

      assert %{"data" => [%{"id" => "10000000-0000-0000-0000-000000000001"}]} = body
    end
  end

  describe "show" do
    test "renders a single Oracle card", %{conn: conn} do
      synced_catalog_fixture()

      conn = get(conn, ~p"/api/v1/catalog/mtg/cards/10000000-0000-0000-0000-000000000001")
      body = json_response(conn, 200)

      assert %{
               "data" => %{
                 "id" => "10000000-0000-0000-0000-000000000001",
                 "name" => "Lightning Bolt",
                 "print_count" => 2,
                 "type_line" => "Instant",
                 "mana_cost" => "{R}",
                 "mana_symbols" => [%{"symbol" => "{R}"}],
                 "release_status" => "released",
                 "legalities" => [%{"key" => "standard"} | _rest],
                 "face_count" => 1
               }
             } = body

      assert [%{"symbol" => "{R}"}] =
               Enum.map(body["data"]["color_identity_symbols"], &Map.take(&1, ["symbol"]))
    end

    test "renders face metadata for multi-face Oracle cards", %{conn: conn} do
      synced_catalog_fixture()

      conn = get(conn, ~p"/api/v1/catalog/mtg/cards/10000000-0000-0000-0000-000000000003")

      assert %{
               "data" => %{
                 "name" => "Delver of Secrets // Insectile Aberration",
                 "face_count" => 2,
                 "card_faces" => [
                   %{"name" => "Delver of Secrets"},
                   %{"name" => "Insectile Aberration", "oracle_text" => "Flying"}
                 ]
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
                 "featured_print_id" => "00000000-0000-0000-0000-000000000146",
                 "standard_family_prints" => [
                   %{
                     "id" => "00000000-0000-0000-0000-000000000146",
                     "icon_svg_uri" => "https://svgs.scryfall.io/sets/m11.svg",
                     "is_standard_family_print" => true,
                     "release_status" => "released"
                   }
                 ],
                 "other_prints" => [%{"id" => "00000000-0000-0000-0000-000000000152"}],
                 "special_prints" => []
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
                 "set_code" => "M11",
                 "release_status" => "released"
               }
             } = json_response(conn, 200)
    end
  end
end
