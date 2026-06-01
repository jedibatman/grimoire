defmodule Grimoire.Repo.Migrations.CreateDeckCommanders do
  use Ecto.Migration

  def change do
    create table(:deck_commanders, primary_key: false) do
      add :id, :binary_id, primary_key: true
      add :commander_designation_id, :binary_id, null: false
      add :role, :string, null: false, default: "commander"
      add :position, :integer, null: false
      add :deck_id, references(:decks, type: :binary_id, on_delete: :delete_all), null: false

      add :oracle_card_id,
          references(:catalog_oracle_cards, type: :binary_id, on_delete: :delete_all),
          null: false

      timestamps(type: :utc_datetime)
    end

    create index(:deck_commanders, [:deck_id])
    create index(:deck_commanders, [:oracle_card_id])
    create unique_index(:deck_commanders, [:commander_designation_id])
    create unique_index(:deck_commanders, [:deck_id, :position])
    create unique_index(:deck_commanders, [:deck_id, :oracle_card_id])

    create constraint(:deck_commanders, :deck_commanders_position_must_be_nonnegative,
             check: "position >= 0"
           )

    create constraint(:deck_commanders, :deck_commanders_role_must_be_known,
             check: "role IN ('commander', 'partner', 'background', 'special')"
           )
  end
end
