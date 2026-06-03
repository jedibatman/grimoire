defmodule GrimoireWeb.Openid.JwksControllerTest do
  use GrimoireWeb.ConnCase, async: false

  import Grimoire.OauthFixtures

  test "returns a non-empty JSON web key set", %{conn: conn} do
    oauth_client_fixture()
    conn = get(conn, ~p"/openid/jwks")

    assert %{"keys" => [first_key | _rest]} = json_response(conn, 200)
    assert first_key["kty"] == "RSA"
    assert is_binary(first_key["kid"])
    assert is_binary(first_key["n"])
    assert is_binary(first_key["e"])
  end
end
