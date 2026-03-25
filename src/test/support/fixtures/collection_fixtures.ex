defmodule Grimoire.CollectionFixtures do
  @moduledoc """
  This module defines test helpers for creating
  entities via the `Grimoire.Collection` context.
  """

  @doc """
  Generate a card.
  """
  def card_fixture(scope, attrs \\ %{}) do
    attrs =
      Enum.into(attrs, %{
        collector_number: "some collector_number",
        condition: "near_mint",
        game: "mtg",
        name: "some name",
        notes: "some notes",
        quantity: 42,
        set_code: "lea"
      })

    {:ok, card} = Grimoire.Collection.create_card(scope, attrs)
    card
  end
end
