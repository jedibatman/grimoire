defmodule Grimoire.OauthFixtures do
  @moduledoc """
  Test helpers for Boruta scopes, clients, and bearer access tokens.
  """

  alias Boruta.Ecto.Admin
  alias Boruta.Ecto.Client
  alias Boruta.Ecto.Scope
  alias Boruta.Ecto.Scopes
  alias Boruta.Oauth.ResourceOwner
  alias Grimoire.Accounts.User
  alias Grimoire.Oauth.SigningCredentials
  alias Grimoire.Repo

  @default_scopes ~w(openid profile email catalog:read catalog:admin cards:read cards:write)
  @rsa_signing_algorithms ~w(RS256 RS384 RS512)

  @doc """
  Ensures the initial OAuth scopes exist for tests.
  """
  def ensure_scopes(scope_names \\ @default_scopes) do
    timestamp = DateTime.utc_now() |> DateTime.truncate(:second)

    scope_names
    |> Enum.uniq()
    |> Enum.map(fn scope_name ->
      %{
        id: Ecto.UUID.generate(),
        name: scope_name,
        label: scope_name,
        public: scope_name in ["openid", "profile", "email"],
        inserted_at: timestamp,
        updated_at: timestamp
      }
    end)
    |> then(fn scopes ->
      Repo.insert_all(Scope, scopes,
        on_conflict: :nothing,
        conflict_target: :name
      )
    end)

    :ok = Scopes.invalidate(:all)
    :ok = Scopes.invalidate(:public)
    :ok
  end

  @doc """
  Creates or updates a Boruta client suitable for PKCE-based browser or test flows.
  """
  def oauth_client_fixture(attrs \\ %{}) do
    ensure_scopes()

    client_id =
      attrs[:id] ||
        attrs["id"] ||
        Ecto.UUID.generate()

    client_attrs =
      %{
        id: client_id,
        name: "Test client #{System.unique_integer([:positive])}",
        confidential: false,
        authorize_scope: true,
        redirect_uris: ["https://client.example.test/callback"],
        supported_grant_types: ["authorization_code", "refresh_token", "revoke", "introspect"],
        token_endpoint_auth_methods: [],
        pkce: true,
        public_refresh_token: true,
        public_revoke: true,
        id_token_signature_alg: "RS512",
        authorized_scopes: Enum.map(@default_scopes, &%{name: &1})
      }
      |> Map.merge(Map.new(attrs))

    case Repo.get(Client, client_id) do
      nil ->
        with :ok <- validate_desired_algorithms(client_attrs, nil),
             {:ok, client} <- SigningCredentials.create_client(client_attrs) do
          client
        else
          _failure -> raise "OAuth fixture client setup failed: signing state is noncompliant."
        end

      client ->
        with :ok <- validate_persisted_signing_state(client),
             :ok <- validate_desired_signing_state(client, client_attrs),
             {:ok, updated_client} <- Admin.update_client(client, client_attrs) do
          updated_client
        else
          _failure ->
            raise "OAuth fixture client setup refused: signing credentials are noncompliant."
        end
    end
  end

  @doc """
  Returns a PKCE verifier/challenge pair for authorization-code tests.
  """
  def pkce_pair do
    code_verifier = Base.url_encode64(:crypto.strong_rand_bytes(48), padding: false)

    %{
      code_verifier: code_verifier,
      code_challenge: Base.url_encode64(:crypto.hash(:sha256, code_verifier), padding: false),
      code_challenge_method: "S256"
    }
  end

  @doc """
  Issues a Boruta access token for the given user and scopes.
  """
  def access_token_fixture(
        %User{} = user,
        scope_names \\ ["cards:read", "cards:write"],
        client_attrs \\ %{}
      ) do
    ensure_scopes(Enum.uniq(@default_scopes ++ scope_names))
    client = oauth_client_fixture(client_attrs)
    oauth_client = Boruta.ClientsAdapter.get_client(client.id)

    resource_owner = %ResourceOwner{
      sub: user.id,
      username: user.email,
      last_login_at: user.last_login_at || user.confirmed_at || user.inserted_at
    }

    {:ok, token} =
      Boruta.AccessTokensAdapter.create(
        %{
          client: oauth_client,
          sub: user.id,
          scope: Enum.join(scope_names, " "),
          resource_owner: resource_owner
        },
        refresh_token: true
      )

    token
  end

  @doc """
  Issues a Boruta access token for the given user and exact scopes.
  """
  def access_token_fixture_exact(
        %User{} = user,
        scope_names,
        client_attrs \\ %{}
      )
      when is_list(scope_names) do
    ensure_scopes(scope_names)
    client = oauth_client_fixture(client_attrs)
    oauth_client = Boruta.ClientsAdapter.get_client(client.id)

    resource_owner = %ResourceOwner{
      sub: user.id,
      username: user.email,
      last_login_at: user.last_login_at || user.confirmed_at || user.inserted_at
    }

    {:ok, token} =
      Boruta.AccessTokensAdapter.create(
        %{
          client: oauth_client,
          sub: user.id,
          scope: Enum.join(scope_names, " "),
          resource_owner: resource_owner
        },
        refresh_token: true
      )

    token
  end

  @doc """
  Generates a PKCE verifier suitable for browser-style authorization code flows.
  """
  def pkce_verifier_fixture do
    32
    |> :crypto.strong_rand_bytes()
    |> Base.url_encode64(padding: false)
  end

  @doc """
  Returns the S256 PKCE challenge for the given verifier.
  """
  def pkce_s256_challenge(verifier) when is_binary(verifier) do
    verifier
    |> then(&:crypto.hash(:sha256, &1))
    |> Base.url_encode64(padding: false)
  end

  @doc """
  Decodes the query parameters from a redirect URL.
  """
  def redirect_query_params(url) when is_binary(url) do
    case URI.parse(url) do
      %URI{query: nil} -> %{}
      %URI{query: query} -> URI.decode_query(query)
    end
  end

  defp validate_persisted_signing_state(client) do
    pair = %{public_key: client.public_key, private_key: client.private_key}

    with :ok <-
           validate_desired_algorithms(
             %{id_token_signature_alg: client.id_token_signature_alg},
             client.userinfo_signed_response_alg
           ),
         {:ok, _validation} <-
           SigningCredentials.validate_pair(pair,
             algorithm: client.id_token_signature_alg,
             id_token_kid: client.id_token_kid
           ) do
      :ok
    else
      _failure -> {:error, :noncompliant_persisted_signing_state}
    end
  end

  defp validate_desired_signing_state(client, client_attrs) do
    algorithm = Map.get(client_attrs, :id_token_signature_alg, client.id_token_signature_alg)
    id_token_kid = Map.get(client_attrs, :id_token_kid, client.id_token_kid)

    userinfo_algorithm =
      Map.get(
        client_attrs,
        :userinfo_signed_response_alg,
        client.userinfo_signed_response_alg
      )

    pair = %{public_key: client.public_key, private_key: client.private_key}

    with :ok <- validate_desired_algorithms(client_attrs, userinfo_algorithm),
         {:ok, _validation} <-
           SigningCredentials.validate_pair(pair,
             algorithm: algorithm,
             id_token_kid: id_token_kid
           ) do
      :ok
    else
      _failure -> {:error, :noncompliant_desired_signing_state}
    end
  end

  defp validate_desired_algorithms(attrs, default_userinfo_algorithm) do
    id_token_algorithm = Map.get(attrs, :id_token_signature_alg, "RS512")

    userinfo_algorithm =
      Map.get(attrs, :userinfo_signed_response_alg, default_userinfo_algorithm)

    if rsa_signing_algorithm?(id_token_algorithm) and
         (is_nil(userinfo_algorithm) or rsa_signing_algorithm?(userinfo_algorithm)) do
      :ok
    else
      {:error, :noncompliant_signing_algorithms}
    end
  end

  defp rsa_signing_algorithm?(algorithm), do: algorithm in @rsa_signing_algorithms
end
