defmodule Grimoire.Repo.Migrations.CreateCatalogPricingRefreshes do
  use Ecto.Migration

  def up do
    create table(:catalog_pricing_refreshes, primary_key: false) do
      add :id, :binary_id, primary_key: true
      add :game, :string, null: false
      add :provider, :string, null: false
      add :dataset_type, :string, null: false
      add :download_uri, :string
      add :source_updated_at, :utc_datetime
      add :size, :bigint
      add :status, :string, null: false
      add :matched_print_count, :integer
      add :updated_print_count, :integer
      add :missing_print_count, :integer
      add :error_summary, :text

      add :oban_job_id,
          references(:oban_jobs, column: :id, type: :bigint, on_delete: :nilify_all)

      add :started_at, :utc_datetime, null: false
      add :finished_at, :utc_datetime

      timestamps(type: :utc_datetime)
    end

    create index(:catalog_pricing_refreshes, [:game, :provider, :dataset_type, :status])
    create index(:catalog_pricing_refreshes, [:started_at])
    create index(:catalog_pricing_refreshes, [:oban_job_id])
  end

  def down do
    drop index(:catalog_pricing_refreshes, [:oban_job_id])
    drop index(:catalog_pricing_refreshes, [:started_at])
    drop index(:catalog_pricing_refreshes, [:game, :provider, :dataset_type, :status])
    drop table(:catalog_pricing_refreshes)
  end
end
