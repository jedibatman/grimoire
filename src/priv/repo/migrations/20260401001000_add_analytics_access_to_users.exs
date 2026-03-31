defmodule Grimoire.Repo.Migrations.AddAnalyticsAccessToUsers do
  use Ecto.Migration

  def change do
    alter table(:users) do
      add :analytics_access, :boolean, null: false, default: false
    end
  end
end
