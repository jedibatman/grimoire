defmodule Grimoire.Decks.Simulation do
  @moduledoc """
  Deterministic mainboard composition model for bounded deck playtesting.

  The playtest model stays intentionally bounded:

  * only `mainboard` entries are included
  * opening hands assume seven cards on the play with no mulligans
  * mana-value access is a draw proxy, not castability or rules execution
  * Commander rules-engine execution is reported separately by the deck page
  """

  alias Decimal, as: D
  alias Grimoire.Catalog.CardPresentation
  alias Grimoire.Decks.{Deck, Entry}

  @opening_hand_size 7
  @early_turns 1..4
  @probability_scale 6
  @mana_value_order ["0", "1", "2", "3", "4", "5", "6+"]
  @section_priority %{mainboard: 0, sideboard: 1, maybeboard: 2}

  defstruct [
    :deck,
    library_entries: [],
    library_size: 0,
    expected_library_size: 0,
    library_gap: 0,
    opening_hand_sample_size: 0,
    land_count: 0,
    nonland_count: 0,
    type_line_unavailable_quantity: 0,
    mana_value_unavailable_quantity: 0,
    excluded_sections: [],
    excluded_section_quantity: 0,
    commander_rules_not_modeled: false,
    assumptions: %{},
    warnings: [],
    opening_hand_land_distribution: [],
    early_land_drop_odds: [],
    mana_value_access: []
  ]

  defmodule LibraryEntry do
    @moduledoc false

    defstruct [
      :entry,
      :name,
      :quantity,
      :type_line,
      :land?,
      :mana_value,
      :mana_value_bucket
    ]
  end

  @doc """
  Builds the deterministic, mainboard-only playtest read model for a preloaded deck.
  """
  def build(%Deck{} = deck) do
    with :ok <- ensure_entries_loaded(deck),
         :ok <- ensure_oracle_cards_loaded(deck.entries) do
      mainboard_entries = Enum.filter(deck.entries, &(&1.section == :mainboard))
      excluded_sections = summarize_excluded_sections(deck.entries)

      library_entries =
        mainboard_entries
        |> Enum.map(&build_library_entry/1)
        |> Enum.sort_by(&library_entry_sort_key/1)

      library_size = total_quantity(library_entries)
      expected_library_size = expected_library_size(deck.format)
      opening_hand_sample_size = min(@opening_hand_size, library_size)
      land_count = count_quantity(library_entries, &(&1.land? == true))
      nonland_count = count_quantity(library_entries, &(&1.land? == false))
      type_line_unavailable_quantity = count_quantity(library_entries, &is_nil(&1.land?))

      mana_value_unavailable_quantity =
        count_quantity(library_entries, &(&1.land? == false and is_nil(&1.mana_value)))

      excluded_section_quantity = Enum.reduce(excluded_sections, 0, &(&1.quantity + &2))
      commander_rules_not_modeled = commander_like_format?(deck.format)
      library_gap = max(expected_library_size - library_size, 0)

      simulation = %__MODULE__{
        deck: deck,
        library_entries: library_entries,
        library_size: library_size,
        expected_library_size: expected_library_size,
        library_gap: library_gap,
        opening_hand_sample_size: opening_hand_sample_size,
        land_count: land_count,
        nonland_count: nonland_count,
        type_line_unavailable_quantity: type_line_unavailable_quantity,
        mana_value_unavailable_quantity: mana_value_unavailable_quantity,
        excluded_sections: excluded_sections,
        excluded_section_quantity: excluded_section_quantity,
        commander_rules_not_modeled: commander_rules_not_modeled,
        assumptions: assumptions(excluded_sections, opening_hand_sample_size),
        opening_hand_land_distribution:
          opening_hand_land_distribution(
            library_size,
            land_count,
            type_line_unavailable_quantity,
            opening_hand_sample_size
          ),
        early_land_drop_odds:
          early_land_drop_odds(library_size, land_count, type_line_unavailable_quantity),
        mana_value_access:
          mana_value_access(library_entries, library_size, opening_hand_sample_size),
        warnings: []
      }

      {:ok, %{simulation | warnings: warnings(simulation)}}
    end
  end

  defp ensure_entries_loaded(%Deck{entries: entries}) when is_list(entries), do: :ok
  defp ensure_entries_loaded(_deck), do: {:error, :unavailable_input}

  defp ensure_oracle_cards_loaded(entries) do
    if Enum.all?(entries, &(Ecto.assoc_loaded?(&1.oracle_card) and not is_nil(&1.oracle_card))) do
      :ok
    else
      {:error, :unavailable_input}
    end
  end

  defp summarize_excluded_sections(entries) do
    entries
    |> Enum.reject(&(&1.section == :mainboard))
    |> Enum.group_by(& &1.section)
    |> Enum.sort_by(fn {section, _entries} -> section_priority(section) end)
    |> Enum.map(fn {section, section_entries} ->
      %{section: section, quantity: total_quantity(section_entries)}
    end)
  end

  defp build_library_entry(%Entry{} = entry) do
    type_line = normalize_optional_text(CardPresentation.type_line(entry.oracle_card))
    land? = classify_land(type_line)

    mana_value =
      if land? == false, do: normalize_mana_value(CardPresentation.mana_value(entry.oracle_card))

    %LibraryEntry{
      entry: entry,
      name: entry.oracle_card.name,
      quantity: normalize_quantity(entry.quantity),
      type_line: type_line,
      land?: land?,
      mana_value: mana_value,
      mana_value_bucket: mana_value_bucket(mana_value)
    }
  end

  defp opening_hand_land_distribution(
         _library_size,
         _land_count,
         _type_line_unavailable_quantity,
         0
       ),
       do: []

  defp opening_hand_land_distribution(
         _library_size,
         _land_count,
         type_line_unavailable_quantity,
         _sample_size
       )
       when type_line_unavailable_quantity > 0,
       do: []

  defp opening_hand_land_distribution(
         library_size,
         land_count,
         _type_line_unavailable_quantity,
         sample_size
       ) do
    Enum.map(0..sample_size, fn lands ->
      %{
        lands: lands,
        cards_seen: sample_size,
        probability: probability_exact(library_size, land_count, sample_size, lands)
      }
    end)
  end

  defp early_land_drop_odds(library_size, _land_count, _type_line_unavailable_quantity)
       when library_size == 0,
       do: []

  defp early_land_drop_odds(_library_size, _land_count, type_line_unavailable_quantity)
       when type_line_unavailable_quantity > 0,
       do: []

  defp early_land_drop_odds(library_size, land_count, _type_line_unavailable_quantity) do
    Enum.map(@early_turns, fn turn ->
      cards_seen = min(@opening_hand_size + turn - 1, library_size)

      %{
        turn: turn,
        cards_seen: cards_seen,
        required_lands: turn,
        probability: probability_at_least(library_size, land_count, cards_seen, turn)
      }
    end)
  end

  defp mana_value_access(_library_entries, 0, _opening_hand_sample_size), do: []

  defp mana_value_access(library_entries, library_size, opening_hand_sample_size) do
    turn_four_cards_seen = min(@opening_hand_size + 3, library_size)

    library_entries
    |> Enum.filter(&(&1.land? == false and is_binary(&1.mana_value_bucket)))
    |> Enum.group_by(& &1.mana_value_bucket)
    |> Enum.map(fn {mana_value_bucket, bucket_entries} ->
      quantity = total_quantity(bucket_entries)

      %{
        mana_value_bucket: mana_value_bucket,
        quantity: quantity,
        opening_hand_cards_seen: opening_hand_sample_size,
        opening_hand_probability:
          probability_at_least(library_size, quantity, opening_hand_sample_size, 1),
        turn_four_cards_seen: turn_four_cards_seen,
        turn_four_probability:
          probability_at_least(library_size, quantity, turn_four_cards_seen, 1)
      }
    end)
    |> Enum.sort_by(&mana_value_order_index(&1.mana_value_bucket))
  end

  defp warnings(%__MODULE__{} = simulation) do
    []
    |> maybe_add_excluded_sections_warning(simulation)
    |> maybe_add_commander_warning(simulation)
    |> maybe_add_undersized_library_warning(simulation)
    |> maybe_add_empty_library_warning(simulation)
    |> maybe_add_type_line_warning(simulation)
    |> maybe_add_mana_value_warning(simulation)
  end

  defp maybe_add_excluded_sections_warning(warnings, %__MODULE__{excluded_section_quantity: 0}),
    do: warnings

  defp maybe_add_excluded_sections_warning(
         warnings,
         %__MODULE__{excluded_sections: excluded_sections, excluded_section_quantity: quantity}
       ) do
    sections =
      excluded_sections
      |> Enum.map_join(", ", &Entry.section_label(&1.section))

    warning = %{
      code: :excluded_sections,
      quantity: quantity,
      sections: excluded_sections,
      message:
        "Excluded #{pluralize(quantity, "copy", "copies")} from #{sections} because deck playtesting stays mainboard only."
    }

    warnings ++ [warning]
  end

  defp maybe_add_commander_warning(
         warnings,
         %__MODULE__{deck: %{format: format}, commander_rules_not_modeled: true}
       ) do
    warning = %{
      code: :commander_rules_not_modeled,
      quantity: 1,
      format: format,
      message:
        "#{format_label(format)} rules-engine runs require construction validation, catalog readiness, banlist provenance, and explicit card capabilities before this deck can be simulated."
    }

    warnings ++ [warning]
  end

  defp maybe_add_commander_warning(warnings, _simulation), do: warnings

  defp maybe_add_undersized_library_warning(warnings, %__MODULE__{library_gap: 0}), do: warnings

  defp maybe_add_undersized_library_warning(
         warnings,
         %__MODULE__{
           expected_library_size: expected_library_size,
           library_size: library_size,
           library_gap: quantity
         }
       ) do
    warning = %{
      code: :undersized_library,
      quantity: quantity,
      expected_library_size: expected_library_size,
      actual_library_size: library_size,
      message:
        "Mainboard has #{library_size} copies, leaving a #{quantity}-card gap against the expected #{expected_library_size}-card library."
    }

    warnings ++ [warning]
  end

  defp maybe_add_empty_library_warning(warnings, %__MODULE__{library_size: 0}) do
    warning = %{
      code: :empty_library,
      quantity: 0,
      message: "No mainboard copies are available to playtest."
    }

    warnings ++ [warning]
  end

  defp maybe_add_empty_library_warning(warnings, _simulation), do: warnings

  defp maybe_add_type_line_warning(warnings, %__MODULE__{type_line_unavailable_quantity: 0}),
    do: warnings

  defp maybe_add_type_line_warning(warnings, %__MODULE__{type_line_unavailable_quantity: quantity}) do
    warning = %{
      code: :type_line_unavailable,
      quantity: quantity,
      message:
        "#{pluralize(quantity, "copy", "copies")} have no usable type line in the current catalog payload, so land classification stays unavailable."
    }

    warnings ++ [warning]
  end

  defp maybe_add_mana_value_warning(warnings, %__MODULE__{mana_value_unavailable_quantity: 0}),
    do: warnings

  defp maybe_add_mana_value_warning(warnings, %__MODULE__{
         mana_value_unavailable_quantity: quantity
       }) do
    warning = %{
      code: :mana_value_unavailable,
      quantity: quantity,
      message:
        "#{pluralize(quantity, "copy", "copies")} have no mana value in the current catalog payload, so mana-value access stays partial."
    }

    warnings ++ [warning]
  end

  defp assumptions(excluded_sections, opening_hand_sample_size) do
    %{
      included_sections: [:mainboard],
      excluded_sections: excluded_sections,
      opening_hand_size: @opening_hand_size,
      opening_hand_sample_size: opening_hand_sample_size,
      play_pattern: :on_the_play,
      mulligans: :not_modeled,
      land_drop_window: Enum.to_list(@early_turns),
      mana_value_access: :draw_proxy_only,
      castability: :not_modeled,
      commander_rules: :readiness_checked_separately,
      rules_text: :ignored
    }
  end

  defp probability_exact(population_size, success_count, sample_size, hits) do
    population_size
    |> hypergeometric_probability(success_count, sample_size, hits)
    |> round_probability()
  end

  defp probability_at_least(_population_size, _success_count, 0, required_hits)
       when required_hits > 0,
       do: D.new("0")

  defp probability_at_least(population_size, success_count, sample_size, required_hits) do
    max_hits = min(success_count, sample_size)

    if required_hits > max_hits do
      D.new("0")
    else
      required_hits..max_hits
      |> Enum.reduce(D.new("0"), fn hits, total ->
        D.add(
          total,
          hypergeometric_probability(population_size, success_count, sample_size, hits)
        )
      end)
      |> round_probability()
    end
  end

  defp hypergeometric_probability(population_size, success_count, sample_size, hits)
       when population_size < 0 or success_count < 0 or sample_size < 0 or hits < 0,
       do: D.new("0")

  defp hypergeometric_probability(population_size, _success_count, sample_size, _hits)
       when sample_size > population_size,
       do: D.new("0")

  defp hypergeometric_probability(_population_size, success_count, _sample_size, hits)
       when hits > success_count,
       do: D.new("0")

  defp hypergeometric_probability(_population_size, _success_count, sample_size, hits)
       when hits > sample_size,
       do: D.new("0")

  defp hypergeometric_probability(population_size, success_count, sample_size, hits) do
    total_combinations = combination(population_size, sample_size)

    if total_combinations == 0 do
      D.new("0")
    else
      successful_combinations =
        combination(success_count, hits) *
          combination(population_size - success_count, sample_size - hits)

      D.div(D.new(successful_combinations), D.new(total_combinations))
    end
  end

  defp combination(_population_size, selection_size)
       when selection_size < 0,
       do: 0

  defp combination(population_size, selection_size)
       when selection_size > population_size,
       do: 0

  defp combination(_population_size, 0), do: 1
  defp combination(population_size, selection_size) when selection_size == population_size, do: 1

  defp combination(population_size, selection_size) do
    selection_size = min(selection_size, population_size - selection_size)

    Enum.reduce(1..selection_size, 1, fn index, acc ->
      div(acc * (population_size - selection_size + index), index)
    end)
  end

  defp round_probability(%D{} = probability), do: D.round(probability, @probability_scale)

  defp count_quantity(entries, predicate) do
    Enum.reduce(entries, 0, fn entry, total ->
      if predicate.(entry), do: total + normalize_quantity(entry.quantity), else: total
    end)
  end

  defp total_quantity(entries) do
    Enum.reduce(entries, 0, fn entry, total -> total + normalize_quantity(entry.quantity) end)
  end

  defp library_entry_sort_key(%LibraryEntry{entry: entry, name: name}) do
    {
      String.downcase(name || ""),
      entry.inserted_at || ~U[0001-01-01 00:00:00Z],
      entry.id
    }
  end

  defp mana_value_order_index(bucket),
    do: Enum.find_index(@mana_value_order, &(&1 == bucket)) || 999

  defp mana_value_bucket(nil), do: nil
  defp mana_value_bucket(value) when value >= 6, do: "6+"
  defp mana_value_bucket(value), do: Integer.to_string(value)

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

  defp normalize_quantity(value) when is_integer(value) and value > 0, do: value
  defp normalize_quantity(_value), do: 0

  defp classify_land(type_line) when is_binary(type_line) do
    if Regex.match?(~r/\bLand\b/u, type_line), do: true, else: false
  end

  defp classify_land(_type_line), do: nil

  defp normalize_optional_text(value) when is_binary(value) do
    value
    |> String.trim()
    |> case do
      "" -> nil
      normalized -> normalized
    end
  end

  defp normalize_optional_text(_value), do: nil

  defp expected_library_size(:commander), do: 100
  defp expected_library_size(_format), do: 60

  defp commander_like_format?(format), do: format in [:commander, :brawl, :oathbreaker]

  defp section_priority(section), do: Map.get(@section_priority, section, 99)

  defp format_label(:oathbreaker), do: "Oathbreaker"

  defp format_label(format) when is_atom(format) do
    format
    |> Atom.to_string()
    |> String.replace("_", " ")
    |> String.capitalize()
  end

  defp format_label(_format), do: "Deck"

  defp pluralize(1, singular, _plural), do: "1 #{singular}"
  defp pluralize(quantity, _singular, plural), do: "#{quantity} #{plural}"
end
