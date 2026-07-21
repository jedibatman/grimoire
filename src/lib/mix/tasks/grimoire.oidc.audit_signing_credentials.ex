defmodule Mix.Tasks.Grimoire.Oidc.AuditSigningCredentials do
  @moduledoc """
  Audits persisted OIDC signing credentials without starting Grimoire.

  The task opens one temporary repository connection and executes the shared
  query-only audit in a repeatable-read, read-only transaction.
  """

  use Mix.Task

  alias Grimoire.Oauth.{SigningCredentialAudit, SigningCredentialTaskSupport}
  alias Grimoire.Repo

  @shortdoc "Audits OIDC signing credentials without starting Grimoire"
  @requirements ["app.config"]
  @switches [format: :string]
  @timeout 30_000
  @error_codes [
    :application_running,
    :application_supervisor_active,
    :endpoint_active,
    :pubsub_active,
    :oban_active,
    :provider_running,
    :provider_supervisor_active,
    :cache_active,
    :repo_already_started,
    :runtime_guard_failed,
    :invalid_arguments,
    :jose_start_failed,
    :repo_start_failed,
    :audit_failed,
    :audit_query_failed,
    :audit_read_only_failed,
    :noncompliant_signing_credentials,
    :transaction_required
  ]

  @impl Mix.Task
  def run(args), do: run(args, [])

  @doc false
  def run(args, deps) when is_list(args) and is_list(deps) do
    case execute(args, deps) do
      {:ok, format, report} ->
        emit(format, :ok, nil, report)

      {:error, format, code, report} ->
        fixed_code = SigningCredentialTaskSupport.fixed_error(code, @error_codes, :audit_failed)
        emit(format, :error, fixed_code, report)
        Mix.raise("OIDC signing credential audit failed [#{fixed_code}]")
    end
  end

  @doc false
  def execute(args, deps \\ []) when is_list(args) and is_list(deps) do
    repo = task_repo(deps)

    with {:ok, format} <- parse_args(args),
         :ok <- command_runtime_check(repo, deps),
         :ok <- ensure_jose(deps),
         :ok <- command_runtime_check(repo, deps) do
      run_with_repo(format, repo, deps)
    else
      {:error, code} -> {:error, best_effort_format(args), code, nil}
    end
  rescue
    _error -> {:error, best_effort_format(args), :audit_failed, nil}
  catch
    _kind, _reason -> {:error, best_effort_format(args), :audit_failed, nil}
  end

  @doc false
  def audit_with_repo(repo, audit_fun \\ &SigningCredentialAudit.audit_in_transaction/1) do
    case repo.transaction(
           fn -> run_read_only_audit(repo, audit_fun) end,
           log: false,
           telemetry_event: false,
           timeout: @timeout
         ) do
      {:ok, result} -> normalize_audit_result(result)
      {:error, :audit_read_only_failed} -> {:error, :audit_read_only_failed, nil}
      {:error, _reason} -> {:error, :audit_failed, nil}
      _other -> {:error, :audit_failed, nil}
    end
  rescue
    _error -> {:error, :audit_failed, nil}
  catch
    _kind, _reason -> {:error, :audit_failed, nil}
  end

  defp run_read_only_audit(repo, audit_fun) do
    case repo.query(
           "SET TRANSACTION ISOLATION LEVEL REPEATABLE READ, READ ONLY",
           [],
           log: false,
           telemetry_event: false,
           timeout: @timeout
         ) do
      {:ok, _result} -> invoke_audit(audit_fun, repo)
      _other -> repo.rollback(:audit_read_only_failed)
    end
  end

  defp parse_args(args) do
    case OptionParser.parse(args, strict: @switches) do
      {opts, [], []} -> parse_format(Keyword.get(opts, :format, "human"))
      _other -> {:error, :invalid_arguments}
    end
  end

  defp parse_format("human"), do: {:ok, :human}
  defp parse_format("json"), do: {:ok, :json}
  defp parse_format(_format), do: {:error, :invalid_arguments}

  defp best_effort_format(args) do
    if Enum.chunk_every(args, 2, 1, :discard) |> Enum.any?(&(&1 == ["--format", "json"])) do
      :json
    else
      :human
    end
  end

  defp runtime_check(deps) do
    deps
    |> Keyword.get(:runtime_check, &SigningCredentialTaskSupport.runtime_absent/0)
    |> invoke_zero_arity(:runtime_guard_failed)
    |> normalize_ok(:runtime_guard_failed)
  end

  defp repository_absent_check(repo, deps) do
    deps
    |> Keyword.get(:repository_absent_check, fn ->
      SigningCredentialTaskSupport.repository_absent(repo)
    end)
    |> invoke_zero_arity(:repo_already_started)
    |> case do
      :ok -> :ok
      _other -> {:error, :repo_already_started}
    end
  end

  defp command_runtime_check(repo, deps) do
    case Keyword.fetch(deps, :command_runtime_check) do
      {:ok, check} ->
        check
        |> invoke_zero_arity(:runtime_guard_failed)
        |> normalize_ok(:runtime_guard_failed)

      :error ->
        default_command_runtime_check(repo, deps)
    end
  end

  defp default_command_runtime_check(repo, deps) do
    if Keyword.has_key?(deps, :runtime_check) or
         Keyword.has_key?(deps, :repository_absent_check) do
      deps
      |> runtime_check()
      |> repository_check_after_runtime(repo, deps)
    else
      SigningCredentialTaskSupport.command_runtime_absent(repo)
    end
  end

  defp repository_check_after_runtime(:ok, repo, deps),
    do: repository_absent_check(repo, deps)

  defp repository_check_after_runtime(error, _repo, _deps), do: error

  defp ensure_jose(deps) do
    starter =
      Keyword.get(deps, :ensure_jose, fn ->
        case Application.ensure_all_started(:jose, :temporary) do
          {:ok, _applications} -> :ok
          _other -> {:error, :jose_start_failed}
        end
      end)

    starter
    |> invoke_zero_arity(:jose_start_failed)
    |> normalize_ok(:jose_start_failed)
  end

  defp run_with_repo(format, repo, deps) do
    audit_fun =
      Keyword.get(deps, :audit, &SigningCredentialAudit.audit_in_transaction/1)

    callback =
      Keyword.get(deps, :repo_callback, fn callback_repo ->
        run_guarded_audit(callback_repo, audit_fun, deps)
      end)

    result = SigningCredentialTaskSupport.with_owned_repo(repo, callback, deps)

    case command_runtime_check(repo, deps) do
      :ok ->
        case result do
          {:ok, {:ok, report}} ->
            {:ok, format, SigningCredentialTaskSupport.sanitize_audit_report(report)}

          {:ok, {:error, code, report}} ->
            {:error, format, code, sanitize_optional_report(report)}

          {:error, :repo_already_started} ->
            {:error, format, :repo_already_started, nil}

          {:error, _reason} ->
            {:error, format, :repo_start_failed, nil}

          _other ->
            {:error, format, :repo_start_failed, nil}
        end

      {:error, code} ->
        {:error, format, code, nil}
    end
  end

  defp run_guarded_audit(repo, audit_fun, deps) do
    case runtime_check(deps) do
      :ok -> run_audit_with_postcheck(repo, audit_fun, deps)
      {:error, code} -> {:error, code, nil}
    end
  end

  defp run_audit_with_postcheck(repo, audit_fun, deps) do
    result = audit_with_repo(repo, audit_fun)

    case runtime_check(deps) do
      :ok -> result
      {:error, code} -> {:error, code, nil}
    end
  end

  defp task_repo(deps) do
    case Keyword.get(deps, :repo, Repo) do
      repo when is_atom(repo) -> repo
      _other -> Repo
    end
  end

  defp invoke_audit(audit_fun, repo) when is_function(audit_fun, 1) do
    audit_fun.(repo)
  rescue
    _error -> {:error, :audit_failed, nil}
  catch
    _kind, _reason -> {:error, :audit_failed, nil}
  end

  defp invoke_audit(_audit_fun, _repo), do: {:error, :audit_failed, nil}

  defp normalize_audit_result({:ok, report}) when is_map(report), do: {:ok, report}

  defp normalize_audit_result({:error, code, report}) when is_atom(code) and is_map(report),
    do: {:error, code, report}

  defp normalize_audit_result(_result), do: {:error, :audit_failed, nil}

  defp sanitize_optional_report(report) when is_map(report),
    do: SigningCredentialTaskSupport.sanitize_audit_report(report)

  defp sanitize_optional_report(_report), do: nil

  defp invoke_zero_arity(function, fallback) when is_function(function, 0) do
    function.()
  rescue
    _error -> {:error, fallback}
  catch
    _kind, _reason -> {:error, fallback}
  end

  defp invoke_zero_arity(_function, fallback), do: {:error, fallback}

  defp normalize_ok(:ok, _fallback), do: :ok
  defp normalize_ok({:error, code}, _fallback) when is_atom(code), do: {:error, code}
  defp normalize_ok(_result, fallback), do: {:error, fallback}

  defp emit(:human, status, code, report) do
    safe_report = report || SigningCredentialTaskSupport.sanitize_audit_report(%{})
    status_text = if status == :ok, do: "PASS", else: "FAIL"
    code_text = if code, do: " code=#{code}", else: ""

    Mix.shell().info(
      "OIDC signing credential audit #{status_text}#{code_text}" <>
        " clients=#{safe_report.clients.total}" <>
        " compliant=#{safe_report.clients.compliant}" <>
        " noncompliant=#{safe_report.clients.noncompliant}" <>
        " expected_client=#{safe_report.clients.expected_present}" <>
        " unexpected_clients=#{safe_report.clients.unexpected}" <>
        " scopes=#{safe_report.scopes.total}" <>
        " expected_scopes=#{safe_report.scopes.expected}" <>
        " present_expected_scopes=#{safe_report.scopes.present_expected}" <>
        " unexpected_scopes=#{safe_report.scopes.unexpected}" <>
        " global_scopes_exact=#{safe_report.scopes.expected_contract}" <>
        " scope_join_rows=#{safe_report.scopes.client_join_rows}" <>
        " scope_association_exact=#{safe_report.scopes.client_association_contract}" <>
        " tokens=#{safe_report.tokens.total}" <>
        " token_authorization_codes=#{safe_report.tokens.code}" <>
        " token_access_tokens=#{safe_report.tokens.access}" <>
        " token_refresh_bearing=#{safe_report.tokens.refresh_bearing}" <>
        " rsa1024=#{safe_report.strengths["1024"]}" <>
        " rsa2048=#{safe_report.strengths["2048"]}" <>
        " rsa3072=#{safe_report.strengths["3072"]}" <>
        " other=#{safe_report.strengths["other"]}" <>
        " pairs_valid=#{safe_report.checks.pairs_valid}" <>
        " algorithms_compatible=#{safe_report.checks.algorithms_compatible}" <>
        " minimum_strength=#{safe_report.checks.minimum_strength}" <>
        " key_ids_consistent=#{safe_report.checks.key_ids_consistent}" <>
        " key_ids_unique=#{safe_report.checks.key_ids_unique}" <>
        " issues=#{issue_total(safe_report.issues)}"
    )
  end

  defp emit(:json, status, code, report) do
    payload = %{
      status: if(status == :ok, do: "pass", else: "fail"),
      code: if(code, do: to_string(code), else: nil),
      report: report || SigningCredentialTaskSupport.sanitize_audit_report(%{})
    }

    Mix.shell().info(Jason.encode!(payload))
  end

  defp issue_total(issues), do: issues |> Map.values() |> Enum.sum()
end
