import Config

# config/runtime.exs is executed for all environments, including
# during releases. It is executed after compilation and before the
# system starts, so it is typically used to load production configuration
# and secrets from environment variables or elsewhere. Do not define
# any compile-time configuration in here, as it won't be applied.
# The block below contains prod specific runtime configuration.

# ## Using releases
#
# If you use `mix release`, you need to explicitly enable the server
# by passing the PHX_SERVER=true when you start it:
#
#     PHX_SERVER=true bin/grimoire start
#
# Alternatively, you can use `mix phx.gen.release` to generate a `bin/server`
# script that automatically sets the env var above.
if System.get_env("PHX_SERVER") do
  config :grimoire, GrimoireWeb.Endpoint, server: true
end

default_port = if(config_env() == :test, do: "4002", else: "4000")
port = String.to_integer(System.get_env("PORT", default_port))

parse_ip = fn
  nil ->
    if config_env() == :prod do
      {0, 0, 0, 0, 0, 0, 0, 0}
    else
      {127, 0, 0, 1}
    end

  value ->
    case :inet.parse_address(String.to_charlist(value)) do
      {:ok, tuple} ->
        tuple

      {:error, :einval} ->
        raise """
        invalid GRIMOIRE_HTTP_IP value: #{inspect(value)}
        Expected an IPv4 or IPv6 address such as 0.0.0.0 or 127.0.0.1
        """
    end
end

http_ip = parse_ip.(System.get_env("GRIMOIRE_HTTP_IP"))

default_scheme =
  System.get_env("GRIMOIRE_SCHEME") || if(config_env() == :prod, do: "https", else: "http")

default_host =
  System.get_env("GRIMOIRE_HOST") ||
    if(config_env() == :prod, do: "example.com", else: "localhost")

issuer =
  System.get_env("GRIMOIRE_ISSUER") ||
    "#{default_scheme}://#{default_host}#{if port in [80, 443], do: "", else: ":#{port}"}"

# OIDC_PROVIDERS_JSON is for true third-party providers only.
# Grimoire's own Boruta-backed provider stays internal to the app and is not
# configured here as a loopback "external" provider.
external_oidc_providers =
  case System.get_env("OIDC_PROVIDERS_JSON") do
    nil ->
      %{}

    json ->
      Jason.decode!(json)
  end

blank_to_nil = fn
  nil -> nil
  "" -> nil
  value -> value
end

parse_runtime_command = fn env_name ->
  case System.get_env(env_name) do
    nil ->
      nil

    value ->
      command = String.trim(value)

      cond do
        command == "" ->
          raise """
          environment variable #{env_name} must not be blank.
          Set it to an existing recognizer executable path or a command available on PATH.
          """

        String.contains?(command, "/") ->
          expanded_command = Path.expand(command)

          if File.regular?(expanded_command) do
            expanded_command
          else
            raise """
            invalid #{env_name} value: #{inspect(value)}
            Expected it to point at an existing recognizer executable.
            """
          end

        true ->
          case System.find_executable(command) do
            nil ->
              raise """
              invalid #{env_name} value: #{inspect(value)}
              Expected it to name a command available on PATH.
              """

            executable_path ->
              executable_path
          end
      end
  end
end

parse_runtime_manifest_path = fn env_name ->
  case System.get_env(env_name) do
    nil ->
      nil

    value ->
      case String.trim(value) do
        "" ->
          raise """
          environment variable #{env_name} must not be blank.
          Set it to an existing manifest path such as native/recognizer/assets/reference/manifest.json
          """

        manifest_path ->
          expanded_manifest_path = Path.expand(manifest_path)

          if File.regular?(expanded_manifest_path) do
            expanded_manifest_path
          else
            raise """
            invalid #{env_name} value: #{inspect(value)}
            Expected it to point at an existing manifest file.
            """
          end
      end
  end
end

parse_unit_interval_env = fn env_name ->
  case System.get_env(env_name) do
    nil ->
      nil

    value ->
      trimmed = String.trim(value)

      if trimmed == "" do
        raise """
        environment variable #{env_name} must not be blank.
        Expected a number between 0.0 and 1.0.
        """
      end

      case Float.parse(trimmed) do
        {parsed, ""} when parsed >= 0.0 and parsed <= 1.0 ->
          parsed

        _other ->
          raise """
          invalid #{env_name} value: #{inspect(value)}
          Expected a number between 0.0 and 1.0.
          """
      end
  end
