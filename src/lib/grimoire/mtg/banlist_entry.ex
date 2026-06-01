defmodule Grimoire.Mtg.BanlistEntry do
  @moduledoc """
  Queryable, versioned banlist entry resolved against local Oracle-card concepts.
  """

  use Ecto.Schema
  import Ecto.Changeset

  alias Grimoire.Catalog.OracleCard
  alias Grimoire.Mtg.BanlistSnapshot

  @restriction_kinds ~w(banned restricted companion_only category unsupported_mechanic)
  @resolution_statuses ~w(resolved category unresolved ambiguous)

  @primary_key {:id, :binary_id, autogenerate: true}
  @foreign_key_type :binary_id
  schema "mtg_banlist_entries" do
    field :format, :string
    field :source_name, :string
    field :normalized_name, :string
    field :restriction_kind, :string
    field :condition_text, :string
    field :category, :string
    field :resolution_status, :string
    field :resolution_notes, :string

    belongs_to :banlist_snapshot, BanlistSnapshot
    belongs_to :oracle_card, OracleCard

    timestamps(type: :utc_datetime)
  end

  @doc """
  Builds a changeset for versioned banlist entries.
  """
  def changeset(entry, attrs) do
    entry
    |> cast(attrs, [
      :banlist_snapshot_id,
      :format,
      :source_name,
      :normalized_name,
      :restriction_kind,
      :condition_text,
      :category,
      :oracle_card_id,
      :resolution_status,
      :resolution_notes
    ])
    |> validate_required([
      :banlist_snapshot_id,
      :format,
      :source_name,
      :normalized_name,
      :restriction_kind,
      :resolution_status
    ])
    |> validate_inclusion(:restriction_kind, @restriction_kinds)
    |> validate_inclusion(:resolution_status, @resolution_statuses)
    |> foreign_key_constraint(:banlist_snapshot_id)
    |> foreign_key_constraint(:oracle_card_id)
    |> check_constraint(:restriction_kind,
      name: :mtg_banlist_entries_restriction_kind_must_be_known
    )
    |> check_constraint(:resolution_status,
      name: :mtg_banlist_entries_resolution_status_must_be_known
    )
  end
end
