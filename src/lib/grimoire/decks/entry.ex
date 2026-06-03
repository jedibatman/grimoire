defmodule Grimoire.Decks.Entry do
  @moduledoc """
  A concept-level Oracle-card entry inside a persisted deck.
  """

  use Ecto.Schema
  import Ecto.Changeset

  alias Grimoire.Catalog.{OracleCard, Print}
  alias Grimoire.Decks.Deck

  @sections [:mainboard, :sideboard, :maybeboard]
  @section_strings Enum.map(@sections, &Atom.to_string/1)

  @primary_key {:id, :binary_id, autogenerate: true}
  @foreign_key_type :binary_id
  schema "deck_entries" do
    field :section, Ecto.Enum, values: @sections, default: :mainboard
    field :quantity, :integer, default: 1

    belongs_to :deck, Deck
    belongs_to :oracle_card, OracleCard
    belongs_to :catalog_print, Print

    timestamps(type: :utc_datetime)
  end

  @doc """
  Returns the supported deck-entry sections.
  """
  def sections, do: @sections

  @doc """
  Returns select options for supported deck-entry sections.
  """
  def section_options do
    Enum.map(@sections, &{section_label(&1), &1})
  end

  @doc """
  Returns a human-readable label for a deck-entry section.
  """
  def section_label(section) when is_binary(section) do
    normalized_section = section |> String.trim() |> String.downcase()

    if normalized_section in @section_strings do
      String.capitalize(normalized_section)
    else
      section
      |> String.trim()
      |> String.capitalize()
    end
  end

  def section_label(section) when is_atom(section) do
    section
    |> Atom.to_string()
    |> String.capitalize()
  end

  @doc """
  Builds a changeset for a deck entry.
  """
  def changeset(entry, attrs) do
    entry
    |> cast(attrs, [:deck_id, :oracle_card_id, :catalog_print_id, :section, :quantity])
    |> validate_required([:deck_id, :oracle_card_id, :section, :quantity])
    |> validate_number(:quantity, greater_than: 0)
    |> foreign_key_constraint(:deck_id)
    |> foreign_key_constraint(:oracle_card_id)
    |> foreign_key_constraint(:catalog_print_id)
    |> check_constraint(:quantity, name: :deck_entries_quantity_must_be_positive)
    |> check_constraint(:section, name: :deck_entries_section_must_be_known)
    |> unique_constraint(:oracle_card_id,
      name: :deck_entries_deck_id_section_oracle_card_id_index,
      message: "has already been taken in that section"
    )
    |> unique_constraint(:catalog_print_id,
      name: :deck_entries_exact_print_unique_index,
      message: "has already been taken in that section"
    )
  end
end
