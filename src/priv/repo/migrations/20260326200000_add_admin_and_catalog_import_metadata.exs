defmodule Grimoire.Repo.Migrations.AddAdminAndCatalogImportMetadata do
  use Ecto.Migration

  def change do
    alter table(:users) do
      add :is_admin, :boolean, null: false, default: false
    end

    alter table(:catalog_imports) do
      add :source_kind, :string, null: false, default: "snapshot"
      add :skipped_count, :integer, null: false, default: 0
      add :warning_summary, :text
    end

    create index(:users, [:is_admin])
    create index(:catalog_imports, [:source_kind])
  end
end
