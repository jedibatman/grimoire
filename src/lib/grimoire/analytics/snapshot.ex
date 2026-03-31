defmodule Grimoire.Analytics.Snapshot do
  @moduledoc """
  Persisted per-user daily collection value snapshot headers.
  """

  use Ecto.Schema
  import Ecto.Changeset

  alias Decimal, as: D
  alias Grimoire.Accounts.User
  alias Grimoire.Analytics.SnapshotPosition

  @capture_sources [
    :collection_create,
    :collection_update,
    :collection_delete,
    :analytics_page,
    :system
  ]

  @primary_key {:id, :binary_id, autogenerate: true}
  @foreign_key_type :binary_id
  schema "collection_value_snapshots" do
    field :snapshot_date, :date
    field :capture_source, Ecto.Enum, values: @capture_sources, default: :system
    field :total_value_usd, :decimal, default: D.new("0")
    field :total_copies, :integer, default: 0
    field :unique_cards, :integer, default: 0
    field :priced_groups, :integer, default: 0
    field :missing_finish_groups, :integer, default: 0
    field :missing_price_groups, :integer, default: 0

    belongs_to :user, User
    has_many :positions, SnapshotPosition

    timestamps(type: :utc_datetime)
  end

  @doc """
  Builds a changeset for a persisted collection value snapshot header.
  """
  def changeset(snapshot, attrs) do
    snapshot
    |> cast(attrs, [
      :snapshot_date,
      :capture_source,
      :total_value_usd,
      :total_copies,
      :unique_cards,
      :priced_groups,
      :missing_finish_groups,
      :missing_price_groups,
      :user_id
    ])
    |> put_default_total_value()
    |> validate_required([
      :snapshot_date,
      :capture_source,
      :total_value_usd,
      :total_copies,
      :unique_cards,
      :priced_groups,
      :missing_finish_groups,
      :missing_price_groups,
      :user_id
    ])
    |> validate_number(:total_value_usd, greater_than_or_equal_to: 0)
    |> validate_number(:total_copies, greater_than_or_equal_to: 0)
    |> validate_number(:unique_cards, greater_than_or_equal_to: 0)
    |> validate_number(:priced_groups, greater_than_or_equal_to: 0)
    |> validate_number(:missing_finish_groups, greater_than_or_equal_to: 0)
    |> validate_number(:missing_price_groups, greater_than_or_equal_to: 0)
    |> foreign_key_constraint(:user_id)
    |> unique_constraint(:snapshot_date,
      name: :collection_value_snapshots_user_id_snapshot_date_index
    )
  end

  defp put_default_total_value(changeset) do
    case get_field(changeset, :total_value_usd) do
      nil -> put_change(changeset, :total_value_usd, D.new("0"))
      _value -> changeset
    end
  end
end
