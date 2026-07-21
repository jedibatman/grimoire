defmodule Grimoire.Oauth.OidcAuditTaskTest do
  use ExUnit.Case, async: false

  alias Mix.Tasks.Grimoire.Oidc.AuditSigningCredentials

  defmodule FakeRepo do
    def start_link(_opts), do: Agent.start_link(fn -> :owned end, name: __MODULE__)
    def get_dynamic_repo, do: Process.get({__MODULE__, :dynamic_repo}, __MODULE__)
    def put_dynamic_repo(repo), do: Process.put({__MODULE__, :dynamic_repo}, repo) || __MODULE__

    def transaction(fun, _opts), do: {:ok, fun.()}

    def query(sql, [], _opts) do
      send(self(), {:audit_sql, sql})
      {:ok, %{rows: [], num_rows: 0}}
    end

    def rollback(reason), do: throw({:rollback, reason})
  end

  setup do
    previous_shell = Mix.shell()
    Mix.shell(Mix.Shell.Process)
    on_exit(fn -> Mix.shell(previous_shell) end)
    :ok
  end

  test "uses a read-only repeatable-read transaction around the shared seam" do
    audit = fn _repo ->
      send(self(), :audit_called)
      {:ok, compliant_report()}
    end

    assert {:ok, report} = AuditSigningCredentials.audit_with_repo(FakeRepo, audit)
    assert report.status == :pass
    assert_receive {:audit_sql, "SET TRANSACTION ISOLATION LEVEL REPEATABLE READ, READ ONLY"}
    assert_receive :audit_called
  end

  test "guards runtime absence before, during, and after the temporary repository" do
    Process.put(:runtime_guard_count, 0)

    runtime_check = fn ->
      count = Process.get(:runtime_guard_count, 0) + 1
      Process.put(:runtime_guard_count, count)
      send(self(), {:runtime_guard, count})
      :ok
    end

    repository_absent_check = fn ->
      count = Process.get(:repository_guard_count, 0) + 1
      Process.put(:repository_guard_count, count)
      send(self(), {:repository_guard, count})
      :ok
    end

    deps = [
      runtime_check: runtime_check,
      repository_absent_check: repository_absent_check,
      ensure_jose: fn ->
        send(self(), :jose_started)
        :ok
      end,
      audit: fn _repo ->
        send(self(), :query_seam_called)
        {:ok, compliant_report()}
      end,
      repo: FakeRepo,
      ensure_repo_apps: fn FakeRepo -> :ok end,
      start_repo: fn FakeRepo, options ->
        send(self(), :temporary_repo_started)
        FakeRepo.start_link(options)
      end,
      stop_repo: fn owned_pid ->
        Agent.stop(owned_pid)
        send(self(), :temporary_repo_stopped)
        :ok
      end
    ]

    assert {:ok, :json, report} =
             AuditSigningCredentials.execute(["--format", "json"], deps)

    assert report.tokens.refresh_bearing == 1
    assert_receive {:runtime_guard, 1}
    assert_receive {:repository_guard, 1}
    assert_receive :jose_started
    assert_receive {:runtime_guard, 2}
    assert_receive {:repository_guard, 2}
    assert_receive :temporary_repo_started
    assert_receive {:runtime_guard, 3}
    assert_receive {:audit_sql, "SET TRANSACTION ISOLATION LEVEL REPEATABLE READ, READ ONLY"}
    assert_receive :query_seam_called
    assert_receive {:runtime_guard, 4}
    assert_receive :temporary_repo_stopped
    assert_receive {:runtime_guard, 5}
    assert_receive {:repository_guard, 3}
  end

  test "refuses repository access while the Grimoire runtime is active" do
    marker = make_ref()

    deps = [
      ensure_jose: fn -> :ok end,
      repo_callback: fn _repo ->
        send(self(), {:unexpected_repo_access, marker})
        {:error, :unexpected}
      end
    ]

    assert {:error, :human, :application_running, nil} =
             AuditSigningCredentials.execute([], deps)

    refute_received {:unexpected_repo_access, ^marker}
  end

  test "refuses a pre-existing Repo before callback without stopping or restarting it" do
    repo_pid = Process.whereis(Grimoire.Repo)
    marker = make_ref()
    assert is_pid(repo_pid)

    deps = [
      runtime_check: fn -> :ok end,
      ensure_jose: fn -> :ok end,
      repo_callback: fn _repo ->
        send(self(), {:unexpected_repo_access, marker})
        {:error, :unexpected}
      end
    ]

    assert {:error, :human, :repo_already_started, nil} =
             AuditSigningCredentials.execute([], deps)

    refute_received {:unexpected_repo_access, ^marker}
    assert Process.whereis(Grimoire.Repo) == repo_pid
  end

  test "requires config only and emits whitelisted machine-readable aggregates" do
    assert AuditSigningCredentials.__info__(:attributes)[:requirements] == ["app.config"]

    unsafe_report =
      compliant_report()
      |> Map.put(:private_key, "BEGIN" <> " PRIVATE KEY")
      |> Map.put(:client_secret, "client-secret-marker")
      |> Map.put(:connection, "post" <> "gres://credential-marker")
      |> Map.put(:dump_path, "/" <> "Users/example/private.dump")
      |> Map.put(:subject, "subject-marker")
      |> Map.put(:key_fingerprint, "fingerprint-marker")

    deps = [
      repo: FakeRepo,
      runtime_check: fn -> :ok end,
      repository_absent_check: fn -> :ok end,
      ensure_jose: fn -> :ok end,
      ensure_repo_apps: fn FakeRepo -> :ok end,
      repo_callback: fn _repo -> {:ok, unsafe_report} end
    ]

    AuditSigningCredentials.run(["--format", "json"], deps)

    assert_receive {:mix_shell, :info, [output]}
    decoded = Jason.decode!(output)
    assert decoded["status"] == "pass"
    assert decoded["report"]["tokens"]["refresh_bearing"] == 1
    assert decoded["report"]["clients"]["expected_present"]
    assert decoded["report"]["checks"]["pairs_valid"]
    assert decoded["report"]["checks"]["algorithms_compatible"]
    assert decoded["report"]["checks"]["minimum_strength"]
    assert decoded["report"]["checks"]["key_ids_consistent"]
    assert decoded["report"]["checks"]["key_ids_unique"]

    for marker <- [
          "PRIVATE KEY",
          "client-secret-marker",
          "postgres://",
          "private.dump",
          "subject-marker",
          "fingerprint-marker"
        ] do
      refute output =~ marker
    end
  end

  test "human output retains the secret-free inventory and conformance checks" do
    deps = [
      repo: FakeRepo,
      runtime_check: fn -> :ok end,
      repository_absent_check: fn -> :ok end,
      ensure_jose: fn -> :ok end,
      ensure_repo_apps: fn FakeRepo -> :ok end,
      repo_callback: fn _repo -> {:ok, compliant_report()} end
    ]

    AuditSigningCredentials.run([], deps)

    assert_receive {:mix_shell, :info, [output]}

    assert output ==
             "OIDC signing credential audit PASS" <>
               " clients=1 compliant=1 noncompliant=0" <>
               " expected_client=true unexpected_clients=0" <>
               " scopes=7 expected_scopes=7 present_expected_scopes=7" <>
               " unexpected_scopes=0 global_scopes_exact=true" <>
               " scope_join_rows=7 scope_association_exact=true" <>
               " tokens=1 token_authorization_codes=0 token_access_tokens=1" <>
               " token_refresh_bearing=1" <>
               " rsa1024=0 rsa2048=0 rsa3072=1 other=0" <>
               " pairs_valid=true algorithms_compatible=true minimum_strength=true" <>
               " key_ids_consistent=true key_ids_unique=true issues=0"
  end

  defp compliant_report do
    %{
      status: :pass,
      client_count: 1,
      compliant_client_count: 1,
      noncompliant_client_count: 0,
      expected_seeded_client_present?: true,
      unexpected_client_count: 0,
      scope_count: 7,
      expected_scope_count: 7,
      present_expected_scope_count: 7,
      unexpected_scope_count: 0,
      expected_scopes_exact?: true,
      expected_client_scope_count: 7,
      expected_client_scope_join_row_count: 7,
      expected_client_scopes_exact?: true,
      oauth_token_count: 1,
      oauth_token_type_counts: %{
        access_token: 1,
        authorization_code: 0,
        refresh_bearing: 1,
        other: 0
      },
      tokens: %{total: 1, access: 1, code: 0, refresh_bearing: 1},
      strength_buckets: %{
        rsa_1024: 0,
        rsa_2048: 0,
        rsa_3072: 1,
        rsa_other_below_minimum: 0,
        rsa_other_accepted: 0,
        unknown: 0
      },
      all_pairs_valid?: true,
      all_algorithms_compatible?: true,
      all_keys_minimum_strength?: true,
      all_key_ids_consistent?: true,
      key_ids_unique?: true,
      issue_counts: %{}
    }
  end
end
