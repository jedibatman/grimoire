defmodule GrimoireWeb.CatalogJSON do
  @moduledoc """
  JSON serializers for the local MTG catalog.
  """

  alias Grimoire.Catalog.{CardPresentation, OracleCard, Print}
  alias Grimoire.Localization

  @doc """
  Renders paginated MTG Oracle-card search results.
  """
  def index(%{result: result} = assigns) do
    locale = locale_from_assigns(assigns)

    %{
      data: Enum.map(result.entries, &oracle_summary(&1, locale)),
      meta: %{
        page: result.page,
        page_size: result.page_size,
        total_entries: result.total_entries,
        total_pages: result.total_pages,
        has_more: result.has_more,
        next_page: result.next_page,
        mode: Atom.to_string(result.mode)
      }
    }
  end

  @doc """
  Renders a single MTG Oracle card.
  """
  def show(%{oracle_card: oracle_card} = assigns) do
    %{data: oracle_detail(oracle_card, locale_from_assigns(assigns))}
  end

  @doc """
  Renders local MTG print families for a single Oracle card.
  """
  def prints(%{oracle_card: oracle_card, grouped_prints: grouped_prints} = assigns) do
    locale = locale_from_assigns(assigns)

    %{
      data: %{
        oracle_card_id: oracle_card.id,
        featured_print_id: oracle_card.featured_print_id,
        print_families: Enum.map(grouped_prints.print_families, &print_family(&1, locale)),
        special_prints: Enum.map(grouped_prints.special_prints, &print_summary(&1, locale))
      }
    }
  end

  @doc """
  Renders a single MTG print.
  """
  def print_show(%{print: print} = assigns) do
    %{data: print_detail(print, locale_from_assigns(assigns))}
  end

  defp oracle_summary(%OracleCard{} = oracle_card, locale) do
    display_print = oracle_card.display_print
    display_record = display_print || oracle_card

    %{
      id: oracle_card.id,
      name: oracle_card.name,
      face_names: oracle_card.face_names,
      print_count: oracle_card.print_count,
      standard_family_print_count: oracle_card.standard_family_print_count,
      featured_print_id: oracle_card.featured_print_id,
      display_print_id: display_print && display_print.id,
      display_print: display_print && print_summary(display_print, locale),
      image_uri: CardPresentation.image_uri(display_record),
      thumbnail_uri: CardPresentation.thumbnail_uri(display_record),
      scryfall_uri: featured_scryfall_uri(display_record),
      mana_cost: CardPresentation.mana_cost(oracle_card),
      mana_symbols: CardPresentation.mana_symbols(oracle_card),
      type_line: CardPresentation.type_line(oracle_card),
      oracle_text: oracle_text_value(oracle_card),
      oracle_text_segments: CardPresentation.oracle_text_segments(oracle_card),
      oracle_text_lines: CardPresentation.oracle_text_lines(oracle_card),
      keywords: CardPresentation.keywords(oracle_card),
      color_identity: CardPresentation.color_identity(oracle_card),
      color_identity_symbols: CardPresentation.color_identity_symbols(oracle_card),
      released_at: CardPresentation.release_date(display_record),
      released_at_display: date_display(CardPresentation.release_date(display_record), locale),
      is_released: CardPresentation.released?(display_record),
      release_status: release_status(display_record),
      face_count: CardPresentation.face_count(oracle_card),
      card_faces: card_faces_json(oracle_card)
    }
  end

  defp oracle_detail(%OracleCard{} = oracle_card, locale) do
    %{
      id: oracle_card.id,
      name: oracle_card.name,
      face_names: oracle_card.face_names,
      print_count: oracle_card.print_count,
      standard_family_print_count: oracle_card.standard_family_print_count,
      featured_print_id: oracle_card.featured_print_id,
      image_uri: featured_image_uri(oracle_card),
      thumbnail_uri: featured_thumbnail_uri(oracle_card),
      scryfall_uri: featured_scryfall_uri(oracle_card),
      mana_cost: CardPresentation.mana_cost(oracle_card),
      mana_symbols: CardPresentation.mana_symbols(oracle_card),
      type_line: CardPresentation.type_line(oracle_card),
      oracle_text: oracle_text_value(oracle_card),
      oracle_text_segments: CardPresentation.oracle_text_segments(oracle_card),
      oracle_text_lines: CardPresentation.oracle_text_lines(oracle_card),
      keywords: CardPresentation.keywords(oracle_card),
      color_identity: CardPresentation.color_identity(oracle_card),
      color_identity_symbols: CardPresentation.color_identity_symbols(oracle_card),
      released_at: CardPresentation.release_date(oracle_card),
      released_at_display: date_display(CardPresentation.release_date(oracle_card), locale),
      is_released: CardPresentation.released?(oracle_card),
      release_status: release_status(oracle_card),
      legalities: CardPresentation.legality_rows(oracle_card),
      face_count: CardPresentation.face_count(oracle_card),
      card_faces: card_faces_json(oracle_card),
      payload: oracle_card.payload
    }
  end

  defp print_summary(%Print{} = print, locale) do
    %{
      id: print.id,
      oracle_card_id: print.oracle_card_id,
      name: print.name,
      face_names: print.face_names,
      set_code: print.set_code,
      set_name: print.set_name,
      collector_number: print.collector_number,
      released_at: print.released_at,
      released_at_display: date_display(print.released_at, locale),
      set_type: print.set_type,
      parent_set_code: print.parent_set_code,
      standard_release_root_code: print.standard_release_root_code,
      type_line: CardPresentation.type_line(print),
      mana_cost: CardPresentation.mana_cost(print),
      mana_symbols: CardPresentation.mana_symbols(print),
      color_identity_symbols: CardPresentation.color_identity_symbols(print),
      thumbnail_uri: print_thumbnail_uri(print),
      layout: print.layout,
      rarity: print.rarity,
      prices: market_prices_json(print),
      prices_display: market_prices_display_json(print, locale),
      available_finishes: CardPresentation.available_finishes(print),
      image_uri: print.image_uri,
      icon_svg_uri: print.icon_svg_uri,
      scryfall_uri: print.scryfall_uri,
      is_released: CardPresentation.released?(print),
      release_status: release_status(print),
      is_standard_family_print: print.is_standard_family_print,
      is_variation: print.is_variation,
      variation_of_print_id: print.variation_of_print_id,
      variation_root_print_id: print.variation_root_print_id,
      is_special_print: special_print?(print),
      treatment_labels: CardPresentation.treatment_labels(print),
      printed_text: CardPresentation.printed_text(print),
      flavor_text: CardPresentation.flavor_text(print),
      face_count: CardPresentation.face_count(print),
      card_faces: card_faces_json(print)
    }
  end

  defp print_detail(%Print{} = print, locale) do
    print
    |> print_summary(locale)
    |> Map.put(:purchase_links, CardPresentation.purchase_links(print))
    |> Map.put(:payload, print.payload)
  end

  defp featured_image_uri(record) do
    CardPresentation.image_uri(record)
  end

  defp featured_thumbnail_uri(record) do
    CardPresentation.thumbnail_uri(record)
  end

  defp featured_scryfall_uri(%{payload: payload}) when is_map(payload) do
    Map.get(payload, "scryfall_uri")
  end

  defp print_family(
         %{
           root_print_id: root_print_id,
           base_print: base_print,
           variations: variations
         },
         locale
       ) do
    %{
      root_print_id: root_print_id,
      base_print: print_summary(base_print, locale),
      variations: Enum.map(variations, &print_summary(&1, locale))
    }
  end

  defp print_thumbnail_uri(%Print{} = print) do
    CardPresentation.thumbnail_uri(print)
  end

  defp card_faces_json(record) do
    Enum.map(CardPresentation.card_faces(record), fn face ->
      %{
        index: face.index,
        name: face.name,
        mana_cost: face.mana_cost,
        mana_symbols: face.mana_symbols,
        type_line: face.type_line,
        oracle_text: face.oracle_text,
        oracle_text_lines: CardPresentation.oracle_text_lines(record, face.index),
        oracle_text_segments: CardPresentation.oracle_text_segments(record, face.index),
        image_uri: face.image_uri,
        modal_image_uri: face.modal_image_uri,
        thumbnail_uri: face.thumbnail_uri
      }
    end)
  end

  defp oracle_text_value(record) do
    record
    |> CardPresentation.oracle_text_paragraphs()
    |> Enum.join("\n")
  end

  defp special_print?(%Print{} = print) do
    set_name = print.set_name || ""

    print.set_type in ["memorabilia", "art_series"] or
      print.layout in ["art_series"] or String.contains?(String.downcase(set_name), "art series")
  end

  defp release_status(record) do
    if CardPresentation.released?(record), do: "released", else: "preview"
  end

  defp market_prices_json(print) do
    CardPresentation.market_prices(print)
    |> Enum.into(%{}, fn {key, value} -> {key, decimal_value(value)} end)
  end

  defp market_prices_display_json(print, locale) do
    print
    |> CardPresentation.market_prices()
    |> build_prices_display(locale)
  end

  defp build_prices_display(prices, locale) do
    prices
    |> display_price_groups()
    |> pick_display_price_group(locale)
    |> Enum.into(%{}, fn {key, value, currency} ->
      {key, Localization.format_currency(value, currency, locale)}
    end)
  end

  defp display_price_groups(prices) do
    [
      {"USD",
       [
         {:usd, prices.usd, "USD"},
         {:usd_foil, prices.usd_foil, "USD"},
         {:usd_etched, prices.usd_etched, "USD"}
       ]},
      {"EUR",
       [
         {:eur, prices.eur, "EUR"},
         {:eur_foil, prices.eur_foil, "EUR"}
       ]}
    ]
    |> Enum.map(fn {currency, rows} ->
      {currency, Enum.reject(rows, fn {_key, value, _currency} -> is_nil(value) end)}
    end)
    |> Enum.reject(fn {_currency, rows} -> rows == [] end)
  end

  defp pick_display_price_group(price_groups, locale) do
    available_currencies = Enum.map(price_groups, &elem(&1, 0))

    case Localization.preferred_currency(locale, available_currencies) do
      nil ->
        price_groups
        |> List.first()
        |> case do
          nil -> []
          {_currency, rows} -> rows
        end

      currency ->
        price_groups
        |> Enum.find_value([], fn
          {^currency, rows} -> rows
          _other -> nil
        end)
    end
  end

  defp date_display(nil, _locale), do: nil
  defp date_display(date, locale), do: Localization.format_date(date, locale)

  defp locale_from_assigns(assigns) do
    Map.get(assigns, :current_locale) ||
      Map.get(assigns, :locale) ||
      Localization.default_locale()
  end

  defp decimal_value(nil), do: nil
  defp decimal_value(value), do: Decimal.to_string(value, :normal)
end
