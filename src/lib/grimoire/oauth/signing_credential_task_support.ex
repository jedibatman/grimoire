defmodule Grimoire.Oauth.SigningCredentialTaskSupport do
  @moduledoc """
  Provides secret-free command safety and reporting for signing-credential tasks.

  No-start commands use the command-boundary guard before opening and after
  closing their temporary repository. While that repository is intentionally
  running, they use the runtime-only guard. Neither guard stops, restarts, or
  otherwise mutates a process it discovers.
  """

  alias Grimoire.Repo

  @issue_codes [
    :duplicate_key_id,
    :key_pair_mismatch,
    :private_key_malformed,
    :private_key_missing_private_material,
    :private_key_not_rsa,
    :public_key_contains_private_material,
    :public_key_malformed,
    :public_key_not_canonical,
    :public_key_not_rsa,
    :rsa_key_too_weak,
    :signing_algorithm_incompatible,
    :signing_credential_invalid,
    :signing_key_id_mismatch,
    :signing_key_id_unresolvable,
    :signing_self_test_failed
  ]

  @type error_code :: atom()
  @type sanitized_report :: map()

  @doc """
  Refuses a no-start operation while an application/provider process is active.

  The repository is deliberately excluded because this guard is also used
  inside the temporary repository callback.
  """
  @spec runtime_absent() :: :ok | {:error, error_code()}
  def runtime_absent, do: runtime_absent([])

  @doc false
  @spec runtime_absent(keyword()) :: :ok | {:error, error_code()}
  def runtime_absent(deps) when is_list(deps) do
    started_applications =
      deps
      |> Keyword.get(:started_applications, &Application.started_applications/0)
      |> invoke_zero_arity!()

    whereis = Keyword.get(deps, :whereis, &Process.whereis/1)
    oban_whereis = Keyword.get(deps, :oban_whereis, &default_oban_whereis/1)
    oban_name = configured_oban_name()

    case application_runtime_absent(started_applications, whereis, oban_whereis, oban_name) do
      :ok -> provider_runtime_absent(started_applications, whereis)
      error -> error
    end
  rescue
    _error -> {:error, :runtime_guard_failed}
  catch
    _kind, _reason -> {:error, :runtime_guard_failed}
  end

  def runtime_absent(_deps), do: {:error, :runtime_guard_failed}

  @doc "Refuses a no-start operation when the configured repository is already running."
  @spec repository_absent(module()) :: :ok | {:error, :repo_already_started}
  def repository_absent(repo \\ Repo), do: repository_absent(repo, [])

  @doc false
  @spec repository_absent(module(), keyword()) :: :ok | {:error, :repo_already_started}
  def repository_absent(repo, deps) when is_atom(repo) and is_list(deps) do
    whereis = Keyword.get(deps, :whereis, &Process.whereis/1)

    if running?(whereis, repo) do
      {:error, :repo_already_started}
    else
      :ok
    end
  rescue
    _error -> {:error, :repo_already_started}
  catch
    _kind, _reason -> {:error, :repo_already_started}
  end

  def repository_absent(_repo, _deps), do: {:error, :repo_already_started}

  @doc "Runs both runtime and repository absence checks at a command boundary."
  @spec command_runtime_absent(module()) :: :ok | {:error, error_code()}
  def command_runtime_absent(repo \\ Repo), do: command_runtime_absent(repo, [])

  @doc false
  @spec command_runtime_absent(module(), keyword()) :: :ok | {:error, error_code()}
  def command_runtime_absent(repo, deps) when is_atom(repo) and is_list(deps) do
    case runtime_absent(deps) do
      :ok -> repository_absent(repo, deps)
      error -> error
    end
  end

  def command_runtime_absent(_repo, _deps), do: {:error, :runtime_guard_failed}

  @doc """
  Runs a callback only with a repository process started and owned by the caller.

  A pre-existing repository is always refused. The callback's dynamic routing
  is pinned to the exact PID returned by `start_link` and restored afterward.
  Cleanup addresses only that PID, so a process that later takes over the
  repository's registered name is neither used nor stopped by this function.
  """
  @spec with_owned_repo(module(), (module() -> term()), keyword()) ::
          {:ok, term()} | {:error, :repo_already_started | :repo_start_failed}
  def with_owned_repo(repo, callback, deps \\ [])

  def with_owned_repo(repo, callback, deps)
      when is_atom(repo) and is_function(callback, 1) and is_list(deps) do
    with :ok <- ensure_repo_apps(repo, deps),
         {:ok, owned_pid} <- start_owned_repo(repo, deps) do
      try do
        previous_dynamic_repo = repo.get_dynamic_repo()
        repo.put_dynamic_repo(owned_pid)

        try do
          {:ok, callback.(repo)}
        after
          repo.put_dynamic_repo(previous_dynamic_repo)
        end
      after
        stop_owned_repo(owned_pid, deps)
      end
    else
      {:error, :repo_already_started} -> {:error, :repo_already_started}
      {:error, _code} -> {:error, :repo_start_failed}
    end
  rescue
    _error -> {:error, :repo_start_failed}
  catch
    _kind, _reason -> {:error, :repo_start_failed}
  end

  def with_owned_repo(_repo, _callback, _deps), do: {:error, :repo_start_failed}

  @doc "Returns the Oban instance name configured for this application."
  @spec configured_oban_name() :: Oban.name()
  def configured_oban_name do
    case Application.get_env(:grimoire, Oban, []) do
      opts when is_list(opts) -> Keyword.get(opts, :name, Oban)
      %{name: name} -> name
      _other -> Oban
    end
  end

  @doc "Reduces a result to an explicitly allowed fixed error code."
  @spec fixed_error(term(), [atom()], atom()) :: atom()
  def fixed_error(code, allowed_codes, fallback)
      when is_atom(code) and is_list(allowed_codes) and is_atom(fallback) do
    if code in allowed_codes, do: code, else: fallback
  end

  def fixed_error(_code, _allowed_codes, fallback) when is_atom(fallback), do: fallback
  def fixed_error(_code, _allowed_codes, _fallback), do: :task_failed

  @doc "Returns a stable, whitelisted aggregate view of an audit report."
  @spec sanitize_audit_report(map()) :: sanitized_report()
  def sanitize_audit_report(report), do: sanitize_audit_report(report, @issue_codes)

  @doc false
  @spec sanitize_audit_report(term(), [atom()]) :: sanitized_report()
  def sanitize_audit_report(report, issue_codes) when is_map(report) and is_list(issue_codes) do
    clients = normalized_clients(report)
    scopes = normalized_scopes(report)
    tokens = normalized_tokens(report)
    checks = normalized_checks(report)

    strengths =
      case nested_map(report, :strengths) do
        map when map_size(map) > 0 -> map
        _empty -> nested_map(report, :strength_buckets)
      end

    issues =
      case nested_map(report, :issues) do
        map when map_size(map) > 0 -> map
        _empty -> nested_map(report, :issue_counts)
      end

    %{
      clients: %{
        total: nonnegative(clients, :total),
        compliant: nonnegative(clients, :compliant),
        noncompliant: nonnegative(clients, :noncompliant),
        expected_present: boolean(clients, [:expected_present, :expected_present?]),
        unexpected: nonnegative(clients, :unexpected)
      },
      scopes: %{
        total: nonnegative(scopes, :total),
        expected: nonnegative(scopes, :expected),
        present_expected: nonnegative(scopes, :present_expected),
        unexpected: nonnegative(scopes, :unexpected),
        expected_contract: boolean(scopes, [:expected_contract, :expected_contract?]),
        client_distinct: nonnegative(scopes, :client_distinct),
        client_join_rows: nonnegative(scopes, :client_join_rows),
        client_association_contract:
          boolean(scopes, [
            :client_association_contract,
            :client_association_contract?
          ])
      },
      tokens: %{
        total: nonnegative(tokens, :total),
        code: nonnegative(tokens, :code),
        access: nonnegative(tokens, :access),
        refresh_bearing: nonnegative(tokens, [:refresh_bearing, :refresh_bearing_count])
      },
      strengths: %{
        "1024" => strength_count(strengths, 1024),
        "2048" => strength_count(strengths, 2048),
        "3072" => strength_count(strengths, 3072),
        "other" => strength_count(strengths, :other)
      },
      checks: %{
        pairs_valid: boolean(checks, [:pairs_valid, :pairs_valid?]),
        algorithms_compatible: boolean(checks, [:algorithms_compatible, :algorithms_compatible?]),
        minimum_strength: boolean(checks, [:minimum_strength, :minimum_strength?]),
        key_ids_consistent: boolean(checks, [:key_ids_consistent, :key_ids_consistent?]),
        key_ids_unique: boolean(checks, [:key_ids_unique, :key_ids_unique?])
      },
      issues: sanitize_issues(issues, issue_codes)
    }
  end

  def sanitize_audit_report(_report, issue_codes) when is_list(issue_codes),
    do: empty_report(issue_codes)

  def sanitize_audit_report(_report, _issue_codes), do: empty_report(@issue_codes)

  defp application_runtime_absent(started_applications, whereis, oban_whereis, oban_name) do
    cond do
      List.keymember?(started_applications, :grimoire, 0) ->
        {:error, :application_running}

      running?(whereis, Grimoire.Supervisor) ->
        {:error, :application_supervisor_active}

      running?(whereis, GrimoireWeb.Endpoint) ->
        {:error, :endpoint_active}

      running?(whereis, Grimoire.PubSub) ->
        {:error, :pubsub_active}

      running?(oban_whereis, oban_name) ->
        {:error, :oban_active}

      true ->
        :ok
    end
  end

  defp provider_runtime_absent(started_applications, whereis) do
    cond do
      List.keymember?(started_applications, :boruta, 0) ->
        {:error, :provider_running}

      running?(whereis, Boruta.Supervisor) ->
        {:error, :provider_supervisor_active}

      running?(whereis, Boruta.Cache) ->
        {:error, :cache_active}

      true ->
        :ok
    end
  end

  defp ensure_repo_apps(repo, deps) do
    case Keyword.get(deps, :ensure_repo_apps) do
      function when is_function(function, 1) ->
        normalize_repo_start_result(invoke_one_arity(function, repo))

      nil ->
        default_ensure_repo_apps(repo)

      _other ->
        {:error, :repo_start_failed}
    end
  end

  defp default_ensure_repo_apps(repo) do
    config = repo.config()
    adapter = repo.__adapter__()

    with {:ok, _started} <- Application.ensure_all_started(:ecto_sql, :temporary),
         {:ok, _adapter_started} <- adapter.ensure_all_started(config, :temporary) do
      :ok
    else
      _other -> {:error, :repo_start_failed}
    end
  rescue
    _error -> {:error, :repo_start_failed}
  catch
    _kind, _reason -> {:error, :repo_start_failed}
  end

  defp start_owned_repo(repo, deps) do
    result =
      case Keyword.get(deps, :start_repo) do
        function when is_function(function, 2) ->
          invoke_two_arity(function, repo, pool_size: 1)

        nil ->
          repo.start_link(pool_size: 1)

        _other ->
          {:error, :repo_start_failed}
      end

    case result do
      {:ok, owned_pid} when is_pid(owned_pid) ->
        if Process.whereis(repo) == owned_pid do
          {:ok, owned_pid}
        else
          stop_owned_repo(owned_pid, deps)
          {:error, :repo_start_failed}
        end

      {:error, {:already_started, _pid}} ->
        {:error, :repo_already_started}

      _other ->
        {:error, :repo_start_failed}
    end
  rescue
    _error -> {:error, :repo_start_failed}
  catch
    _kind, _reason -> {:error, :repo_start_failed}
  end

  defp stop_owned_repo(owned_pid, deps) when is_pid(owned_pid) do
    if Process.alive?(owned_pid) do
      result =
        case Keyword.get(deps, :stop_repo) do
          function when is_function(function, 1) -> invoke_one_arity(function, owned_pid)
          nil -> GenServer.stop(owned_pid, :normal, 5_000)
          _other -> {:error, :repo_start_failed}
        end

      case result do
        :ok -> :ok
        _other -> throw(:owned_repo_stop_failed)
      end
    else
      :ok
    end
  end

  defp normalize_repo_start_result(:ok), do: :ok
  defp normalize_repo_start_result({:ok, _started}), do: :ok
  defp normalize_repo_start_result(_result), do: {:error, :repo_start_failed}

  defp invoke_one_arity(function, argument) do
    function.(argument)
  rescue
    _error -> {:error, :repo_start_failed}
  catch
    _kind, _reason -> {:error, :repo_start_failed}
  end

  defp invoke_two_arity(function, first, second) do
    function.(first, second)
  rescue
    _error -> {:error, :repo_start_failed}
  catch
    _kind, _reason -> {:error, :repo_start_failed}
  end

  defp default_oban_whereis(name) do
    if Process.whereis(Oban.Registry) == nil, do: nil, else: Oban.whereis(name)
  end

  defp invoke_zero_arity!(function) when is_function(function, 0), do: function.()
  defp invoke_zero_arity!(_function), do: raise(ArgumentError, "invalid guard dependency")

  defp running?(whereis, name) when is_function(whereis, 1) do
    case whereis.(name) do
      nil -> false
      pid when is_pid(pid) -> true
      {_registered_name, _node} -> true
      _other -> raise ArgumentError, "invalid process lookup result"
    end
  end

  defp running?(_whereis, _name), do: raise(ArgumentError, "invalid process lookup")

  defp normalized_clients(report) do
    nested = nested_map(report, :clients)

    if map_size(nested) > 0 do
      nested
    else
      %{
        total: map_value(report, :client_count),
        compliant: map_value(report, :compliant_client_count),
        noncompliant: map_value(report, :noncompliant_client_count),
        expected_present: map_value(report, :expected_seeded_client_present?),
        unexpected: map_value(report, :unexpected_client_count)
      }
    end
  end

  defp normalized_scopes(report) do
    nested = nested_map(report, :scopes)

    if map_size(nested) > 0 do
      nested
    else
      %{
        total: map_value(report, :scope_count),
        expected: map_value(report, :expected_scope_count),
        present_expected: map_value(report, :present_expected_scope_count),
        unexpected: map_value(report, :unexpected_scope_count),
        expected_contract: map_value(report, :expected_scopes_exact?),
        client_distinct: map_value(report, :expected_client_scope_count),
        client_join_rows: map_value(report, :expected_client_scope_join_row_count),
        client_association_contract: map_value(report, :expected_client_scopes_exact?)
      }
    end
  end

  defp normalized_tokens(report) do
    nested = nested_map(report, :tokens)

    if map_size(nested) > 0 do
      nested
    else
      type_counts = nested_map(report, :oauth_token_type_counts)

      %{
        total: map_value(report, :oauth_token_count),
        code: map_value(type_counts, :authorization_code),
        access: map_value(type_counts, :access_token),
        refresh_bearing: map_value(type_counts, :refresh_bearing)
      }
    end
  end

  defp normalized_checks(report) do
    nested = nested_map(report, :checks)

    if map_size(nested) > 0 do
      nested
    else
      %{
        pairs_valid: map_value(report, :all_pairs_valid?),
        algorithms_compatible: map_value(report, :all_algorithms_compatible?),
        minimum_strength: map_value(report, :all_keys_minimum_strength?),
        key_ids_consistent: map_value(report, :all_key_ids_consistent?),
        key_ids_unique: map_value(report, :key_ids_unique?)
      }
    end
  end

  defp sanitize_issues(issues, issue_codes) do
    Map.new(issue_codes, fn code -> {code, nonnegative(issues, code)} end)
  end

  defp strength_count(map, bits) do
    keys =
      case bits do
        1024 -> [1024, "1024", :rsa_1024]
        2048 -> [2048, "2048", :rsa_2048]
        3072 -> [3072, "3072", :rsa_3072]
        :other -> [:other, "other", :rsa_other]
      end

    case bits do
      :other ->
        nonnegative(map, keys) +
          nonnegative(map, :rsa_other_below_minimum) +
          nonnegative(map, :rsa_other_accepted) +
          nonnegative(map, :unknown)

      _integer ->
        nonnegative(map, keys)
    end
  end

  defp nested_map(map, key) do
    case map_value(map, key) do
      value when is_map(value) -> value
      _other -> %{}
    end
  end

  defp nonnegative(map, keys) when is_list(keys) do
    Enum.find_value(keys, 0, fn key ->
      case map_value(map, key) do
        value when is_integer(value) and value >= 0 -> value
        _other -> nil
      end
    end)
  end

  defp nonnegative(map, key), do: nonnegative(map, [key])

  defp boolean(map, keys) do
    Enum.reduce_while(keys, false, fn key, _default ->
      case map_value(map, key) do
        true -> {:halt, true}
        false -> {:halt, false}
        _other -> {:cont, false}
      end
    end)
  end

  defp map_value(map, key), do: Map.get(map, key, Map.get(map, to_string(key)))

  defp empty_report(issue_codes) do
    %{
      clients: %{
        total: 0,
        compliant: 0,
        noncompliant: 0,
        expected_present: false,
        unexpected: 0
      },
      scopes: %{
        total: 0,
        expected: 0,
        present_expected: 0,
        unexpected: 0,
        expected_contract: false,
        client_distinct: 0,
        client_join_rows: 0,
        client_association_contract: false
      },
      tokens: %{total: 0, code: 0, access: 0, refresh_bearing: 0},
      strengths: %{"1024" => 0, "2048" => 0, "3072" => 0, "other" => 0},
      checks: %{
        pairs_valid: false,
        algorithms_compatible: false,
        minimum_strength: false,
        key_ids_consistent: false,
        key_ids_unique: false
      },
      issues: Map.new(issue_codes, &{&1, 0})
    }
  end
end
