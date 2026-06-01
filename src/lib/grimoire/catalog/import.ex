defmodule Grimoire.Catalog.Import do
  @moduledoc """
  Tracks bulk catalog imports for a specific game/provider dataset.
  """

  use Ecto.Schema
  import Ecto.Changeset

  @statuses ~w(started completed failed skipped)
  @source_kinds ~w(seed snapshot)

  @primary_key {:id, :binary_id, autogenerate: true}
  @foreign_key_type :binary_id
  schema "catalog_imports" do
    field :game, :string
    field :provider, :string
    field :dataset_type, :string
    field :source_kind, :string
    field :selection, :string
    field :download_uri, :string
    field :source_updated_at, :utc_datetime
    field :size, :integer
    field :status, :string
    field :card_count, :integer
    field :oracle_count, :integer
    field :print_count, :integer
    field :standard_family_print_count, :integer
    field :set_count, :integer
    field :skipped_count, :integer
    field :sets_source_uri, :string
    field :sets_updated_at, :utc_datetime
    field :sets_digest, :string
    field :warning_summary, :string
    field :error_summary, :string
    field :oban_job_id, :integer
    field :started_at, :utc_datetime
    field :finished_at, :utc_datetime

    timestamps(type: :utc_datetime)
  end

  @doc """
  Builds a changeset for catalog import audit rows.
  """
  def changeset(import, attrs) do
    import
    |> cast(attrs, [
      :game,
      :provider,
      :dataset_type,
      :source_kind,
      :selection,
      :download_uri,
      :source_updated_at,
      :size,
      :status,
      :card_count,
      :oracle_count,
      :print_count,
      :standard_family_print_count,
      :set_count,
      :skipped_count,
      :sets_source_uri,
      :sets_updated_at,
      :sets_digest,
      :warning_summary,
      :error_summary,
      :oban_job_id,
      :started_at,
      :finished_at
    ])
    |> validate_required([:game, :provider, :dataset_type, :source_kind, :status, :started_at])
    |> validate_inclusion(:status, @statuses)
    |> validate_inclusion(:source_kind, @source_kinds)
  end
end
