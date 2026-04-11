defmodule Grimoire.Recognition.ML.CatalogLabels do
  @moduledoc """
  Catalog-backed derivation helpers for recognition-ML manifests.
  """

  import Ecto.Query

  alias Grimoire.Catalog.{CardPresentation, OracleCard, Print}
  alias Grimoire.Recognition.ML.{LayoutFamilyMap, ReleaseCohort}
  alias Grimoire.Repo

  @top_level_type_allowlist ~w(artifact battle creature enchantment instant land planeswalker sorcery)

  @doc """
  Returns a layout inventory derived from local non-digital catalog prints.
  """
  def layout_inventory(opts \\ []) do
    from(print in Print,
      where: print.game == "mtg",
      group_by: print.layout,
      order_by: [asc: print.layout],
      select: %{
        layout: print.layout,
        sample_count: count(print.id),
        oracle_card_count: count(print.oracle_card_id, :distinct),
        set_count: count(print.set_code, :distinct)
      }
    )
    |> maybe_filter_frame_family(Keyword.get(opts, :frame_family))
    |> maybe_filter_released_after(Keyword.get(opts, :released_after))
    |> maybe_filter_released_before(Keyword.get(opts, :released_before))
    |> Repo.all()
    |> Enum.map(fn row ->
      Map.put(row, :layout_family, LayoutFamilyMap.classify(row.layout))
    end)
  end

  @doc """
  Builds derived-label rows for the given capture manifest rows.
  """
  def derive_labels_rows(captures) when is_list(captures) do
    print_index = load_print_index(captures)
    oracle_index = load_oracle_index(captures, print_index)

    Enum.map(captures, fn capture ->
      build_row(capture, print_index, oracle_index)
    end)
  end

  defp load_print_index(captures) do
    captures
    |> Enum.map(&Map.get(&1, "print_id"))
    |> Enum.reject(&is_nil/1)
    |> Enum.uniq()
    |> case do
      [] ->
        %{}

      ids ->
        from(print in Print, where: print.id in ^ids, preload: [:oracle_card])
        |> Repo.all()
        |> Map.new(&{&1.id, &1})
    end
  end

  defp load_oracle_index(captures, print_index) do
    capture_oracle_ids =
      captures
      |> Enum.map(&Map.get(&1, "oracle_card_id"))
      |> Enum.reject(&is_nil/1)

    print_oracle_ids =
      print_index
      |> Map.values()
      |> Enum.map(& &1.oracle_card_id)

    capture_oracle_ids
    |> Kernel.++(print_oracle_ids)
    |> Enum.uniq()
    |> case do
      [] ->
        %{}

      ids ->
        from(oracle in OracleCard, where: oracle.id in ^ids)
        |> Repo.all()
        |> Map.new(&{&1.id, &1})
    end
  end

  defp build_row(capture, print_index, oracle_index) do
    print = Map.get(print_index, Map.get(capture, "print_id"))
    oracle = resolve_oracle(print, capture, oracle_index)
    label_source = print || oracle
    title_text = card_field(label_source, &CardPresentation.face_name/1, "")
    mana_cost_text = card_field(label_source, &CardPresentation.mana_cost/1, nil)
    type_line_text = card_field(label_source, &CardPresentation.type_line/1, "")
    raw_layout = raw_layout_for(print, oracle)
    layout = normalized_layout(raw_layout, type_line_text)

    %{
      "capture_id" => Map.fetch!(capture, "capture_id"),
      "oracle_card_id" => capture_oracle_id(capture, oracle),
      "print_id" => capture_print_id(capture, print),
      "color_identity" => color_identity_for(oracle),
      "top_level_types" => top_level_types(type_line_text),
      "raw_layout" => raw_layout,
      "layout" => layout,
      "layout_family" => LayoutFamilyMap.classify(layout),
      "released_at" => iso_date(print && print.released_at),
      "frame_family" => frame_family_for(print),
      "face_count" => card_field(label_source, &CardPresentation.face_count/1, 1),
      "title_text" => title_text,
      "mana_cost_text" => blank_to_nil(mana_cost_text),
      "type_line_text" => type_line_text,
      "text_box_fingerprint" => text_box_fingerprint_for(label_source),
      "collector_number_text" => blank_to_nil(print && print.collector_number),
      "set_code_text" => blank_to_nil(print && String.downcase(print.set_code || "")),
      "negative_class" => negative_class_for(capture)
    }
  end

  defp resolve_oracle(%Print{oracle_card: %OracleCard{} = oracle_card}, _capture, _oracle_index),
    do: oracle_card

  defp resolve_oracle(%Print{oracle_card_id: oracle_card_id}, _capture, oracle_index),
    do: Map.get(oracle_index, oracle_card_id)

  defp resolve_oracle(nil, capture, oracle_index),
    do: Map.get(oracle_index, Map.get(capture, "oracle_card_id"))

  defp card_field(nil, _fun, default), do: default
  defp card_field(record, fun, _default), do: fun.(record)

  defp capture_oracle_id(capture, oracle),
    do: Map.get(capture, "oracle_card_id") || (oracle && oracle.id)

  defp capture_print_id(capture, print), do: Map.get(capture, "print_id") || (print && print.id)
  defp color_identity_for(nil), do: []
  defp color_identity_for(oracle), do: CardPresentation.color_identity(oracle)
  defp text_box_fingerprint_for(nil), do: []
  defp text_box_fingerprint_for(record), do: text_box_fingerprint(record)

  defp raw_layout_for(%Print{layout: layout}, _oracle) when is_binary(layout), do: layout

  defp raw_layout_for(_print, %OracleCard{payload: payload}),
    do: Map.get(payload || %{}, "layout", "unknown")

  defp raw_layout_for(_print, _oracle), do: "unknown"

  defp normalized_layout("normal", type_line_text) do
    if saga_type_line?(type_line_text), do: "saga", else: "normal"
  end

  defp normalized_layout(layout, _type_line_text), do: layout

  defp frame_family_for(%Print{} = print), do: ReleaseCohort.frame_family(print)

  defp frame_family_for(_print), do: "unknown"

  defp maybe_filter_frame_family(query, nil), do: query

  defp maybe_filter_frame_family(query, frame_family) do
    case ReleaseCohort.frame_values(frame_family) do
      values when is_list(values) and values != [] ->
        from(print in query,
          where:
            fragment(
              "?->>'frame' = ANY(?)",
              print.payload,
              type(^values, {:array, :string})
            )
        )

      [] ->
        from(print in query,
          where:
            fragment(
              "coalesce(?->>'frame', '') <> ALL(?)",
              print.payload,
              type(^~w(1993 1997 2003 2015 future), {:array, :string})
            )
        )

      nil ->
        raise ArgumentError,
              "unsupported frame_family=#{inspect(frame_family)} expected one of #{inspect(ReleaseCohort.known_frame_families() ++ ["unknown"])}"
    end
  end

  defp maybe_filter_released_after(query, nil), do: query

  defp maybe_filter_released_after(query, %Date{} = released_after) do
    from(print in query,
      where: not is_nil(print.released_at) and print.released_at >= ^released_after
    )
  end

  defp maybe_filter_released_before(query, nil), do: query

  defp maybe_filter_released_before(query, %Date{} = released_before) do
    from(print in query,
      where: not is_nil(print.released_at) and print.released_at <= ^released_before
    )
  end

  defp top_level_types(type_line) do
    type_line
    |> to_string()
    |> String.split([" -- ", " - "], parts: 2)
    |> List.first()
    |> to_string()
    |> String.downcase()
    |> String.split(~r/[^a-z]+/, trim: true)
    |> Enum.filter(&(&1 in @top_level_type_allowlist))
    |> Enum.uniq()
    |> Enum.sort()
  end

  defp saga_type_line?(type_line_text) do
    type_line_text
    |> to_string()
    |> String.downcase()
    |> String.contains?("saga")
  end

  defp text_box_fingerprint(record) do
    record
    |> CardPresentation.oracle_text_paragraphs()
    |> Enum.map(&normalize_phrase/1)
    |> Enum.reject(&(&1 == ""))
    |> Enum.uniq()
  end

  defp normalize_phrase(text) do
    text
    |> String.downcase()
    |> String.replace(~r/[^a-z0-9\s]/u, " ")
    |> String.replace(~r/\s+/u, " ")
    |> String.trim()
  end

  defp negative_class_for(capture) do
    cond do
      is_binary(Map.get(capture, "negative_class")) ->
        Map.get(capture, "negative_class")

      Map.get(capture, "source_kind") == "hard_negative" and
          is_nil(Map.get(capture, "oracle_card_id")) ->
        "wrong_card"

      is_nil(Map.get(capture, "oracle_card_id")) ->
        "unknown_card"

      true ->
        "none"
    end
  end

  defp blank_to_nil(nil), do: nil

  defp blank_to_nil(value) when is_binary(value) do
    if String.trim(value) == "", do: nil, else: value
  end

  defp iso_date(%Date{} = date), do: Date.to_iso8601(date)
  defp iso_date(_date), do: nil
end
