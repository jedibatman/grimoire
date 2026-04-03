defmodule Grimoire.Repo.Migrations.CreateCatalogRefreshSignalEvaluations do
  use Ecto.Migration

  def up do
    create table(:catalog_refresh_signal_evaluations, primary_key: false) do
      add :id, :binary_id, primary_key: true
      add :decision, :string, null: false
      add :signal_keys, {:array, :string}, default: [], null: false
      add :reason_summary, :text, null: false
      add :error_summary, :text
      add :observed_bulk_updated_at, :utc_datetime
      add :observed_bulk_size, :bigint
      add :observed_sets_updated_at, :utc_datetime
      add :observed_set_codes, {:array, :string}, default: [], null: false

      add :snapshot_job_id,
          references(:oban_jobs, column: :id, type: :bigint, on_delete: :nilify_all)

      add :evaluated_at, :utc_datetime, null: false

      timestamps(type: :utc_datetime)
    end

    create index(:catalog_refresh_signal_evaluations, [:decision])
    create index(:catalog_refresh_signal_evaluations, [:evaluated_at])
    create index(:catalog_refresh_signal_evaluations, [:snapshot_job_id])
  end

  def down do
    drop index(:catalog_refresh_signal_evaluations, [:snapshot_job_id])
    drop index(:catalog_refresh_signal_evaluations, [:evaluated_at])
    drop index(:catalog_refresh_signal_evaluations, [:decision])
    drop table(:catalog_refresh_signal_evaluations)
  end
end
