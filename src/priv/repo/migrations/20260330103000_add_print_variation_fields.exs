defmodule Grimoire.Repo.Migrations.AddPrintVariationFields do
  use Ecto.Migration

  def up do
    alter table(:catalog_prints) do
      add :is_variation, :boolean, default: false, null: false
      add :variation_of_print_id, :uuid
      add :variation_root_print_id, :uuid
    end

    create index(:catalog_prints, [:variation_of_print_id])
    create index(:catalog_prints, [:variation_root_print_id])
    create index(:catalog_prints, [:oracle_card_id, :variation_root_print_id])

    execute("""
    UPDATE catalog_prints
    SET is_variation = COALESCE((payload->>'variation')::boolean, false),
        variation_of_print_id = NULLIF(payload->>'variation_of', '')::uuid,
        variation_root_print_id = CASE
          WHEN COALESCE((payload->>'variation')::boolean, false) = false THEN id
          WHEN NULLIF(payload->>'variation_of', '') IS NOT NULL THEN NULLIF(payload->>'variation_of', '')::uuid
          ELSE id
        END
    """)
  end

  def down do
    drop index(:catalog_prints, [:oracle_card_id, :variation_root_print_id])
    drop index(:catalog_prints, [:variation_root_print_id])
    drop index(:catalog_prints, [:variation_of_print_id])

    alter table(:catalog_prints) do
      remove :variation_root_print_id
      remove :variation_of_print_id
      remove :is_variation
    end
  end
end
