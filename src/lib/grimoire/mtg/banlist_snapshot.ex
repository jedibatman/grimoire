defmodule Grimoire.Mtg.BanlistSnapshot do
  @moduledoc """
  Versioned provenance record for a Magic format banlist source.
  """

  use Ecto.Schema
  import Ecto.Changeset

  alias Grimoire.Mtg.BanlistEntry

  @source_kinds ~w(url file manual)
  @statuses ~w(started completed failed)

  @primary_key {:id, :binary_id, autogenerate: true}
  @foreign_key_type :binary_id
  schema "mtg_banlist_snapshots" do
    field :format, :string
    field :source_kind, :string
    field :source_uri, :string
    field :source_version, :string
    field :source_sha256, :string
    field :effective_date, :date
    field :status, :string
    field :entry_count, :integer, default: 0
    field :unresolved_entry_count, :integer, default: 0
    field :error_summary, :string
    field :ingested_at, :utc_datetime

    has_many :entries, BanlistEntry, foreign_key: :banlist_snapshot_id

    timestamps(type: :utc_datetime)
  end

  @doc """
  Builds a changeset for banlist snapshot provenance records.
  """
  def changeset(snapshot, attrs) do
    snapshot
    |> cast(attrs, [
      :format,
      :source_kind,
      :source_uri,
      :source_version,
      :source_sha256,
      :effective_date,
      :status,
      :entry_count,
      :unresolved_entry_count,
      :error_summary,
      :ingested_at
    ])
    |> validate_required([
      :format,
      :source_kind,
      :source_uri,
      :source_version,
      :source_sha256,
      :status,
      :ingested_at
    ])
    |> validate_inclusion(:source_kind, @source_kinds)
    |> validate_inclusion(:status, @statuses)
    |> unique_constraint([:format, :source_sha256])
    |> check_constraint(:source_kind, name: :mtg_banlist_snapshots_source_kind_must_be_known)
    |> check_constraint(:status, name: :mtg_banlist_snapshots_status_must_be_known)
  end
end
