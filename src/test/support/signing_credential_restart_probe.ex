defmodule Grimoire.SigningCredentialRestartProbe do
  @moduledoc """
  Secret-free subprocess probe for signing-credential restart durability.

  The probe runs only in the test environment against a disposable database.
  It verifies a fresh full-application lifecycle, an initially empty Boruta
  cache, the strong seeded pair, and equality with the disposable database's
  public identity baseline. It emits only one fixed success marker.
  """

  alias Boruta.Ecto.Clients
  alias Grimoire.Oauth.SigningCredentialRotation
  alias Grimoire.Oauth.SigningCredentials
  alias Grimoire.OidcTokenVerifier
  alias Grimoire.Repo

  @database_name_regex ~r/\Agrimoire_test_durability_[0-9a-f]{16}\z/
  @expected_scopes ~w(openid profile email cards:read cards:write catalog:read catalog:admin)
  @preparation_marker "signing_retirement_preparation=ready"
  @retirement_marker "signing_retirement_probe=retired"
  @rotation_marker "signing_rotation_probe=rotated"
  @success_marker "signing_restart_probe=stable"

  @doc "Returns whether a database name belongs to this disposable test harness."
  @spec disposable_database_name?(term()) :: boolean()
  def disposable_database_name?(database),
    do: is_binary(database) and Regex.match?(@database_name_regex, database)

  @doc "Starts one full test application with a normal single-connection pool."
  @spec start_full_application!() :: :ok
  def start_full_application! do
    database = require_disposable_test_database!()

    if application_started?(:grimoire) do
      fail!("full test application was already running")
    end

    configure_single_connection_repo!()

    case Application.ensure_all_started(:grimoire) do
      {:ok, _started} -> :ok
      {:error, _reason} -> fail!("full test application could not be started")
    end

    require_active_repo_database!(database)
  end

  @doc "Runs the fixed durability checks and emits sanitized success evidence."
  @spec run!() :: :ok
  def run! do
    require_disposable_test_database!()
    require_full_application!()
    require_empty_cache!()

    client = load_seeded_client!()
    require_strong_generated_pair!(client)
    require_public_identity_baseline!(client)
    require_populated_cache!()

    IO.puts(@success_marker)
    :ok
  end

  @doc "Prepares one weak pair in the disposable store and emits a fixed marker."
  @spec prepare_weak_pair!() :: :ok
  def prepare_weak_pair! do
    start_repo_only!()
    client_id = Application.fetch_env!(:grimoire, :oidc_self_client_id)
    dumped_id = dump_client_id!(client_id)
    pair = weak_pair()

    case Repo.query(
           """
           UPDATE oauth_clients
           SET public_key = $1, private_key = $2, id_token_kid = NULL
           WHERE id = $3::uuid
           """,
           [pair.public_key, pair.private_key, dumped_id],
           log: false
         ) do
      {:ok, %{num_rows: 1}} -> :ok
      _failure -> fail!("weak disposable signing state could not be prepared")
    end

    IO.puts(@preparation_marker)
    :ok
  end

  @doc "Runs the real offline rotation against the disposable store."
  @spec rotate_weak_pair!() :: :ok
  def rotate_weak_pair! do
    start_repo_only!()
    client_id = Application.fetch_env!(:grimoire, :oidc_self_client_id)

    case SigningCredentialRotation.rotate(Repo,
           client_id: client_id,
           expected_scopes: @expected_scopes
         ) do
      {:ok, _sanitized_report} -> :ok
      _failure -> fail!("disposable signing rotation failed")
    end

    IO.puts(@rotation_marker)
    :ok
  end

  @doc "Proves the weak public identity is absent after a fresh full start."
  @spec verify_weak_pair_retired!() :: :ok
  def verify_weak_pair_retired! do
    require_disposable_test_database!()
    require_full_application!()
    require_empty_cache!()

    client = load_seeded_client!()
    require_strong_generated_pair!(client)
    require_retired_public_identity!(client)
    require_populated_cache!()

    IO.puts(@retirement_marker)
    :ok
  end

  defp require_disposable_test_database! do
    database_url = System.get_env("DATABASE_URL")

    url_database =
      case database_url do
        url when is_binary(url) ->
          url |> Ecto.Repo.Supervisor.parse_url() |> Keyword.get(:database)

        _missing ->
          nil
      end

    configured_database =
      :grimoire
      |> Application.fetch_env!(Repo)
      |> effective_database()

    unless Mix.env() == :test and disposable_database_name?(url_database) and
             configured_database == url_database do
      fail!("restart probe requires a disposable test database")
    end

    url_database
  end

  defp application_started?(application) do
    Application.started_applications()
    |> List.keymember?(application, 0)
  end

  defp configure_single_connection_repo! do
    repo_config =
      :grimoire
      |> Application.fetch_env!(Repo)
      |> Keyword.delete(:pool)
      |> Keyword.put(:pool_size, 1)

    Application.put_env(:grimoire, Repo, repo_config)
  end

  defp effective_database(config) do
    parsed_url = Ecto.Repo.Supervisor.parse_url(Keyword.get(config, :url) || "")
    config |> Keyword.merge(parsed_url) |> Keyword.get(:database)
  end

  defp require_active_repo_database!(expected_database) do
    active_database = Repo.config() |> effective_database()

    unless disposable_database_name?(active_database) and active_database == expected_database do
      fail!("active repository target did not match the disposable test database")
    end

    :ok
  end

  defp start_repo_only! do
    database = require_disposable_test_database!()

    if application_started?(:grimoire) or application_started?(:boruta) do
      fail!("offline signing probe found an active provider runtime")
    end

    configure_single_connection_repo!()

    Enum.each([:crypto, :jose, :ecto_sql, :postgrex], fn application ->
      case Application.ensure_all_started(application) do
        {:ok, _started} -> :ok
        {:error, _reason} -> fail!("offline signing dependency could not be started")
      end
    end)

    case Repo.start_link() do
      {:ok, _pid} -> :ok
      {:error, _reason} -> fail!("offline signing repository could not be started")
    end

    require_active_repo_database!(database)
  end

  defp require_full_application! do
    processes = [
      Process.whereis(Grimoire.Supervisor),
      Process.whereis(Grimoire.Repo),
      Process.whereis(Boruta.Cache)
    ]

    unless Enum.all?(processes, &is_pid/1) do
      fail!("full application lifecycle was not running")
    end
  end

  defp require_empty_cache! do
    unless Boruta.Cache.count_all() == 0 do
      fail!("provider cache was not empty at clean application start")
    end
  end

  defp load_seeded_client! do
    client_id = Application.fetch_env!(:grimoire, :oidc_self_client_id)

    case Boruta.ClientsAdapter.get_client(client_id) do
      %Boruta.Oauth.Client{} = client -> client
      _other -> fail!("seeded provider client could not be loaded")
    end
  end

  defp require_strong_generated_pair!(client) do
    pair = %{public_key: client.public_key, private_key: client.private_key}

    case SigningCredentials.validate_pair(pair,
           algorithm: client.id_token_signature_alg,
           id_token_kid: client.id_token_kid,
           generated: true
         ) do
      {:ok, %{modulus_bits: 3072, public_exponent: 65_537}} -> :ok
      _failure -> fail!("seeded signing credential was not repository-strength")
    end
  end

  defp require_public_identity_baseline!(client) do
    with dumped_id <- dump_client_id!(client.id),
         {:ok, %{rows: [[true]], num_rows: 1}} <-
           Repo.query(
             """
             SELECT c.public_key = b.public_key
             FROM oauth_clients AS c
             INNER JOIN grimoire_signing_durability_baseline AS b
               ON b.client_id = c.id
             WHERE c.id = $1::uuid
             """,
             [dumped_id],
             log: false
           ) do
      :ok
    else
      _failure -> fail!("seeded public signing identity changed across restart")
    end
  end

  defp require_retired_public_identity!(client) do
    dumped_id = dump_client_id!(client.id)

    with {:ok, %{rows: [[retired_public_key]], num_rows: 1}} <-
           Repo.query(
             "SELECT public_key FROM grimoire_signing_durability_baseline WHERE client_id = $1::uuid",
             [dumped_id],
             log: false
           ),
         true <- client.public_key != retired_public_key,
         keys when is_list(keys) <- Clients.list_clients_jwk(),
         :ok <- OidcTokenVerifier.validate_public_jwks(keys),
         true <- length(keys) == 1,
         {:ok, retired_public} <- public_parameters(retired_public_key),
         {:ok, current_public} <- public_parameters(client.public_key),
         false <- Enum.any?(keys, &same_public_parameters?(&1, retired_public)),
         true <- Enum.any?(keys, &same_public_parameters?(&1, current_public)) do
      :ok
    else
      _failure -> fail!("retired public signing identity remained available")
    end
  end

  defp public_parameters(public_key) do
    {_fields, jwk} = public_key |> JOSE.JWK.from_pem() |> JOSE.JWK.to_map()

    case jwk do
      %{"kty" => "RSA", "n" => modulus, "e" => exponent}
      when is_binary(modulus) and is_binary(exponent) ->
        {:ok, {modulus, exponent}}

      _other ->
        {:error, :invalid_public_key}
    end
  rescue
    _error -> {:error, :invalid_public_key}
  end

  defp same_public_parameters?(key, {modulus, exponent}) when is_map(key),
    do: Map.get(key, "n") == modulus and Map.get(key, "e") == exponent

  defp same_public_parameters?(_key, _parameters), do: false

  defp dump_client_id!(client_id) do
    case Ecto.UUID.dump(client_id) do
      {:ok, dumped_id} -> dumped_id
      :error -> fail!("configured documentation client id was invalid")
    end
  end

  defp weak_pair do
    private_jwk = JOSE.JWK.generate_key({:rsa, 1024, 65_537})
    public_jwk = JOSE.JWK.to_public(private_jwk)
    {_public_type, public_key} = JOSE.JWK.to_pem(public_jwk)
    {_private_type, private_key} = JOSE.JWK.to_pem(private_jwk)

    %{public_key: public_key, private_key: private_key}
  end

  defp require_populated_cache! do
    unless Boruta.Cache.count_all() > 0 do
      fail!("provider client load did not populate the fresh cache")
    end
  end

  defp fail!(message), do: raise(message)
end
