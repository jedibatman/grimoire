defmodule Grimoire.OidcSigningTasksTest do
  use ExUnit.Case, async: false

  alias Mix.Tasks.Grimoire.Oidc.AuditSigningCredentials
  alias Mix.Tasks.Grimoire.Oidc.RotateSigningCredentials

  @acknowledgements [
    "--ack-stopped-writers",
    "--ack-fresh-isolated-restore",
    "--ack-approved-inventory",
    "--ack-old-id-token-invalidation",
    "--ack-forward-only-recovery"
  ]

  defmodule FakeAuditRepo do
    def transaction(fun, _opts), do: {:ok, fun.()}

    def query(sql, [], _opts) do
      send(self(), {:audit_sql, sql})
      {:ok, %{rows: [], num_rows: 0}}
    end

    def rollback(reason), do: throw({:rollback, reason})
  end

  defmodule OwnedRepo do
    def start_link(_opts), do: Agent.start_link(fn -> :owned end, name: __MODULE__)
    def get_dynamic_repo, do: Process.get({__MODULE__, :dynamic_repo}, __MODULE__)
    def put_dynamic_repo(repo), do: Process.put({__MODULE__, :dynamic_repo}, repo) || __MODULE__
  end

  defmodule RaceRepo do
    def start_link(_opts), do: Agent.start_link(fn -> :foreign end, name: __MODULE__)
    def get_dynamic_repo, do: Process.get({__MODULE__, :dynamic_repo}, __MODULE__)
    def put_dynamic_repo(repo), do: Process.put({__MODULE__, :dynamic_repo}, repo) || __MODULE__
  end

  setup do
    previous_shell = Mix.shell()
    Mix.shell(Mix.Shell.Process)
    on_exit(fn -> Mix.shell(previous_shell) end)
    :ok
  end

  test "audit wrapper makes read-only repeatable-read its first statement" do
    audit = fn _repo ->
      send(self(), :audit_called)
      {:ok, compliant_report()}
    end

    assert {:ok, report} =
             AuditSigningCredentials.audit_with_repo(FakeAuditRepo, audit)

    assert report.status == :pass

    assert_receive {:audit_sql, "SET TRANSACTION ISOLATION LEVEL REPEATABLE READ, READ ONLY"}

    assert_receive :audit_called
  end

  test "audit runner emits only whitelisted JSON aggregates" do
    unsafe_report =
      compliant_report()
      |> Map.put(:private_key, "BEGIN" <> " PRIVATE KEY")
      |> Map.put(:connection, "post" <> "gres://secret")
      |> Map.put(:dump_path, "/" <> "Users/example/private.dump")
      |> Map.put(:subject, "subject-secret")

    deps = runner_deps(fn _repo -> {:ok, unsafe_report} end)

    AuditSigningCredentials.run(["--format", "json"], deps)

    assert_receive {:mix_shell, :info, [output]}
    decoded = Jason.decode!(output)

    assert decoded["status"] == "pass"
    assert decoded["report"]["clients"]["total"] == 1
    refute output =~ "PRIVATE KEY"
    refute output =~ "postgres://"
    refute output =~ "private.dump"
    refute output =~ "subject-secret"
  end

  test "rotation refuses each missing execution-time acknowledgement before repository access" do
    Enum.each(@acknowledgements, fn omitted ->
      args = List.delete(@acknowledgements, omitted)
      marker = make_ref()

      deps =
        runner_deps(fn _repo ->
          send(self(), {:unexpected_repo_access, marker})
          {:error, :unexpected}
        end)

      assert {:error, :human, :acknowledgements_required, nil} =
               RotateSigningCredentials.execute(args, deps)

      refute_received {:unexpected_repo_access, ^marker}
    end)
  end

  test "rotation runner refuses an active cache before repository access" do
    marker = make_ref()

    deps = [
      repository_absent_check: fn -> :ok end,
      runtime_check: fn -> {:error, :cache_active} end,
      ensure_jose: fn -> :ok end,
      repo_callback: fn _repo ->
        send(self(), {:unexpected_repo_access, marker})
        {:error, :unexpected}
      end
    ]

    assert {:error, :human, :cache_active, nil} =
             RotateSigningCredentials.execute(@acknowledgements, deps)

    refute_received {:unexpected_repo_access, ^marker}
  end

  test "audit and rotation refuse an already-started repository before acquisition" do
    repo_pid = Process.whereis(Grimoire.Repo)
    assert is_pid(repo_pid)

    Enum.each(
      [
        {AuditSigningCredentials, []},
        {RotateSigningCredentials, @acknowledgements}
      ],
      fn {task, args} ->
        marker = make_ref()

        deps = [
          runtime_check: fn -> :ok end,
          ensure_jose: fn -> :ok end,
          repo_callback: fn _repo ->
            send(self(), {:unexpected_repo_access, marker})
            {:error, :unexpected}
          end
        ]

        assert {:error, :human, :repo_already_started, nil} = task.execute(args, deps)
        refute_received {:unexpected_repo_access, ^marker}
        assert Process.whereis(Grimoire.Repo) == repo_pid
      end
    )
  end

  test "both runners repeat the repository guard immediately before acquisition" do
    Enum.each(
      [
        {AuditSigningCredentials, []},
        {RotateSigningCredentials, @acknowledgements}
      ],
      fn {task, args} ->
        counter = make_ref()
        marker = make_ref()
        Process.put(counter, 0)

        deps = [
          repository_absent_check: fn ->
            count = Process.get(counter, 0) + 1
            Process.put(counter, count)

            if count == 1, do: :ok, else: {:error, :repo_already_started}
          end,
          runtime_check: fn -> :ok end,
          ensure_jose: fn -> :ok end,
          repo_callback: fn _repo ->
            send(self(), {:unexpected_repo_access, marker})
            {:error, :unexpected}
          end
        ]

        assert {:error, :human, :repo_already_started, nil} = task.execute(args, deps)
        assert Process.get(counter) == 2
        refute_received {:unexpected_repo_access, ^marker}
        Process.delete(counter)
      end
    )
  end

  test "both runners atomically refuse a repository that appears after the last guard" do
    Enum.each(
      [
        {AuditSigningCredentials, []},
        {RotateSigningCredentials, @acknowledgements}
      ],
      fn {task, args} ->
        guard_counter = make_ref()
        callback_marker = make_ref()
        stop_marker = make_ref()
        test_process = self()
        Process.put(guard_counter, 0)

        deps = [
          repo: RaceRepo,
          command_runtime_check: fn ->
            Process.put(guard_counter, Process.get(guard_counter, 0) + 1)
            :ok
          end,
          ensure_jose: fn -> :ok end,
          ensure_repo_apps: fn RaceRepo -> :ok end,
          start_repo: fn RaceRepo, options ->
            assert Process.get(guard_counter) == 2
            assert options == [pool_size: 1]
            {:ok, foreign_pid} = RaceRepo.start_link(options)
            send(test_process, {:foreign_repo_started, foreign_pid})
            RaceRepo.start_link(options)
          end,
          stop_repo: fn pid ->
            send(test_process, {:unexpected_repo_stop, stop_marker, pid})
            :ok
          end,
          repo_callback: fn _repo ->
            send(test_process, {:unexpected_mutation_callback, callback_marker})
            {:ok, compliant_report()}
          end
        ]

        assert {:error, :human, :repo_already_started, nil} = task.execute(args, deps)
        assert Process.get(guard_counter) == 3
        assert_receive {:foreign_repo_started, foreign_pid}
        assert Process.alive?(foreign_pid)
        assert Agent.get(foreign_pid, & &1) == :foreign
        refute_received {:unexpected_mutation_callback, ^callback_marker}
        refute_received {:unexpected_repo_stop, ^stop_marker, _pid}
        Agent.stop(foreign_pid)
        Process.delete(guard_counter)
      end
    )
  end

  test "rotation runner emits a fixed secret-free JSON success result" do
    unsafe_report =
      compliant_report()
      |> Map.put(:client_secret, "client-secret-marker")
      |> Map.put(:token, "jwt-token-marker")
      |> Map.put(:key_fingerprint, "fingerprint-marker")

    deps = runner_deps(fn _repo -> {:ok, unsafe_report} end)

    RotateSigningCredentials.run(@acknowledgements ++ ["--format", "json"], deps)

    assert_receive {:mix_shell, :info, [output]}
    decoded = Jason.decode!(output)

    assert decoded["status"] == "rotated"
    assert decoded["report"]["strengths"]["3072"] == 1
    refute output =~ "client-secret-marker"
    refute output =~ "jwt-token-marker"
    refute output =~ "fingerprint-marker"
  end

  test "audit and rotation runners never request application startup" do
    assert AuditSigningCredentials.__info__(:attributes)[:requirements] == ["app.config"]
    assert RotateSigningCredentials.__info__(:attributes)[:requirements] == ["app.config"]
  end

  defp runner_deps(repo_callback) do
    [
      repo: OwnedRepo,
      repository_absent_check: fn -> :ok end,
      runtime_check: fn -> :ok end,
      ensure_jose: fn -> :ok end,
      ensure_repo_apps: fn OwnedRepo -> :ok end,
      repo_callback: repo_callback
    ]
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
      expected_scopes_exact?: true,
      expected_client_scopes_exact?: true,
      oauth_token_count: 0,
      oauth_token_type_counts: %{access_token: 0, authorization_code: 0, other: 0},
      strength_buckets: %{
        rsa_1024: 0,
        rsa_2048: 0,
        rsa_3072: 1,
        rsa_other_below_minimum: 0,
        rsa_other_accepted: 0,
        unknown: 0
      },
      issue_counts: %{
        duplicate_key_id: 0,
        key_pair_mismatch: 0,
        private_key_malformed: 0,
        private_key_missing_private_material: 0,
        private_key_not_rsa: 0,
        public_key_contains_private_material: 0,
        public_key_malformed: 0,
        public_key_not_canonical: 0,
        public_key_not_rsa: 0,
        rsa_key_too_weak: 0,
        signing_algorithm_incompatible: 0,
        signing_credential_invalid: 0,
        signing_key_id_mismatch: 0,
        signing_key_id_unresolvable: 0,
        signing_self_test_failed: 0
      }
    }
  end
end
