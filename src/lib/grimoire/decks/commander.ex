defmodule Grimoire.Decks.Commander do
  @moduledoc """
  A deck-construction commander designation for a user-owned deck.

  Commander-designated cards are intentionally separate from `deck_entries` so
  the construction command zone is not modeled as an entry section.
  """

  use Ecto.Schema
  import Ecto.Changeset

  alias Grimoire.Catalog.{OracleCard, Print}
  alias Grimoire.Decks.Deck

  @roles ~w(commander partner background special)

  @primary_key {:id, :binary_id, autogenerate: true}
  @foreign_key_type :binary_id
  schema "deck_commanders" do
    field :commander_designation_id, :binary_id
    field :role, :string, default: "commander"
    field :position, :integer

    belongs_to :deck, Deck
    belongs_to :oracle_card, OracleCard
    belongs_to :catalog_print, Print

    timestamps(type: :utc_datetime)
  end

  @doc """
  Builds a changeset for a commander designation.
  """
  def changeset(commander, attrs) do
    commander
    |> cast(attrs, [
      :commander_designation_id,
      :role,
      :position,
      :deck_id,
      :oracle_card_id,
      :catalog_print_id
    ])
    |> put_designation_id()
    |> validate_required([
      :commander_designation_id,
      :role,
      :position,
      :deck_id,
      :oracle_card_id
    ])
    |> validate_number(:position, greater_than_or_equal_to: 0)
    |> validate_inclusion(:role, @roles)
    |> foreign_key_constraint(:deck_id)
    |> foreign_key_constraint(:oracle_card_id)
    |> foreign_key_constraint(:catalog_print_id)
    |> unique_constraint(:commander_designation_id)
    |> unique_constraint(:position, name: :deck_commanders_deck_id_position_index)
    |> unique_constraint(:oracle_card_id, name: :deck_commanders_deck_id_oracle_card_id_index)
    |> check_constraint(:position, name: :deck_commanders_position_must_be_nonnegative)
    |> check_constraint(:role, name: :deck_commanders_role_must_be_known)
  end

  defp put_designation_id(changeset) do
    case get_field(changeset, :commander_designation_id) do
      nil -> put_change(changeset, :commander_designation_id, Ecto.UUID.generate())
      _designation_id -> changeset
    end
  end
end
