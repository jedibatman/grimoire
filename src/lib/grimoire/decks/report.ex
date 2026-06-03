defmodule Grimoire.Decks.Report do
  @moduledoc """
  Current-state ownership and analytics read model for a deck.

  The report stays concept-first like deck entries themselves, but it joins in two
  current-state inputs at read time:

  * owned collection copies grouped by `catalog_prints.oracle_card_id`
  * one explicit display-print USD price anchor per Oracle card

  Ownership is allocated deterministically across duplicate Oracle-card entries by
  section priority (`mainboard`, `sideboard`, `maybeboard`) so the same owned
  copies are never counted twice.
  """

  alias Decimal, as: D
  alias Grimoire.Catalog.{CardPresentation, Print}
  alias Grimoire.Decks.{Deck, Entry}

  @zero D.new("0")
  @curve_labels ["0", "1", "2", "3", "4", "5", "6+"]
  @legality_status_order ["legal", "not_legal", "restricted", "banned", "unavailable"]
  @section_priority %{mainboard: 0, sideboard: 1, maybeboard: 2}
  @color_rows [
    %{symbol: "W", label: "White"},
    %{symbol: "U", label: "Blue"},
    %{symbol: "B", label: "Black"},
    %{symbol: "R", label: "Red"},
    %{symbol: "G", label: "Green"},
    %{symbol: "C", label: "Colorless"}
  ]

  defstruct [
    :deck,
    entries: [],
    total_required_quantity: 0,
    total_owned_quantity: 0,
    total_missing_quantity: 0,
    current_value_usd: @zero,
    missing_value_usd: @zero,
    owned_quantity_without_price: 0,
    missing_quantity_without_price: 0,
    price_anchor_unavailable_entry_count: 0,
    curve_buckets: [],
    curve_unavailable_quantity: 0,
    color_totals: [],
    color_unavailable_quantity: 0,
    legality: %{
      format: nil,
      label: nil,
      statuses: []
    }
  ]

  defmodule EntryReport do
    @moduledoc false

    defstruct [
      :entry,
      :display_print,
      :required_quantity,
      :owned_quantity,
      :missing_quantity,
      :unit_price_usd,
      :owned_value_usd,
      :missing_value_usd,
      :mana_value,
      :curve_bucket,
      :color_identity,
      :format_legality_status,
      :format_legality_label
    ]
  end

  @doc """
  Builds a current-state deck report from a preloaded deck plus batched ownership
  and display-print maps.
  """
  def build(%Deck{} = deck, opts \\ []) do
    owned_quantities_by_oracle_id =
      Keyword.get(opts, :owned_quantities_by_oracle_id, %{})
      |> normalize_owned_quantities()

    display_prints_by_oracle_id = Keyword.get(opts, :display_prints_by_oracle_id, %{})

    entry_reports =
      deck.entries
      |> group_entries_by_oracle_id()
      |> Enum.flat_map(fn {oracle_card_id, entries} ->
        allocate_owned_quantities(
          entries,
          Map.get(owned_quantities_by_oracle_id, oracle_card_id, 0),
          Map.get(display_prints_by_oracle_id, oracle_card_id),
          deck.format
        )
      end)
      |> Enum.sort_by(&entry_sort_key/1)

    aggregate_report(deck, entry_reports)
  end

  defp group_entries_by_oracle_id(entries) do
    entries
    |> Enum.group_by(& &1.oracle_card_id)
    |> Enum.sort_by(fn {oracle_card_id, entries} ->
      {oracle_card_name(entries), oracle_card_id}
    end)
  end

  defp oracle_card_name([%Entry{oracle_card: %{name: name}} | _entries]) when is_binary(name) do
    String.downcase(name)
  end

  defp oracle_card_name(_entries), do: ""

  defp allocate_owned_quantities(entries, owned_quantity, display_print, deck_format) do
    entries
    |> Enum.sort_by(&entry_priority_sort_key/1)
    |> Enum.map_reduce(max(owned_quantity, 0), fn entry, remaining_owned_quantity ->
      entry_report =
        build_entry_report(entry, remaining_owned_quantity, display_print, deck_format)

      {entry_report, max(remaining_owned_quantity - entry.quantity, 0)}
    end)
    |> elem(0)
  end

  defp build_entry_report(%Entry{} = entry, remaining_owned_quantity, display_print, deck_format) do
    display_print = entry_display_print(entry, display_print)
    required_quantity = max(entry.quantity || 0, 0)
    owned_quantity = min(required_quantity, max(remaining_owned_quantity, 0))
    missing_quantity = max(required_quantity - owned_quantity, 0)
    unit_price_usd = unit_price_anchor_usd(display_print)
    color_identity = normalize_color_identity(CardPresentation.color_identity(entry.oracle_card))
    mana_value = normalize_mana_value(CardPresentation.mana_value(entry.oracle_card))
    curve_bucket = curve_bucket(mana_value)
    legality_status = legality_status(entry.oracle_card, deck_format)

    %EntryReport{
      entry: entry,
      display_print: display_print,
      required_quantity: required_quantity,
      owned_quantity: owned_quantity,
      missing_quantity: missing_quantity,
      unit_price_usd: unit_price_usd,
      owned_value_usd: extended_value(unit_price_usd, owned_quantity),
      missing_value_usd: extended_value(unit_price_usd, missing_quantity),
      mana_value: mana_value,
      curve_bucket: curve_bucket,
      color_identity: color_identity,
      format_legality_status: legality_status,
      format_legality_label: legality_label(legality_status)
    }
  end

  defp entry_display_print(%Entry{catalog_print: %Print{} = catalog_print}, _fallback),
    do: catalog_print

  defp entry_display_print(%Entry{}, fallback), do: fallback

  defp aggregate_report(%Deck{} = deck, entry_reports) do
    totals =
      Enum.reduce(entry_reports, initial_totals(deck.format), fn entry_report, totals ->
        totals
        |> Map.update!(:total_required_quantity, &(&1 + entry_report.required_quantity))
        |> Map.update!(:total_owned_quantity, &(&1 + entry_report.owned_quantity))
        |> Map.update!(:total_missing_quantity, &(&1 + entry_report.missing_quantity))
        |> Map.update!(:current_value_usd, &sum_decimal(&1, entry_report.owned_value_usd))
        |> Map.update!(:missing_value_usd, &sum_decimal(&1, entry_report.missing_value_usd))
        |> maybe_track_missing_price(entry_report)
        |> update_curve(entry_report)
        |> update_colors(entry_report)
        |> update_legality(entry_report)
      end)

    %__MODULE__{
      deck: deck,
      entries: entry_reports,
      total_required_quantity: totals.total_required_quantity,
      total_owned_quantity: totals.total_owned_quantity,
      total_missing_quantity: totals.total_missing_quantity,
      current_value_usd: totals.current_value_usd,
      missing_value_usd: totals.missing_value_usd,
      owned_quantity_without_price: totals.owned_quantity_without_price,
      missing_quantity_without_price: totals.missing_quantity_without_price,
      price_anchor_unavailable_entry_count: totals.price_anchor_unavailable_entry_count,
      curve_buckets: curve_rows(totals.curve_buckets),
      curve_unavailable_quantity: totals.curve_unavailable_quantity,
      color_totals: color_rows(totals.color_totals),
      color_unavailable_quantity: totals.color_unavailable_quantity,
      legality: %{
        format: deck.format,
        label: format_label(deck.format),
        statuses: legality_rows(totals.legality_counts)
      }
    }
  end

  defp initial_totals(deck_format) do
    %{
      total_required_quantity: 0,
      total_owned_quantity: 0,
      total_missing_quantity: 0,
      current_value_usd: @zero,
      missing_value_usd: @zero,
      owned_quantity_without_price: 0,
      missing_quantity_without_price: 0,
      price_anchor_unavailable_entry_count: 0,
      curve_buckets: Map.new(@curve_labels, &{&1, 0}),
      curve_unavailable_quantity: 0,
      color_totals: Map.new(@color_rows, &{&1.symbol, 0}),
      color_unavailable_quantity: 0,
      legality_counts:
        Map.new(@legality_status_order, &{&1, 0})
        |> Map.put_new("unavailable", 0)
        |> Map.put(:format, deck_format)
    }
  end

  defp maybe_track_missing_price(totals, %EntryReport{unit_price_usd: %D{}}), do: totals

  defp maybe_track_missing_price(totals, %EntryReport{} = entry_report) do
    totals
    |> Map.update!(:owned_quantity_without_price, &(&1 + entry_report.owned_quantity))
    |> Map.update!(:missing_quantity_without_price, &(&1 + entry_report.missing_quantity))
    |> Map.update!(:price_anchor_unavailable_entry_count, &(&1 + 1))
  end

  defp update_curve(totals, %EntryReport{curve_bucket: nil, required_quantity: quantity}) do
    Map.update!(totals, :curve_unavailable_quantity, &(&1 + quantity))
  end

  defp update_curve(totals, %EntryReport{curve_bucket: bucket, required_quantity: quantity}) do
    update_in(totals, [:curve_buckets, bucket], &(&1 + quantity))
  end

  defp update_colors(totals, %EntryReport{color_identity: [], required_quantity: quantity}) do
    Map.update!(totals, :color_unavailable_quantity, &(&1 + quantity))
  end

  defp update_colors(totals, %EntryReport{color_identity: colors, required_quantity: quantity}) do
    Enum.reduce(colors, totals, fn color, acc ->
      update_in(acc, [:color_totals, color], &(&1 + quantity))
    end)
  end

  defp update_legality(totals, %EntryReport{
         format_legality_status: status,
         required_quantity: quantity
       }) do
    update_in(totals, [:legality_counts, status], &(&1 + quantity))
  end

  defp curve_rows(curve_buckets) do
    Enum.map(@curve_labels, fn label ->
      %{label: label, quantity: Map.get(curve_buckets, label, 0)}
    end)
  end

  defp color_rows(color_totals) do
    Enum.map(@color_rows, fn %{symbol: symbol, label: label} ->
      %{symbol: symbol, label: label, quantity: Map.get(color_totals, symbol, 0)}
    end)
  end

  defp legality_rows(legality_counts) do
    Enum.map(@legality_status_order, fn status ->
      %{
        status: status,
        label: legality_label(status),
        quantity: Map.get(legality_counts, status, 0)
      }
    end)
  end

  defp entry_sort_key(%EntryReport{entry: entry}) do
    {
      section_priority(entry.section),
      String.downcase(entry.oracle_card.name || ""),
      entry.inserted_at || ~U[0001-01-01 00:00:00Z],
      entry.id
    }
  end

  defp entry_priority_sort_key(%Entry{} = entry) do
    {
      section_priority(entry.section),
      entry.inserted_at || ~U[0001-01-01 00:00:00Z],
      entry.id
    }
  end

  defp section_priority(section), do: Map.get(@section_priority, section, 99)

  defp normalize_owned_quantities(map) when is_map(map) do
    Enum.reduce(map, %{}, fn {oracle_card_id, quantity}, acc ->
      quantity = normalize_integer(quantity)
      Map.update(acc, oracle_card_id, quantity, &(&1 + quantity))
    end)
  end

  defp normalize_owned_quantities(rows) when is_list(rows) do
    Enum.reduce(rows, %{}, fn row, acc ->
      oracle_card_id = Map.get(row, :oracle_card_id) || Map.get(row, "oracle_card_id")
      quantity = Map.get(row, :owned_quantity) || Map.get(row, "owned_quantity")
      quantity = normalize_integer(quantity)

      if is_binary(oracle_card_id) do
        Map.update(acc, oracle_card_id, quantity, &(&1 + quantity))
      else
        acc
      end
    end)
  end

  defp normalize_owned_quantities(_other), do: %{}

  defp normalize_integer(value) when is_integer(value), do: value
  defp normalize_integer(value) when is_float(value), do: trunc(value)

  defp normalize_integer(%Decimal{} = value) do
    value
    |> Decimal.to_integer()
  rescue
    _error -> 0
  end

  defp normalize_integer(value) when is_binary(value) do
    case Integer.parse(String.trim(value)) do
      {parsed, ""} -> parsed
      _ -> 0
    end
  end

  defp normalize_integer(_value), do: 0

  defp unit_price_anchor_usd(%Print{price_usd: %D{} = price_usd}), do: price_usd
  defp unit_price_anchor_usd(_display_print), do: nil

  defp normalize_mana_value(nil), do: nil
  defp normalize_mana_value(value) when is_integer(value) and value >= 0, do: value
  defp normalize_mana_value(value) when is_float(value) and value >= 0, do: trunc(value)

  defp normalize_mana_value(%D{} = value) do
    value
    |> D.to_integer()
    |> normalize_mana_value()
  rescue
    _error -> nil
  end

  defp normalize_mana_value(_value), do: nil

  defp curve_bucket(nil), do: nil
  defp curve_bucket(value) when value >= 6, do: "6+"
  defp curve_bucket(value), do: Integer.to_string(value)

  defp normalize_color_identity(colors) when is_list(colors) do
    normalized_colors =
      colors
      |> Enum.map(&normalize_color/1)
      |> Enum.reject(&is_nil/1)
      |> Enum.uniq()

    cond do
      colors == [] -> ["C"]
      normalized_colors == [] -> []
      true -> normalized_colors
    end
  end

  defp normalize_color_identity(_colors), do: []

  defp normalize_color(color) when color in ["W", "U", "B", "R", "G"], do: color
  defp normalize_color(_color), do: nil

  defp legality_status(%{payload: %{"legalities" => legalities}}, deck_format)
       when is_map(legalities) do
    deck_format
    |> format_key()
    |> case do
      nil -> "unavailable"
      format_key -> legality_status_value(Map.get(legalities, format_key))
    end
  end

  defp legality_status(_oracle_card, _deck_format), do: "unavailable"

  defp legality_status_value("legal"), do: "legal"
  defp legality_status_value("not_legal"), do: "not_legal"
  defp legality_status_value("restricted"), do: "restricted"
  defp legality_status_value("banned"), do: "banned"
  defp legality_status_value(_value), do: "unavailable"

  defp legality_label("legal"), do: "Legal"
  defp legality_label("not_legal"), do: "Not legal"
  defp legality_label("restricted"), do: "Restricted"
  defp legality_label("banned"), do: "Banned"
  defp legality_label("unavailable"), do: "Unavailable"
  defp legality_label(_status), do: "Unavailable"

  defp format_key(format) when is_atom(format), do: Atom.to_string(format)
  defp format_key(_format), do: nil

  defp format_label(:oathbreaker), do: "Oathbreaker"

  defp format_label(format) when is_atom(format) do
    format
    |> Atom.to_string()
    |> String.replace("_", " ")
    |> String.capitalize()
  end

  defp extended_value(%D{} = unit_price, quantity) when is_integer(quantity) and quantity > 0 do
    D.mult(unit_price, D.new(quantity))
  end

  defp extended_value(%D{}, _quantity), do: @zero
  defp extended_value(_unit_price, _quantity), do: nil

  defp sum_decimal(%D{} = total, %D{} = value), do: D.add(total, value)
  defp sum_decimal(%D{} = total, _value), do: total
end
