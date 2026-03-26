defmodule GrimoireWeb.Openid.DiscoveryControllerTest do
  use GrimoireWeb.ConnCase, async: true

  test "returns the provider discovery document", %{conn: conn} do
    issuer = Application.fetch_env!(:boruta, Boruta.Oauth)[:issuer]

    conn = get(conn, ~p"/.well-known/openid-configuration")

    assert %{
             "issuer" => ^issuer,
             "authorization_endpoint" => auth_endpoint,
             "token_endpoint" => token_endpoint,
             "userinfo_endpoint" => userinfo_endpoint,
             "jwks_uri" => jwks_uri,
             "revocation_endpoint" => revocation_endpoint,
             "introspection_endpoint" => introspection_endpoint,
             "scopes_supported" => scopes_supported,
             "response_types_supported" => ["code"],
             "grant_types_supported" => grant_types_supported,
             "code_challenge_methods_supported" => code_challenge_methods_supported
           } = json_response(conn, 200)

    assert auth_endpoint == issuer <> "/openid/authorize"
    assert token_endpoint == issuer <> "/oauth/token"
    assert userinfo_endpoint == issuer <> "/openid/userinfo"
    assert jwks_uri == issuer <> "/openid/jwks"
    assert revocation_endpoint == issuer <> "/oauth/revoke"
    assert introspection_endpoint == issuer <> "/oauth/introspect"

    assert scopes_supported ==
             ~w(openid profile email cards:read cards:write catalog:read catalog:admin)

    assert grant_types_supported == ["authorization_code", "refresh_token"]
    assert code_challenge_methods_supported == ["S256", "plain"]
  end
end
