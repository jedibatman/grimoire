# This file is responsible for configuring your application
# and its dependencies with the aid of the Config module.
#
# This configuration file is loaded before any dependency and
# is restricted to this project.

# General application configuration
import Config

project_root = Path.expand("../..", __DIR__)
source_root = Path.expand("..", __DIR__)

config :grimoire, :scopes,
  user: [
    default: true,
    module: Grimoire.Accounts.Scope,
    assign_key: :current_scope,
    access_path: [:user, :id],
    schema_key: :user_id,
    schema_type: :binary_id,
    schema_table: :users,
    test_data_fixture: Grimoire.AccountsFixtures,
    test_setup_helper: :register_and_log_in_user
  ]

config :grimoire,
  ecto_repos: [Grimoire.Repo],
  generators: [timestamp_type: :utc_datetime, binary_id: true]

config :grimoire,
  initial_oauth_scopes:
    ~w(openid profile email cards:read cards:write catalog:read catalog:admin),
  oidc_self_client_id: "11111111-1111-1111-1111-111111111111"

config :grimoire, Grimoire.Catalog.Scryfall,
  api_base_url: "https://api.scryfall.com",
  user_agent: "Grimoire/0.1 (+https://github.com/jedibatman/grimoire)"

config :grimoire, Grimoire.Collection.Valuation,
  condition_multipliers: %{
    mint: "1.10",
    near_mint: "1.00",
    light_played: "0.85",
    moderately_played: "0.70",
    heavily_played: "0.50",
    damaged: "0.30"
  }

pricing_refresh_cron = "@daily"
pricing_refresh_stale_after_seconds = 24 * 60 * 60
catalog_snapshot_refresh_cron = "@weekly"
catalog_snapshot_refresh_stale_after_seconds = 7 * 24 * 60 * 60
catalog_signal_cron = "@daily"

config :grimoire, :pricing_refresh,
  cron: pricing_refresh_cron,
  stale_after_seconds: pricing_refresh_stale_after_seconds

config :grimoire, :catalog_snapshot_refresh,
  cron: catalog_snapshot_refresh_cron,
  stale_after_seconds: catalog_snapshot_refresh_stale_after_seconds

config :grimoire, :catalog_signal, cron: catalog_signal_cron

config :grimoire, Grimoire.Recognition,
  adapter: Grimoire.Recognition.Runtime.SystemAdapter,
  command: Path.expand("../../native/recognizer/target/debug/recognizer", __DIR__),
  timeout_ms: 5_000,
  reference_manifest_path:
    Path.expand("../../native/recognizer/assets/reference/manifest.json", __DIR__),
  confidence_threshold: 0.92,
  runner_up_margin: 0.05

config :grimoire, Grimoire.Recognition.Retention,
  retention_window_seconds: 24 * 60 * 60,
  list_limit: 25

config :boruta, Boruta.Oauth,
  repo: Grimoire.Repo,
  issuer: "http://localhost:4000",
  contexts: [resource_owners: Grimoire.Oauth.ResourceOwners]

config :grimoire, Oban,
  repo: Grimoire.Repo,
  queues: [catalog_refresh: 1, catalog_signal: 1, pricing_refresh: 2, recognition_retention: 1],
  plugins: [
    {Oban.Plugins.Pruner, max_age: 7 * 24 * 60 * 60},
    {Oban.Plugins.Cron,
     crontab: [
       {catalog_snapshot_refresh_cron, Grimoire.Operations.Workers.CatalogRefreshWorker,
        args: %{source_kind: "snapshot"}},
       {catalog_signal_cron, Grimoire.Operations.Workers.CatalogSignalWorker},
       {pricing_refresh_cron, Grimoire.Operations.Workers.PricingRefreshWorker}
     ]}
  ]

# Configure the endpoint
config :grimoire, GrimoireWeb.Endpoint,
  url: [host: "localhost"],
  adapter: Bandit.PhoenixAdapter,
  render_errors: [
    formats: [html: GrimoireWeb.ErrorHTML, json: GrimoireWeb.ErrorJSON],
    layout: false
  ],
  pubsub_server: Grimoire.PubSub,
  live_view: [signing_salt: "UGWrLsig"]

# Configure the mailer
#
# By default it uses the "Local" adapter which stores the emails
# locally. You can see the emails in your browser, at "/dev/mailbox".
#
# For production it's recommended to configure a different adapter
# at the `config/runtime.exs`.
config :grimoire, Grimoire.Mailer, adapter: Swoosh.Adapters.Local

# Configure esbuild (the version is required)
config :esbuild,
  version: "0.25.4",
  grimoire: [
    args:
      ~w(js/app.js --bundle --target=es2022 --outdir=../priv/static/assets/js --external:/fonts/* --external:/images/* --alias:@=.),
    cd: Path.join(source_root, "assets"),
    env: %{"NODE_PATH" => [Path.join(project_root, "deps"), Mix.Project.build_path()]}
  ]

# Configure tailwind (the version is required)
config :tailwind,
  version: "4.1.12",
  grimoire: [
    args: ~w(
      --input=assets/css/app.css
      --output=priv/static/assets/css/app.css
    ),
    cd: source_root
  ]

# Configure Elixir's Logger
config :logger, :default_formatter,
  format: "$time $metadata[$level] $message\n",
  metadata: [:request_id, :job_id, :attempt, :artifact_id, :source_kind]

# Use Jason for JSON parsing in Phoenix
config :phoenix, :json_library, Jason

config :grimoire, Grimoire.Recognition.ML,
  workspace_root: Path.expand("../../tmp/recognition-ml", __DIR__),
  annotation_tool: :cvat,
  layout_family_map_path: Path.expand("../priv/recognition_ml/layout_family_map.v1.json", __DIR__)

# Import environment specific config. This must remain at the bottom
# of this file so it overrides the configuration defined above.
import_config "#{config_env()}.exs"
