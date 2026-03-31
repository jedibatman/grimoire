defmodule Grimoire.Catalog.Print do
  @moduledoc """
  MTG catalog printings keyed by the Scryfall print UUID.
  """

  use Ecto.Schema

  alias Grimoire.Catalog.{CatalogSet, Import, OracleCard}

  @primary_key {:id, :binary_id, autogenerate: false}
  @foreign_key_type :binary_id
  schema "catalog_prints" do
    field :game, :string
    field :provider, :string
    field :name, :string
    field :face_names, {:array, :string}, default: []
    field :set_code, :string
    field :set_name, :string
    field :collector_number, :string
    field :released_at, :date
    field :set_type, :string
    field :layout, :string
    field :rarity, :string
    field :price_usd, :decimal
    field :price_usd_foil, :decimal
    field :price_usd_etched, :decimal
    field :price_eur, :decimal
    field :price_eur_foil, :decimal
    field :price_tix, :decimal
    field :is_nonfoil_available, :boolean, default: false
    field :is_foil_available, :boolean, default: false
    field :is_etched_available, :boolean, default: false
    field :scryfall_uri, :string
    field :image_uri, :string
    field :search_text, :string
    field :parent_set_code, :string
    field :icon_svg_uri, :string
    field :standard_release_root_code, :string
    field :is_standard_family_print, :boolean, default: false
    field :is_variation, :boolean, default: false
    field :variation_of_print_id, :binary_id
    field :variation_root_print_id, :binary_id
    field :payload, :map

    belongs_to :oracle_card, OracleCard
    belongs_to :catalog_import, Import

    belongs_to :catalog_set, CatalogSet,
      foreign_key: :set_code,
      references: :code,
      define_field: false,
      type: :string

    timestamps(type: :utc_datetime)
  end
end
