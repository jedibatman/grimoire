defmodule Grimoire.Repo.Migrations.AddCatalogSetsAndStandardFamilyFields do
  use Ecto.Migration

  def up do
    create table(:catalog_sets, primary_key: false) do
      add :code, :string, primary_key: true
      add :scryfall_id, :binary_id, null: false
      add :name, :string, null: false
      add :set_type, :string
      add :released_at, :date
      add :parent_set_code, :string
      add :icon_svg_uri, :string
      add :search_uri, :string
      add :card_count, :integer
      add :digital, :boolean, null: false, default: false
      add :standard_release_root_code, :string
      add :is_mainline_standard_release, :boolean, null: false, default: false
      add :is_standard_release_member, :boolean, null: false, default: false

      add :catalog_import_id,
          references(:catalog_imports, type: :binary_id, on_delete: :nilify_all)

      timestamps(type: :utc_datetime)
    end

    create index(:catalog_sets, [:catalog_import_id])
    create index(:catalog_sets, [:parent_set_code])
    create index(:catalog_sets, [:standard_release_root_code])
    create index(:catalog_sets, [:is_mainline_standard_release])
    create index(:catalog_sets, [:is_standard_release_member])

    rename table(:catalog_oracle_cards), :representative_print_id, to: :featured_print_id
    rename table(:catalog_oracle_cards), :standard_print_count, to: :standard_family_print_count

    rename table(:catalog_prints), :is_standard_set_print, to: :is_standard_family_print

    alter table(:catalog_prints) do
      add :parent_set_code, :string
      add :icon_svg_uri, :string
      add :standard_release_root_code, :string
    end

    alter table(:catalog_imports) do
      add :standard_family_print_count, :integer
      add :set_count, :integer
      add :sets_source_uri, :string
      add :sets_updated_at, :utc_datetime
      add :sets_digest, :string
    end

    execute("""
    UPDATE catalog_oracle_cards
    SET standard_family_print_count = COALESCE(standard_family_print_count, 0)
    """)

    execute("""
    UPDATE catalog_prints
    SET
      standard_release_root_code = CASE
        WHEN is_standard_family_print THEN set_code
        ELSE NULL
      END,
      parent_set_code = NULL,
      icon_svg_uri = NULL
    """)

    execute("""
    UPDATE catalog_imports
    SET standard_family_print_count = COALESCE(standard_family_print_count, print_count, card_count, 0)
    """)

    drop index(:catalog_prints, [:oracle_card_id, :is_standard_set_print])
    create index(:catalog_prints, [:oracle_card_id, :is_standard_family_print])
    create index(:catalog_prints, [:standard_release_root_code])
    create index(:catalog_prints, [:parent_set_code])
  end

  def down do
    drop index(:catalog_prints, [:parent_set_code])
    drop index(:catalog_prints, [:standard_release_root_code])
    drop index(:catalog_prints, [:oracle_card_id, :is_standard_family_print])
    create index(:catalog_prints, [:oracle_card_id, :is_standard_set_print])

    alter table(:catalog_imports) do
      remove :sets_digest
      remove :sets_updated_at
      remove :sets_source_uri
      remove :set_count
      remove :standard_family_print_count
    end

    alter table(:catalog_prints) do
      remove :standard_release_root_code
      remove :icon_svg_uri
      remove :parent_set_code
    end

    rename table(:catalog_prints), :is_standard_family_print, to: :is_standard_set_print
    rename table(:catalog_oracle_cards), :standard_family_print_count, to: :standard_print_count
    rename table(:catalog_oracle_cards), :featured_print_id, to: :representative_print_id

    drop index(:catalog_sets, [:is_standard_release_member])
    drop index(:catalog_sets, [:is_mainline_standard_release])
    drop index(:catalog_sets, [:standard_release_root_code])
    drop index(:catalog_sets, [:parent_set_code])
    drop index(:catalog_sets, [:catalog_import_id])
    drop table(:catalog_sets)
  end
end
