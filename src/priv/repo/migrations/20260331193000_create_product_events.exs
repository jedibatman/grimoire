defmodule Grimoire.Repo.Migrations.CreateProductEvents do
  use Ecto.Migration

  def change do
    create table(:product_events, primary_key: false) do
      add :id, :binary_id, primary_key: true
      add :event_name, :string, null: false
      add :surface, :string, null: false
      add :device_class, :string, null: false, default: "unknown"
      add :acquisition_context, :string
      add :value_intent, :string
      add :metadata, :map, null: false, default: %{}
      add :user_id, references(:users, type: :binary_id, on_delete: :delete_all), null: false

      timestamps(type: :utc_datetime, updated_at: false)
    end

    create index(:product_events, [:user_id])
    create index(:product_events, [:event_name])
    create index(:product_events, [:surface])
    create index(:product_events, [:inserted_at])
    create index(:product_events, [:user_id, :inserted_at])
  end
end
