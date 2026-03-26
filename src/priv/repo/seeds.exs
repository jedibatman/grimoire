alias Boruta.Ecto.Admin
alias Boruta.Ecto.Client
alias Boruta.Ecto.Scope
alias Grimoire.Repo

issuer = Application.fetch_env!(:boruta, Boruta.Oauth)[:issuer]
scope_names = Application.fetch_env!(:grimoire, :initial_oauth_scopes)
self_client_id = Application.fetch_env!(:grimoire, :oidc_self_client_id)

scope_label = fn
  "openid" -> "OpenID Connect identity"
  "profile" -> "Basic profile"
  "email" -> "Email address"
  "catalog:read" -> "Read MTG catalog"
  "catalog:admin" -> "Administer MTG catalog imports"
  "cards:read" -> "Read collection cards"
  "cards:write" -> "Write collection cards"
  name -> name
end

redirect_uris =
  [
    "#{issuer}/api/docs/oauth2-redirect"
  ]
  |> Enum.uniq()

scope_names
|> Enum.each(fn name ->
  case Repo.get_by(Scope, name: name) do
    nil ->
      {:ok, _scope} =
        Admin.create_scope(%{
          name: name,
          label: scope_label.(name),
          public: name in ["openid", "profile", "email"]
        })

    _scope ->
      :ok
  end
end)

client_attrs = %{
  id: self_client_id,
  name: "Grimoire first-party public client",
  confidential: false,
  authorize_scope: true,
  redirect_uris: redirect_uris,
  supported_grant_types: ["authorization_code", "refresh_token", "revoke", "introspect"],
  token_endpoint_auth_methods: [],
  pkce: true,
  public_refresh_token: true,
  public_revoke: true,
  id_token_signature_alg: "RS512",
  authorized_scopes: Enum.map(scope_names, &%{name: &1}),
  metadata: %{
    "kind" => "first_party",
    "notes" =>
      "Seeded public PKCE client used by the built-in OpenAPI docs and future first-party OIDC clients."
  }
}

case Repo.get(Client, self_client_id) do
  nil ->
    {:ok, _client} = Admin.create_client(client_attrs)
    IO.puts("Seeded OAuth client #{self_client_id}")

  client ->
    {:ok, _client} = Admin.update_client(client, client_attrs)
    IO.puts("Updated OAuth client #{self_client_id}")
end
