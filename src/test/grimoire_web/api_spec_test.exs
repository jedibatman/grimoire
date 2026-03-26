defmodule GrimoireWeb.ApiSpecTest do
  use ExUnit.Case, async: true

  alias GrimoireWeb.ApiSpec
  alias OpenApiSpex.OpenApi

  test "declares the OAuth2 authorization code security scheme" do
    spec = ApiSpec.spec() |> OpenApi.to_map()
    security_scheme = spec["components"]["securitySchemes"]["oauth2"]

    assert security_scheme["type"] == "oauth2"

    assert security_scheme["flows"]["authorizationCode"]["authorizationUrl"] ==
             "/openid/authorize"

    assert security_scheme["flows"]["authorizationCode"]["tokenUrl"] == "/oauth/token"
    assert Map.has_key?(security_scheme["flows"]["authorizationCode"]["scopes"], "catalog:read")
    assert Map.has_key?(security_scheme["flows"]["authorizationCode"]["scopes"], "catalog:admin")
    assert Map.has_key?(security_scheme["flows"]["authorizationCode"]["scopes"], "cards:read")
    assert Map.has_key?(security_scheme["flows"]["authorizationCode"]["scopes"], "cards:write")
  end

  test "documents the versioned card and catalog endpoints" do
    spec = ApiSpec.spec() |> OpenApi.to_map()

    assert Map.has_key?(spec["paths"], "/api/v1/cards")
    assert Map.has_key?(spec["paths"], "/api/v1/cards/{id}")
    assert Map.has_key?(spec["paths"], "/api/v1/catalog/mtg/cards")
    assert Map.has_key?(spec["paths"], "/api/v1/catalog/mtg/cards/{id}")
    assert Map.has_key?(spec["paths"], "/api/v1/catalog/mtg/cards/{id}/prints")
    assert Map.has_key?(spec["paths"], "/api/v1/catalog/mtg/prints/{id}")
    assert Map.has_key?(spec["paths"], "/api/v1/admin/catalog/mtg/import")
  end
end
