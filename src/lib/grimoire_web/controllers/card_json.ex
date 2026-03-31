defmodule GrimoireWeb.CardJSON do
  alias Grimoire.Collection.CardSummary
  alias Grimoire.Localization

  @doc """
  Renders a list of cards.
  """
  def index(%{cards: cards} = assigns) do
    locale = locale_from_assigns(assigns)
    %{data: for(card <- cards, do: data(card, locale))}
  end

  @doc """
  Renders a single card.
  """
  def show(%{card: card} = assigns) do
    %{data: data(card, locale_from_assigns(assigns))}
  end

  defp data(%CardSummary{} = card, locale) do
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
      unit_price_usd_display: currency_display(card.unit_price_usd, "USD", locale),
      estimated_value_usd: decimal_value(card.estimated_value_usd),
      estimated_value_usd_display: currency_display(card.estimated_value_usd, "USD", locale),
      valuation_status: valuation_status(card.valuation_status)
    }
  end

  defp decimal_value(nil), do: nil
  defp decimal_value(value), do: Decimal.to_string(value, :normal)

  defp valuation_status(nil), do: nil
  defp valuation_status(value) when is_atom(value), do: Atom.to_string(value)
  defp valuation_status(value), do: value

  defp currency_display(nil, _currency, _locale), do: nil

  defp currency_display(value, currency, locale),
    do: Localization.format_currency(value, currency, locale)

  defp locale_from_assigns(assigns) do
    Map.get(assigns, :current_locale) ||
      Map.get(assigns, :locale) ||
      Localization.default_locale()
  end
end
