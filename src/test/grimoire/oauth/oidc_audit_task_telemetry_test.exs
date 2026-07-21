defmodule Grimoire.Oauth.OidcAuditTaskTelemetryTest do
  use ExUnit.Case, async: false

  alias Mix.Tasks.Grimoire.Oidc.AuditSigningCredentials

  @event [:grimoire, :audit_wrapper_test_repo, :query]

  defmodule IsolatedRepo do
    use Ecto.Repo,
      otp_app: :grimoire,
      adapter: Ecto.Adapters.Postgres
  end

  setup do
    options =
      Grimoire.Repo.config()
      |> Keyword.put(:name, IsolatedRepo)
      |> Keyword.put(:pool, DBConnection.ConnectionPool)
      |> Keyword.put(:pool_size, 1)
      |> Keyword.put(:telemetry_prefix, @event |> Enum.drop(-1))

    _repo_pid = start_supervised!({IsolatedRepo, options})

    {:ok, repo: IsolatedRepo}
  end

  test "successful wrapper audit emits no Repo query telemetry after a calibrated control", %{
    repo: repo
  } do
    calibrate_repo_query_telemetry!(repo)

    assert {:ok, %{status: :pass}} =
             AuditSigningCredentials.audit_with_repo(repo, fn _repo ->
               {:ok, %{status: :pass}}
             end)

    refute_receive :repo_query_event, 25
  end

  test "failing wrapper audit emits no Repo query telemetry after a calibrated control", %{
    repo: repo
  } do
    calibrate_repo_query_telemetry!(repo)

    assert {:error, :noncompliant_signing_credentials, %{status: :fail}} =
             AuditSigningCredentials.audit_with_repo(repo, fn _repo ->
               {:error, :noncompliant_signing_credentials, %{status: :fail}}
             end)

    refute_receive :repo_query_event, 25
  end

  def handle_repo_query(_event, _measurements, _metadata, test_process) do
    send(test_process, :repo_query_event)
  end

  defp calibrate_repo_query_telemetry!(repo) do
    handler_id = {__MODULE__, self(), make_ref()}

    :ok = :telemetry.attach(handler_id, @event, &__MODULE__.handle_repo_query/4, self())
    on_exit(fn -> :telemetry.detach(handler_id) end)

    _result = repo.query!("SELECT 1", [], log: false)
    assert_receive :repo_query_event
    drain_repo_query_events()
    :ok
  end

  defp drain_repo_query_events do
    receive do
      :repo_query_event -> drain_repo_query_events()
    after
      0 -> :ok
    end
  end
end
