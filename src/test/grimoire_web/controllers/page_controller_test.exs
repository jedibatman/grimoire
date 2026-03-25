defmodule GrimoireWeb.PageControllerTest do
  use GrimoireWeb.ConnCase

  test "GET /", %{conn: conn} do
    conn = get(conn, ~p"/")

    assert html_response(conn, 200) =~
             "Catalog your cardboard without surrendering identity control."
  end
end
