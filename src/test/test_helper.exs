{:ok, _} = Application.ensure_all_started(:grimoire)

truncatable_tables =
  Grimoire.Repo.query!(
    "select tablename from pg_tables where schemaname = current_schema() and tablename != 'schema_migrations'"
  ).rows
  |> List.flatten()

if truncatable_tables != [] do
  quoted_tables = Enum.map_join(truncatable_tables, ", ", &"\"#{&1}\"")
  Grimoire.Repo.query!("TRUNCATE TABLE #{quoted_tables} RESTART IDENTITY CASCADE")
end

ExUnit.start()
Ecto.Adapters.SQL.Sandbox.mode(Grimoire.Repo, :manual)
