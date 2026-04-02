defmodule GrimoireWeb.ApiSpec do
  @moduledoc """
  OpenAPI definition for the versioned Grimoire REST surface.
  """

  alias OpenApiSpex.OpenApi.Decode

  @games ~w(mtg pokemon lorcana yugioh other)
  @finishes ~w(unknown nonfoil foil etched)
  @conditions ~w(mint near_mint light_played moderately_played heavily_played damaged)

  def spec do
    Decode.decode(%{
      "openapi" => "3.1.0",
      "info" => %{
        "title" => "Grimoire API",
        "version" => "v1",
        "description" =>
          "Versioned REST API for Grimoire collection management. Browser auth uses magic links and external OIDC, while API access uses OAuth2/OIDC bearer tokens minted by Grimoire."
      },
      "servers" => [%{"url" => "/"}],
      "paths" => %{
        "/api/health" => %{
          "get" => %{
            "summary" => "Health check",
            "responses" => %{
              "200" => %{
                "description" => "Service is healthy",
                "content" => %{
                  "application/json" => %{
                    "schema" => %{"$ref" => "#/components/schemas/HealthResponse"}
                  }
                }
              }
            }
          }
        },
        "/api/health/recognition" => %{
          "get" => %{
            "summary" => "Recognition runtime health check",
            "responses" => %{
              "200" => %{
                "description" => "Recognition runtime is healthy",
                "content" => %{
                  "application/json" => %{
                    "schema" => %{
                      "$ref" => "#/components/schemas/RecognitionHealthResponse"
                    }
                  }
                }
              },
              "503" => %{
                "description" => "Recognition runtime is degraded or unavailable",
                "content" => %{
                  "application/json" => %{
                    "schema" => %{
                      "$ref" => "#/components/schemas/RecognitionHealthResponse"
                    }
                  }
                }
              }
            }
          }
        },
        "/api/v1/cards" => %{
          "get" => %{
            "summary" => "List collection cards",
            "operationId" => "listCards",
            "security" => [%{"oauth2" => ["cards:read"]}],
            "responses" => %{
              "200" => %{
                "description" => "Cards visible to the authenticated resource owner",
                "content" => %{
                  "application/json" => %{
                    "schema" => %{"$ref" => "#/components/schemas/CardListResponse"}
                  }
                }
              },
              "401" => error_response("Authentication is required"),
              "403" => error_response("The token is missing the required scopes")
            }
          },
          "post" => %{
            "summary" => "Create a collection card",
            "operationId" => "createCard",
            "security" => [%{"oauth2" => ["cards:write"]}],
            "requestBody" => %{
              "required" => true,
              "content" => %{
                "application/json" => %{
                  "schema" => %{"$ref" => "#/components/schemas/CardWriteRequest"}
                }
              }
            },
            "responses" => %{
              "201" => %{
                "description" => "Created card",
                "content" => %{
                  "application/json" => %{
                    "schema" => %{"$ref" => "#/components/schemas/CardResponse"}
                  }
                }
              },
              "401" => error_response("Authentication is required"),
              "403" => error_response("The token is missing the required scopes"),
              "422" => validation_error_response()
            }
          }
        },
        "/api/v1/cards/{id}" => %{
          "parameters" => [
            %{
              "name" => "id",
              "in" => "path",
              "required" => true,
              "description" => "Card UUID",
              "schema" => %{"type" => "string", "format" => "uuid"}
            }
          ],
          "get" => %{
            "summary" => "Fetch a single collection card",
            "operationId" => "getCard",
            "security" => [%{"oauth2" => ["cards:read"]}],
            "responses" => %{
              "200" => %{
                "description" => "Requested card",
                "content" => %{
                  "application/json" => %{
                    "schema" => %{"$ref" => "#/components/schemas/CardResponse"}
                  }
                }
              },
              "401" => error_response("Authentication is required"),
              "403" => error_response("The token is missing the required scopes"),
              "404" => error_response("The card could not be found")
            }
          },
          "patch" => %{
            "summary" => "Update a collection card",
            "operationId" => "updateCard",
            "security" => [%{"oauth2" => ["cards:write"]}],
            "requestBody" => %{
              "required" => true,
              "content" => %{
                "application/json" => %{
                  "schema" => %{"$ref" => "#/components/schemas/CardWriteRequest"}
                }
              }
            },
            "responses" => %{
              "200" => %{
                "description" => "Updated card",
                "content" => %{
                  "application/json" => %{
                    "schema" => %{"$ref" => "#/components/schemas/CardResponse"}
                  }
                }
              },
              "401" => error_response("Authentication is required"),
              "403" => error_response("The token is missing the required scopes"),
              "404" => error_response("The card could not be found"),
              "422" => validation_error_response()
            }
          },
          "delete" => %{
            "summary" => "Delete a collection card",
            "operationId" => "deleteCard",
            "security" => [%{"oauth2" => ["cards:write"]}],
            "responses" => %{
              "204" => %{"description" => "Card deleted"},
              "401" => error_response("Authentication is required"),
              "403" => error_response("The token is missing the required scopes"),
              "404" => error_response("The card could not be found")
            }
          }
        },
        "/api/v1/catalog/mtg/cards" => %{
          "get" => %{
            "summary" => "Search MTG Oracle cards",
            "operationId" => "searchCatalogCards",
            "security" => [%{"oauth2" => ["catalog:read"]}],
            "parameters" => [
              %{
                "name" => "q",
                "in" => "query",
                "required" => false,
                "description" =>
                  "Card name or face name search text. Omit or set to * to browse.",
                "schema" => %{"type" => "string"}
              },
              %{
                "name" => "sets",
                "in" => "query",
                "required" => false,
                "style" => "form",
                "explode" => true,
                "description" =>
                  "Set codes. When combined with rarities, one matching local print must satisfy the print-scoped filters together.",
                "schema" => %{"type" => "array", "items" => %{"type" => "string"}}
              },
              %{
                "name" => "rarities",
                "in" => "query",
                "required" => false,
                "style" => "form",
                "explode" => true,
                "description" =>
                  "Print rarities. Combined with sets using same-print matching, not independent print matches.",
                "schema" => %{"type" => "array", "items" => %{"type" => "string"}}
              },
              %{
                "name" => "colors",
                "in" => "query",
                "required" => false,
                "style" => "form",
                "explode" => true,
                "schema" => %{"type" => "array", "items" => %{"type" => "string"}}
              },
              %{
                "name" => "types",
                "in" => "query",
                "required" => false,
                "style" => "form",
                "explode" => true,
                "schema" => %{"type" => "array", "items" => %{"type" => "string"}}
              },
              %{
                "name" => "page",
                "in" => "query",
                "required" => false,
                "schema" => %{"type" => "integer", "minimum" => 1}
              }
            ],
            "responses" => %{
              "200" => %{
                "description" => "Paginated MTG catalog results",
                "content" => %{
                  "application/json" => %{
                    "schema" => %{"$ref" => "#/components/schemas/CatalogSearchResponse"}
                  }
                }
              },
              "401" => error_response("Authentication is required"),
              "403" => error_response("The token is missing the required scopes"),
              "503" => error_response("The MTG catalog has not been synced yet")
            }
          }
        },
        "/api/v1/catalog/mtg/cards/{id}" => %{
          "parameters" => [
            %{
              "name" => "id",
              "in" => "path",
              "required" => true,
              "description" => "Scryfall Oracle card UUID",
              "schema" => %{"type" => "string", "format" => "uuid"}
            }
          ],
          "get" => %{
            "summary" => "Fetch a single MTG Oracle card",
            "operationId" => "getCatalogCard",
            "security" => [%{"oauth2" => ["catalog:read"]}],
            "responses" => %{
              "200" => %{
                "description" => "Requested MTG Oracle card",
                "content" => %{
                  "application/json" => %{
                    "schema" => %{
                      "$ref" => "#/components/schemas/CatalogOracleCardDetailResponse"
                    }
                  }
                }
              },
              "401" => error_response("Authentication is required"),
              "403" => error_response("The token is missing the required scopes"),
              "404" => error_response("The Oracle card could not be found"),
              "503" => error_response("The MTG catalog has not been synced yet")
            }
          }
        },
        "/api/v1/catalog/mtg/cards/{id}/prints" => %{
          "parameters" => [
            %{
              "name" => "id",
              "in" => "path",
              "required" => true,
              "description" => "Scryfall Oracle card UUID",
              "schema" => %{"type" => "string", "format" => "uuid"}
            }
          ],
          "get" => %{
            "summary" => "List printings for a single MTG Oracle card",
            "operationId" => "listCatalogCardPrints",
            "security" => [%{"oauth2" => ["catalog:read"]}],
            "responses" => %{
              "200" => %{
                "description" => "Grouped prints for the requested MTG Oracle card",
                "content" => %{
                  "application/json" => %{
                    "schema" => %{"$ref" => "#/components/schemas/CatalogPrintListResponse"}
                  }
                }
              },
              "401" => error_response("Authentication is required"),
              "403" => error_response("The token is missing the required scopes"),
              "404" => error_response("The Oracle card could not be found"),
              "503" => error_response("The MTG catalog has not been synced yet")
            }
          }
        },
        "/api/v1/catalog/mtg/prints/{id}" => %{
          "parameters" => [
            %{
              "name" => "id",
              "in" => "path",
              "required" => true,
              "description" => "Scryfall print UUID",
              "schema" => %{"type" => "string", "format" => "uuid"}
            }
          ],
          "get" => %{
            "summary" => "Fetch a single MTG print",
            "operationId" => "getCatalogPrint",
            "security" => [%{"oauth2" => ["catalog:read"]}],
            "responses" => %{
              "200" => %{
                "description" => "Requested MTG print",
                "content" => %{
                  "application/json" => %{
                    "schema" => %{"$ref" => "#/components/schemas/CatalogPrintDetailResponse"}
                  }
                }
              },
              "401" => error_response("Authentication is required"),
              "403" => error_response("The token is missing the required scopes"),
              "404" => error_response("The print could not be found"),
              "503" => error_response("The MTG catalog has not been synced yet")
            }
          }
        },
        "/api/v1/admin/catalog/mtg/import" => %{
          "post" => %{
            "summary" => "Run a privileged MTG catalog import",
            "operationId" => "adminImportCatalog",
            "security" => [%{"oauth2" => ["catalog:admin"]}],
            "requestBody" => %{
              "required" => true,
              "content" => %{
                "application/json" => %{
                  "schema" => %{"$ref" => "#/components/schemas/CatalogImportRequest"}
                }
              }
            },
            "responses" => %{
              "202" => %{
                "description" => "Import job accepted",
                "content" => %{
                  "application/json" => %{
                    "schema" => %{"$ref" => "#/components/schemas/CatalogRefreshJobResponse"}
                  }
                }
              },
              "401" => error_response("Authentication is required"),
              "403" =>
                error_response(
                  "The token is missing the required scopes or the user is not an admin"
                ),
              "422" => validation_error_response()
            }
          }
        }
      },
      "components" => %{
        "securitySchemes" => %{
          "oauth2" => %{
            "type" => "oauth2",
            "description" => "Use an authorization code + PKCE flow issued by Grimoire.",
            "flows" => %{
              "authorizationCode" => %{
                "authorizationUrl" => "/openid/authorize",
                "tokenUrl" => "/oauth/token",
                "scopes" => %{
                  "openid" => "OpenID Connect identity scope",
                  "profile" => "Basic profile claims",
                  "email" => "Email address claims",
                  "catalog:read" => "Read MTG catalog data",
                  "catalog:admin" => "Run privileged MTG catalog imports",
                  "cards:read" => "Read collection cards",
                  "cards:write" => "Create, update, and delete collection cards"
                }
              }
            }
          }
        },
        "schemas" => %{
          "HealthResponse" => %{
            "type" => "object",
            "required" => ["status", "service"],
            "properties" => %{
              "status" => %{"type" => "string", "enum" => ["ok"]},
              "service" => %{"type" => "string"}
            }
          },
          "RecognitionHealthResponse" => %{
            "type" => "object",
            "required" => ["status", "service"],
            "properties" => %{
              "status" => %{"type" => "string", "enum" => ["ok", "degraded"]},
              "service" => %{"type" => "string", "enum" => ["grimoire-recognition"]},
              "reason" => %{
                "type" => "string",
                "enum" => [
                  "runtime_unavailable",
                  "timeout",
                  "runtime_failed",
                  "invalid_response"
                ]
              }
            }
          },
          "Card" => card_schema(),
          "CatalogOracleCardSummary" => catalog_oracle_card_summary_schema(),
          "CatalogOracleCardDetail" => catalog_oracle_card_detail_schema(),
          "CatalogCardFace" => catalog_card_face_schema(),
          "CatalogManaSymbol" => catalog_mana_symbol_schema(),
          "CatalogLegalityRow" => catalog_legality_row_schema(),
          "CatalogPrintSummary" => catalog_print_summary_schema(),
          "CatalogPrintFamily" => catalog_print_family_schema(),
          "CatalogPrintDetail" => catalog_print_detail_schema(),
          "CatalogPrintList" => catalog_print_list_schema(),
          "CatalogSearchMeta" => %{
            "type" => "object",
            "required" => [
              "page",
              "page_size",
              "total_entries",
              "total_pages",
              "has_more",
              "mode"
            ],
            "properties" => %{
              "page" => %{"type" => "integer"},
              "page_size" => %{"type" => "integer"},
              "total_entries" => %{"type" => "integer"},
              "total_pages" => %{"type" => "integer"},
              "has_more" => %{"type" => "boolean"},
              "next_page" => %{"type" => ["integer", "null"]},
              "mode" => %{"type" => "string", "enum" => ["browse", "search"]}
            }
          },
          "CardResponse" =>
            response_schema(%{"data" => %{"$ref" => "#/components/schemas/Card"}}),
          "CardListResponse" =>
            response_schema(%{
              "data" => %{"type" => "array", "items" => %{"$ref" => "#/components/schemas/Card"}}
            }),
          "CatalogSearchResponse" =>
            response_schema(%{
              "data" => %{
                "type" => "array",
                "items" => %{"$ref" => "#/components/schemas/CatalogOracleCardSummary"}
              },
              "meta" => %{"$ref" => "#/components/schemas/CatalogSearchMeta"}
            }),
          "CatalogOracleCardDetailResponse" =>
            response_schema(%{
              "data" => %{"$ref" => "#/components/schemas/CatalogOracleCardDetail"}
            }),
          "CatalogPrintListResponse" =>
            response_schema(%{"data" => %{"$ref" => "#/components/schemas/CatalogPrintList"}}),
          "CatalogPrintDetailResponse" =>
            response_schema(%{"data" => %{"$ref" => "#/components/schemas/CatalogPrintDetail"}}),
          "CatalogRefreshJobSummary" => catalog_refresh_job_summary_schema(),
          "CatalogRefreshJobResponse" =>
            response_schema(%{
              "data" => %{"$ref" => "#/components/schemas/CatalogRefreshJobSummary"}
            }),
          "CatalogImportRequest" => %{
            "type" => "object",
            "required" => ["source"],
            "properties" => %{
              "source" => %{"type" => "string", "enum" => ["seed", "snapshot"]},
              "force" => %{"type" => "boolean", "default" => false},
              "from_file" => %{"type" => ["string", "null"]},
              "sets_from_file" => %{"type" => ["string", "null"]}
            }
          },
          "CardWritePayload" => %{
            "type" => "object",
            "required" => ["quantity", "finish", "condition"],
            "properties" => %{
              "catalog_print_id" => %{"type" => ["string", "null"], "format" => "uuid"},
              "game" => %{"type" => "string", "enum" => @games, "default" => "mtg"},
              "name" => %{"type" => ["string", "null"]},
              "set_code" => %{"type" => ["string", "null"]},
              "collector_number" => %{"type" => ["string", "null"]},
              "quantity" => %{"type" => "integer", "minimum" => 1, "default" => 1},
              "finish" => %{"type" => "string", "enum" => @finishes, "default" => "nonfoil"},
              "condition" => %{
                "type" => "string",
                "enum" => @conditions,
                "default" => "near_mint"
              },
              "notes" => %{"type" => ["string", "null"]}
            }
          },
          "CardWriteRequest" =>
            response_schema(%{"card" => %{"$ref" => "#/components/schemas/CardWritePayload"}}),
          "ErrorResponse" => %{
            "type" => "object",
            "required" => ["errors"],
            "properties" => %{
              "errors" => %{
                "type" => "object",
                "properties" => %{"detail" => %{"type" => "string"}}
              }
            }
          },
          "ValidationErrorResponse" => %{
            "type" => "object",
            "required" => ["errors"],
            "properties" => %{
              "errors" => %{
                "type" => "object",
                "additionalProperties" => %{"type" => "array", "items" => %{"type" => "string"}}
              }
            }
          }
        }
      }
    })
  end

  defp card_schema do
    %{
      "type" => "object",
      "required" => ["id", "game", "name", "copy_count", "quantity", "finish", "condition"],
      "properties" => %{
        "id" => %{"type" => "string", "format" => "uuid"},
        "catalog_print_id" => %{"type" => ["string", "null"], "format" => "uuid"},
        "game" => %{"type" => "string", "enum" => @games},
        "name" => %{"type" => "string"},
        "set_code" => %{"type" => ["string", "null"]},
        "collector_number" => %{"type" => ["string", "null"]},
        "copy_count" => %{"type" => "integer"},
        "quantity" => %{"type" => "integer"},
        "finish" => %{"type" => "string", "enum" => @finishes},
        "condition" => %{"type" => "string", "enum" => @conditions},
        "notes" => %{"type" => ["string", "null"]},
        "unit_price_usd" => %{"type" => ["string", "null"]},
        "unit_price_usd_display" => %{"type" => ["string", "null"]},
        "estimated_value_usd" => %{"type" => ["string", "null"]},
        "estimated_value_usd_display" => %{"type" => ["string", "null"]},
        "valuation_status" => %{
          "type" => ["string", "null"],
          "enum" => ["priced", "missing_finish", "missing_price", nil]
        }
      }
    }
  end

  defp catalog_oracle_card_summary_schema do
    %{
      "type" => "object",
      "required" => ["id", "name", "print_count", "standard_family_print_count"],
      "properties" => %{
        "id" => %{"type" => "string", "format" => "uuid"},
        "name" => %{"type" => "string"},
        "face_names" => %{"type" => "array", "items" => %{"type" => "string"}},
        "print_count" => %{"type" => "integer"},
        "standard_family_print_count" => %{"type" => "integer"},
        "featured_print_id" => %{"type" => ["string", "null"], "format" => "uuid"},
        "display_print_id" => %{"type" => ["string", "null"], "format" => "uuid"},
        "display_print" => %{
          "anyOf" => [
            %{"$ref" => "#/components/schemas/CatalogPrintSummary"},
            %{"type" => "null"}
          ]
        },
        "image_uri" => %{"type" => ["string", "null"], "format" => "uri"},
        "thumbnail_uri" => %{"type" => ["string", "null"], "format" => "uri"},
        "scryfall_uri" => %{"type" => ["string", "null"], "format" => "uri"},
        "mana_cost" => %{"type" => ["string", "null"]},
        "mana_symbols" => %{
          "type" => "array",
          "items" => %{"$ref" => "#/components/schemas/CatalogManaSymbol"}
        },
        "type_line" => %{"type" => ["string", "null"]},
        "oracle_text" => %{"type" => ["string", "null"]},
        "oracle_text_lines" => %{
          "type" => "array",
          "items" => %{
            "type" => "object",
            "properties" => %{
              "blank?" => %{"type" => "boolean"},
              "text" => %{"type" => "string"},
              "segments" => %{
                "type" => "array",
                "items" => %{"type" => "object"}
              }
            }
          }
        },
        "keywords" => %{"type" => "array", "items" => %{"type" => "string"}},
        "color_identity" => %{"type" => "array", "items" => %{"type" => "string"}},
        "color_identity_symbols" => %{
          "type" => "array",
          "items" => %{"$ref" => "#/components/schemas/CatalogManaSymbol"}
        },
        "released_at" => %{"type" => ["string", "null"], "format" => "date"},
        "released_at_display" => %{"type" => ["string", "null"]},
        "is_released" => %{"type" => "boolean"},
        "release_status" => %{"type" => "string", "enum" => ["released", "preview"]},
        "face_count" => %{"type" => "integer"},
        "card_faces" => %{
          "type" => "array",
          "items" => %{"$ref" => "#/components/schemas/CatalogCardFace"}
        }
      }
    }
  end

  defp catalog_oracle_card_detail_schema do
    %{
      "allOf" => [
        %{"$ref" => "#/components/schemas/CatalogOracleCardSummary"},
        %{
          "type" => "object",
          "required" => ["payload"],
          "properties" => %{
            "legalities" => %{
              "type" => "array",
              "items" => %{"$ref" => "#/components/schemas/CatalogLegalityRow"}
            },
            "payload" => %{"type" => "object"}
          }
        }
      ]
    }
  end

  defp catalog_print_summary_schema do
    %{
      "type" => "object",
      "required" => [
        "id",
        "oracle_card_id",
        "name",
        "set_code",
        "set_name",
        "collector_number",
        "is_standard_family_print"
      ],
      "properties" => %{
        "id" => %{"type" => "string", "format" => "uuid"},
        "oracle_card_id" => %{"type" => "string", "format" => "uuid"},
        "name" => %{"type" => "string"},
        "face_names" => %{"type" => "array", "items" => %{"type" => "string"}},
        "set_code" => %{"type" => "string"},
        "set_name" => %{"type" => "string"},
        "collector_number" => %{"type" => "string"},
        "released_at" => %{"type" => ["string", "null"], "format" => "date"},
        "released_at_display" => %{"type" => ["string", "null"]},
        "set_type" => %{"type" => ["string", "null"]},
        "parent_set_code" => %{"type" => ["string", "null"]},
        "standard_release_root_code" => %{"type" => ["string", "null"]},
        "type_line" => %{"type" => ["string", "null"]},
        "mana_cost" => %{"type" => ["string", "null"]},
        "mana_symbols" => %{
          "type" => "array",
          "items" => %{"$ref" => "#/components/schemas/CatalogManaSymbol"}
        },
        "color_identity_symbols" => %{
          "type" => "array",
          "items" => %{"$ref" => "#/components/schemas/CatalogManaSymbol"}
        },
        "thumbnail_uri" => %{"type" => ["string", "null"], "format" => "uri"},
        "layout" => %{"type" => ["string", "null"]},
        "rarity" => %{"type" => ["string", "null"]},
        "prices" => %{
          "type" => "object",
          "properties" => %{
            "usd" => %{"type" => ["string", "null"]},
            "usd_foil" => %{"type" => ["string", "null"]},
            "usd_etched" => %{"type" => ["string", "null"]},
            "eur" => %{"type" => ["string", "null"]},
            "eur_foil" => %{"type" => ["string", "null"]},
            "tix" => %{"type" => ["string", "null"]}
          }
        },
        "prices_display" => %{
          "type" => "object",
          "properties" => %{
            "usd" => %{"type" => ["string", "null"]},
            "usd_foil" => %{"type" => ["string", "null"]},
            "usd_etched" => %{"type" => ["string", "null"]},
            "eur" => %{"type" => ["string", "null"]},
            "eur_foil" => %{"type" => ["string", "null"]}
          }
        },
        "available_finishes" => %{
          "type" => "array",
          "items" => %{"type" => "string", "enum" => Enum.reject(@finishes, &(&1 == "unknown"))}
        },
        "image_uri" => %{"type" => ["string", "null"], "format" => "uri"},
        "icon_svg_uri" => %{"type" => ["string", "null"], "format" => "uri"},
        "scryfall_uri" => %{"type" => ["string", "null"], "format" => "uri"},
        "is_released" => %{"type" => "boolean"},
        "release_status" => %{"type" => "string", "enum" => ["released", "preview"]},
        "is_standard_family_print" => %{"type" => "boolean"},
        "is_variation" => %{"type" => "boolean"},
        "variation_of_print_id" => %{"type" => ["string", "null"], "format" => "uuid"},
        "variation_root_print_id" => %{"type" => ["string", "null"], "format" => "uuid"},
        "is_special_print" => %{"type" => "boolean"},
        "treatment_labels" => %{"type" => "array", "items" => %{"type" => "string"}},
        "printed_text" => %{"type" => ["string", "null"]},
        "flavor_text" => %{"type" => ["string", "null"]},
        "face_count" => %{"type" => "integer"},
        "card_faces" => %{
          "type" => "array",
          "items" => %{"$ref" => "#/components/schemas/CatalogCardFace"}
        }
      }
    }
  end

  defp catalog_print_family_schema do
    %{
      "type" => "object",
      "required" => ["root_print_id", "base_print", "variations"],
      "properties" => %{
        "root_print_id" => %{"type" => ["string", "null"], "format" => "uuid"},
        "base_print" => %{"$ref" => "#/components/schemas/CatalogPrintSummary"},
        "variations" => %{
          "type" => "array",
          "items" => %{"$ref" => "#/components/schemas/CatalogPrintSummary"}
        }
      }
    }
  end

  defp catalog_mana_symbol_schema do
    %{
      "type" => "object",
      "required" => ["symbol"],
      "properties" => %{
        "symbol" => %{"type" => "string"},
        "svg_uri" => %{"type" => ["string", "null"], "format" => "uri"},
        "english" => %{"type" => ["string", "null"]},
        "represents_mana" => %{"type" => "boolean"},
        "cmc" => %{"type" => ["number", "null"]}
      }
    }
  end

  defp catalog_card_face_schema do
    %{
      "type" => "object",
      "required" => ["index", "name"],
      "properties" => %{
        "index" => %{"type" => "integer"},
        "name" => %{"type" => "string"},
        "mana_cost" => %{"type" => ["string", "null"]},
        "mana_symbols" => %{
          "type" => "array",
          "items" => %{"$ref" => "#/components/schemas/CatalogManaSymbol"}
        },
        "type_line" => %{"type" => ["string", "null"]},
        "oracle_text" => %{"type" => ["string", "null"]},
        "oracle_text_lines" => %{
          "type" => "array",
          "items" => %{
            "type" => "object",
            "properties" => %{
              "blank?" => %{"type" => "boolean"},
              "text" => %{"type" => "string"},
              "segments" => %{
                "type" => "array",
                "items" => %{"type" => "object"}
              }
            }
          }
        },
        "image_uri" => %{"type" => ["string", "null"], "format" => "uri"},
        "modal_image_uri" => %{"type" => ["string", "null"], "format" => "uri"},
        "thumbnail_uri" => %{"type" => ["string", "null"], "format" => "uri"}
      }
    }
  end

  defp catalog_legality_row_schema do
    %{
      "type" => "object",
      "required" => ["key", "label", "status", "display_status"],
      "properties" => %{
        "key" => %{"type" => "string"},
        "label" => %{"type" => "string"},
        "status" => %{"type" => "string"},
        "display_status" => %{"type" => "string"}
      }
    }
  end

  defp catalog_print_detail_schema do
    %{
      "allOf" => [
        %{"$ref" => "#/components/schemas/CatalogPrintSummary"},
        %{
          "type" => "object",
          "required" => ["payload"],
          "properties" => %{
            "purchase_links" => %{
              "type" => "object",
              "additionalProperties" => %{"type" => "string", "format" => "uri"}
            },
            "payload" => %{"type" => "object"}
          }
        }
      ]
    }
  end

  defp catalog_print_list_schema do
    %{
      "type" => "object",
      "required" => [
        "oracle_card_id",
        "featured_print_id",
        "print_families",
        "special_prints"
      ],
      "properties" => %{
        "oracle_card_id" => %{"type" => "string", "format" => "uuid"},
        "featured_print_id" => %{"type" => ["string", "null"], "format" => "uuid"},
        "print_families" => %{
          "type" => "array",
          "items" => %{"$ref" => "#/components/schemas/CatalogPrintFamily"}
        },
        "special_prints" => %{
          "type" => "array",
          "items" => %{"$ref" => "#/components/schemas/CatalogPrintSummary"}
        }
      }
    }
  end

  defp catalog_refresh_job_summary_schema do
    %{
      "type" => "object",
      "required" => [
        "id",
        "domain",
        "domain_label",
        "operation",
        "operation_label",
        "queue",
        "worker",
        "state",
        "state_label",
        "attempt",
        "max_attempts",
        "conflict"
      ],
      "properties" => %{
        "id" => %{"type" => "integer"},
        "domain" => %{"type" => "string", "enum" => ["card_data"]},
        "domain_label" => %{"type" => "string"},
        "operation" => %{"type" => "string", "enum" => ["catalog_refresh"]},
        "operation_label" => %{"type" => "string"},
        "queue" => %{"type" => "string"},
        "worker" => %{"type" => "string"},
        "state" => %{
          "type" => "string",
          "enum" => [
            "available",
            "scheduled",
            "executing",
            "retryable",
            "completed",
            "cancelled",
            "discarded"
          ]
        },
        "state_label" => %{"type" => "string"},
        "source_kind" => %{"type" => ["string", "null"], "enum" => ["seed", "snapshot", nil]},
        "attempt" => %{"type" => "integer"},
        "max_attempts" => %{"type" => "integer"},
        "conflict" => %{"type" => "boolean"},
        "inserted_at" => %{"type" => ["string", "null"], "format" => "date-time"},
        "scheduled_at" => %{"type" => ["string", "null"], "format" => "date-time"},
        "attempted_at" => %{"type" => ["string", "null"], "format" => "date-time"},
        "cancelled_at" => %{"type" => ["string", "null"], "format" => "date-time"},
        "completed_at" => %{"type" => ["string", "null"], "format" => "date-time"},
        "discarded_at" => %{"type" => ["string", "null"], "format" => "date-time"},
        "last_error" => %{"type" => ["string", "null"]},
        "import_id" => %{"type" => ["string", "null"], "format" => "uuid"},
        "import_status" => %{
          "type" => ["string", "null"],
          "enum" => ["started", "completed", "failed", "skipped", nil]
        },
        "import_started_at" => %{"type" => ["string", "null"], "format" => "date-time"},
        "import_finished_at" => %{"type" => ["string", "null"], "format" => "date-time"},
        "import_source_updated_at" => %{"type" => ["string", "null"], "format" => "date-time"},
        "import_sets_updated_at" => %{"type" => ["string", "null"], "format" => "date-time"},
        "import_error_summary" => %{"type" => ["string", "null"]},
        "import_warning_summary" => %{"type" => ["string", "null"]},
        "import_card_count" => %{"type" => ["integer", "null"]},
        "import_oracle_count" => %{"type" => ["integer", "null"]},
        "import_print_count" => %{"type" => ["integer", "null"]},
        "import_set_count" => %{"type" => ["integer", "null"]},
        "import_skipped_count" => %{"type" => ["integer", "null"]}
      }
    }
  end

  defp response_schema(properties) do
    %{
      "type" => "object",
      "required" => Map.keys(properties),
      "properties" => properties
    }
  end

  defp error_response(description) do
    %{
      "description" => description,
      "content" => %{
        "application/json" => %{
          "schema" => %{"$ref" => "#/components/schemas/ErrorResponse"}
        }
      }
    }
  end

  defp validation_error_response do
    %{
      "description" => "Validation error",
      "content" => %{
        "application/json" => %{
          "schema" => %{"$ref" => "#/components/schemas/ValidationErrorResponse"}
        }
      }
    }
  end
end
