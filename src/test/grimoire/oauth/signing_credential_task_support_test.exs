defmodule Grimoire.Oauth.SigningCredentialTaskSupportTest do
  use ExUnit.Case, async: false

  alias Grimoire.Oauth.SigningCredentialTaskSupport

  @moduletag timeout: 30_000

  defmodule ExistingRepo do
  end

  defmodule TaskOwnedRepo do
    def start_link(_opts), do: Agent.start_link(fn -> :owned end, name: __MODULE__)
    def get_dynamic_repo, do: Process.get({__MODULE__, :dynamic_repo}, __MODULE__)
    def put_dynamic_repo(repo), do: Process.put({__MODULE__, :dynamic_repo}, repo) || __MODULE__
  end

  defmodule RoutingRepo do
    use Ecto.Repo,
      otp_app: :grimoire,
      adapter: Ecto.Adapters.Postgres
  end

  test "runtime guard rejects every independently active application component" do
    assert {:error, :application_running} =
             SigningCredentialTaskSupport.runtime_absent(
               runtime_deps(started_applications: fn -> [{:grimoire, nil, nil}] end)
             )

    assert {:error, :provider_running} =
             SigningCredentialTaskSupport.runtime_absent(
               runtime_deps(started_applications: fn -> [{:boruta, nil, nil}] end)
             )

    for {component, code} <- [
          {Grimoire.Supervisor, :application_supervisor_active},
          {GrimoireWeb.Endpoint, :endpoint_active},
          {Grimoire.PubSub, :pubsub_active},
          {Boruta.Supervisor, :provider_supervisor_active},
          {Boruta.Cache, :cache_active}
        ] do
      whereis = fn name -> if name == component, do: self(), else: nil end

      assert {:error, ^code} =
               SigningCredentialTaskSupport.runtime_absent(runtime_deps(whereis: whereis))
    end
  end

  test "runtime guard checks the Oban name sourced from application configuration" do
    test_process = self()

    oban_whereis = fn name ->
      send(test_process, {:oban_name_checked, name})
      test_process
    end

    assert {:error, :oban_active} =
             SigningCredentialTaskSupport.runtime_absent(runtime_deps(oban_whereis: oban_whereis))

    assert_receive {:oban_name_checked, configured_name}
    assert configured_name == SigningCredentialTaskSupport.configured_oban_name()
  end

  test "command boundary refuses a pre-existing repository without stopping or restarting it" do
    {:ok, repo_pid} = Agent.start_link(fn -> :existing end)
    test_process = self()

    whereis = fn
      ExistingRepo -> repo_pid
      _component -> nil
    end

    deps = runtime_deps(whereis: whereis)

    assert {:error, :repo_already_started} =
             SigningCredentialTaskSupport.command_runtime_absent(ExistingRepo, deps)

    assert Process.alive?(repo_pid)
    assert Agent.get(repo_pid, & &1) == :existing
    refute_received {:temporary_repo_callback, ^test_process}
  end

  test "pinned routing never reaches or stops a foreign repository replacement" do
    test_process = self()
    repo_options = routing_repo_options()

    callback = fn RoutingRepo ->
      owned_pid = RoutingRepo.get_dynamic_repo()
      assert is_pid(owned_pid)
      GenServer.stop(owned_pid)

      {:ok, foreign_pid} = RoutingRepo.start_link(repo_options)
      send(test_process, {:foreign_replacement, foreign_pid})

      mutation_result =
        try do
          case RoutingRepo.query(
                 "SET application_name = 'signing_owned_route_probe'",
                 [],
                 log: false
               ) do
            {:ok, _result} -> :unexpected_success
            {:error, _error} -> :owned_route_failed
          end
        rescue
          _error -> :owned_route_failed
        catch
          _kind, _reason -> :owned_route_failed
        end

      send(test_process, {:owned_route_mutation, mutation_result})
      :callback_complete
    end

    assert {:ok, :callback_complete} =
             SigningCredentialTaskSupport.with_owned_repo(RoutingRepo, callback,
               ensure_repo_apps: fn RoutingRepo -> :ok end,
               start_repo: fn RoutingRepo, start_options ->
                 RoutingRepo.start_link(Keyword.merge(repo_options, start_options))
               end
             )

    assert_receive {:foreign_replacement, foreign_pid}
    on_exit(fn -> if Process.alive?(foreign_pid), do: GenServer.stop(foreign_pid) end)

    assert_receive {:owned_route_mutation, :owned_route_failed}
    assert RoutingRepo.get_dynamic_repo() == RoutingRepo
    assert Process.whereis(RoutingRepo) == foreign_pid
    assert Process.alive?(foreign_pid)

    assert {:ok, %{rows: [[application_name]]}} =
             RoutingRepo.query("SHOW application_name", [], log: false)

    refute application_name == "signing_owned_route_probe"
    GenServer.stop(foreign_pid)
  end

  test "sanitizer retains required checks while discarding unsafe fields" do
    unsafe =
      compliant_report()
      |> Map.put(:private_key, "BEGIN" <> " PRIVATE KEY")
      |> Map.put(:connection_string, "post" <> "gres://credential-marker")
      |> Map.put(:client_identifier, "client-marker")

    report = SigningCredentialTaskSupport.sanitize_audit_report(unsafe)

    assert report.clients.expected_present
    assert report.scopes.client_join_rows == 7
    assert report.scopes.client_association_contract
    assert report.checks.pairs_valid
    assert report.checks.algorithms_compatible
    assert report.checks.minimum_strength
    assert report.checks.key_ids_consistent
    assert report.checks.key_ids_unique

    serialized = Jason.encode!(report)
    refute serialized =~ "PRIVATE KEY"
    refute serialized =~ "postgres://"
    refute serialized =~ "client-marker"
  end

  test "audit task stages in a real no-start subprocess without loading rotation" do
    expression = """
    if :code.is_loaded(Grimoire.Oauth.SigningCredentialRotation) != false,
      do: System.halt(20)

    Code.ensure_loaded!(Mix.Tasks.Grimoire.Oidc.AuditSigningCredentials)

    if :code.is_loaded(Grimoire.Oauth.SigningCredentialRotation) != false,
      do: System.halt(21)

    case Mix.Tasks.Grimoire.Oidc.AuditSigningCredentials.execute(["--format", "json"]) do
      {:ok, :json, _report} -> :ok
      _failure -> System.halt(22)
    end


    if Process.whereis(Grimoire.Repo) != nil,
      do: System.halt(23)

    if :code.is_loaded(Grimoire.Oauth.SigningCredentialRotation) != false,
      do: System.halt(24)

    IO.puts("signing_audit_no_start=pass")
    """

    case System.cmd(
           "mix",
           ["run", "--no-start", "--no-compile", "--no-deps-check", "-e", expression],
           cd: File.cwd!(),
           env: [{"MIX_ENV", "test"}],
           stderr_to_stdout: true
         ) do
      {output, 0} -> assert output =~ "signing_audit_no_start=pass"
      {_output, _status} -> flunk("real no-start signing audit probe failed")
    end
  end

  test "fixed error reduction accepts only the caller's explicit code set" do
    assert :repo_already_started =
             SigningCredentialTaskSupport.fixed_error(
               :repo_already_started,
               [:repo_already_started],
               :audit_failed
             )

    assert :audit_failed =
             SigningCredentialTaskSupport.fixed_error(
               :unexpected_internal_value,
               [:repo_already_started],
               :audit_failed
             )
  end

  defp runtime_deps(overrides) do
    Keyword.merge(
      [
        started_applications: fn -> [] end,
        whereis: fn _name -> nil end,
        oban_whereis: fn _name -> nil end
      ],
      overrides
    )
  end

  defp routing_repo_options do
    :grimoire
    |> Application.fetch_env!(Grimoire.Repo)
    |> Keyword.put(:pool, DBConnection.ConnectionPool)
    |> Keyword.put(:pool_size, 1)
  end

  defp compliant_report do
    %{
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
      oauth_token_count: 0,
      oauth_token_type_counts: %{
        access_token: 0,
        authorization_code: 0,
        refresh_bearing: 0,
        other: 0
      },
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