end

parse_positive_integer_env = fn env_name ->
  case System.get_env(env_name) do
    nil ->
      nil

    value ->
      trimmed = String.trim(value)

      if trimmed == "" do
        raise """
        environment variable #{env_name} must not be blank.
        Expected a positive integer number of milliseconds.
        """
      end

      case Integer.parse(trimmed) do
        {parsed, ""} when parsed > 0 ->
          parsed

        _other ->
          raise """
          invalid #{env_name} value: #{inspect(value)}
          Expected a positive integer number of milliseconds.
          """
      end
  end
end

parse_runtime_dir = fn env_name, default_path ->
  value = System.get_env(env_name) || default_path

  case String.trim(value) do
    "" ->
      raise """
      environment variable #{env_name} must not be blank.
      Set it to an app-owned retention directory path.
      """

    root ->
      expanded_root = Path.expand(root)

      if expanded_root == "/" do
        raise """
        invalid #{env_name} value: #{inspect(value)}
        Expected it to point at an app-owned retention directory, not the filesystem root.
        """
      else
        expanded_root
      end
  end
end

recognition_runtime_overrides =
  []
  |> then(fn overrides ->
    case parse_runtime_command.("GRIMOIRE_RECOGNITION_COMMAND") do
      nil -> overrides
      command -> Keyword.put(overrides, :command, command)
    end
  end)
  |> then(fn overrides ->
    case parse_positive_integer_env.("GRIMOIRE_RECOGNITION_TIMEOUT_MS") do
      nil -> overrides
      timeout_ms -> Keyword.put(overrides, :timeout_ms, timeout_ms)
    end
  end)
  |> then(fn overrides ->
    case parse_runtime_manifest_path.("GRIMOIRE_RECOGNITION_REFERENCE_MANIFEST_PATH") do
      nil -> overrides
      manifest_path -> Keyword.put(overrides, :reference_manifest_path, manifest_path)
    end
  end)
  |> then(fn overrides ->
    case parse_unit_interval_env.("GRIMOIRE_RECOGNITION_CONFIDENCE_THRESHOLD") do
      nil -> overrides
      confidence_threshold -> Keyword.put(overrides, :confidence_threshold, confidence_threshold)
    end
  end)
  |> then(fn overrides ->
    case parse_unit_interval_env.("GRIMOIRE_RECOGNITION_RUNNER_UP_MARGIN") do
      nil -> overrides
      runner_up_margin -> Keyword.put(overrides, :runner_up_margin, runner_up_margin)
    end
  end)

if recognition_runtime_overrides != [] do
  config :grimoire, Grimoire.Recognition, recognition_runtime_overrides
end

recognition_retention_root =
  parse_runtime_dir.(
    "GRIMOIRE_RECOGNITION_RETENTION_DIR",
    Path.join([System.user_home!(), ".local", "share", "grimoire", "recognition-retention"])
  )

config :grimoire, Grimoire.Recognition.Retention, retention_root: recognition_retention_root

# The optional interop provider is a local external IdP used for development
# and CI smoke coverage. It is treated the same as any other third-party
# provider and may appear on the unified anonymous sign-in page.
interop_provider =
  case {
    System.get_env("OIDC_INTEROP_ISSUER"),
    System.get_env("OIDC_INTEROP_CLIENT_ID"),
    System.get_env("OIDC_INTEROP_CLIENT_SECRET")
  } do
    {issuer, client_id, client_secret}
    when is_binary(issuer) and issuer != "" and is_binary(client_id) and client_id != "" ->
      %{
        "interop" => %{
          "label" => System.get_env("OIDC_INTEROP_LABEL", "OIDC Interop"),
          "base_url" => issuer,
          "client_id" => client_id,
          "client_secret" => blank_to_nil.(client_secret),
          "scope" => System.get_env("OIDC_INTEROP_SCOPE", "openid profile email")
        }
      }

    _ ->
      %{}
  end

config :grimoire, GrimoireWeb.Endpoint, http: [ip: http_ip, port: port]

config :boruta, Boruta.Oauth, issuer: issuer

