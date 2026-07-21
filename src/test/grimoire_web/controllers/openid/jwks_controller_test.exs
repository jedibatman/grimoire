defmodule GrimoireWeb.Openid.JwksControllerTest do
  use GrimoireWeb.ConnCase, async: false

  import Grimoire.OauthFixtures

  alias Grimoire.OidcTokenVerifier

  test "returns unique, strong, public-only RSA signing keys", %{conn: conn} do
    oauth_client_fixture()
    conn = get(conn, ~p"/openid/jwks")

    assert %{"keys" => keys} = json_response(conn, 200)
    assert :ok = OidcTokenVerifier.validate_public_jwks(keys)
  end
end
