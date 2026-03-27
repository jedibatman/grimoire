defmodule GrimoireWeb.PageControllerTest do
  use GrimoireWeb.ConnCase

  test "GET /", %{conn: conn} do
    conn = get(conn, ~p"/")

    html = html_response(conn, 200)

    assert html =~ "Keep your card catalog calm."
    assert html =~ "A personal Magic collection manager"
  end
end
