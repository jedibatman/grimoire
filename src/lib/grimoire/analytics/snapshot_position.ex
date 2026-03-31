defmodule Grimoire.Analytics.SnapshotPosition do
  @moduledoc """
  Persisted per-position collection valuation row for a daily snapshot.
  """

  use Ecto.Schema
  import Ecto.Changeset

  alias Grimoire.Analytics.Snapshot

  @games [:mtg, :pokemon, :lorcana, :yugioh, :other]
  @conditions [:mint, :near_mint, :light_played, :moderately_played, :heavily_played, :damaged]
  @finishes [:unknown, :nonfoil, :foil, :etched]
  @valuation_statuses [:priced, :missing_finish, :missing_price]

  @primary_key {:id, :binary_id, autogenerate: true}
  @foreign_key_type :binary_id
  schema "collection_value_snapshot_positions" do
    field :position_key, :string
    field :game, Ecto.Enum, values: @games
    field :name, :string
    field :set_code, :string
    field :collector_number, :string
    field :catalog_print_id, :binary_id
    field :finish, Ecto.Enum, values: @finishes
    field :condition, Ecto.Enum, values: @conditions
    field :notes, :string
    field :copy_count, :integer
    field :valuation_status, Ecto.Enum, values: @valuation_statuses
    field :unit_price_usd, :decimal
    field :estimated_value_usd, :decimal

    belongs_to :snapshot, Snapshot

    timestamps(type: :utc_datetime, updated_at: false)
  end

  @doc """
  Builds a changeset for a persisted collection value snapshot position row.
  """
  def changeset(position, attrs) do
    position
    |> cast(attrs, [
      :position_key,
      :game,
      :name,
      :set_code,
      :collector_number,
      :catalog_print_id,
      :finish,
      :condition,
      :notes,
      :copy_count,
      :valuation_status,
      :unit_price_usd,
      :estimated_value_usd,
      :snapshot_id
    ])
    |> validate_required([
      :position_key,
      :game,
      :name,
      :finish,
      :condition,
      :copy_count,
      :valuation_status,
      :snapshot_id
    ])
    |> validate_number(:copy_count, greater_than: 0)
    |> foreign_key_constraint(:snapshot_id)
    |> unique_constraint(:position_key,
      name: :collection_value_snapshot_positions_snapshot_id_position_key_index
    )
  end
end
