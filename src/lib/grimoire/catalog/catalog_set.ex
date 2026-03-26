defmodule Grimoire.Catalog.CatalogSet do
  @moduledoc """
  Local MTG set metadata imported from Scryfall's `/sets` endpoint.
  """

  use Ecto.Schema

  alias Grimoire.Catalog.{Import, Print}

  @primary_key {:code, :string, autogenerate: false}
  @foreign_key_type :binary_id
  schema "catalog_sets" do
    field :scryfall_id, :binary_id
    field :name, :string
    field :set_type, :string
    field :released_at, :date
    field :parent_set_code, :string
    field :icon_svg_uri, :string
    field :search_uri, :string
    field :card_count, :integer
    field :digital, :boolean, default: false
    field :standard_release_root_code, :string
    field :is_mainline_standard_release, :boolean, default: false
    field :is_standard_release_member, :boolean, default: false

    belongs_to :catalog_import, Import
    has_many :prints, Print, foreign_key: :set_code, references: :code

    timestamps(type: :utc_datetime)
  end
end
