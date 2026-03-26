defmodule Grimoire.Repo.Migrations.CreateCatalogTables do
  use Ecto.Migration

  def up do
    execute("CREATE EXTENSION IF NOT EXISTS pg_trgm")

    create table(:catalog_imports, primary_key: false) do
      add :id, :binary_id, primary_key: true
      add :game, :string, null: false
      add :provider, :string, null: false
      add :dataset_type, :string, null: false
      add :download_uri, :string
      add :source_updated_at, :utc_datetime
      add :size, :bigint
      add :status, :string, null: false
      add :card_count, :integer
      add :error_summary, :text
      add :started_at, :utc_datetime, null: false
      add :finished_at, :utc_datetime

      timestamps(type: :utc_datetime)
    end

    create index(:catalog_imports, [:game, :provider, :dataset_type, :status])
    create index(:catalog_imports, [:started_at])

    create table(:catalog_cards, primary_key: false) do
      add :id, :binary_id, primary_key: true
      add :game, :string, null: false
      add :provider, :string, null: false
      add :oracle_id, :binary_id, null: false
      add :name, :string, null: false
      add :face_names, {:array, :string}, default: [], null: false
      add :set_code, :string, null: false
      add :set_name, :string, null: false
      add :collector_number, :string, null: false
      add :released_at, :date
      add :layout, :string
      add :rarity, :string
      add :scryfall_uri, :string
      add :image_uri, :string
      add :search_text, :text, null: false
      add :payload, :map, null: false

      add :catalog_import_id,
          references(:catalog_imports, type: :binary_id, on_delete: :nilify_all)

      timestamps(type: :utc_datetime)
    end

    create index(:catalog_cards, [:game, :provider, :oracle_id])
    create index(:catalog_cards, [:game, :provider, :set_code, :collector_number])
    create index(:catalog_cards, [:catalog_import_id])

    execute("""
    CREATE INDEX catalog_cards_search_text_trgm_idx
    ON catalog_cards
    USING gin (search_text gin_trgm_ops)
    """)

    alter table(:cards) do
      add :catalog_card_id, references(:catalog_cards, type: :binary_id, on_delete: :nothing)
    end

    create index(:cards, [:catalog_card_id])
  end

  def down do
    drop index(:cards, [:catalog_card_id])

    alter table(:cards) do
      remove :catalog_card_id
    end

    execute("DROP INDEX IF EXISTS catalog_cards_search_text_trgm_idx")

    drop index(:catalog_cards, [:catalog_import_id])
    drop index(:catalog_cards, [:game, :provider, :set_code, :collector_number])
    drop index(:catalog_cards, [:game, :provider, :oracle_id])
    drop table(:catalog_cards)

    drop index(:catalog_imports, [:started_at])
    drop index(:catalog_imports, [:game, :provider, :dataset_type, :status])
    drop table(:catalog_imports)

    execute("DROP EXTENSION IF EXISTS pg_trgm")
  end
end
