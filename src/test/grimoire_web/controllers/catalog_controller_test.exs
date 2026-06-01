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
      assert detail =~ "docker compose --profile catalog run --rm catalog-bootstrap"
      assert detail =~ "docker compose --profile catalog run --rm catalog-sync"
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
      assert first["released_at_display"] == "Jul 16, 2010"
    end

    test "supports browse mode for an empty query", %{conn: conn} do
      synced_catalog_fixture()

      conn = get(conn, ~p"/api/v1/catalog/mtg/cards")

      assert %{"data" => cards, "meta" => %{"mode" => "browse"}} = json_response(conn, 200)
      assert "Lightning Strike" in Enum.map(cards, & &1["name"])
      assert "Command Tower" in Enum.map(cards, & &1["name"])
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
                 "print_families" => print_families,
                 "special_prints" => []
               }
             } = json_response(conn, 200)

      assert Enum.any?(print_families, fn family ->
               family["root_print_id"] == "00000000-0000-0000-0000-000000000146" and
                 family["base_print"]["id"] == "00000000-0000-0000-0000-000000000146" and
                 family["base_print"]["icon_svg_uri"] == "https://svgs.scryfall.io/sets/m11.svg" and
                 family["base_print"]["is_standard_family_print"] == true and
                 family["base_print"]["release_status"] == "released" and
                 family["base_print"]["is_variation"] == false and
                 family["base_print"]["variation_of_print_id"] == nil and
                 family["base_print"]["variation_root_print_id"] ==
                   "00000000-0000-0000-0000-000000000146" and
                 family["base_print"]["printed_text"] == nil and
                 family["base_print"]["flavor_text"] == nil and
                 family["variations"] == []
             end)
    end

    test "renders local print variations as nested print families", %{conn: conn} do
      import = catalog_import_fixture(%{set_count: 1})

      oracle_card =
        catalog_oracle_card_fixture(%{
          catalog_import: import,
          id: "30000000-0000-0000-0000-000000000301",
          name: "Diplomatic Relations",
          featured_print_id: "30000000-0000-0000-0000-000000000311"
        })

      catalog_set =
        catalog_set_fixture(%{
          catalog_import: import,
          code: "EOE",
          name: "Edge of Eternities",
          set_type: "expansion",
          released_at: ~D[2025-08-01]
        })

      base_print =
        catalog_print_fixture(%{
          catalog_import: import,
          catalog_set: catalog_set,
          oracle_card: oracle_card,
          id: "30000000-0000-0000-0000-000000000311",
          set_code: "EOE",
          set_name: "Edge of Eternities",
          collector_number: "177",
          released_at: ~D[2025-08-01],
          rarity: "common",
          printed_text: "Target creature gets +4/+0 and gains vigilance until end of turn."
        })

      catalog_print_fixture(%{
        catalog_import: import,
        catalog_set: catalog_set,
        oracle_card: oracle_card,
        id: "30000000-0000-0000-0000-000000000312",
        set_code: "EOE",
        set_name: "Edge of Eternities",
        collector_number: "177†",
        released_at: ~D[2026-03-21],
        rarity: "common",
        is_variation: true,
        variation_of_print_id: base_print.id,
        variation_root_print_id: base_print.id,
        printed_text:
          "Target creature you control gets +4/+0 and gains vigilance until end of turn.",
        flavor_text: "Trust is the first treaty."
      })

      conn = get(conn, ~p"/api/v1/catalog/mtg/cards/30000000-0000-0000-0000-000000000301/prints")

      assert %{
               "data" => %{
                 "print_families" => [
                   %{
                     "root_print_id" => "30000000-0000-0000-0000-000000000311",
                     "base_print" => %{
                       "id" => "30000000-0000-0000-0000-000000000311",
                       "is_variation" => false,
                       "variation_of_print_id" => nil,
                       "variation_root_print_id" => "30000000-0000-0000-0000-000000000311",
                       "printed_text" =>
                         "Target creature gets +4/+0 and gains vigilance until end of turn.",
                       "flavor_text" => nil
                     },
                     "variations" => [
                       %{
                         "id" => "30000000-0000-0000-0000-000000000312",
                         "is_variation" => true,
                         "variation_of_print_id" => "30000000-0000-0000-0000-000000000311",
                         "variation_root_print_id" => "30000000-0000-0000-0000-000000000311",
                         "printed_text" =>
                           "Target creature you control gets +4/+0 and gains vigilance until end of turn.",
                         "flavor_text" => "Trust is the first treaty."
                       }
                     ]
                   }
                 ]
               }
             } = json_response(conn, 200)
    end
  end

  describe "print_show" do
    test "renders a single print", %{conn: conn} do
      import = catalog_import_fixture(%{set_count: 1})

      oracle_card =
        catalog_oracle_card_fixture(%{
          catalog_import: import,
          id: "40000000-0000-0000-0000-000000000001",
          name: "Lightning Bolt",
          featured_print_id: "40000000-0000-0000-0000-000000000101"
        })

      catalog_set =
        catalog_set_fixture(%{
          catalog_import: import,
          code: "M11",
          name: "Magic 2011",
          set_type: "core"
        })

      catalog_print_fixture(%{
        catalog_import: import,
        catalog_set: catalog_set,
        oracle_card: oracle_card,
        id: "40000000-0000-0000-0000-000000000101",
        set_code: "M11",
        set_name: "Magic 2011",
        collector_number: "146",
        finishes: ["nonfoil", "foil"],
        prices: %{
          "usd" => "1.23",
          "usd_foil" => "2.34",
          "usd_etched" => nil,
          "eur" => "1.10",
          "eur_foil" => "2.05",
          "tix" => "0.12"
        }
      })

      conn = get(conn, ~p"/api/v1/catalog/mtg/prints/40000000-0000-0000-0000-000000000101")

      assert %{
               "data" => %{
                 "id" => "40000000-0000-0000-0000-000000000101",
                 "oracle_card_id" => "40000000-0000-0000-0000-000000000001",
                 "set_code" => "M11",
                 "release_status" => "released",
                 "is_variation" => false,
                 "variation_of_print_id" => nil,
                 "available_finishes" => ["nonfoil", "foil"],
                 "prices" => %{
                   "usd" => "1.23",
                   "usd_foil" => "2.34",
                   "usd_etched" => nil,
                   "eur" => "1.10",
                   "eur_foil" => "2.05",
                   "tix" => "0.12"
                 },
                 "prices_display" => %{
                   "usd" => "$1.23",
                   "usd_foil" => "$2.34"
                 },
                 "purchase_links" => %{}
               }
             } = json_response(conn, 200)
    end

    test "formats display fields using the saved locale", %{} do
      user = user_fixture(%{preferred_locale: "en-GB"})
      token = access_token_fixture(user, ["catalog:read"])

      import = catalog_import_fixture(%{set_count: 1})

      oracle_card =
        catalog_oracle_card_fixture(%{
          catalog_import: import,
          id: "40000000-0000-0000-0000-000000000201",
          name: "Lightning Bolt",
          featured_print_id: "40000000-0000-0000-0000-000000000202"
        })

      catalog_set =
        catalog_set_fixture(%{
          catalog_import: import,
          code: "M11",
          name: "Magic 2011",
          set_type: "core",
          released_at: ~D[2010-07-16]
        })

      catalog_print_fixture(%{
        catalog_import: import,
        catalog_set: catalog_set,
        oracle_card: oracle_card,
        id: "40000000-0000-0000-0000-000000000202",
        set_code: "M11",
        set_name: "Magic 2011",
        collector_number: "146",
        released_at: ~D[2010-07-16],
        prices: %{
          "usd" => "1.23",
          "usd_foil" => "2.34",
          "usd_etched" => nil,
          "eur" => "1.10",
          "eur_foil" => "2.05",
          "tix" => "0.12"
        }
      })

      conn =
        build_conn()
        |> put_req_header("accept", "application/json")
        |> put_req_header("authorization", "Bearer #{token.value}")
        |> put_req_header("accept-language", "en-US,en;q=0.9")

      conn = get(conn, ~p"/api/v1/catalog/mtg/prints/40000000-0000-0000-0000-000000000202")

      assert %{
               "released_at_display" => "16 Jul 2010",
               "prices_display" => %{"eur" => "€1.10", "eur_foil" => "€2.05"}
             } = json_response(conn, 200)["data"]
    end
  end
end
