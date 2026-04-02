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

  test "documents the additive recognition-specific health endpoint" do
    spec = ApiSpec.spec() |> OpenApi.to_map()

    assert spec["paths"]["/api/health"]["get"]["responses"]["200"]["content"]["application/json"][
             "schema"
           ]["$ref"] == "#/components/schemas/HealthResponse"

    recognition_health = spec["paths"]["/api/health/recognition"]["get"]
    recognition_schema = spec["components"]["schemas"]["RecognitionHealthResponse"]

    assert Map.keys(recognition_health["responses"]) |> Enum.sort() == ["200", "503"]

    assert recognition_schema["properties"]["status"]["enum"] == ["ok", "degraded"]

    assert recognition_schema["properties"]["service"]["enum"] == ["grimoire-recognition"]

    assert recognition_schema["properties"]["reason"]["enum"] == [
             "runtime_unavailable",
             "timeout",
             "runtime_failed",
             "invalid_response"
           ]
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

  test "documents browse-first catalog search parameters and metadata" do
    spec = ApiSpec.spec() |> OpenApi.to_map()
    get_operation = spec["paths"]["/api/v1/catalog/mtg/cards"]["get"]
    params = Map.new(get_operation["parameters"], &{&1["name"], &1})

    refute params["q"]["required"]
    assert params["sets"]["schema"]["type"] == "array"
    assert params["rarities"]["schema"]["type"] == "array"
    assert params["colors"]["schema"]["type"] == "array"
    assert params["types"]["schema"]["type"] == "array"

    meta = spec["components"]["schemas"]["CatalogSearchMeta"]["properties"]
    assert meta["has_more"]["type"] == "boolean"
    assert meta["next_page"]["type"] == ["integer", "null"]
    assert meta["mode"]["enum"] == ["browse", "search"]
  end

  test "documents catalog refresh job summary audit detail fields" do
    spec = ApiSpec.spec() |> OpenApi.to_map()
    summary = spec["components"]["schemas"]["CatalogRefreshJobSummary"]["properties"]

    assert Map.has_key?(summary, "import_source_updated_at")
    assert Map.has_key?(summary, "import_sets_updated_at")
    assert Map.has_key?(summary, "import_skipped_count")
  end

  test "documents UI-ready oracle and print fields" do
    spec = ApiSpec.spec() |> OpenApi.to_map()

    card_schema = spec["components"]["schemas"]["Card"]["properties"]
    assert Map.has_key?(card_schema, "copy_count")
    assert Map.has_key?(card_schema, "finish")
    assert Map.has_key?(card_schema, "unit_price_usd")
    assert Map.has_key?(card_schema, "unit_price_usd_display")
    assert Map.has_key?(card_schema, "estimated_value_usd")
    assert Map.has_key?(card_schema, "estimated_value_usd_display")
    assert Map.has_key?(card_schema, "valuation_status")

    oracle_summary = spec["components"]["schemas"]["CatalogOracleCardSummary"]["properties"]
    assert Map.has_key?(oracle_summary, "mana_cost")
    assert Map.has_key?(oracle_summary, "type_line")
    assert Map.has_key?(oracle_summary, "oracle_text")
    assert Map.has_key?(oracle_summary, "keywords")
    assert Map.has_key?(oracle_summary, "thumbnail_uri")
    assert Map.has_key?(oracle_summary, "released_at_display")

    print_summary = spec["components"]["schemas"]["CatalogPrintSummary"]["properties"]
    assert Map.has_key?(print_summary, "thumbnail_uri")
    assert Map.has_key?(print_summary, "type_line")
    assert Map.has_key?(print_summary, "is_special_print")
    assert Map.has_key?(print_summary, "is_variation")
    assert Map.has_key?(print_summary, "variation_of_print_id")
    assert Map.has_key?(print_summary, "variation_root_print_id")
    assert Map.has_key?(print_summary, "printed_text")
    assert Map.has_key?(print_summary, "flavor_text")
    assert Map.has_key?(print_summary, "prices")
    assert Map.has_key?(print_summary, "prices_display")
    assert Map.has_key?(print_summary, "released_at_display")
    assert Map.has_key?(print_summary, "available_finishes")

    print_list = spec["components"]["schemas"]["CatalogPrintList"]["properties"]
    assert Map.has_key?(print_list, "featured_print_id")
    assert Map.has_key?(print_list, "print_families")
    assert Map.has_key?(print_list, "special_prints")

    print_family = spec["components"]["schemas"]["CatalogPrintFamily"]["properties"]
    assert Map.has_key?(print_family, "root_print_id")
    assert Map.has_key?(print_family, "base_print")
    assert Map.has_key?(print_family, "variations")

    print_detail =
      spec["components"]["schemas"]["CatalogPrintDetail"]["allOf"]
      |> List.last()
      |> Map.fetch!("properties")

    assert Map.has_key?(print_detail, "purchase_links")
  end
end
