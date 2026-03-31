defmodule Grimoire.CollectionFixtures do
  @moduledoc """
  This module defines test helpers for creating
  entities via the `Grimoire.Collection` context.
  """

  import Grimoire.CatalogFixtures

  @doc """
  Generate a manual card fixture for a non-MTG entry.
  """
  def card_fixture(scope, attrs \\ %{}) do
    attrs =
      Enum.into(attrs, %{
        collector_number: "some collector_number",
        condition: "near_mint",
        finish: "nonfoil",
        game: "pokemon",
        name: "some name",
        notes: "some notes",
        quantity: 42,
        set_code: "SVP"
      })

    {:ok, card} = Grimoire.Collection.create_card(scope, attrs)
    card
  end

  @doc """
  Generate a catalog-backed MTG card fixture.
  """
  def mtg_card_fixture(scope, attrs \\ %{}) do
    catalog_print =
      attrs[:catalog_print] ||
        attrs["catalog_print"] ||
        catalog_print_fixture()

    attrs =
      attrs
      |> Enum.into(%{
        catalog_print_id: catalog_print.id,
        quantity: 2,
        finish: "nonfoil",
        condition: "near_mint",
        notes: "catalog-backed"
      })
      |> Map.delete(:catalog_print)
      |> Map.delete("catalog_print")

    {:ok, card} = Grimoire.Collection.create_card(scope, attrs)
    card
  end
end
