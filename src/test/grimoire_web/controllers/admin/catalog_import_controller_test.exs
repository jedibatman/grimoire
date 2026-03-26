defmodule GrimoireWeb.Admin.CatalogImportControllerTest do
  use GrimoireWeb.ConnCase

  import Grimoire.AccountsFixtures
  import Grimoire.CatalogFixtures
  import Grimoire.OauthFixtures

  setup %{conn: conn} do
    conn =
      conn
      |> put_req_header("accept", "application/json")

    {:ok, conn: conn}
  end

  test "requires the catalog:admin scope", %{conn: conn} do
    user = user_fixture(%{is_admin: true})
    token = access_token_fixture(user, ["catalog:read"])

    conn =
      conn
      |> put_req_header("authorization", "Bearer #{token.value}")
      |> post(~p"/api/v1/admin/catalog/mtg/import", %{source: "snapshot"})

    assert %{"errors" => %{"required_scopes" => ["catalog:admin"]}} = json_response(conn, 403)
  end

  test "requires an admin user even if the token has the admin scope", %{conn: conn} do
    user = user_fixture()
    token = access_token_fixture(user, ["catalog:admin"])

    conn =
      conn
      |> put_req_header("authorization", "Bearer #{token.value}")
      |> post(~p"/api/v1/admin/catalog/mtg/import", %{source: "snapshot"})

    assert %{"errors" => %{"detail" => detail}} = json_response(conn, 403)
    assert detail =~ "internal admin user"
  end

  test "imports the committed seed for admin users", %{conn: conn} do
    user = user_fixture(%{is_admin: true})
    token = access_token_fixture(user, ["catalog:admin"])

    with_seed_fixture(fn ->
      conn =
        conn
        |> put_req_header("authorization", "Bearer #{token.value}")
        |> post(~p"/api/v1/admin/catalog/mtg/import", %{source: "seed"})

      assert %{
               "data" => %{
                 "source_kind" => "seed",
                 "status" => "completed",
                 "card_count" => 4
               }
             } = json_response(conn, 200)
    end)
  end

  test "accepts snapshot imports from a provided file for admin users", %{conn: conn} do
    user = user_fixture(%{is_admin: true})
    token = access_token_fixture(user, ["catalog:admin"])

    conn =
      conn
      |> put_req_header("authorization", "Bearer #{token.value}")
      |> post(~p"/api/v1/admin/catalog/mtg/import", %{
        source: "snapshot",
        from_file: default_cards_fixture_path(),
        force: true
      })

    assert %{
             "data" => %{
               "source_kind" => "snapshot",
               "status" => "completed",
               "card_count" => 4
             }
           } = json_response(conn, 200)
  end
end
