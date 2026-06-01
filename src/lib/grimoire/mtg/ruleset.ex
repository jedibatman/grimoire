defmodule Grimoire.Mtg.Ruleset do
  @moduledoc """
  Versioned provenance record for an ingested Magic Comprehensive Rules source.

  The record intentionally stores source metadata, digests, parser status, and
  structural counts rather than verbatim official rules text.
  """

  use Ecto.Schema
  import Ecto.Changeset

  alias Grimoire.Mtg.RuleEntry

  @source_kinds ~w(url file)
  @statuses ~w(started completed failed)

  @primary_key {:id, :binary_id, autogenerate: true}
  @foreign_key_type :binary_id
  schema "mtg_rulesets" do
    field :rules_version, :string
    field :effective_date, :date
    field :source_kind, :string
    field :source_uri, :string
    field :source_sha256, :string
    field :parser_version, :string
    field :status, :string
    field :rule_count, :integer, default: 0
    field :heading_count, :integer, default: 0
    field :error_summary, :string
    field :ingested_at, :utc_datetime

    has_many :entries, RuleEntry, foreign_key: :ruleset_id

    timestamps(type: :utc_datetime)
  end

  @doc """
  Builds a changeset for ruleset provenance records.
  """
  def changeset(ruleset, attrs) do
    ruleset
    |> cast(attrs, [
      :rules_version,
      :effective_date,
      :source_kind,
      :source_uri,
      :source_sha256,
      :parser_version,
      :status,
      :rule_count,
      :heading_count,
      :error_summary,
      :ingested_at
    ])
    |> validate_required([
      :rules_version,
      :source_kind,
      :source_uri,
      :source_sha256,
      :parser_version,
      :status,
      :ingested_at
    ])
    |> validate_inclusion(:source_kind, @source_kinds)
    |> validate_inclusion(:status, @statuses)
    |> unique_constraint([:source_sha256, :parser_version])
    |> check_constraint(:source_kind, name: :mtg_rulesets_source_kind_must_be_known)
    |> check_constraint(:status, name: :mtg_rulesets_status_must_be_known)
  end
end
