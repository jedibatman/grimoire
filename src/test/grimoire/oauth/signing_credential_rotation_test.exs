defmodule Grimoire.Oauth.SigningCredentialRotationTest do
  use ExUnit.Case, async: false

  import Ecto.Query, only: [from: 2]
  import Grimoire.AccountsFixtures

  alias Boruta.Ecto.{Client, Scope, Token}
  alias Ecto.Adapters.SQL.Sandbox
  alias Grimoire.Accounts.{ExternalIdentity, User, UserToken}
  alias Grimoire.Oauth.{SigningCredentialAudit, SigningCredentialRotation, SigningCredentials}
  alias Grimoire.Repo

  @client_id "11111111-1111-1111-1111-111111111111"
  @scopes ~w(openid profile email cards:read cards:write catalog:read catalog:admin)
  @expected_scope_count 7

  @non_key_fields [
    :id,
    :name,
    :secret,
    :confidential,
    :authorize_scope,
    :redirect_uris,
    :supported_grant_types,
    :pkce,
    :public_refresh_token,
    :public_revoke,
    :access_token_ttl,
    :authorization_code_ttl,
    :id_token_ttl,
    :refresh_token_ttl,
    :id_token_signature_alg,
    :token_endpoint_auth_methods,
    :token_endpoint_jwt_auth_alg,
    :userinfo_signed_response_alg,
    :jwt_public_key,
    :jwks_uri,
    :logo_uri,
    :metadata,
    :inserted_at
  ]

  setup_all do
    grimoire_was_started = application_started?(:grimoire)

    if grimoire_was_started do
      :ok = Application.stop(:grimoire)
    end

    if application_started?(:boruta) do
      :ok = Application.stop(:boruta)
    end

    {:ok, repo_pid} =
      Repo.start_link(pool: DBConnection.ConnectionPool, pool_size: 1)

    Process.unlink(repo_pid)

    on_exit(fn ->
      if Process.alive?(repo_pid) do
        Supervisor.stop(repo_pid)
      end

      if grimoire_was_started do
        {:ok, _applications} = Application.ensure_all_started(:grimoire)
        :ok = Sandbox.mode(Repo, :manual)
      end
    end)

    :ok
  end

  setup tags do
    truncate_test_tables()
    on_exit(&truncate_test_tables/0)

    insert_expected_scopes()
    client = create_client(@client_id)

    unless tags[:strong_source] do
      replace_pair(client.id, rsa_pair(1024), nil)
    end

    :ok
  end

  test "rotates one weak client in place and preserves non-key and identity state" do
    user = user_fixture()
    scope = user_scope_fixture(user)
    identity = external_identity_fixture(scope)
    {_token, session_record} = UserToken.build_session_token(user)
    session_record = Repo.insert!(session_record)

    before_client = Repo.get!(Client, @client_id)
    before_non_key = Map.take(before_client, @non_key_fields)
    before_scope_names = client_scope_names()
    before_key = {before_client.public_key, before_client.private_key}

    assert {:ok, report} = rotate()

    after_client = Repo.get!(Client, @client_id)

    assert Map.take(after_client, @non_key_fields) == before_non_key
    assert client_scope_names() == before_scope_names
    assert {after_client.public_key, after_client.private_key} != before_key
    assert is_nil(after_client.id_token_kid)

    assert {:ok, %{modulus_bits: 3072, public_exponent: 65_537}} =
             SigningCredentials.validate_pair(
               %{public_key: after_client.public_key, private_key: after_client.private_key},
               algorithm: after_client.id_token_signature_alg,
               generated: true
             )

    assert report.clients == %{
             total: 1,
             compliant: 1,
             noncompliant: 0,
             expected_present: true,
             unexpected: 0
           }

    assert report.tokens.total == 0
    assert report.strengths["3072"] == 1
    assert Repo.get!(UserToken, session_record.id).context == session_record.context
    assert Repo.get!(ExternalIdentity, identity.id).user_id == user.id
    assert Repo.get!(User, user.id).email == user.email
    assert Repo.aggregate(Token, :count) == 0
  end

  @tag strong_source: true
  test "refuses an already-compliant source without changing it" do
    before_client = Repo.get!(Client, @client_id)

    assert {:error, :already_compliant} = rotate()

    after_client = Repo.get!(Client, @client_id)
    assert after_client.public_key == before_client.public_key
    assert after_client.private_key == before_client.private_key
    assert after_client.updated_at == before_client.updated_at
  end

  test "refuses unexpected client inventory" do
    _unexpected = create_client(Ecto.UUID.generate())
    assert {:error, :unexpected_client_inventory} = rotate()
    assert_weak_pair_unchanged()
  end

  test "refuses any OAuth token or authorization-code row" do
    Repo.insert!(%Token{
      type: "code",
      value: "opaque-test-value",
      client_id: @client_id,
      expires_at: 1
    })

    assert {:error, :oauth_tokens_present} = rotate()
    assert_weak_pair_unchanged()
  end

  test "refuses global or client scope drift" do
    timestamp = DateTime.utc_now() |> DateTime.truncate(:second)

    Repo.insert!(%Scope{
      id: Ecto.UUID.generate(),
      name: "unexpected:scope",
      public: false,
      inserted_at: timestamp,
      updated_at: timestamp
    })

    assert {:error, :unexpected_scope_inventory} = rotate()
    assert_weak_pair_unchanged()
  end

  test "refuses malformed, duplicate, or overlong configured scope contracts" do
    invalid_scope_contracts = [
      List.replace_at(@scopes, 6, nil),
      List.replace_at(@scopes, 6, "openid"),
      @scopes ++ ["openid"]
    ]

    Enum.each(invalid_scope_contracts, fn expected_scopes ->
      assert {:error, :invalid_client_configuration} =
               rotate(expected_scopes: expected_scopes)

      assert_weak_pair_unchanged()
    end)
  end

  test "default pg_stat_activity preflight detects a real second session" do
    {:ok, connection} = start_independent_connection()
    on_exit(fn -> stop_connection(connection) end)

    assert {:error, :other_database_session} = rotate()

    assert_weak_pair_unchanged()
  end

  test "a real session arriving after post-write audit forces final rollback" do
    test_process = self()

    before_commit_guard = fn ->
      {:ok, connection} = start_independent_connection()
      assert {:ok, _result} = Postgrex.query(connection, "SELECT 1", [])
      send(test_process, {:late_connection, connection})
      :ok
    end

    assert {:error, :other_database_session} =
             rotate(before_commit_guard: before_commit_guard)

    assert_receive {:late_connection, connection}
    stop_connection(connection)
    assert_weak_pair_unchanged()
  end

  test "a real cache appearing after post-write audit forces final rollback" do
    test_process = self()

    before_commit_guard = fn ->
      {:ok, cache} = Agent.start_link(fn -> nil end, name: Boruta.Cache)
      send(test_process, {:late_cache, cache})
      :ok
    end

    result =
      rotate(
        before_commit_guard: before_commit_guard,
        runtime_check: &SigningCredentialRotation.runtime_absent/0
      )

    assert_receive {:late_cache, cache}

    try do
      assert {:error, :cache_active} = result
      assert_weak_pair_unchanged()
    after
      Agent.stop(cache)
    end
  end

  test "live table-lock contention returns a fixed refusal without mutation" do
    {:ok, connection} = start_independent_connection()

    try do
      assert {:ok, _result} = Postgrex.query(connection, "BEGIN", [])

      assert {:ok, _result} =
               Postgrex.query(
                 connection,
                 "LOCK TABLE oauth_clients IN SHARE ROW EXCLUSIVE MODE",
                 []
               )

      assert {:error, :rotation_lock_unavailable} =
               rotate(preflight_session_count: fn _repo -> {:ok, 1} end)

      assert_weak_pair_unchanged()
    after
      _result = Postgrex.query(connection, "ROLLBACK", [])
      stop_connection(connection)
    end
  end

  test "competing live rotations yield one stable compliant result" do
    before_client = Repo.get!(Client, @client_id)
    before_non_key = Map.take(before_client, @non_key_fields)
    before_scope_names = client_scope_names()
    test_process = self()

    winner =
      Task.async(fn ->
        rotate(
          after_locks: fn ->
            send(test_process, :winner_holds_locks)

            receive do
              :release_winner -> :ok
            after
              10_000 -> {:error, :timeout}
            end
          end
        )
      end)

    assert_receive :winner_holds_locks, 10_000

    competitor_name = String.to_atom("rotation_competitor_#{System.unique_integer([:positive])}")

    {:ok, competitor_repo} =
      Repo.start_link(
        name: competitor_name,
        pool: DBConnection.ConnectionPool,
        pool_size: 1
      )

    Process.unlink(competitor_repo)

    competitor =
      Task.async(fn ->
        previous_repo = Repo.get_dynamic_repo()
        Repo.put_dynamic_repo(competitor_name)

        try do
          rotate(preflight_session_count: fn _repo -> {:ok, 1} end)
        after
          Repo.put_dynamic_repo(previous_repo)
        end
      end)

    assert {:error, :rotation_in_progress} = Task.await(competitor, 10_000)
    Supervisor.stop(competitor_repo)
    send(winner.pid, :release_winner)

    assert {:ok, report} = Task.await(winner, 60_000)
    assert report.clients.compliant == 1
    assert report.strengths["3072"] == 1

    after_client = Repo.get!(Client, @client_id)
    assert Map.take(after_client, @non_key_fields) == before_non_key
    assert client_scope_names() == before_scope_names
    assert after_client.public_key != before_client.public_key
    assert after_client.private_key != before_client.private_key

    assert {:ok, %{modulus_bits: 3072, public_exponent: 65_537}} =
             SigningCredentials.validate_pair(
               %{public_key: after_client.public_key, private_key: after_client.private_key},
               algorithm: after_client.id_token_signature_alg,
               generated: true
             )

    assert {:error, :already_compliant} = rotate()
  end

  test "generation failure rolls back without changing the weak pair" do
    assert {:error, :generation_failed} =
             rotate(generate_pair: fn -> {:error, :injected} end)

    assert_weak_pair_unchanged()
  end

  test "validation failure rolls back without changing the weak pair" do
    assert {:error, :validation_failed} =
             rotate(validate_pair: fn _pair -> {:error, :injected} end)

    assert_weak_pair_unchanged()
  end

  test "suppresses secret-bearing query telemetry for a successful rotation" do
    source = Repo.get!(Client, @client_id)
    {:ok, replacement} = SigningCredentials.generate_pair()

    markers = [
      source.public_key,
      source.private_key,
      replacement.public_key,
      replacement.private_key
    ]

    {result, query_events} =
      with_calibrated_query_probe(markers, fn ->
        rotate(generate_pair: fn -> {:ok, replacement} end)
      end)

    assert {:ok, report} = result
    assert report.clients.compliant == 1
    assert query_events == []
  end

  test "suppresses secret-bearing query telemetry and output for a failed rotation" do
    markers = [
      "rotation-public-marker-#{Ecto.UUID.generate()}",
      "rotation-private-marker-#{Ecto.UUID.generate()}"
    ]

    replace_pair(
      @client_id,
      %{public_key: Enum.at(markers, 0), private_key: Enum.at(markers, 1)},
      nil
    )

    result_ref = make_ref()

    captured_log =
      ExUnit.CaptureLog.capture_log(fn ->
        result =
          with_calibrated_query_probe(markers, fn ->
            rotate()
          end)

        send(self(), {result_ref, result})
      end)

    assert_receive {^result_ref,
                    {{:error, :source_signing_credential_not_approved}, query_events}}

    assert query_events == []
    assert marker_free?(captured_log, markers)

    assert marker_free?(
             inspect({:error, :source_signing_credential_not_approved}),
             markers
           )
  end

  test "a failure after persistence rolls back the in-place update" do
    before_client = Repo.get!(Client, @client_id)

    assert {:error, :persistence_failed} =
             rotate(after_persist: fn -> {:error, :injected} end)

    after_client = Repo.get!(Client, @client_id)
    assert after_client.public_key == before_client.public_key
    assert after_client.private_key == before_client.private_key
    assert after_client.id_token_kid == before_client.id_token_kid
    assert after_client.updated_at == before_client.updated_at
  end

  test "post-write audit failure rolls back the in-place update" do
    before_client = Repo.get!(Client, @client_id)
    counter = make_ref()
    Process.put(counter, 0)
    on_exit(fn -> Process.delete(counter) end)

    audit = fn repo ->
      count = Process.get(counter, 0) + 1
      Process.put(counter, count)

      if count == 1 do
        SigningCredentialAudit.audit_in_transaction(repo)
      else
        {:error, :audit_query_failed, %{}}
      end
    end

    assert {:error, :post_write_audit_failed} = rotate(audit: audit)

    after_client = Repo.get!(Client, @client_id)
    assert after_client.public_key == before_client.public_key
    assert after_client.private_key == before_client.private_key
    assert after_client.id_token_kid == before_client.id_token_kid
    assert after_client.updated_at == before_client.updated_at
  end

  test "runtime guard detects a cache that appears while the application is stopped" do
    assert :ok = SigningCredentialRotation.runtime_absent()
    {:ok, cache} = Agent.start_link(fn -> nil end, name: Boruta.Cache)

    try do
      assert {:error, :cache_active} = SigningCredentialRotation.runtime_absent()
    after
      Agent.stop(cache)
    end
  end

  defp rotate(extra_opts \\ []) do
    opts =
      Keyword.merge(
        [
          client_id: @client_id,
          expected_scopes: @scopes,
          runtime_check: fn -> :ok end
        ],
        extra_opts
      )

    SigningCredentialRotation.rotate(Repo, opts)
  end

  defp application_started?(application) do
    Application.started_applications()
    |> List.keymember?(application, 0)
  end

  defp truncate_test_tables do
    if Process.whereis(Repo) do
      table_names =
        Repo.query!(
          "SELECT tablename FROM pg_tables WHERE schemaname = current_schema() AND tablename != 'schema_migrations'",
          [],
          log: false
        ).rows
        |> List.flatten()

      if table_names != [] do
        quoted_tables = Enum.map_join(table_names, ", ", &~s("#{&1}"))
        Repo.query!("TRUNCATE TABLE #{quoted_tables} RESTART IDENTITY CASCADE", [], log: false)
      end
    end

    :ok
  end

  defp insert_expected_scopes do
    timestamp = DateTime.utc_now() |> DateTime.truncate(:second)

    scopes =
      Enum.map(@scopes, fn scope_name ->
        %{
          id: Ecto.UUID.generate(),
          name: scope_name,
          label: scope_name,
          public: scope_name in ["openid", "profile", "email"],
          inserted_at: timestamp,
          updated_at: timestamp
        }
      end)

    {@expected_scope_count, nil} = Repo.insert_all(Scope, scopes, log: false)
    :ok
  end

  defp create_client(client_id) do
    attrs = %{
      id: client_id,
      name: "Rotation test client",
      confidential: false,
      authorize_scope: true,
      redirect_uris: ["https://client.example.test/callback"],
      supported_grant_types: ["authorization_code", "refresh_token", "revoke", "introspect"],
      token_endpoint_auth_methods: [],
      pkce: true,
      public_refresh_token: true,
      public_revoke: true,
      id_token_signature_alg: "RS512",
      authorized_scopes: Enum.map(@scopes, &%{name: &1})
    }

    case SigningCredentials.create_client(attrs) do
      {:ok, client} -> client
      {:error, _code} -> raise "rotation test client setup failed"
    end
  end

  defp start_independent_connection do
    connection_options =
      :grimoire
      |> Application.fetch_env!(Repo)
      |> Keyword.take([
        :hostname,
        :port,
        :username,
        :password,
        :database,
        :ssl,
        :ssl_opts,
        :socket_options,
        :parameters,
        :timeout,
        :connect_timeout
      ])

    Postgrex.start_link(connection_options)
  end

  defp stop_connection(connection) when is_pid(connection) do
    if Process.alive?(connection) do
      GenServer.stop(connection)
    end

    :ok
  end

  defp replace_pair(client_id, pair, id_token_kid) do
    {1, nil} =
      Repo.update_all(
        from(client in Client, where: client.id == ^client_id),
        [
          set: [
            public_key: pair.public_key,
            private_key: pair.private_key,
            id_token_kid: id_token_kid
          ]
        ],
        log: false
      )
  end

  defp rsa_pair(bits) do
    private_jwk = JOSE.JWK.generate_key({:rsa, bits, 65_537})
    public_jwk = JOSE.JWK.to_public(private_jwk)
    {_public_type, public_key} = JOSE.JWK.to_pem(public_jwk)
    {_private_type, private_key} = JOSE.JWK.to_pem(private_jwk)

    %{public_key: public_key, private_key: private_key}
  end

  defp with_calibrated_query_probe(markers, function) do
    owner = self()
    probe = make_ref()
    handler_id = {__MODULE__, probe}
    event_name = Keyword.fetch!(Repo.config(), :telemetry_prefix) ++ [:query]

    handler = fn _event, _measurements, metadata, {recipient, reference, needles} ->
      send(recipient, {reference, metadata_contains_marker?(metadata, needles)})
    end

    :ok = :telemetry.attach(handler_id, event_name, handler, {owner, probe, markers})

    try do
      {:ok, _result} = Repo.query("SELECT $1::text", [List.first(markers)], log: false)
      assert_receive {^probe, true}

      result = function.()
      {result, drain_query_events(probe, [])}
    after
      :telemetry.detach(handler_id)
    end
  end

  defp drain_query_events(probe, events) do
    receive do
      {^probe, marker_present?} when is_boolean(marker_present?) ->
        drain_query_events(probe, [marker_present? | events])
    after
      0 -> Enum.reverse(events)
    end
  end

  defp metadata_contains_marker?(value, markers) when is_binary(value) do
    Enum.any?(markers, fn marker ->
      is_binary(marker) and byte_size(marker) > 0 and :binary.match(value, marker) != :nomatch
    end)
  end

  defp metadata_contains_marker?(value, markers) when is_map(value) do
    value
    |> Map.to_list()
    |> Enum.any?(fn {key, nested} ->
      metadata_contains_marker?(key, markers) or
        metadata_contains_marker?(nested, markers)
    end)
  end

  defp metadata_contains_marker?(value, markers) when is_tuple(value) do
    value
    |> Tuple.to_list()
    |> metadata_contains_marker?(markers)
  end

  defp metadata_contains_marker?(value, markers) when is_list(value) do
    Enum.any?(value, &metadata_contains_marker?(&1, markers))
  end

  defp metadata_contains_marker?(_value, _markers), do: false

  defp marker_free?(text, markers) when is_binary(text),
    do: not metadata_contains_marker?(text, markers)

  defp client_scope_names do
    Repo.all(
      from(client in Client,
        join: scope in assoc(client, :authorized_scopes),
        where: client.id == ^@client_id,
        order_by: scope.name,
        select: scope.name
      )
    )
  end

  defp assert_weak_pair_unchanged do
    client = Repo.get!(Client, @client_id)
    assert is_nil(client.id_token_kid)

    assert {:error, :rsa_key_too_weak} =
             SigningCredentials.validate_pair(%{
               public_key: client.public_key,
               private_key: client.private_key
             })
  end
end
