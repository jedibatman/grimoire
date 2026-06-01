defmodule Grimoire.Repo.Migrations.CreateMtgRulesetsAndBanlists do
  use Ecto.Migration

  def change do
    create table(:mtg_rulesets, primary_key: false) do
      add :id, :binary_id, primary_key: true
      add :rules_version, :string, null: false
      add :effective_date, :date
      add :source_kind, :string, null: false
      add :source_uri, :text, null: false
      add :source_sha256, :string, null: false
      add :parser_version, :string, null: false
      add :status, :string, null: false
      add :rule_count, :integer, null: false, default: 0
      add :heading_count, :integer, null: false, default: 0
      add :error_summary, :text
      add :ingested_at, :utc_datetime, null: false

      timestamps(type: :utc_datetime)
    end

    create index(:mtg_rulesets, [:rules_version])
    create index(:mtg_rulesets, [:status])
    create unique_index(:mtg_rulesets, [:source_sha256, :parser_version])

    create constraint(:mtg_rulesets, :mtg_rulesets_source_kind_must_be_known,
             check: "source_kind IN ('url', 'file')"
           )

    create constraint(:mtg_rulesets, :mtg_rulesets_status_must_be_known,
             check: "status IN ('started', 'completed', 'failed')"
           )

    create table(:mtg_rule_entries, primary_key: false) do
      add :id, :binary_id, primary_key: true

      add :ruleset_id, references(:mtg_rulesets, type: :binary_id, on_delete: :delete_all),
        null: false

      add :number, :string, null: false
      add :parent_number, :string
      add :title, :text
      add :depth, :integer, null: false
      add :order_index, :integer, null: false
      add :entry_digest, :string, null: false

      timestamps(type: :utc_datetime)
    end

    create index(:mtg_rule_entries, [:ruleset_id])
    create unique_index(:mtg_rule_entries, [:ruleset_id, :number])
    create index(:mtg_rule_entries, [:number])

    create table(:mtg_banlist_snapshots, primary_key: false) do
      add :id, :binary_id, primary_key: true
      add :format, :string, null: false
      add :source_kind, :string, null: false
      add :source_uri, :text, null: false
      add :source_version, :string, null: false
      add :source_sha256, :string, null: false
      add :effective_date, :date
      add :status, :string, null: false
      add :entry_count, :integer, null: false, default: 0
      add :unresolved_entry_count, :integer, null: false, default: 0
      add :error_summary, :text
      add :ingested_at, :utc_datetime, null: false

      timestamps(type: :utc_datetime)
    end

    create index(:mtg_banlist_snapshots, [:format])
    create index(:mtg_banlist_snapshots, [:status])
    create unique_index(:mtg_banlist_snapshots, [:format, :source_sha256])

    create constraint(:mtg_banlist_snapshots, :mtg_banlist_snapshots_source_kind_must_be_known,
             check: "source_kind IN ('url', 'file', 'manual')"
           )

    create constraint(:mtg_banlist_snapshots, :mtg_banlist_snapshots_status_must_be_known,
             check: "status IN ('started', 'completed', 'failed')"
           )

    create table(:mtg_banlist_entries, primary_key: false) do
      add :id, :binary_id, primary_key: true

      add :banlist_snapshot_id,
          references(:mtg_banlist_snapshots, type: :binary_id, on_delete: :delete_all),
          null: false

      add :format, :string, null: false
      add :source_name, :text, null: false
      add :normalized_name, :text, null: false
      add :restriction_kind, :string, null: false
      add :condition_text, :text
      add :category, :string

      add :oracle_card_id,
          references(:catalog_oracle_cards, type: :binary_id, on_delete: :nilify_all)

      add :resolution_status, :string, null: false
      add :resolution_notes, :text

      timestamps(type: :utc_datetime)
    end

    create index(:mtg_banlist_entries, [:banlist_snapshot_id])
    create index(:mtg_banlist_entries, [:format, :normalized_name])
    create index(:mtg_banlist_entries, [:oracle_card_id])
    create index(:mtg_banlist_entries, [:resolution_status])

    create constraint(:mtg_banlist_entries, :mtg_banlist_entries_restriction_kind_must_be_known,
             check:
               "restriction_kind IN ('banned', 'restricted', 'companion_only', 'category', 'unsupported_mechanic')"
           )

    create constraint(:mtg_banlist_entries, :mtg_banlist_entries_resolution_status_must_be_known,
             check: "resolution_status IN ('resolved', 'category', 'unresolved', 'ambiguous')"
           )
  end
end
