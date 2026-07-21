defmodule Mix.Tasks.Grimoire.Oidc.RotateSigningCredentials do
  @moduledoc """
  Rotates the configured local OIDC signing key while Grimoire is stopped.

  This command is intentionally gated by explicit execution-time
  acknowledgements. It opens one temporary repository connection and exits
  without starting Grimoire, Boruta, Phoenix, Oban, or the Boruta cache.
  """

  use Mix.Task

  alias Grimoire.Oauth.{SigningCredentialRotation, SigningCredentialTaskSupport}
  alias Grimoire.Repo

  @shortdoc "Rotates the stopped local OIDC signing credential"
  @requirements ["app.config"]

  @switches [
    ack_stopped_writers: :boolean,
    ack_fresh_isolated_restore: :boolean,
    ack_approved_inventory: :boolean,
    ack_old_id_token_invalidation: :boolean,
    ack_forward_only_recovery: :boolean,
    format: :string
  ]

  @required_acknowledgements [
    :ack_stopped_writers,
    :ack_fresh_isolated_restore,
    :ack_approved_inventory,
    :ack_old_id_token_invalidation,
    :ack_forward_only_recovery
  ]

  @impl Mix.Task
  def run(args), do: run(args, [])

  @doc false
  def run(args, deps) when is_list(args) and is_list(deps) do
    case execute(args, deps) do
      {:ok, format, report} ->
        emit(format, :ok, nil, report)

      {:error, format, code, report} ->
        fixed_code = SigningCredentialRotation.fixed_error(code)
        emit(format, :error, fixed_code, report)
        Mix.raise("OIDC signing credential rotation failed [#{fixed_code}]")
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
    _error -> {:error, best_effort_format(args), :rotation_failed, nil}
  catch
    _kind, _reason -> {:error, best_effort_format(args), :rotation_failed, nil}
  end

  defp parse_args(args) do
    case OptionParser.parse(args, strict: @switches) do
      {opts, [], []} ->
        with {:ok, format} <- parse_format(Keyword.get(opts, :format, "human")),
             true <-
               Enum.all?(@required_acknowledgements, &(Keyword.get(opts, &1) == true)) do
          {:ok, format}
        else
          false -> {:error, :acknowledgements_required}
          {:error, code} -> {:error, code}
        end

      _other ->
        {:error, :invalid_arguments}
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
    client_id = Application.fetch_env!(:grimoire, :oidc_self_client_id)
    expected_scopes = Application.fetch_env!(:grimoire, :initial_oauth_scopes)

    rotation_options =
      [
        client_id: client_id,
        expected_scopes: expected_scopes,
        runtime_check:
          Keyword.get(deps, :runtime_check, &SigningCredentialTaskSupport.runtime_absent/0)
      ] ++ Keyword.get(deps, :rotation_options, [])

    callback =
      Keyword.get(deps, :repo_callback, fn callback_repo ->
        SigningCredentialRotation.rotate(callback_repo, rotation_options)
      end)

    result = SigningCredentialTaskSupport.with_owned_repo(repo, callback, deps)

    case command_runtime_check(repo, deps) do
      :ok ->
        case result do
          {:ok, {:ok, report}} ->
            {:ok, format, SigningCredentialRotation.sanitize_audit_report(report)}

          {:ok, {:error, code}} ->
            {:error, format, code, nil}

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

  defp task_repo(deps) do
    case Keyword.get(deps, :repo, Repo) do
      repo when is_atom(repo) -> repo
      _other -> Repo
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

  defp normalize_ok(:ok, _fallback), do: :ok
  defp normalize_ok({:error, code}, _fallback) when is_atom(code), do: {:error, code}
  defp normalize_ok(_result, fallback), do: {:error, fallback}

  defp emit(:human, status, code, report) do
    status_text = if status == :ok, do: "PASS", else: "FAIL"
    code_text = if code, do: " code=#{code}", else: ""

    report_text =
      case report do
        %{clients: clients, scopes: scopes, tokens: tokens, strengths: strengths} ->
          " clients=#{clients.total}" <>
            " compliant=#{clients.compliant}" <>
            " scopes=#{scopes.total}" <>
            " tokens=#{tokens.total}" <>
            " rsa3072=#{strengths["3072"]}"

        _other ->
          ""
      end

    Mix.shell().info("OIDC signing credential rotation #{status_text}#{code_text}#{report_text}")
  end

  defp emit(:json, status, code, report) do
    payload = %{
      status: if(status == :ok, do: "rotated", else: "refused"),
      code: if(code, do: to_string(code), else: nil),
      report: report
    }

    Mix.shell().info(Jason.encode!(payload))
  end
end
