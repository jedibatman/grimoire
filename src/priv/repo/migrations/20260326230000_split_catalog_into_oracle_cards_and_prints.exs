defmodule Grimoire.Repo.Migrations.SplitCatalogIntoOracleCardsAndPrints do
  use Ecto.Migration

  def up do
    create table(:catalog_oracle_cards, primary_key: false) do
      add :id, :binary_id, primary_key: true
      add :game, :string, null: false
      add :provider, :string, null: false
      add :name, :string, null: false
      add :face_names, {:array, :string}, default: [], null: false
      add :search_text, :text, null: false
      add :representative_print_id, :binary_id
      add :print_count, :integer, null: false, default: 0
      add :standard_print_count, :integer, null: false, default: 0
      add :payload, :map, null: false

      add :catalog_import_id,
          references(:catalog_imports, type: :binary_id, on_delete: :nilify_all)

      timestamps(type: :utc_datetime)
    end

    create index(:catalog_oracle_cards, [:game, :provider, :name])
    create index(:catalog_oracle_cards, [:catalog_import_id])

    execute("""
    CREATE INDEX catalog_oracle_cards_search_text_trgm_idx
    ON catalog_oracle_cards
    USING gin (search_text gin_trgm_ops)
    """)

    create table(:catalog_prints, primary_key: false) do
      add :id, :binary_id, primary_key: true

      add :oracle_card_id,
          references(:catalog_oracle_cards, type: :binary_id, on_delete: :delete_all), null: false

      add :game, :string, null: false
      add :provider, :string, null: false
      add :name, :string, null: false
      add :face_names, {:array, :string}, default: [], null: false
      add :set_code, :string, null: false
      add :set_name, :string, null: false
      add :collector_number, :string, null: false
      add :released_at, :date
      add :set_type, :string
      add :layout, :string
      add :rarity, :string
      add :scryfall_uri, :string
      add :image_uri, :string
      add :search_text, :text, null: false
      add :is_standard_set_print, :boolean, null: false, default: false
      add :payload, :map, null: false

      add :catalog_import_id,
          references(:catalog_imports, type: :binary_id, on_delete: :nilify_all)

      timestamps(type: :utc_datetime)
    end

    create index(:catalog_prints, [:game, :provider, :oracle_card_id])
    create index(:catalog_prints, [:game, :provider, :set_code, :collector_number])
    create index(:catalog_prints, [:catalog_import_id])
    create index(:catalog_prints, [:oracle_card_id, :is_standard_set_print])

    alter table(:catalog_imports) do
      add :oracle_count, :integer
      add :print_count, :integer
    end

    alter table(:cards) do
      add :catalog_print_id,
          references(:catalog_prints, type: :binary_id, on_delete: :nilify_all)
    end

    create index(:cards, [:catalog_print_id])

    execute("""
    INSERT INTO catalog_oracle_cards (
      id,
      game,
      provider,
      name,
      face_names,
      search_text,
      representative_print_id,
      print_count,
      standard_print_count,
      payload,
      catalog_import_id,
      inserted_at,
      updated_at
    )
    SELECT
      ranked.oracle_id,
      ranked.game,
      ranked.provider,
      ranked.name,
      ranked.face_names,
      ranked.search_text,
      ranked.id,
      ranked.print_count,
      0,
      ranked.payload,
      ranked.catalog_import_id,
      ranked.inserted_at,
      ranked.updated_at
    FROM (
      SELECT
        c.*,
        ROW_NUMBER() OVER (
          PARTITION BY c.oracle_id
          ORDER BY c.released_at DESC NULLS LAST, c.updated_at DESC, c.id DESC
        ) AS rank,
        COUNT(*) OVER (PARTITION BY c.oracle_id) AS print_count
      FROM catalog_cards AS c
    ) AS ranked
    WHERE ranked.rank = 1
    """)

    execute("""
    INSERT INTO catalog_prints (
      id,
      oracle_card_id,
      game,
      provider,
      name,
      face_names,
      set_code,
      set_name,
      collector_number,
      released_at,
      set_type,
      layout,
      rarity,
      scryfall_uri,
      image_uri,
      search_text,
      is_standard_set_print,
      payload,
      catalog_import_id,
      inserted_at,
      updated_at
    )
    SELECT
      id,
      oracle_id,
      game,
      provider,
      name,
      face_names,
      set_code,
      set_name,
      collector_number,
      released_at,
      NULL,
      layout,
      rarity,
      scryfall_uri,
      image_uri,
      search_text,
      FALSE,
      payload,
      catalog_import_id,
      inserted_at,
      updated_at
    FROM catalog_cards
    """)

    execute("""
    UPDATE cards
    SET catalog_print_id = catalog_card_id
    WHERE catalog_card_id IS NOT NULL
    """)

    execute("""
    WITH import_counts AS (
      SELECT
        catalog_import_id,
        COUNT(*)::integer AS print_count,
        COUNT(DISTINCT oracle_card_id)::integer AS oracle_count
      FROM catalog_prints
      WHERE catalog_import_id IS NOT NULL
      GROUP BY catalog_import_id
    )
    UPDATE catalog_imports AS imports
    SET
      oracle_count = import_counts.oracle_count,
      print_count = import_counts.print_count,
      card_count = COALESCE(imports.card_count, import_counts.print_count)
    FROM import_counts
    WHERE imports.id = import_counts.catalog_import_id
    """)

    execute("""
    UPDATE catalog_imports
    SET
      oracle_count = COALESCE(oracle_count, 0),
      print_count = COALESCE(print_count, card_count, 0)
    """)

    drop index(:cards, [:catalog_card_id])

    alter table(:cards) do
      remove :catalog_card_id
    end

    execute("DROP INDEX IF EXISTS catalog_cards_search_text_trgm_idx")

    drop index(:catalog_cards, [:catalog_import_id])
    drop index(:catalog_cards, [:game, :provider, :set_code, :collector_number])
    drop index(:catalog_cards, [:game, :provider, :oracle_id])
    drop table(:catalog_cards)
  end

  def down do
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

    execute("""
    INSERT INTO catalog_cards (
      id,
      game,
      provider,
      oracle_id,
      name,
      face_names,
      set_code,
      set_name,
      collector_number,
      released_at,
      layout,
      rarity,
      scryfall_uri,
      image_uri,
      search_text,
      payload,
      catalog_import_id,
      inserted_at,
      updated_at
    )
    SELECT
      id,
      game,
      provider,
      oracle_card_id,
      name,
      face_names,
      set_code,
      set_name,
      collector_number,
      released_at,
      layout,
      rarity,
      scryfall_uri,
      image_uri,
      search_text,
      payload,
      catalog_import_id,
      inserted_at,
      updated_at
    FROM catalog_prints
    """)

    execute("""
    UPDATE cards
    SET catalog_card_id = catalog_print_id
    WHERE catalog_print_id IS NOT NULL
    """)

    drop index(:cards, [:catalog_print_id])

    alter table(:cards) do
      remove :catalog_print_id
    end

    alter table(:catalog_imports) do
      remove :print_count
      remove :oracle_count
    end

    drop index(:catalog_prints, [:oracle_card_id, :is_standard_set_print])
    drop index(:catalog_prints, [:catalog_import_id])
    drop index(:catalog_prints, [:game, :provider, :set_code, :collector_number])
    drop index(:catalog_prints, [:game, :provider, :oracle_card_id])
    drop table(:catalog_prints)

    execute("DROP INDEX IF EXISTS catalog_oracle_cards_search_text_trgm_idx")

    drop index(:catalog_oracle_cards, [:catalog_import_id])
    drop index(:catalog_oracle_cards, [:game, :provider, :name])
    drop table(:catalog_oracle_cards)
  end
end
