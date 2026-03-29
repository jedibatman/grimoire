defmodule Grimoire.Catalog.OracleCard do
  @moduledoc """
  Canonical MTG card concepts keyed by Scryfall `oracle_id`.
  """

  use Ecto.Schema

  alias Grimoire.Catalog.{Import, Print}

  @primary_key {:id, :binary_id, autogenerate: false}
  @foreign_key_type :binary_id
  schema "catalog_oracle_cards" do
    field :game, :string
    field :provider, :string
    field :name, :string
    field :face_names, {:array, :string}, default: []
    field :search_text, :string
    field :featured_print_id, :binary_id
    field :print_count, :integer, default: 0
    field :standard_family_print_count, :integer, default: 0
    field :payload, :map
    field :display_print, :map, virtual: true

    belongs_to :catalog_import, Import
    has_many :prints, Print, foreign_key: :oracle_card_id, references: :id

    timestamps(type: :utc_datetime)
  end
end
