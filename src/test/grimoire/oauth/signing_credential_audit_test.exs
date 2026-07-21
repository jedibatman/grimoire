defmodule Grimoire.Oauth.SigningCredentialAuditTest do
  use Grimoire.DataCase, async: false

  import Grimoire.OauthFixtures

  alias Boruta.Ecto.{Client, Scope, Token}
  alias Grimoire.Oauth.{SigningCredentialAudit, SigningCredentialTaskSupport}

  @moduletag timeout: 120_000

  defmodule OutsideTransactionRepo do
    def in_transaction?, do: false
  end

  test "requires a caller-owned transaction" do
    assert {:error, :transaction_required, report} =
             SigningCredentialAudit.audit_in_transaction(OutsideTransactionRepo)

    assert report.status == :fail
    assert aggregate_only?(report)
  end

  test "permits an empty store and returns only aggregate values" do
    assert {:ok, report} = audit()

    assert report.status == :pass
    assert report.client_count == 0
    assert report.noncompliant_client_count == 0
    assert report.all_pairs_valid?
    assert report.all_algorithms_compatible?
    assert report.all_keys_minimum_strength?
    assert report.all_key_ids_consistent?
    assert report.key_ids_unique?
    assert aggregate_only?(report)
  end

  test "reports a compliant strong client and a real refresh-bearing token count" do
    client = oauth_client_fixture(%{id: documentation_client_id()})

    Repo.insert!(%Token{
      type: "access_token",
      value: Ecto.UUID.generate(),
      refresh_token: Ecto.UUID.generate(),
      expires_at: System.system_time(:second) + 60,
      client_id: client.id
    })

    assert {:ok, report} = audit()
    assert report.client_count == 1
    assert report.compliant_client_count == 1
    assert report.strength_buckets.rsa_3072 == 1
    assert report.oauth_token_count == 1
    assert report.oauth_token_type_counts.access_token == 1
    assert report.oauth_token_type_counts.refresh_bearing == 1
    assert report.tokens.refresh_bearing == 1

    sanitized = SigningCredentialTaskSupport.sanitize_audit_report(report)
    assert sanitized.tokens.refresh_bearing == 1
    assert aggregate_only?(report)
  end

  test "suppresses secret-bearing query telemetry for a successful audit" do
    client = oauth_client_fixture(%{id: documentation_client_id()})
    marker_pair = rsa_pair(3072)
    replace_pair(client, marker_pair)
    markers = [marker_pair.public_key, marker_pair.private_key]

    assert {:ok, {{:ok, report}, query_events}} =
             Repo.transaction(
               fn ->
                 with_calibrated_query_probe(markers, fn ->
                   SigningCredentialAudit.audit_in_transaction(Repo)
                 end)
               end,
               log: false,
               telemetry_event: false
             )

    assert report.status == :pass
    assert query_events == []
  end

  test "suppresses secret-bearing query telemetry and output for a failed audit" do
    client = oauth_client_fixture(%{id: documentation_client_id()})

    markers = [
      "audit-public-marker-#{Ecto.UUID.generate()}",
      "audit-private-marker-#{Ecto.UUID.generate()}"
    ]

    update_client(client, public_key: Enum.at(markers, 0), private_key: Enum.at(markers, 1))
    result_ref = make_ref()

    captured_log =
      ExUnit.CaptureLog.capture_log(fn ->
        result =
          Repo.transaction(
            fn ->
              with_calibrated_query_probe(markers, fn ->
                SigningCredentialAudit.audit_in_transaction(Repo)
              end)
            end,
            log: false,
            telemetry_event: false
          )

        send(self(), {result_ref, result})
      end)

    assert_receive {^result_ref,
                    {:ok, {{:error, :noncompliant_signing_credentials, report}, query_events}}}

    assert report.status == :fail
    assert query_events == []
    assert marker_free?(captured_log, markers)
    assert marker_free?(inspect({:error, :noncompliant_signing_credentials, report}), markers)
  end

  test "surfaces duplicate expected-client scope join rows as association drift" do
    client = oauth_client_fixture(%{id: documentation_client_id()})
    scope = Repo.get_by!(Scope, name: "openid")

    Repo.query!(
      "INSERT INTO oauth_clients_scopes (client_id, scope_id) VALUES ($1::uuid, $2::uuid)",
      [dump_uuid!(client.id), dump_uuid!(scope.id)],
      log: false
    )

    assert {:ok, report} = audit()
    assert report.expected_client_scope_count == 7
    assert report.expected_client_scope_join_row_count == 8
    refute report.expected_client_scopes_exact?

    sanitized = SigningCredentialTaskSupport.sanitize_audit_report(report)
    assert sanitized.scopes.client_distinct == 7
    assert sanitized.scopes.client_join_rows == 8
    refute sanitized.scopes.client_association_contract
  end

  test "collects weakness without hiding otherwise valid pair checks" do
    client = oauth_client_fixture(%{id: documentation_client_id()})
    weak_pair = rsa_pair(1024)
    replace_pair(client, weak_pair)

    assert {:error, :noncompliant_signing_credentials, report} = audit()
    assert report.noncompliant_client_count == 1
    assert report.strength_buckets.rsa_1024 == 1
    assert report.issue_counts.rsa_key_too_weak == 1
    assert report.issue_counts.signing_self_test_failed == 0
    assert report.issue_counts.key_pair_mismatch == 0
    assert report.all_pairs_valid?
  end

  test "collects independent malformed public and private findings" do
    client = oauth_client_fixture(%{id: documentation_client_id()})

    update_client(client, public_key: "not-a-pem", private_key: "not-a-pem")

    assert {:error, :noncompliant_signing_credentials, report} = audit()
    assert report.issue_counts.public_key_malformed == 1
    assert report.issue_counts.private_key_malformed == 1
    assert report.issue_counts.signing_key_id_unresolvable == 1
    refute report.all_pairs_valid?
  end

  test "reports mismatched pairs and the failed signing self-test" do
    client = oauth_client_fixture(%{id: documentation_client_id()})
    replacement_private = rsa_pair(2048).private_key

    update_client(client, private_key: replacement_private)

    assert {:error, :noncompliant_signing_credentials, report} = audit()
    assert report.issue_counts.key_pair_mismatch == 1
    assert report.issue_counts.signing_self_test_failed == 1
    refute report.all_pairs_valid?
  end

  test "reports every client that shares a current JWKS key identifier" do
    first = oauth_client_fixture(%{id: documentation_client_id()})
    second = oauth_client_fixture()

    replace_pair(second, %{public_key: first.public_key, private_key: first.private_key})

    assert {:error, :noncompliant_signing_credentials, report} = audit()
    assert report.issue_counts.duplicate_key_id == 2
    assert report.noncompliant_client_count == 2
    refute report.key_ids_unique?
  end

  test "rejects incompatible configured algorithms and stale key-id overrides" do
    client = oauth_client_fixture(%{id: documentation_client_id()})

    update_client(client, id_token_signature_alg: "HS512")

    assert {:error, :noncompliant_signing_credentials, report} = audit()
    assert report.issue_counts.signing_algorithm_incompatible == 1
    refute report.all_algorithms_compatible?

    update_client(client,
      id_token_signature_alg: "RS512",
      userinfo_signed_response_alg: "HS512"
    )

    assert {:error, :noncompliant_signing_credentials, report} = audit()
    assert report.issue_counts.signing_algorithm_incompatible == 1
    refute report.all_algorithms_compatible?

    update_client(client,
      userinfo_signed_response_alg: nil,
      id_token_kid: "stale-test-key-id"
    )

    assert {:error, :noncompliant_signing_credentials, report} = audit()
    assert report.issue_counts.signing_algorithm_incompatible == 0
    assert report.issue_counts.signing_key_id_mismatch == 1
    assert report.issue_counts.signing_key_id_unresolvable == 1
    refute report.all_key_ids_consistent?
    assert aggregate_only?(report)
  end

  defp audit do
    case Repo.transaction(fn -> SigningCredentialAudit.audit_in_transaction(Repo) end,
           log: false
         ) do
      {:ok, result} -> result
      _failure -> flunk("signing-credential audit transaction failed")
    end
  end

  defp documentation_client_id do
    Application.fetch_env!(:grimoire, :oidc_self_client_id)
  end

  defp replace_pair(client, pair) do
    update_client(client, public_key: pair.public_key, private_key: pair.private_key)
  end

  defp dump_uuid!(uuid) do
    case Ecto.UUID.dump(uuid) do
      {:ok, dumped} -> dumped
      :error -> flunk("failed to prepare disposable scope association")
    end
  end

  defp update_client(client, fields) do
    {count, nil} =
      Repo.update_all(
        from(persisted in Client, where: persisted.id == ^client.id),
        [set: fields],
        log: false
      )

    unless count == 1, do: flunk("failed to prepare disposable signing state")
    :ok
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

  defp aggregate_only?(value) when is_map(value) do
    Enum.all?(value, fn {key, nested} -> is_atom(key) and aggregate_only?(nested) end)
  end

  defp aggregate_only?(value) when is_list(value), do: Enum.all?(value, &aggregate_only?/1)
  defp aggregate_only?(value), do: is_atom(value) or is_boolean(value) or is_integer(value)
end
