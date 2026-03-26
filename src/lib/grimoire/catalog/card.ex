defmodule Grimoire.Catalog.Card do
  @moduledoc """
  A canonical MTG catalog printing imported from Scryfall bulk data.
  """

  use Ecto.Schema

  alias Grimoire.Catalog.Import

  @primary_key {:id, :binary_id, autogenerate: false}
  @foreign_key_type :binary_id
  schema "catalog_cards" do
    field :game, :string
    field :provider, :string
    field :oracle_id, Ecto.UUID
    field :name, :string
    field :face_names, {:array, :string}, default: []
    field :set_code, :string
    field :set_name, :string
    field :collector_number, :string
    field :released_at, :date
    field :layout, :string
    field :rarity, :string
    field :scryfall_uri, :string
    field :image_uri, :string
    field :search_text, :string
    field :payload, :map

    belongs_to :catalog_import, Import

    timestamps(type: :utc_datetime)
  end
end
