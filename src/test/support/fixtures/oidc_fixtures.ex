defmodule Grimoire.OidcFixtures do
  @moduledoc """
  Test helpers for external OIDC relying-party flows backed by Bypass.
  """

  defstruct [
    :slug,
    :label,
    :issuer,
    :client_id,
    :client_secret,
    :client_authentication_method,
    :scope,
    :jwk,
    :kid,
    :responses
  ]

  @doc """
  Starts a stub OIDC provider suitable for Assent browser-flow tests.
  """
  def oidc_provider_fixture(attrs \\ %{}) do
    bypass = Bypass.open()
    {:ok, responses} = Agent.start_link(fn -> %{} end)

    issuer = Map.get(attrs, :issuer, "http://127.0.0.1:#{bypass.port}")
    slug = Map.get(attrs, :slug, "stub")
    label = Map.get(attrs, :label, "Stub OIDC")
    client_id = Map.get(attrs, :client_id, "stub-client")
    client_secret = Map.get(attrs, :client_secret, "stub-secret")

    client_authentication_method =
      Map.get(attrs, :client_authentication_method, "client_secret_post")

    scope = Map.get(attrs, :scope, "profile email")
    kid = Map.get(attrs, :kid, "stub-key-#{System.unique_integer([:positive])}")
    jwk = JOSE.JWK.generate_key({:rsa, 2048}) |> JOSE.JWK.merge(%{"kid" => kid})

    provider = %__MODULE__{
      slug: slug,
      label: label,
      issuer: issuer,
      client_id: client_id,
      client_secret: client_secret,
      client_authentication_method: client_authentication_method,
      scope: scope,
      jwk: jwk,
      kid: kid,
      responses: responses
    }

    Bypass.stub(bypass, "GET", "/.well-known/openid-configuration", fn conn ->
      handle_request(conn, provider)
    end)

    Bypass.stub(bypass, "POST", "/token", fn conn ->
      handle_request(conn, provider)
    end)

    Bypass.stub(bypass, "GET", "/jwks", fn conn ->
      handle_request(conn, provider)
    end)

    Bypass.stub(bypass, "GET", "/userinfo", fn conn ->
      handle_request(conn, provider)
    end)

    provider
  end

  @doc """
  Returns the runtime provider config map consumed by `Grimoire.OIDC`.
  """
  def provider_config(%__MODULE__{} = provider) do
    %{
      "label" => provider.label,
      "base_url" => provider.issuer,
      "client_id" => provider.client_id,
      "client_secret" => provider.client_secret,
      "client_authentication_method" => provider.client_authentication_method,
      "scope" => provider.scope
    }
  end

  @doc """
  Queues a token response for a specific authorization code.
  """
  def queue_token_response(%__MODULE__{} = provider, code, claims)
      when is_binary(code) and is_map(claims) do
    Agent.update(provider.responses, fn responses ->
      Map.put(responses, code, claims)
    end)
  end

  defp handle_request(conn, provider) do
    case {conn.method, conn.request_path} do
      {"GET", "/.well-known/openid-configuration"} ->
        json(conn, 200, %{
          "issuer" => provider.issuer,
          "authorization_endpoint" => provider.issuer <> "/authorize",
          "token_endpoint" => provider.issuer <> "/token",
          "jwks_uri" => provider.issuer <> "/jwks",
          "userinfo_endpoint" => provider.issuer <> "/userinfo",
          "response_types_supported" => ["code"],
          "subject_types_supported" => ["public"],
          "id_token_signing_alg_values_supported" => ["RS256"],
          "token_endpoint_auth_methods_supported" => ["client_secret_post"]
        })

      {"POST", "/token"} ->
        {:ok, body, conn} = Plug.Conn.read_body(conn)
        params = URI.decode_query(body)
        code = params["code"]
        claims = Agent.get(provider.responses, &Map.get(&1, code))

        case claims do
          nil ->
            json(conn, 400, %{"error" => "invalid_grant"})

          claims ->
            Agent.update(provider.responses, &Map.delete(&1, code))

            json(conn, 200, %{
              "access_token" => "external-access-#{System.unique_integer([:positive])}",
              "token_type" => "Bearer",
              "expires_in" => 300,
              "id_token" => sign_id_token(provider, claims)
            })
        end

      {"GET", "/jwks"} ->
        {_fields, public_key} = JOSE.JWK.to_public_map(provider.jwk)
        json(conn, 200, %{"keys" => [public_key]})

      {"GET", "/userinfo"} ->
        json(conn, 200, %{})

      _ ->
        Plug.Conn.resp(conn, 404, "not found")
    end
  end

  defp sign_id_token(provider, claims) do
    now = System.system_time(:second)

    jwt_claims =
      %{
        "iss" => provider.issuer,
        "sub" => Map.fetch!(claims, "sub"),
        "aud" => provider.client_id,
        "exp" => now + 300,
        "iat" => now,
        "nonce" => Map.fetch!(claims, "nonce"),
        "email" => Map.get(claims, "email"),
        "email_verified" => Map.get(claims, "email_verified"),
        "preferred_username" => Map.get(claims, "preferred_username", Map.get(claims, "email"))
      }
      |> Enum.reject(fn {_key, value} -> is_nil(value) end)
      |> Map.new()

    {_, token} =
      JOSE.JWT.sign(provider.jwk, %{"alg" => "RS256", "kid" => provider.kid}, jwt_claims)
      |> JOSE.JWS.compact()

    token
  end

  defp json(conn, status, payload) do
    body = Jason.encode!(payload)

    conn
    |> Plug.Conn.put_resp_content_type("application/json")
    |> Plug.Conn.resp(status, body)
  end
end