config :grimoire,
       :oidc_providers,
       external_oidc_providers |> Map.merge(interop_provider)

catalog_cache_dir =
  System.get_env("GRIMOIRE_CATALOG_CACHE_DIR") ||
    Path.join([System.user_home!(), ".cache", "grimoire", "catalog"])

config :grimoire, Grimoire.Catalog.Scryfall,
  api_base_url: System.get_env("SCRYFALL_API_BASE_URL", "https://api.scryfall.com"),
  user_agent:
    System.get_env(
      "SCRYFALL_USER_AGENT",
      "Grimoire/0.1 (+https://github.com/jedibatman/grimoire)"
    ),
  cache_dir: catalog_cache_dir

database_url = System.get_env("DATABASE_URL")
maybe_ipv6 = if System.get_env("ECTO_IPV6") in ~w(true 1), do: [:inet6], else: []
pool_size = String.to_integer(System.get_env("POOL_SIZE") || "10")

if database_url do
  config :grimoire, Grimoire.Repo,
    url: database_url,
    pool_size: pool_size,
    socket_options: maybe_ipv6
end

if config_env() == :prod and is_nil(database_url) do
  raise """
  environment variable DATABASE_URL is missing.
  For example: ecto://USER:PASS@HOST/DATABASE
  """
end

if config_env() == :prod do
  # The secret key base is used to sign/encrypt cookies and other secrets.
  # A default value is used in config/dev.exs and config/test.exs but you
  # want to use a different value for prod and you most likely don't want
  # to check this value into version control, so we use an environment
  # variable instead.
  secret_key_base =
    System.get_env("SECRET_KEY_BASE") ||
      raise """
      environment variable SECRET_KEY_BASE is missing.
      You can generate one by calling: mix phx.gen.secret
      """

  host = System.get_env("PHX_HOST") || "example.com"

  config :grimoire, :dns_cluster_query, System.get_env("DNS_CLUSTER_QUERY")

  config :grimoire, GrimoireWeb.Endpoint,
    url: [host: host, port: 443, scheme: "https"],
    http: [
      ip: http_ip,
      port: port
    ],
    secret_key_base: secret_key_base

  # ## SSL Support
  #
  # To get SSL working, you will need to add the `https` key
  # to your endpoint configuration:
  #
  #     config :grimoire, GrimoireWeb.Endpoint,
  #       https: [
  #         ...,
  #         port: 443,
  #         cipher_suite: :strong,
  #         keyfile: System.get_env("SOME_APP_SSL_KEY_PATH"),
  #         certfile: System.get_env("SOME_APP_SSL_CERT_PATH")
  #       ]
  #
  # The `cipher_suite` is set to `:strong` to support only the
  # latest and more secure SSL ciphers. This means old browsers
  # and clients may not be supported. You can set it to
  # `:compatible` for wider support.
  #
  # `:keyfile` and `:certfile` expect an absolute path to the key
  # and cert in disk or a relative path inside priv, for example
  # "priv/ssl/server.key". For all supported SSL configuration
  # options, see https://hexdocs.pm/plug/Plug.SSL.html#configure/1
  #
  # We also recommend setting `force_ssl` in your config/prod.exs,
  # ensuring no data is ever sent via http, always redirecting to https:
  #
  #     config :grimoire, GrimoireWeb.Endpoint,
  #       force_ssl: [hsts: true]
  #
  # Check `Plug.SSL` for all available options in `force_ssl`.

  # ## Configuring the mailer
  #
  # In production you need to configure the mailer to use a different adapter.
  # Here is an example configuration for Mailgun:
  #
  #     config :grimoire, Grimoire.Mailer,
  #       adapter: Swoosh.Adapters.Mailgun,
  #       api_key: System.get_env("MAILGUN_API_KEY"),
  #       domain: System.get_env("MAILGUN_DOMAIN")
  #
  # Most non-SMTP adapters require an API client. Swoosh supports Req, Hackney,
  # and Finch out-of-the-box. This configuration is typically done at
  # compile-time in your config/prod.exs:
  #
  #     config :swoosh, :api_client, Swoosh.ApiClient.Req
  #
  # See https://hexdocs.pm/swoosh/Swoosh.html#module-installation for details.
end
