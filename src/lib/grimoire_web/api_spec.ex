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
          "CardResponse" =>
            response_schema(%{"data" => %{"$ref" => "#/components/schemas/Card"}}),
          "CardListResponse" =>
            response_schema(%{
              "data" => %{"type" => "array", "items" => %{"$ref" => "#/components/schemas/Card"}}
            }),
          "CardWritePayload" => %{
            "type" => "object",
            "required" => ["game", "name", "quantity", "condition"],
            "properties" => %{
              "game" => %{"type" => "string", "enum" => @games, "default" => "mtg"},
              "name" => %{"type" => "string"},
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
