defmodule GrimoireWeb.CardJSON do
  alias Grimoire.Collection.Card

  @doc """
  Renders a list of cards.
  """
  def index(%{cards: cards}) do
    %{data: for(card <- cards, do: data(card))}
  end

  @doc """
  Renders a single card.
  """
  def show(%{card: card}) do
    %{data: data(card)}
  end

  defp data(%Card{} = card) do
    %{
      id: card.id,
      catalog_print_id: card.catalog_print_id,
      game: card.game,
      name: card.name,
      set_code: card.set_code,
      collector_number: card.collector_number,
      quantity: card.quantity,
      condition: card.condition,
      notes: card.notes
    }
  end
end
