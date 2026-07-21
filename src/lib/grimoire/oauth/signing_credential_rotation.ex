defmodule Grimoire.Oauth.SigningCredentialRotation do
  @moduledoc """
  Performs the one-time, offline rotation of the configured OIDC client key.

  The caller must stop every application writer and prove the approved local
  inventory before invoking this module. Rotation uses one checked-out
  connection, a transaction-scoped advisory lock, write-conflicting table
  locks, and a client row lock. It changes only signing-key fields and the row
  timestamp, then runs the shared query-only signing audit before commit.

  Public results contain fixed atoms and sanitized aggregate reports only.
  Credential values, client records, query errors, and changesets must never be
  inspected by callers.
  """

  import Ecto.Query, only: [from: 2]

  alias Boruta.Ecto.Client

  alias Grimoire.Oauth.{
    SigningCredentialAudit,
    SigningCredentials,
    SigningCredentialTaskSupport
  }

  @advisory_lock_key 3_452_648_317_786_292_772
  @expected_scope_count 7
  @timeout 30_000

  @table_lock_sql """
  LOCK TABLE
    oauth_clients,
    oauth_tokens,
    oauth_scopes,
    oauth_clients_scopes
  IN SHARE ROW EXCLUSIVE MODE NOWAIT
  """

  @session_count_sql """
  SELECT count(*)::integer
  FROM pg_catalog.pg_stat_activity
  WHERE datname = current_database()
    AND backend_type = 'client backend'
  """

  @inventory_sql """
  SELECT
    (SELECT count(*) FROM oauth_clients)::integer,
    (SELECT count(*) FROM oauth_tokens)::integer,
    (SELECT count(*) FROM oauth_scopes)::integer,
    (SELECT count(*) FROM oauth_clients_scopes)::integer
  """

  @client_lock_sql """
  SELECT public_key, private_key, id_token_signature_alg, id_token_kid
  FROM oauth_clients
  WHERE id = $1::text::uuid
  FOR UPDATE NOWAIT
  """

  @scope_names_sql "SELECT name FROM oauth_scopes ORDER BY name"

  @client_scope_names_sql """
  SELECT scope.name
  FROM oauth_clients_scopes AS client_scope
  JOIN oauth_scopes AS scope ON scope.id = client_scope.scope_id
  WHERE client_scope.client_id = $1::text::uuid
  ORDER BY scope.name
  """

  @issue_codes [
    :client_scope_inventory_mismatch,
    :duplicate_key_id,
    :expected_client_missing,
    :key_pair_mismatch,
    :oauth_tokens_present,
    :private_key_malformed,
    :private_key_missing_private_material,
    :private_key_not_rsa,
    :public_key_contains_private_material,
    :public_key_malformed,
    :public_key_not_canonical,
    :public_key_not_rsa,
    :rsa_key_too_weak,
    :scope_inventory_mismatch,
    :signing_algorithm_incompatible,
    :signing_credential_invalid,
    :signing_key_id_mismatch,
    :signing_key_id_unresolvable,
    :signing_self_test_failed,
    :unexpected_client
  ]

  @error_codes [
    :acknowledgements_required,
    :already_compliant,
    :application_running,
    :application_supervisor_active,
    :audit_failed,
    :audit_query_failed,
    :audit_read_only_failed,
    :cache_active,
    :client_not_found,
    :client_scope_inventory_drift,
    :database_query_failed,
    :endpoint_active,
    :generation_failed,
    :invalid_arguments,
    :invalid_client_configuration,
    :jose_start_failed,
    :noncompliant_signing_credentials,
    :other_database_session,
    :oauth_tokens_present,
    :oban_active,
    :persistence_failed,
    :post_write_audit_failed,
    :post_write_audit_noncompliant,
    :provider_running,
    :provider_supervisor_active,
    :pubsub_active,
    :repo_already_started,
    :repo_start_failed,
    :rotation_failed,
    :rotation_in_progress,
    :rotation_lock_unavailable,
    :runtime_guard_failed,
    :source_inventory_not_approved,
    :source_signing_credential_not_approved,
    :transaction_failed,
    :transaction_required,
    :unexpected_client_inventory,
    :unexpected_scope_inventory,
    :unexpected_update_count,
    :validation_failed
  ]

  @type error_code :: atom()
  @type sanitized_report :: map()

  @doc """
  Rotates the configured documentation client's known RSA-1,024 pair in place.

  Required options are `:client_id` and `:expected_scopes`. The remaining
  function options are dependency seams for focused tests; command callers use
  the secure defaults.
  """
  @spec rotate(Ecto.Repo.t(), keyword()) ::
          {:ok, sanitized_report()} | {:error, error_code()}
  def rotate(repo, opts) when is_atom(repo) and is_list(opts) do
    with {:ok, client_id, expected_scopes} <- validate_configuration(opts),
         :ok <- invoke_runtime_check(opts),
         result <-
           repo.checkout(
             fn -> rotate_with_checkout(repo, client_id, expected_scopes, opts) end,
             timeout: @timeout
           ) do
      normalize_rotation_result(result)
    else
      {:error, code} -> {:error, fixed_error(code)}
      _other -> {:error, :rotation_failed}
    end
  rescue
    _error -> {:error, :rotation_failed}
  catch
    _kind, _reason -> {:error, :rotation_failed}
  end

  def rotate(_repo, _opts), do: {:error, :invalid_arguments}

  @doc """
  Refuses operation while the Grimoire or Boruta runtime is active.

  The repository process is intentionally not checked here because the
  no-start command calls this function both before and after opening its one
  temporary repository connection.
  """
  @spec runtime_absent() :: :ok | {:error, error_code()}
  defdelegate runtime_absent(), to: SigningCredentialTaskSupport

  @doc "Returns a stable, whitelisted view of an audit report."
  @spec sanitize_audit_report(map()) :: sanitized_report()
  def sanitize_audit_report(report),
    do: SigningCredentialTaskSupport.sanitize_audit_report(report, @issue_codes)

  @doc false
  @spec fixed_error(term()) :: error_code()
  def fixed_error(code),
    do: SigningCredentialTaskSupport.fixed_error(code, @error_codes, :rotation_failed)

  defp validate_configuration(opts) do
    client_id = Keyword.get(opts, :client_id)

    with {:ok, expected_scopes} <- validate_expected_scopes(Keyword.get(opts, :expected_scopes)),
         {:ok, normalized_client_id} <- Ecto.UUID.cast(client_id) do
      {:ok, normalized_client_id, Enum.sort(expected_scopes)}
    else
      _other -> {:error, :invalid_client_configuration}
    end
  rescue
    _error -> {:error, :invalid_client_configuration}
  end

  defp validate_expected_scopes(scopes)
       when is_list(scopes) and length(scopes) == @expected_scope_count do
    if Enum.all?(scopes, &is_binary/1) and
         MapSet.size(MapSet.new(scopes)) == @expected_scope_count do
      {:ok, scopes}
    else
      {:error, :invalid_client_configuration}
    end
  end

  defp validate_expected_scopes(_scopes), do: {:error, :invalid_client_configuration}

  defp invoke_runtime_check(opts) do
    opts
    |> Keyword.get(:runtime_check, &runtime_absent/0)
    |> invoke_zero_arity(:runtime_guard_failed)
  end

  defp rotate_with_checkout(repo, client_id, expected_scopes, opts) do
    case require_single_preflight_session(repo, opts) do
      :ok -> rotate_transaction(repo, client_id, expected_scopes, opts)
      {:error, code} -> {:error, code}
    end
  end

  defp rotate_transaction(repo, client_id, expected_scopes, opts) do
    case repo.transaction(
           fn -> perform_rotation_or_rollback(repo, client_id, expected_scopes, opts) end,
           log: false,
           telemetry_event: false,
           timeout: @timeout
         ) do
      {:ok, report} -> {:ok, sanitize_audit_report(report)}
      {:error, code} -> {:error, fixed_error(code)}
      _other -> {:error, :transaction_failed}
    end
  rescue
    _error -> {:error, :transaction_failed}
  catch
    _kind, _reason -> {:error, :transaction_failed}
  end

  defp perform_rotation_or_rollback(repo, client_id, expected_scopes, opts) do
    case perform_rotation(repo, client_id, expected_scopes, opts) do
      {:ok, report} -> report
      {:error, code} -> repo.rollback(fixed_error(code))
    end
  end

  defp perform_rotation(repo, client_id, expected_scopes, opts) do
    with :ok <- acquire_advisory_lock(repo),
         :ok <- acquire_table_locks(repo),
         :ok <- require_single_database_session(repo),
         :ok <- invoke_hook(opts, :after_locks, :rotation_failed),
         {:ok, client_key_state} <- lock_client(repo, client_id),
         :ok <- verify_inventory(repo, client_id, expected_scopes),
         :ok <- verify_approved_weak_source(repo, client_key_state, opts),
         {:ok, pair} <- generate_pair(opts),
         :ok <- validate_generated_pair(pair, opts),
         :ok <- persist_pair(repo, client_id, pair),
         :ok <- invoke_hook(opts, :after_persist, :persistence_failed),
         {:ok, report} <- post_write_audit(repo, opts),
         :ok <- invoke_hook(opts, :before_commit_guard, :rotation_failed),
         :ok <- invoke_runtime_check(opts),
         :ok <- require_single_database_session(repo) do
      {:ok, report}
    else
      {:error, code} -> {:error, code}
      _other -> {:error, :rotation_failed}
    end
  end

  defp acquire_advisory_lock(repo) do
    case query(repo, "SELECT pg_try_advisory_xact_lock($1::bigint)", [@advisory_lock_key]) do
      {:ok, %{rows: [[true]]}} -> :ok
      {:ok, %{rows: [[false]]}} -> {:error, :rotation_in_progress}
      _other -> {:error, :rotation_lock_unavailable}
    end
  end

  defp acquire_table_locks(repo) do
    case query(repo, @table_lock_sql, []) do
      {:ok, _result} -> :ok
      _other -> {:error, :rotation_lock_unavailable}
    end
  end

  defp require_single_preflight_session(repo, opts) do
    result =
      case Keyword.get(opts, :preflight_session_count) do
        function when is_function(function, 1) ->
          invoke_one_arity(function, repo, :database_query_failed)

        nil ->
          database_session_count(repo)

        _other ->
          {:error, :database_query_failed}
      end

    case result do
      {:ok, 1} -> :ok
      {:ok, _count} -> {:error, :other_database_session}
      {:error, code} -> {:error, code}
    end
  end

  defp require_single_database_session(repo) do
    case database_session_count(repo) do
      {:ok, 1} -> :ok
      {:ok, _count} -> {:error, :other_database_session}
      {:error, code} -> {:error, code}
    end
  end

  defp database_session_count(repo) do
    with {:ok, _result} <- query(repo, "SELECT pg_stat_clear_snapshot()", []),
         {:ok, %{rows: [[count]]}} when is_integer(count) and count >= 0 <-
           query(repo, @session_count_sql, []) do
      {:ok, count}
    else
      _other -> {:error, :database_query_failed}
    end
  end

  defp lock_client(repo, client_id) do
    case query(repo, @client_lock_sql, [client_id]) do
      {:ok,
       %{
         num_rows: 1,
         rows: [[public_key, private_key, signature_algorithm, id_token_kid]]
       }} ->
        {:ok,
         %{
           public_key: public_key,
           private_key: private_key,
           algorithm: signature_algorithm,
           id_token_kid: id_token_kid
         }}

      {:ok, %{num_rows: 0}} ->
        {:error, :client_not_found}

      {:ok, _result} ->
        {:error, :unexpected_client_inventory}

      {:error, _code} ->
        {:error, :rotation_lock_unavailable}
    end
  end

  defp verify_inventory(repo, client_id, expected_scopes) do
    with {:ok, %{rows: [[client_count, token_count, scope_count, join_count]]}} <-
           query(repo, @inventory_sql, []),
         :ok <- verify_client_count(client_count),
         :ok <- verify_token_count(token_count),
         :ok <- verify_scope_counts(scope_count, join_count, expected_scopes),
         {:ok, scope_names} <- select_names(repo, @scope_names_sql, []),
         true <- scope_names == expected_scopes,
         {:ok, client_scope_names} <-
           select_names(repo, @client_scope_names_sql, [client_id]),
         true <- client_scope_names == expected_scopes do
      :ok
    else
      {:error, code} -> {:error, code}
      false -> {:error, :unexpected_scope_inventory}
      _other -> {:error, :database_query_failed}
    end
  end

  defp verify_client_count(1), do: :ok
  defp verify_client_count(_count), do: {:error, :unexpected_client_inventory}

  defp verify_token_count(0), do: :ok
  defp verify_token_count(_count), do: {:error, :oauth_tokens_present}

  defp verify_scope_counts(scope_count, join_count, expected_scopes)
       when scope_count == @expected_scope_count and
              join_count == @expected_scope_count and
              length(expected_scopes) == @expected_scope_count,
       do: :ok

  defp verify_scope_counts(_scope_count, _join_count, _expected_scopes),
    do: {:error, :unexpected_scope_inventory}

  defp select_names(repo, sql, params) do
    case query(repo, sql, params) do
      {:ok, %{rows: rows}} -> {:ok, Enum.map(rows, &List.first/1)}
      _other -> {:error, :database_query_failed}
    end
  end

  defp verify_approved_weak_source(repo, client_key_state, opts) do
    pair = Map.take(client_key_state, [:public_key, :private_key])

    validation =
      SigningCredentials.validate_pair(pair,
        algorithm: client_key_state.algorithm,
        id_token_kid: client_key_state.id_token_kid
      )

    with {:error, :rsa_key_too_weak} <- validation,
         {:error, _audit_code, report} <- audit(repo, opts),
         true <- approved_weak_report?(report) do
      :ok
    else
      {:ok, _validation} -> {:error, :already_compliant}
      _other -> {:error, :source_signing_credential_not_approved}
    end
  end

  defp generate_pair(opts) do
    opts
    |> Keyword.get(:generate_pair, &SigningCredentials.generate_pair/0)
    |> invoke_zero_arity(:generation_failed)
    |> case do
      {:ok, pair} when is_map(pair) -> {:ok, pair}
      _other -> {:error, :generation_failed}
    end
  end

  defp validate_generated_pair(pair, opts) do
    validator =
      Keyword.get(opts, :validate_pair, fn generated_pair ->
        SigningCredentials.validate_pair(generated_pair,
          algorithm: "RS512",
          generated: true
        )
      end)

    case invoke_one_arity(validator, pair, :validation_failed) do
      {:ok, _validation} -> :ok
      :ok -> :ok
      _other -> {:error, :validation_failed}
    end
  end

  defp persist_pair(repo, client_id, pair) do
    public_key = pair_value(pair, :public_key)
    private_key = pair_value(pair, :private_key)

    if is_binary(public_key) and is_binary(private_key) do
      now = DateTime.utc_now() |> DateTime.truncate(:second)

      {count, nil} =
        repo.update_all(
          from(client in Client, where: client.id == ^client_id),
          [
            set: [
              public_key: public_key,
              private_key: private_key,
              id_token_kid: nil,
              updated_at: now
            ]
          ],
          log: false,
          telemetry_event: false
        )

      case count do
        1 -> :ok
        _other -> {:error, :unexpected_update_count}
      end
    else
      {:error, :persistence_failed}
    end
  rescue
    _error -> {:error, :persistence_failed}
  catch
    _kind, _reason -> {:error, :persistence_failed}
  end

  defp post_write_audit(repo, opts) do
    case audit(repo, opts) do
      {:ok, report} ->
        if approved_strong_report?(report) do
          {:ok, report}
        else
          {:error, :post_write_audit_noncompliant}
        end

      {:error, _code, _report} ->
        {:error, :post_write_audit_failed}

      _other ->
        {:error, :post_write_audit_failed}
    end
  end

  defp audit(repo, opts) do
    case Keyword.get(opts, :audit) do
      function when is_function(function, 1) ->
        invoke_one_arity(function, repo, :audit_failed)

      nil ->
        SigningCredentialAudit.audit_in_transaction(repo)

      _other ->
        {:error, :audit_failed, sanitize_audit_report(%{})}
    end
  rescue
    _error -> {:error, :audit_failed, sanitize_audit_report(%{})}
  catch
    _kind, _reason -> {:error, :audit_failed, sanitize_audit_report(%{})}
  end

  defp approved_weak_report?(report) do
    sanitized = sanitize_audit_report(report)

    approved_inventory?(sanitized) and
      sanitized.clients.compliant == 0 and
      sanitized.clients.noncompliant == 1 and
      sanitized.strengths["1024"] == 1 and
      sanitized.strengths["2048"] == 0 and
      sanitized.strengths["3072"] == 0 and
      sanitized.strengths["other"] == 0 and
      Map.get(sanitized.issues, :rsa_key_too_weak, 0) == 1 and
      issue_total(sanitized.issues) == 1
  end

  defp approved_strong_report?(report) do
    sanitized = sanitize_audit_report(report)

    approved_inventory?(sanitized) and
      sanitized.clients.compliant == 1 and
      sanitized.clients.noncompliant == 0 and
      sanitized.strengths["1024"] == 0 and
      sanitized.strengths["2048"] == 0 and
      sanitized.strengths["3072"] == 1 and
      sanitized.strengths["other"] == 0 and
      issue_total(sanitized.issues) == 0
  end

  defp approved_inventory?(report) do
    approved_client_inventory?(report.clients) and
      approved_scope_inventory?(report.scopes) and
      approved_token_inventory?(report.tokens)
  end

  defp approved_client_inventory?(clients),
    do: clients.total == 1 and clients.expected_present and clients.unexpected == 0

  defp approved_scope_inventory?(scopes) do
    scopes.total == @expected_scope_count and
      scopes.expected_contract and
      scopes.client_association_contract
  end

  defp approved_token_inventory?(tokens) do
    tokens.total == 0 and
      tokens.code == 0 and
      tokens.access == 0 and
      tokens.refresh_bearing == 0
  end

  defp invoke_hook(opts, key, fallback) do
    opts
    |> Keyword.get(key, fn -> :ok end)
    |> invoke_zero_arity(fallback)
    |> case do
      :ok -> :ok
      _other -> {:error, fallback}
    end
  end

  defp invoke_zero_arity(function, fallback) when is_function(function, 0) do
    function.()
  rescue
    _error -> {:error, fallback}
  catch
    _kind, _reason -> {:error, fallback}
  end

  defp invoke_zero_arity(_function, fallback), do: {:error, fallback}

  defp invoke_one_arity(function, argument, fallback) when is_function(function, 1) do
    function.(argument)
  rescue
    _error -> {:error, fallback}
  catch
    _kind, _reason -> {:error, fallback}
  end

  defp invoke_one_arity(_function, _argument, fallback), do: {:error, fallback}

  defp normalize_rotation_result({:ok, report}), do: {:ok, report}
  defp normalize_rotation_result({:error, code}), do: {:error, fixed_error(code)}
  defp normalize_rotation_result(_other), do: {:error, :rotation_failed}

  defp query(repo, sql, params) do
    case repo.query(sql, params,
           log: false,
           telemetry_event: false,
           timeout: @timeout
         ) do
      {:ok, result} -> {:ok, result}
      {:error, _error} -> {:error, :database_query_failed}
    end
  rescue
    _error -> {:error, :database_query_failed}
  catch
    _kind, _reason -> {:error, :database_query_failed}
  end

  defp pair_value(pair, key),
    do: Map.get(pair, key, Map.get(pair, Atom.to_string(key)))

  defp issue_total(issues) do
    issues
    |> Map.values()
    |> Enum.sum()
  end
end
