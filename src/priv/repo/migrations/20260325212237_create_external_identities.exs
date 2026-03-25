defmodule Grimoire.Repo.Migrations.CreateExternalIdentities do
  use Ecto.Migration

  def change do
    create table(:external_identities, primary_key: false) do
      add :id, :binary_id, primary_key: true
      add :provider, :string, null: false
      add :issuer, :string, null: false
      add :subject, :string, null: false
      add :email, :citext
      add :email_verified, :boolean, default: false, null: false
      add :claims, :map, null: false, default: %{}
      add :last_used_at, :utc_datetime, null: false
      add :user_id, references(:users, type: :binary_id, on_delete: :delete_all), null: false

      timestamps(type: :utc_datetime)
    end

    create index(:external_identities, [:user_id])
    create unique_index(:external_identities, [:issuer, :subject])
    create unique_index(:external_identities, [:user_id, :provider])
  end
end
