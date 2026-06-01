defmodule Grimoire.Repo.Migrations.AddCatalogImportSelection do
  use Ecto.Migration

  def change do
    alter table(:catalog_imports) do
      add :selection, :string
    end

    create index(:catalog_imports, [:selection])
  end
end
