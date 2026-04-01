defmodule Grimoire.DeckFixtures do
  @moduledoc """
  Test helpers for the `Grimoire.Decks` context.
  """

  import Grimoire.CatalogFixtures

  alias Grimoire.Decks

  @doc """
  Creates a scoped deck fixture.
  """
  def deck_fixture(scope, attrs \\ %{}) do
    attrs =
      Enum.into(attrs, %{
        name: "Artifact Ramp",
        format: "commander",
        notes: "Ready for mainboard, sideboard, and maybeboard work."
      })

    {:ok, deck} = Decks.create_deck(scope, attrs)
    deck
  end

  @doc """
  Creates a scoped deck entry fixture.
  """
  def deck_entry_fixture(scope, attrs \\ %{}) do
    attrs = Map.new(attrs)
    deck = attrs[:deck] || attrs["deck"] || deck_fixture(scope)

    oracle_card =
      attrs[:oracle_card] ||
        attrs["oracle_card"] ||
        catalog_oracle_card_fixture(%{name: attrs[:name] || attrs["name"] || "Lightning Bolt"})

    entry_attrs =
      attrs
      |> Enum.into(%{
        oracle_card_id: oracle_card.id,
        section: "mainboard",
        quantity: 1
      })
      |> Map.delete(:deck)
      |> Map.delete("deck")
      |> Map.delete(:oracle_card)
      |> Map.delete("oracle_card")

    {:ok, entry} = Decks.add_or_update_entry(scope, deck, entry_attrs)
    entry
  end
end
