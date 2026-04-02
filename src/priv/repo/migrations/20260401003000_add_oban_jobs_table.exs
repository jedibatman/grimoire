defmodule Grimoire.Repo.Migrations.AddObanJobsTable do
  use Ecto.Migration

  def up do
    Oban.Migrations.up(version: 12)

    alter table(:catalog_imports) do
      add :oban_job_id, references(:oban_jobs, column: :id, type: :bigint, on_delete: :nilify_all)
    end

    create index(:catalog_imports, [:oban_job_id])
  end

  def down do
    drop index(:catalog_imports, [:oban_job_id])

    alter table(:catalog_imports) do
      remove :oban_job_id
    end

    Oban.Migrations.down(version: 12)
  end
end
