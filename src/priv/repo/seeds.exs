alias Boruta.Ecto.Admin
alias Boruta.Ecto.Client
alias Boruta.Ecto.Scope
alias Grimoire.Oauth.SigningCredentialAudit
alias Grimoire.Oauth.SigningCredentials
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

case Repo.transaction(
       fn -> SigningCredentialAudit.audit_in_transaction(Repo) end,
       log: false
     ) do
  {:ok, {:ok, _report}} ->
    :ok

  _failure ->
    raise "OAuth client setup refused: persisted signing credentials require explicit local remediation."
end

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
    case SigningCredentials.create_client(client_attrs) do
      {:ok, _client} -> IO.puts("Seeded OAuth documentation client")
      {:error, _reason} -> raise "OAuth documentation client setup failed."
    end

  client ->
    validation_options = [
      algorithm: client_attrs.id_token_signature_alg,
      id_token_kid: client.id_token_kid
    ]

    pair = %{public_key: client.public_key, private_key: client.private_key}

    with {:ok, _validation} <- SigningCredentials.validate_pair(pair, validation_options),
         {:ok, _client} <-
           Admin.update_client(
             client,
             Map.put(client_attrs, :id_token_kid, client.id_token_kid)
           ) do
      IO.puts("Updated OAuth documentation client")
    else
      _failure ->
        raise "OAuth documentation client setup refused: signing credentials are noncompliant."
    end
end
