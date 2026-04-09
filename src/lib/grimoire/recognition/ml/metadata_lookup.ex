defmodule Grimoire.Recognition.ML.MetadataLookup do
  @moduledoc """
  Metadata-first candidate lookup for the anatomy prototype.
  """

  alias Grimoire.Recognition.ML.Manifest

  @title_weight 0.75
  @type_weight 0.15
  @mana_weight 0.05
  @collector_weight 0.05

  @doc """
  Reads and filters the derived-label corpus for the current prototype scope.
  """
  def load_label_rows!(path) do
    path
    |> Manifest.read_rows!()
    |> Enum.filter(&prototype_row?/1)
  end

  @doc """
  Returns the best candidates for the extracted metadata.
  """
  def lookup(extracted, label_rows, opts \\ []) when is_map(extracted) and is_list(label_rows) do
    limit = Keyword.get(opts, :limit, 5)

    label_rows
    |> Enum.map(&score_candidate(extracted, &1))
    |> Enum.filter(&(&1.score > 0.4))
    |> Enum.sort_by(&sort_key/1)
    |> Enum.take(limit)
  end

  @doc """
  Normalizes title-like OCR text for fuzzy lookup.
  """
  def normalize_title(text), do: normalize_text(text)

  @doc """
  Normalizes type-line OCR text for fuzzy lookup.
  """
  def normalize_type_line(text), do: normalize_text(text)

  @doc """
  Attempts to parse collector metadata from OCR collector-strip text.
  """
  def parse_collector_strip(text) when is_binary(text) do
    normalized = normalize_text(text)
    do_parse_collector_strip(normalized)
  end

  def parse_collector_strip(_text), do: %{collector_number_text: nil, set_code_text: nil}

  defp do_parse_collector_strip(nil), do: %{collector_number_text: nil, set_code_text: nil}

  defp do_parse_collector_strip(normalized) do
    set_code_text =
      normalized
      |> String.split(" ", trim: true)
      |> Enum.find(fn token ->
        token =~ ~r/^[a-z0-9]{3,5}$/u and token =~ ~r/[a-z]/u and token != "magic"
      end)

    %{
      collector_number_text:
        case Regex.run(~r/#\s*([0-9]{1,4}[A-Z★*]?)/u, normalized, capture: :all_but_first) ||
               Regex.run(~r/\b([0-9]{1,4}[A-Z★*]?)\b/u, normalized, capture: :all_but_first) do
          [collector] -> collector
          _other -> nil
        end,
      set_code_text: set_code_text
    }
  end

  defp prototype_row?(row) do
    row["negative_class"] == "none" and
      row["layout_family"] == "single_face_physical" and
      row["layout"] == "normal"
  end

  defp score_candidate(extracted, row) do
    title_similarity =
      similarity(
        extracted[:title_text_normalized],
        normalize_title(row["title_text"])
      )

    type_similarity =
      similarity(
        extracted[:type_line_text_normalized],
        normalize_type_line(row["type_line_text"])
      )

    mana_similarity =
      exact_similarity(extracted[:mana_cost_text_normalized], row["mana_cost_text"])

    collector_similarity =
      exact_similarity(extracted[:collector_number_text], row["collector_number_text"])

    score =
      title_similarity * @title_weight +
        type_similarity * @type_weight +
        mana_similarity * @mana_weight +
        collector_similarity * @collector_weight

    %{
      score: Float.round(score, 4),
      oracle_card_id: row["oracle_card_id"],
      print_id: row["print_id"],
      title_text: row["title_text"],
      type_line_text: row["type_line_text"],
      mana_cost_text: row["mana_cost_text"],
      collector_number_text: row["collector_number_text"],
      title_similarity: Float.round(title_similarity, 4),
      type_similarity: Float.round(type_similarity, 4),
      mana_similarity: Float.round(mana_similarity, 4),
      collector_similarity: Float.round(collector_similarity, 4)
    }
  end

  defp similarity(nil, _right), do: 0.0
  defp similarity(_left, nil), do: 0.0

  defp similarity(left, right) when is_binary(left) and is_binary(right) do
    left
    |> String.jaro_distance(right)
    |> max(token_overlap(left, right))
  end

  defp exact_similarity(nil, _right), do: 0.0
  defp exact_similarity(_left, nil), do: 0.0

  defp exact_similarity(left, right) when is_binary(left) and is_binary(right) do
    if normalize_text(left) == normalize_text(right), do: 1.0, else: 0.0
  end

  defp token_overlap(left, right) do
    left_tokens = MapSet.new(String.split(left, " ", trim: true))
    right_tokens = MapSet.new(String.split(right, " ", trim: true))
    union_size = MapSet.union(left_tokens, right_tokens) |> MapSet.size()

    if union_size == 0 do
      0.0
    else
      MapSet.intersection(left_tokens, right_tokens)
      |> MapSet.size()
      |> Kernel./(union_size)
    end
  end

  defp sort_key(candidate) do
    {-candidate.score, -candidate.title_similarity, candidate.title_text,
     candidate.oracle_card_id}
  end

  defp normalize_text(nil), do: nil

  defp normalize_text(text) when is_binary(text) do
    text
    |> String.downcase()
    |> String.replace(~r/[“”‘’"']/u, "")
    |> String.replace(~r/[^[:alnum:]#*+\-\/,: ]/u, " ")
    |> String.replace(~r/\s+/u, " ")
    |> String.trim()
    |> case do
      "" -> nil
      normalized -> normalized
    end
  end
end
