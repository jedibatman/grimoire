defmodule Grimoire.Oauth.SigningCredentialsPersistenceTest do
  use Grimoire.DataCase, async: false

  import ExUnit.CaptureLog
  import Grimoire.OauthFixtures, only: [ensure_scopes: 0]

  alias Boruta.Ecto.Client
  alias Grimoire.Oauth.SigningCredentials

  @scopes ~w(openid profile email catalog:read catalog:admin cards:read cards:write)
  @query_event [:grimoire, :repo, :query]
  @telemetry_operation :signing_credential_client_creation

  setup do
    ensure_scopes()
    :ok
  end

  test "creates exactly one client with an explicit strong pair and retained registration" do
    attrs = client_attrs(%{userinfo_signed_response_alg: nil})

    assert {:ok, %Client{} = client} = SigningCredentials.create_client(attrs)

    persisted = Repo.get!(Client, client.id) |> Repo.preload(:authorized_scopes)

    assert persisted.id == attrs.id
    assert persisted.redirect_uris == attrs.redirect_uris
    assert persisted.pkce
    assert persisted.id_token_signature_alg == "RS512"
    assert persisted.userinfo_signed_response_alg == nil
    assert Enum.map(persisted.authorized_scopes, & &1.name) |> Enum.sort() == Enum.sort(@scopes)

    assert {:ok, %{modulus_bits: 3072, public_exponent: 65_537}} =
             SigningCredentials.validate_pair(
               %{public_key: persisted.public_key, private_key: persisted.private_key},
               algorithm: persisted.id_token_signature_alg,
               id_token_kid: persisted.id_token_kid,
               generated: true
             )

    assert Repo.aggregate(Client, :count) == 1
    assert join_count() == length(@scopes)
  end

  test "creates a client with RSA-signed UserInfo" do
    attrs = client_attrs(%{userinfo_signed_response_alg: "RS512"})

    assert {:ok, %Client{} = client} = SigningCredentials.create_client(attrs)

    assert Repo.get!(Client, client.id).userinfo_signed_response_alg == "RS512"
    assert Repo.aggregate(Client, :count) == 1
    assert join_count() == length(@scopes)
  end

  test "invalid client insertion rolls back the client and scope associations" do
    attrs = %{client_attrs() | redirect_uris: ["not-a-valid-redirect"]}

    assert {:error, :client_creation_failed} = SigningCredentials.create_client(attrs)
    assert Repo.aggregate(Client, :count) == 0
    assert join_count() == 0
  end

  test "failed pair generation and weak explicit application commit nothing" do
    attrs = client_attrs()

    assert {:error, :client_creation_failed} =
             SigningCredentials.create_client(attrs,
               pair_generator: fn -> {:error, :injected_generation_failure} end
             )

    weak_pair = rsa_pair(1024)

    assert {:error, :client_creation_failed} =
             SigningCredentials.create_client(attrs,
               pair_generator: fn -> {:ok, weak_pair} end
             )

    assert Repo.aggregate(Client, :count) == 0
    assert join_count() == 0
  end

  test "incompatible client signing algorithms roll back without credential evidence" do
    pair = rsa_pair(3072)
    secret = "incompatible-algorithm-client-secret"

    invalid_algorithms = [
      %{id_token_signature_alg: "HS512"},
      %{id_token_signature_alg: "unknown"},
      %{id_token_signature_alg: nil},
      %{userinfo_signed_response_alg: "HS512"},
      %{userinfo_signed_response_alg: "unknown"}
    ]

    for invalid_attrs <- invalid_algorithms do
      telemetry_ref = attach_query_observer()

      log =
        capture_log([level: :debug], fn ->
          attrs = client_attrs(Map.put(invalid_attrs, :secret, secret))

          case SigningCredentials.create_client(attrs,
                 pair_generator: fn -> {:ok, pair} end,
                 telemetry_ref: telemetry_ref
               ) do
            {:error, :client_creation_failed} -> :ok
            _other -> flunk("incompatible signing algorithm was not rejected")
          end
        end)

      assert_secret_free_query_observations()
      assert_secret_free_output(log, pair, secret)
    end

    assert Repo.aggregate(Client, :count) == 0
    assert join_count() == 0
  end

  test "successful insertion emits neither credential logs nor secret-bearing query telemetry" do
    pair = rsa_pair(3072)
    secret = "successful-insert-client-secret"
    telemetry_ref = attach_query_observer()

    log =
      capture_log([level: :debug], fn ->
        case SigningCredentials.create_client(client_attrs(%{secret: secret}),
               pair_generator: fn -> {:ok, pair} end,
               telemetry_ref: telemetry_ref
             ) do
          {:ok, %Client{}} -> :ok
          _failure -> flunk("safe client insertion did not succeed")
        end
      end)

    assert_secret_free_query_observations()
    assert_secret_free_output(log, pair, secret)
  end

  test "database insertion failure emits neither credential logs nor secret-bearing query telemetry" do
    id = Ecto.UUID.generate()
    existing_pair = rsa_pair(3072)

    case SigningCredentials.create_client(client_attrs(%{id: id, secret: "existing-secret"}),
           pair_generator: fn -> {:ok, existing_pair} end
         ) do
      {:ok, %Client{}} -> :ok
      _failure -> flunk("database-failure precondition client was not created")
    end

    pair = rsa_pair(3072)
    rejected_secret = "rejected-duplicate-client-secret"
    telemetry_ref = attach_query_observer()

    log =
      capture_log([level: :debug], fn ->
        case SigningCredentials.create_client(
               client_attrs(%{id: id, secret: rejected_secret}),
               pair_generator: fn -> {:ok, pair} end,
               telemetry_ref: telemetry_ref
             ) do
          {:error, :client_creation_failed} -> :ok
          _other -> flunk("database insertion failure was not reduced to the fixed error")
        end
      end)

    assert_secret_free_query_observations()
    assert_secret_free_output(log, pair, rejected_secret)
    assert Repo.aggregate(Client, :count) == 1
  end

  defp client_attrs(overrides \\ %{}) do
    Map.merge(
      %{
        id: Ecto.UUID.generate(),
        name: "Strong signing test client",
        confidential: false,
        authorize_scope: true,
        redirect_uris: ["https://client.example.test/callback"],
        supported_grant_types: ["authorization_code", "refresh_token", "revoke"],
        token_endpoint_auth_methods: [],
        pkce: true,
        public_refresh_token: true,
        public_revoke: true,
        id_token_signature_alg: "RS512",
        authorized_scopes: Enum.map(@scopes, &%{name: &1})
      },
      overrides
    )
  end

  defp rsa_pair(bits) do
    private_jwk = JOSE.JWK.generate_key({:rsa, bits, 65_537})
    public_jwk = JOSE.JWK.to_public(private_jwk)
    {_public_type, public_key} = JOSE.JWK.to_pem(public_jwk)
    {_private_type, private_key} = JOSE.JWK.to_pem(private_jwk)

    %{public_key: public_key, private_key: private_key}
  end

  defp join_count do
    %{rows: [[count]]} =
      Repo.query!("SELECT count(*)::integer FROM oauth_clients_scopes", [], log: false)

    count
  end

  defp attach_query_observer do
    owner_pid = self()
    telemetry_ref = make_ref()
    handler_id = {__MODULE__, owner_pid, telemetry_ref}

    :ok =
      :telemetry.attach(
        handler_id,
        @query_event,
        &observe_query/4,
        %{owner_pid: owner_pid, telemetry_ref: telemetry_ref}
      )

    on_exit(fn -> :telemetry.detach(handler_id) end)
    telemetry_ref
  end

  defp observe_query(_event, _measurements, metadata, config) do
    if metadata.options[:grimoire_operation] == @telemetry_operation and
         metadata.options[:signing_credentials_test_ref] == config.telemetry_ref do
      parameters_present? = metadata.params != [] or metadata.cast_params not in [nil, []]
      send(config.owner_pid, {:query_observation, parameters_present?})
    end
  end

  defp assert_secret_free_query_observations do
    observations = receive_query_observations([])

    if observations == [] do
      flunk("expected query telemetry observations from the test process")
    end

    if Enum.any?(observations) do
      flunk("query telemetry exposed signing credential material")
    end
  end

  defp receive_query_observations(acc) do
    receive do
      {:query_observation, contains_credentials?} ->
        receive_query_observations([contains_credentials? | acc])
    after
      0 -> Enum.reverse(acc)
    end
  end

  defp assert_secret_free_output(output, pair, secret) do
    if contains_marker?(output, credential_markers(pair, secret)) do
      flunk("captured log output exposed signing credential material")
    end
  end

  defp credential_markers(pair, secret) do
    [
      pair.public_key,
      pair.private_key,
      secret,
      "BEGIN PUBLIC KEY",
      "BEGIN PRIVATE KEY",
      "BEGIN RSA PRIVATE KEY"
    ]
  end

  defp contains_marker?(value, markers) when is_binary(value) do
    Enum.any?(markers, &String.contains?(value, &1))
  end

  defp contains_marker?(value, markers) when is_map(value) do
    Enum.any?(value, fn {key, nested_value} ->
      contains_marker?(key, markers) or contains_marker?(nested_value, markers)
    end)
  end

  defp contains_marker?(value, markers) when is_list(value) do
    Enum.any?(value, &contains_marker?(&1, markers))
  end

  defp contains_marker?(value, markers) when is_tuple(value) do
    value
    |> Tuple.to_list()
    |> contains_marker?(markers)
  end

  defp contains_marker?(_value, _markers), do: false
end
