defmodule GrimoireWeb.CatalogJSON do
  @moduledoc """
  JSON serializers for the local MTG catalog.
  """

  alias Grimoire.Catalog.Card

  @doc """
  Renders paginated MTG catalog search results.
  """
  def index(%{result: result}) do
    %{
      data: Enum.map(result.entries, &summary/1),
      meta: %{
        page: result.page,
        page_size: result.page_size,
        total_entries: result.total_entries,
        total_pages: result.total_pages
      }
    }
  end

  @doc """
  Renders a single MTG catalog printing with related-print summaries.
  """
  def show(%{card: card, related_printings: related_printings}) do
    %{
      data:
        detail(card)
        |> Map.put(:related_printings, Enum.map(related_printings, &summary/1))
    }
  end

  defp summary(%Card{} = card) do
    %{
      id: card.id,
      oracle_id: card.oracle_id,
      name: card.name,
      face_names: card.face_names,
      set_code: card.set_code,
      set_name: card.set_name,
      collector_number: card.collector_number,
      released_at: card.released_at,
      layout: card.layout,
      rarity: card.rarity,
      image_uri: card.image_uri,
      scryfall_uri: card.scryfall_uri
    }
  end

  defp detail(%Card{} = card) do
    %{
      id: card.id,
      oracle_id: card.oracle_id,
      name: card.name,
      face_names: card.face_names,
      set_code: card.set_code,
      set_name: card.set_name,
      collector_number: card.collector_number,
      released_at: card.released_at,
      layout: card.layout,
      rarity: card.rarity,
      image_uri: card.image_uri,
      scryfall_uri: card.scryfall_uri,
      payload: card.payload
    }
  end
end
