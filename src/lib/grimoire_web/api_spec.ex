defmodule GrimoireWeb.ApiSpec do
  @moduledoc """
  OpenAPI definition for the versioned Grimoire REST surface.
  """

  alias OpenApiSpex.OpenApi.Decode

  @games ~w(mtg pokemon lorcana yugioh other)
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
            "summary" => "Search MTG catalog printings",
            "operationId" => "searchCatalogCards",
            "security" => [%{"oauth2" => ["catalog:read"]}],
            "parameters" => [
              %{
                "name" => "q",
                "in" => "query",
                "required" => true,
                "description" => "Card name or face name search text",
                "schema" => %{"type" => "string"}
              },
              %{
                "name" => "set_code",
                "in" => "query",
                "required" => false,
                "schema" => %{"type" => "string"}
              },
              %{
                "name" => "collector_number",
                "in" => "query",
                "required" => false,
                "schema" => %{"type" => "string"}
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
              "422" => validation_error_response(),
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
              "description" => "Scryfall printing UUID",
              "schema" => %{"type" => "string", "format" => "uuid"}
            }
          ],
          "get" => %{
            "summary" => "Fetch a single MTG catalog printing",
            "operationId" => "getCatalogCard",
            "security" => [%{"oauth2" => ["catalog:read"]}],
            "responses" => %{
              "200" => %{
                "description" => "Requested MTG printing",
                "content" => %{
                  "application/json" => %{
                    "schema" => %{"$ref" => "#/components/schemas/CatalogCardDetailResponse"}
                  }
                }
              },
              "401" => error_response("Authentication is required"),
              "403" => error_response("The token is missing the required scopes"),
              "404" => error_response("The catalog card could not be found"),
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
              "200" => %{
                "description" => "Import completed or no-op",
                "content" => %{
                  "application/json" => %{
                    "schema" => %{"$ref" => "#/components/schemas/CatalogImportResponse"}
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
          "Card" => card_schema(),
          "CatalogCardSummary" => catalog_card_summary_schema(),
          "CatalogCardDetail" => catalog_card_detail_schema(),
          "CatalogSearchMeta" => %{
            "type" => "object",
            "required" => ["page", "page_size", "total_entries", "total_pages"],
            "properties" => %{
              "page" => %{"type" => "integer"},
              "page_size" => %{"type" => "integer"},
              "total_entries" => %{"type" => "integer"},
              "total_pages" => %{"type" => "integer"}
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
                "items" => %{"$ref" => "#/components/schemas/CatalogCardSummary"}
              },
              "meta" => %{"$ref" => "#/components/schemas/CatalogSearchMeta"}
            }),
          "CatalogCardDetailResponse" =>
            response_schema(%{"data" => %{"$ref" => "#/components/schemas/CatalogCardDetail"}}),
          "CatalogImportPayload" => catalog_import_payload_schema(),
          "CatalogImportResponse" =>
            response_schema(%{"data" => %{"$ref" => "#/components/schemas/CatalogImportPayload"}}),
          "CatalogImportRequest" => %{
            "type" => "object",
            "required" => ["source"],
            "properties" => %{
              "source" => %{"type" => "string", "enum" => ["seed", "snapshot"]},
              "force" => %{"type" => "boolean", "default" => false},
              "from_file" => %{"type" => ["string", "null"]}
            }
          },
          "CardWritePayload" => %{
            "type" => "object",
            "required" => ["quantity", "condition"],
            "properties" => %{
              "catalog_card_id" => %{"type" => ["string", "null"], "format" => "uuid"},
              "game" => %{"type" => "string", "enum" => @games, "default" => "mtg"},
              "name" => %{"type" => ["string", "null"]},
              "set_code" => %{"type" => ["string", "null"]},
              "collector_number" => %{"type" => ["string", "null"]},
              "quantity" => %{"type" => "integer", "minimum" => 1, "default" => 1},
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
      "required" => ["id", "game", "name", "quantity", "condition"],
      "properties" => %{
        "id" => %{"type" => "string", "format" => "uuid"},
        "catalog_card_id" => %{"type" => ["string", "null"], "format" => "uuid"},
        "game" => %{"type" => "string", "enum" => @games},
        "name" => %{"type" => "string"},
        "set_code" => %{"type" => ["string", "null"]},
        "collector_number" => %{"type" => ["string", "null"]},
        "quantity" => %{"type" => "integer"},
        "condition" => %{"type" => "string", "enum" => @conditions},
        "notes" => %{"type" => ["string", "null"]}
      }
    }
  end

  defp catalog_card_summary_schema do
    %{
      "type" => "object",
      "required" => ["id", "oracle_id", "name", "set_code", "set_name", "collector_number"],
      "properties" => %{
        "id" => %{"type" => "string", "format" => "uuid"},
        "oracle_id" => %{"type" => "string", "format" => "uuid"},
        "name" => %{"type" => "string"},
        "face_names" => %{"type" => "array", "items" => %{"type" => "string"}},
        "set_code" => %{"type" => "string"},
        "set_name" => %{"type" => "string"},
        "collector_number" => %{"type" => "string"},
        "released_at" => %{"type" => ["string", "null"], "format" => "date"},
        "layout" => %{"type" => ["string", "null"]},
        "rarity" => %{"type" => ["string", "null"]},
        "image_uri" => %{"type" => ["string", "null"], "format" => "uri"},
        "scryfall_uri" => %{"type" => ["string", "null"], "format" => "uri"}
      }
    }
  end

  defp catalog_card_detail_schema do
    %{
      "allOf" => [
        %{"$ref" => "#/components/schemas/CatalogCardSummary"},
        %{
          "type" => "object",
          "required" => ["payload", "related_printings"],
          "properties" => %{
            "payload" => %{"type" => "object"},
            "related_printings" => %{
              "type" => "array",
              "items" => %{"$ref" => "#/components/schemas/CatalogCardSummary"}
            }
          }
        }
      ]
    }
  end

  defp catalog_import_payload_schema do
    %{
      "type" => "object",
      "required" => ["status"],
      "properties" => %{
        "id" => %{"type" => ["string", "null"], "format" => "uuid"},
        "dataset_type" => %{"type" => ["string", "null"]},
        "source_kind" => %{"type" => ["string", "null"], "enum" => ["seed", "snapshot", nil]},
        "status" => %{
          "type" => "string",
          "enum" => ["started", "completed", "failed", "skipped", "noop"]
        },
        "detail" => %{"type" => ["string", "null"]},
        "download_uri" => %{"type" => ["string", "null"]},
        "source_updated_at" => %{"type" => ["string", "null"], "format" => "date-time"},
        "card_count" => %{"type" => ["integer", "null"]},
        "skipped_count" => %{"type" => ["integer", "null"]},
        "warning_summary" => %{"type" => ["string", "null"]},
        "error_summary" => %{"type" => ["string", "null"]},
        "started_at" => %{"type" => ["string", "null"], "format" => "date-time"},
        "finished_at" => %{"type" => ["string", "null"], "format" => "date-time"}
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
