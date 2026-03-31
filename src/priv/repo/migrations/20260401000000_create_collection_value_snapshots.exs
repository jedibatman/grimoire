defmodule Grimoire.Repo.Migrations.CreateCollectionValueSnapshots do
  use Ecto.Migration

  def change do
    create table(:collection_value_snapshots, primary_key: false) do
      add :id, :binary_id, primary_key: true
      add :snapshot_date, :date, null: false
      add :capture_source, :string, null: false, default: "system"
      add :total_value_usd, :decimal, null: false, default: 0
      add :total_copies, :integer, null: false, default: 0
      add :unique_cards, :integer, null: false, default: 0
      add :priced_groups, :integer, null: false, default: 0
      add :missing_finish_groups, :integer, null: false, default: 0
      add :missing_price_groups, :integer, null: false, default: 0
      add :user_id, references(:users, type: :binary_id, on_delete: :delete_all), null: false

      timestamps(type: :utc_datetime)
    end

    create unique_index(:collection_value_snapshots, [:user_id, :snapshot_date])
    create index(:collection_value_snapshots, [:snapshot_date])

    create table(:collection_value_snapshot_positions, primary_key: false) do
      add :id, :binary_id, primary_key: true
      add :position_key, :string, null: false
      add :game, :string, null: false
      add :name, :string, null: false
      add :set_code, :string
      add :collector_number, :string
      add :catalog_print_id, :binary_id
      add :finish, :string, null: false
      add :condition, :string, null: false
      add :notes, :string
      add :copy_count, :integer, null: false
      add :valuation_status, :string, null: false
      add :unit_price_usd, :decimal
      add :estimated_value_usd, :decimal

      add :snapshot_id,
          references(:collection_value_snapshots, type: :binary_id, on_delete: :delete_all),
          null: false

      timestamps(type: :utc_datetime, updated_at: false)
    end

    create index(:collection_value_snapshot_positions, [:snapshot_id])
    create unique_index(:collection_value_snapshot_positions, [:snapshot_id, :position_key])
  end
end
