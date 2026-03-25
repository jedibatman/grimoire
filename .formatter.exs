[
  import_deps: [:ecto, :ecto_sql, :phoenix],
  subdirectories: ["src/priv/*/migrations"],
  plugins: [Phoenix.LiveView.HTMLFormatter],
  inputs: [
    "*.{heex,ex,exs}",
    "src/config/**/*.{heex,ex,exs}",
    "src/lib/**/*.{heex,ex,exs}",
    "src/test/**/*.{heex,ex,exs}",
    "src/priv/*/seeds.exs"
  ]
]
