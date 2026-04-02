defmodule Grimoire.Catalog.PricingRefresh do
  @moduledoc """
  Tracks pricing-only refresh attempts for the local catalog.
  """

  use Ecto.Schema
  import Ecto.Changeset

  @statuses ~w(started completed failed skipped)

  @primary_key {:id, :binary_id, autogenerate: true}
  @foreign_key_type :binary_id
  schema "catalog_pricing_refreshes" do
    field :game, :string
    field :provider, :string
    field :dataset_type, :string
    field :download_uri, :string
    field :source_updated_at, :utc_datetime
    field :size, :integer
    field :status, :string
    field :matched_print_count, :integer
    field :updated_print_count, :integer
    field :missing_print_count, :integer
    field :error_summary, :string
    field :oban_job_id, :integer
    field :started_at, :utc_datetime
    field :finished_at, :utc_datetime

    timestamps(type: :utc_datetime)
  end

  @doc """
  Builds a changeset for pricing refresh audit rows.
  """
  def changeset(pricing_refresh, attrs) do
    pricing_refresh
    |> cast(attrs, [
      :game,
      :provider,
      :dataset_type,
      :download_uri,
      :source_updated_at,
      :size,
      :status,
      :matched_print_count,
      :updated_print_count,
      :missing_print_count,
      :error_summary,
      :oban_job_id,
      :started_at,
      :finished_at
    ])
    |> validate_required([:game, :provider, :dataset_type, :status, :started_at])
    |> validate_inclusion(:status, @statuses)
  end
end
