defmodule Grimoire.Repo.Migrations.AddDeckCardPrintPreferences do
  use Ecto.Migration

  def up do
    alter table(:deck_entries) do
      add :catalog_print_id,
          references(:catalog_prints, type: :binary_id, on_delete: :nilify_all)
    end

    alter table(:deck_commanders) do
      add :catalog_print_id,
          references(:catalog_prints, type: :binary_id, on_delete: :nilify_all)
    end

    drop index(:deck_entries, [:deck_id, :section, :oracle_card_id],
           name: :deck_entries_deck_id_section_oracle_card_id_index
         )

    create index(:deck_entries, [:catalog_print_id])
    create index(:deck_commanders, [:catalog_print_id])

    create unique_index(:deck_entries, [:deck_id, :section, :oracle_card_id],
             name: :deck_entries_deck_id_section_oracle_card_id_index,
             where: "catalog_print_id IS NULL"
           )

    create unique_index(:deck_entries, [:deck_id, :section, :oracle_card_id, :catalog_print_id],
             name: :deck_entries_exact_print_unique_index,
             where: "catalog_print_id IS NOT NULL"
           )
  end

  def down do
    drop index(:deck_entries, [:deck_id, :section, :oracle_card_id, :catalog_print_id],
           name: :deck_entries_exact_print_unique_index
         )

    drop index(:deck_entries, [:deck_id, :section, :oracle_card_id],
           name: :deck_entries_deck_id_section_oracle_card_id_index
         )

    create unique_index(:deck_entries, [:deck_id, :section, :oracle_card_id],
             name: :deck_entries_deck_id_section_oracle_card_id_index
           )

    drop index(:deck_commanders, [:catalog_print_id])
    drop index(:deck_entries, [:catalog_print_id])

    alter table(:deck_commanders) do
      remove :catalog_print_id
    end

    alter table(:deck_entries) do
      remove :catalog_print_id
    end
  end
end
