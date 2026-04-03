defmodule Grimoire.Repo.Migrations.CreateRecognitionRetentionTables do
  use Ecto.Migration

  def change do
    create table(:recognition_retention_policies, primary_key: false) do
      add :id, :binary_id, primary_key: true
      add :singleton, :boolean, null: false, default: true
      add :mode, :string, null: false, size: 32

      timestamps(type: :utc_datetime)
    end

    create unique_index(:recognition_retention_policies, [:singleton],
             name: :recognition_retention_policies_singleton_index
           )

    create constraint(:recognition_retention_policies, :recognition_retention_policies_mode_check,
             check: "mode in ('ephemeral_only', 'retain_for_24_hours')"
           )

    create constraint(
             :recognition_retention_policies,
             :recognition_retention_policies_singleton_check,
             check: "singleton = true"
           )

    create table(:recognition_retained_artifacts, primary_key: false) do
      add :id, :binary_id, primary_key: true

      add :uploader_id,
          references(:users, type: :binary_id, on_delete: :nilify_all),
          null: false

      add :storage_key, :string, null: false, size: 160
      add :filename, :string, null: false, size: 255
      add :content_type, :string, null: false, size: 100
      add :byte_size, :integer, null: false
      add :retained_at, :utc_datetime, null: false
      add :expires_at, :utc_datetime, null: false
      add :purged_at, :utc_datetime
      add :outcome_summary, :string, size: 280
      add :purge_error_summary, :string, size: 280

      timestamps(type: :utc_datetime)
    end

    create unique_index(:recognition_retained_artifacts, [:storage_key])
    create index(:recognition_retained_artifacts, [:uploader_id])
    create index(:recognition_retained_artifacts, [:expires_at])
    create index(:recognition_retained_artifacts, [:purged_at])
    create index(:recognition_retained_artifacts, [:retained_at])

    create constraint(
             :recognition_retained_artifacts,
             :recognition_retained_artifacts_byte_size_check,
             check: "byte_size > 0"
           )

    create constraint(
             :recognition_retained_artifacts,
             :recognition_retained_artifacts_content_type_check,
             check: "content_type in ('image/gif', 'image/jpeg', 'image/png', 'image/webp')"
           )

    create constraint(
             :recognition_retained_artifacts,
             :recognition_retained_artifacts_expiry_check,
             check: "expires_at >= retained_at"
           )

    create constraint(
             :recognition_retained_artifacts,
             :recognition_retained_artifacts_purge_sequence_check,
             check: "purged_at is null or purged_at >= retained_at"
           )
  end
end
