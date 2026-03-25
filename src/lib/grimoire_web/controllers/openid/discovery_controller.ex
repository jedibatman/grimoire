defmodule GrimoireWeb.Openid.DiscoveryController do
  @moduledoc """
  Serves the OpenID Provider metadata document.
  """

  use GrimoireWeb, :controller

  def show(conn, _params) do
    issuer = Application.fetch_env!(:boruta, Boruta.Oauth)[:issuer]

    json(conn, %{
      issuer: issuer,
      authorization_endpoint: issuer <> "/openid/authorize",
      token_endpoint: issuer <> "/oauth/token",
      userinfo_endpoint: issuer <> "/openid/userinfo",
      jwks_uri: issuer <> "/openid/jwks",
      revocation_endpoint: issuer <> "/oauth/revoke",
      introspection_endpoint: issuer <> "/oauth/introspect",
      scopes_supported: Application.fetch_env!(:grimoire, :initial_oauth_scopes),
      response_types_supported: ["code"],
      response_modes_supported: ["query"],
      grant_types_supported: ["authorization_code", "refresh_token"],
      subject_types_supported: ["public"],
      id_token_signing_alg_values_supported: ["RS512"],
      token_endpoint_auth_methods_supported: ["none", "client_secret_basic", "client_secret_post"],
      code_challenge_methods_supported: ["S256", "plain"],
      claims_supported: ["sub", "email", "email_verified", "preferred_username"]
    })
  end
end
