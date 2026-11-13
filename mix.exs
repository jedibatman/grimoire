defmodule Grimoire.MixProject do
  use Mix.Project

  def project do
    [
      app: :grimoire,
      version: "0.1.0",
      elixir: "~> 1.15",
      config_path: "src/config/config.exs",
      elixirc_paths: elixirc_paths(Mix.env()),
      test_paths: ["src/test"],
      start_permanent: Mix.env() == :prod,
      aliases: aliases(),
      deps: deps(),
      docs: docs(),
      compilers: [:phoenix_live_view] ++ Mix.compilers(),
      listeners: [Phoenix.CodeReloader]
    ]
  end

  # Configuration for the OTP application.
  #
  # Type `mix help compile.app` for more information.
  def application do
    [
      mod: {Grimoire.Application, []},
      extra_applications: [:logger, :runtime_tools]
    ]
  end

  def cli do
    [
      preferred_envs: [check: :test, precommit: :test]
    ]
  end

  # Specifies which paths to compile per environment.
  defp elixirc_paths(:test), do: ["src/lib", "src/test/support"]
  defp elixirc_paths(_), do: ["src/lib"]

  # Specifies your project dependencies.
  #
  # Type `mix help deps` for examples and options.
  defp deps do
    [
      {:bcrypt_elixir, "~> 3.0"},
      {:assent, "~> 0.3.1"},
      {:boruta, "~> 2.3.5"},
      {:bypass, "~> 2.1", only: :test},
      {:credo, "~> 1.7", only: [:dev, :test], runtime: false},
      {:ex_doc, "~> 0.38", only: :dev, runtime: false},
      {:open_api_spex, "~> 3.22"},
      {:oban, "~> 2.20"},
      {:phoenix, "~> 1.8.5"},
      {:phoenix_ecto, "~> 4.5"},
      {:ecto_sql, "~> 3.13"},
      {:postgrex, ">= 0.0.0"},
      {:phoenix_html, "~> 4.1"},
      {:phoenix_live_reload, "~> 1.2", only: :dev},
      {:phoenix_live_view, "~> 1.1.0"},
      {:lazy_html, ">= 0.1.0", only: :test},
      {:phoenix_live_dashboard, "~> 0.8.3"},
      {:esbuild, "~> 0.10", runtime: Mix.env() == :dev},
      {:tailwind, "~> 0.3", runtime: Mix.env() == :dev},
      {:heroicons,
       github: "tailwindlabs/heroicons",
       tag: "v2.2.0",
       sparse: "optimized",
       app: false,
       compile: false,
       depth: 1},
      {:swoosh, "~> 1.16"},
      {:req, "~> 0.5"},
      {:telemetry_metrics, "~> 1.0"},
      {:telemetry_poller, "~> 1.0"},
      {:gettext, "~> 1.0"},
      {:jaxon, "~> 2.0"},
      {:jason, "~> 1.2"},
      {:dns_cluster, "~> 0.2.0"},
      {:bandit, "~> 1.5"}
    ]
  end

  # Aliases are shortcuts or tasks specific to the current project.
  # For example, to install project dependencies and perform other setup tasks, run:
  #
  #     $ mix setup
  #
  # See the documentation for `Mix` for more info on aliases.
  defp aliases do
    [
      "dev.init": ["deps.get", "assets.setup", "assets.build", "ecto.setup"],
      setup: ["deps.get", "ecto.setup", "catalog.bootstrap mtg", "assets.setup", "assets.build"],
      "ecto.setup": ["ecto.create", "ecto.migrate", "run src/priv/repo/seeds.exs"],
      "ecto.reset": ["ecto.drop", "ecto.setup"],
      test: ["ecto.create --quiet", "ecto.migrate --quiet", "test"],
      "assets.setup": ["tailwind.install --if-missing", "esbuild.install --if-missing"],
      "assets.build": ["compile", "tailwind grimoire", "esbuild grimoire"],
      "assets.deploy": [
        "tailwind grimoire --minify",
        "esbuild grimoire --minify",
        "phx.digest"
      ],
      check: [
        "format --check-formatted",
        "compile --warnings-as-errors",
        "credo --strict",
        "test"
      ],
      precommit: ["format", "check"]
    ]
  end

  defp docs do
    [
      main: "readme",
      extras: [
        "README.md",
        "AGENTS.md",
        "docs/architecture.md",
        "docs/development/phoenix-development.md",
        "docs/development/target-development.md",
        "docs/operations/phoenix-operations.md",
        "docs/operations/target-operations.md",
        "docs/decisions/decision-index.md",
        "docs/decisions/0001-scryfall-current-catalog-source.md",
        "docs/decisions/0002-rules-provenance-without-verbatim-text.md",
        "docs/decisions/0003-vue-frontend-for-target.md",
        "docs/decisions/0004-dotnet-feature-first-modular-monolith.md"
      ],
      source_ref: "main"
    ]
  end
end
