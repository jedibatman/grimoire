defmodule Grimoire.Oauth.SigningCredentialDurabilityTest do
  use ExUnit.Case, async: false

  @baseline_table "grimoire_signing_durability_baseline"
  @probe_marker "signing_restart_probe=stable"
  @preparation_marker "signing_retirement_preparation=ready"
  @retirement_marker "signing_retirement_probe=retired"
  @rotation_marker "signing_rotation_probe=rotated"

  test "explicit rotation immediately retires the weak public key" do
    database = disposable_database_name()
    database_config = test_database_config!()

    create_database!(database_config.admin_options, database)

    on_exit(fn ->
      drop_database!(database_config.admin_options, database)
    end)

    subprocess_env = subprocess_env(database_config, database)

    run_mix!(["ecto.migrate", "--quiet"], subprocess_env, "database migration")
    run_seed_setup!(subprocess_env, "initial setup")
    run_offline_probe!(subprocess_env, :prepare_weak_pair!, @preparation_marker)
    install_public_identity_baseline!(database_config.admin_options, database)
    run_offline_probe!(subprocess_env, :rotate_weak_pair!, @rotation_marker)
    run_retirement_probe!(subprocess_env)
  end

  test "seeded signing identity survives repeated setup and two clean full-app restarts" do
    database = disposable_database_name()
    database_config = test_database_config!()

    create_database!(database_config.admin_options, database)

    on_exit(fn ->
      drop_database!(database_config.admin_options, database)
    end)

    subprocess_env = subprocess_env(database_config, database)

    run_mix!(["ecto.migrate", "--quiet"], subprocess_env, "database migration")
    run_seed_setup!(subprocess_env, "initial setup")
    install_public_identity_baseline!(database_config.admin_options, database)

    first_result = run_restart_probe!(subprocess_env)

    run_seed_setup!(subprocess_env, "repeated setup")

    second_result = run_restart_probe!(subprocess_env)

    unless first_result == :stable and first_result == second_result do
      flunk("clean restarts did not report one stable signing identity")
    end
  end

  defp disposable_database_name do
    suffix = :crypto.strong_rand_bytes(8) |> Base.encode16(case: :lower)
    "grimoire_test_durability_#{suffix}"
  end

  defp test_database_config! do
    configured = Application.fetch_env!(:grimoire, Grimoire.Repo)
    parsed_url = Ecto.Repo.Supervisor.parse_url(Keyword.get(configured, :url) || "")
    effective = Keyword.merge(configured, parsed_url)
    source_database = Keyword.get(effective, :database)

    unless Mix.env() == :test and is_binary(source_database) and
             String.contains?(String.downcase(source_database), "test") do
      flunk("durability proof requires an explicitly configured test database")
    end

    %{
      configured_url: Keyword.get(configured, :url),
      effective: effective,
      admin_options: postgrex_options(effective, "postgres")
    }
  end

  defp postgrex_options(config, database) do
    config
    |> Keyword.take([
      :hostname,
      :username,
      :password,
      :port,
      :socket_options,
      :ssl,
      :ssl_opts,
      :parameters,
      :connect_timeout,
      :timeout
    ])
    |> Keyword.put(:database, database)
  end

  defp create_database!(admin_options, database) do
    require_safe_database_name!(database)

    with_postgrex!(admin_options, "database creation", fn connection ->
      case Postgrex.query(connection, ~s(CREATE DATABASE "#{database}"), []) do
        {:ok, _result} -> :ok
        {:error, _reason} -> flunk("disposable test database could not be created")
      end
    end)
  end

  defp drop_database!(admin_options, database) do
    require_safe_database_name!(database)

    with_postgrex!(admin_options, "database cleanup", fn connection ->
      case Postgrex.query(
             connection,
             "DROP DATABASE IF EXISTS \"#{database}\" WITH (FORCE)",
             []
           ) do
        {:ok, _result} -> :ok
        {:error, _reason} -> raise "disposable test database cleanup failed"
      end
    end)
  end

  defp install_public_identity_baseline!(admin_options, database) do
    database_options = Keyword.put(admin_options, :database, database)

    with_postgrex!(database_options, "identity baseline", fn connection ->
      create_baseline = """
      CREATE TABLE #{@baseline_table} AS
      SELECT id AS client_id, public_key
      FROM oauth_clients
      """

      with {:ok, _result} <- Postgrex.query(connection, create_baseline, []),
           {:ok, %{rows: [[1]]}} <-
             Postgrex.query(connection, "SELECT COUNT(*) FROM #{@baseline_table}", []) do
        :ok
      else
        _failure -> flunk("seeded public signing identity baseline was not singular")
      end
    end)
  end

  defp with_postgrex!(options, operation, callback) do
    case Postgrex.start_link(options) do
      {:ok, connection} ->
        try do
          callback.(connection)
        after
          if Process.alive?(connection), do: GenServer.stop(connection)
        end

      {:error, _reason} ->
        flunk("isolated durability #{operation} connection failed")
    end
  end

  defp require_safe_database_name!(database) do
    unless Grimoire.SigningCredentialRestartProbe.disposable_database_name?(database) do
      flunk("refusing an unsafe disposable database name")
    end
  end

  defp subprocess_env(database_config, database) do
    [
      {"MIX_ENV", "test"},
      {"DATABASE_URL", database_url(database_config, database)},
      {"POOL_SIZE", "1"},
      {"PHX_SERVER", nil}
    ]
  end

  defp database_url(%{configured_url: url}, database) when is_binary(url) do
    url
    |> URI.parse()
    |> Map.put(:path, "/#{database}")
    |> URI.to_string()
  end

  defp database_url(%{effective: config}, database) do
    username = config |> Keyword.fetch!(:username) |> URI.encode(&URI.char_unreserved?/1)
    password = config |> Keyword.get(:password, "") |> URI.encode(&URI.char_unreserved?/1)
    hostname = Keyword.fetch!(config, :hostname)
    port = Keyword.get(config, :port)
    port_segment = if port, do: ":#{port}", else: ""

    "ecto://#{username}:#{password}@#{hostname}#{port_segment}/#{database}"
  end

  defp run_restart_probe!(subprocess_env) do
    output =
      run_mix!(
        [
          "run",
          "--no-start",
          "-e",
          "Grimoire.SigningCredentialRestartProbe.start_full_application!(); " <>
            "Grimoire.SigningCredentialRestartProbe.run!()"
        ],
        subprocess_env,
        "full application restart"
      )

    if String.contains?(output, @probe_marker) do
      :stable
    else
      flunk("full application restart did not produce sanitized durability evidence")
    end
  end

  defp run_retirement_probe!(subprocess_env) do
    output =
      run_mix!(
        [
          "run",
          "--no-start",
          "-e",
          "Grimoire.SigningCredentialRestartProbe.start_full_application!(); " <>
            "Grimoire.SigningCredentialRestartProbe.verify_weak_pair_retired!()"
        ],
        subprocess_env,
        "retired-key verification"
      )

    require_probe_marker!(output, @retirement_marker, "retired-key verification")
  end

  defp run_offline_probe!(subprocess_env, function, marker) do
    function_name = Atom.to_string(function)

    output =
      run_mix!(
        [
          "run",
          "--no-start",
          "-e",
          "Grimoire.SigningCredentialRestartProbe.#{function_name}()"
        ],
        subprocess_env,
        "offline signing operation"
      )

    require_probe_marker!(output, marker, "offline signing operation")
  end

  defp require_probe_marker!(output, marker, operation) do
    if String.contains?(output, marker) do
      :ok
    else
      flunk("#{operation} did not produce sanitized durability evidence")
    end
  end

  defp run_seed_setup!(subprocess_env, operation) do
    run_mix!(
      [
        "run",
        "--no-start",
        "-e",
        "Grimoire.SigningCredentialRestartProbe.start_full_application!(); " <>
          "Code.eval_file(\"src/priv/repo/seeds.exs\")"
      ],
      subprocess_env,
      operation
    )
  end

  defp run_mix!(arguments, subprocess_env, operation) do
    result =
      try do
        System.cmd("mix", arguments,
          cd: File.cwd!(),
          env: subprocess_env,
          stderr_to_stdout: true
        )
      rescue
        _error -> :launch_failed
      end

    case result do
      {output, 0} ->
        output

      {_output, _status} ->
        flunk("isolated durability #{operation} failed")

      :launch_failed ->
        flunk("isolated durability #{operation} could not be launched")
    end
  end
end
