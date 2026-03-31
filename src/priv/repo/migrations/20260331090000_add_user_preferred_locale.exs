defmodule Grimoire.Repo.Migrations.AddUserPreferredLocale do
  use Ecto.Migration

  def change do
    alter table(:users) do
      add :preferred_locale, :string
    end
  end
end
