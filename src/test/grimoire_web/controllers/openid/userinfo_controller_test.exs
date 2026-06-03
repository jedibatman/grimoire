defmodule GrimoireWeb.Openid.UserinfoControllerTest do
  use GrimoireWeb.ConnCase, async: false

  import Grimoire.AccountsFixtures
  import Grimoire.OauthFixtures

  describe "userinfo" do
    test "rejects an unauthenticated GET request with a bearer-style challenge", %{conn: conn} do
      conn = get(conn, ~p"/openid/userinfo")

      assert response(conn, 401) == ""
      assert [challenge] = get_resp_header(conn, "www-authenticate")
      assert challenge =~ ~s(error="invalid_request")
    end

    test "rejects an unauthenticated POST request with a bearer-style challenge", %{conn: conn} do
      conn = post(conn, ~p"/openid/userinfo")

      assert response(conn, 401) == ""
      assert [challenge] = get_resp_header(conn, "www-authenticate")
      assert challenge =~ ~s(error="invalid_request")
    end

    test "returns user claims for an authorized access token", %{conn: conn} do
      user = user_fixture()
      user_id = user.id
      email = user.email
      token = access_token_fixture_exact(user, ["email"])

      conn =
        conn
        |> put_req_header("authorization", "Bearer #{token.value}")
        |> get(~p"/openid/userinfo")

      assert %{
               "sub" => ^user_id,
               "email" => ^email,
               "email_verified" => true
             } = json_response(conn, 200)
    end
  end
end
