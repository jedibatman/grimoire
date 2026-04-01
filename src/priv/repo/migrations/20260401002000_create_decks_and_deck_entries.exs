defmodule Grimoire.Repo.Migrations.CreateDecksAndDeckEntries do
  use Ecto.Migration

  def change do
    create table(:decks, primary_key: false) do
      add :id, :binary_id, primary_key: true
      add :name, :string, null: false
      add :format, :string, null: false, default: "commander"
      add :notes, :text
      add :user_id, references(:users, type: :binary_id, on_delete: :delete_all), null: false

      timestamps(type: :utc_datetime)
    end

    create index(:decks, [:user_id])
    create index(:decks, [:user_id, :updated_at])
    create index(:decks, [:user_id, :name])

    create table(:deck_entries, primary_key: false) do
      add :id, :binary_id, primary_key: true
      add :section, :string, null: false
      add :quantity, :integer, null: false, default: 1
      add :deck_id, references(:decks, type: :binary_id, on_delete: :delete_all), null: false

      add :oracle_card_id,
          references(:catalog_oracle_cards, type: :binary_id, on_delete: :delete_all),
          null: false

      timestamps(type: :utc_datetime)
    end

    create index(:deck_entries, [:deck_id])
    create index(:deck_entries, [:oracle_card_id])
    create unique_index(:deck_entries, [:deck_id, :section, :oracle_card_id])

    create constraint(:deck_entries, :deck_entries_quantity_must_be_positive,
             check: "quantity > 0"
           )

    create constraint(:deck_entries, :deck_entries_section_must_be_known,
             check: "section IN ('mainboard', 'sideboard', 'maybeboard')"
           )
  end
end
