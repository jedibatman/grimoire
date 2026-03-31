defmodule GrimoireWeb.CardJSON do
  alias Grimoire.Collection.CardSummary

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

  defp data(%CardSummary{} = card) do
    %{
      id: card.id,
      catalog_print_id: card.catalog_print_id,
      game: card.game,
      name: card.name,
      set_code: card.set_code,
      collector_number: card.collector_number,
      copy_count: card.copy_count,
      quantity: card.quantity,
      finish: card.finish,
      condition: card.condition,
      notes: card.notes,
      unit_price_usd: decimal_value(card.unit_price_usd),
      estimated_value_usd: decimal_value(card.estimated_value_usd),
      valuation_status: valuation_status(card.valuation_status)
    }
  end

  defp decimal_value(nil), do: nil
  defp decimal_value(value), do: Decimal.to_string(value, :normal)

  defp valuation_status(nil), do: nil
  defp valuation_status(value) when is_atom(value), do: Atom.to_string(value)
  defp valuation_status(value), do: value
end
