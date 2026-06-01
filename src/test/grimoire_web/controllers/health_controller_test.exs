defmodule GrimoireWeb.HealthControllerTest do
  use GrimoireWeb.ConnCase

  test "GET /api/health stays the lightweight app-readiness contract", %{conn: conn} do
    conn = get(conn, ~p"/api/health")

    assert json_response(conn, 200) == %{"status" => "ok", "service" => "grimoire"}
  end
end
