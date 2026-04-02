defmodule GrimoireWeb.Admin.CatalogImportControllerTest do
  use GrimoireWeb.ConnCase

  import Grimoire.AccountsFixtures
  import Grimoire.CatalogFixtures
  import Grimoire.OauthFixtures

  alias Grimoire.Repo
  alias Oban.Job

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

  test "queues the committed seed refresh for admin users", %{conn: conn} do
    user = user_fixture(%{is_admin: true})
    token = access_token_fixture(user, ["catalog:admin"])

    with_seed_fixture(fn ->
      conn =
        conn
        |> put_req_header("authorization", "Bearer #{token.value}")
        |> post(~p"/api/v1/admin/catalog/mtg/import", %{source: "seed"})

      assert %{
               "data" => %{
                 "id" => job_id,
                 "operation" => "catalog_refresh",
                 "operation_label" => "Seed refresh",
                 "queue" => "catalog_refresh",
                 "source_kind" => "seed",
                 "state" => "available",
                 "state_label" => "Queued",
                 "conflict" => false,
                 "import_status" => nil
               }
             } = json_response(conn, 202)

      assert %Job{id: ^job_id, state: "available", queue: "catalog_refresh"} =
               Repo.get!(Job, job_id)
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
        sets_from_file: sets_fixture_path(),
        force: true
      })

    assert %{
             "data" => %{
               "id" => job_id,
               "operation" => "catalog_refresh",
               "operation_label" => "Snapshot refresh",
               "queue" => "catalog_refresh",
               "source_kind" => "snapshot",
               "state" => "available",
               "state_label" => "Queued",
               "conflict" => false,
               "import_status" => nil
             }
           } = json_response(conn, 202)

    assert %Job{id: ^job_id, state: "available", queue: "catalog_refresh"} =
             Repo.get!(Job, job_id)
  end

  test "returns validation errors for unsupported sources and seed-only path misuse", %{
    conn: conn
  } do
    user = user_fixture(%{is_admin: true})
    token = access_token_fixture(user, ["catalog:admin"])

    invalid_source_conn =
      conn
      |> put_req_header("authorization", "Bearer #{token.value}")
      |> post(~p"/api/v1/admin/catalog/mtg/import", %{source: "bogus"})

    assert %{"errors" => %{"source_kind" => ["is invalid"]}} =
             json_response(invalid_source_conn, 422)

    seed_path_conn =
      conn
      |> recycle()
      |> put_req_header("accept", "application/json")
      |> put_req_header("authorization", "Bearer #{token.value}")
      |> post(~p"/api/v1/admin/catalog/mtg/import", %{
        source: "seed",
        from_file: default_cards_fixture_path()
      })

    assert %{"errors" => %{"from_file" => ["is only supported for `snapshot` refreshes"]}} =
             json_response(seed_path_conn, 422)
  end
end
