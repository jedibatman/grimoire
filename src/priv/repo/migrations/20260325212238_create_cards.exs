defmodule Grimoire.Repo.Migrations.CreateCards do
  use Ecto.Migration

  def change do
    create table(:cards, primary_key: false) do
      add :id, :binary_id, primary_key: true
      add :game, :string, null: false, default: "mtg"
      add :name, :string, null: false
      add :set_code, :string
      add :collector_number, :string
      add :quantity, :integer, null: false, default: 1
      add :condition, :string, null: false, default: "near_mint"
      add :notes, :string
      add :user_id, references(:users, type: :binary_id, on_delete: :delete_all), null: false

      timestamps(type: :utc_datetime)
    end

    create index(:cards, [:user_id])
    create index(:cards, [:user_id, :name])
  end
end
