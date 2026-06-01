defmodule Grimoire.Repo.Migrations.DropRecognitionRetentionTables do
  use Ecto.Migration

  def change do
    drop_if_exists table(:recognition_retained_artifacts)
    drop_if_exists table(:recognition_retention_policies)
  end
end
