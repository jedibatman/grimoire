defmodule Grimoire.Catalog.SetFamily do
  @moduledoc """
  Resolves Standard release family membership from imported Scryfall set metadata.
  """

  @mainline_set_types MapSet.new(["core", "expansion"])

  @doc """
  Loads and normalizes Scryfall set rows from a local JSON file.

  The file may contain either the raw `/sets` response object or the `data` array.
  """
  def load_set_rows!(path) do
    path
    |> File.read!()
    |> Jason.decode!()
    |> unwrap_rows()
    |> normalize_rows()
  end

  @doc """
  Resolves parent-aware Standard release membership for a list of normalized set rows.
  """
  def resolve(rows) when is_list(rows) do
    rows = normalize_rows(rows)
    rows_by_code = Map.new(rows, &{&1.code, &1})

    Enum.into(rows, %{}, fn row ->
      root_code = standard_release_root_code(row.code, rows_by_code)

      {row.code,
       Map.merge(row, %{
         standard_release_root_code: root_code,
         is_mainline_standard_release: MapSet.member?(@mainline_set_types, row.set_type),
         is_standard_release_member: not is_nil(root_code)
       })}
    end)
  end

  @doc """
  Normalizes a list of raw Scryfall set payloads or already-normalized rows.
  """
  def normalize_rows(rows) when is_list(rows) do
    Enum.map(rows, &normalize_input_row/1)
  end

  @doc """
  Returns the normalized uppercase set code for a Scryfall payload value.
  """
  def normalize_code(code) when is_binary(code), do: String.upcase(code)
  def normalize_code(_code), do: nil

  defp unwrap_rows(%{"data" => rows}) when is_list(rows), do: rows
  defp unwrap_rows(rows) when is_list(rows), do: rows
  defp unwrap_rows(_other), do: []

  defp normalize_set_row(payload) do
    code = normalize_code(payload["code"])

    %{
      code: code,
      scryfall_id: payload["id"],
      name: payload["name"] || code,
      set_type: payload["set_type"],
      released_at: parse_date(payload["released_at"]),
      parent_set_code: normalize_code(payload["parent_set_code"]),
      icon_svg_uri: payload["icon_svg_uri"],
      search_uri: payload["search_uri"],
      card_count: payload["card_count"],
      digital: payload["digital"] || false
    }
  end

  defp normalize_input_row(%{code: _code} = row), do: row
  defp normalize_input_row(payload), do: normalize_set_row(payload)

  defp standard_release_root_code(nil, _rows_by_code), do: nil

  defp standard_release_root_code(code, rows_by_code) do
    do_standard_release_root_code(code, rows_by_code, MapSet.new())
  end

  defp do_standard_release_root_code(nil, _rows_by_code, _seen), do: nil

  defp do_standard_release_root_code(code, rows_by_code, seen) do
    cond do
      MapSet.member?(seen, code) ->
        nil

      row = rows_by_code[code] ->
        if MapSet.member?(@mainline_set_types, row.set_type) do
          code
        else
          do_standard_release_root_code(
            row.parent_set_code,
            rows_by_code,
            MapSet.put(seen, code)
          )
        end

      true ->
        nil
    end
  end

  defp parse_date(nil), do: nil

  defp parse_date(value) when is_binary(value) do
    case Date.from_iso8601(value) do
      {:ok, date} -> date
      _ -> nil
    end
  end
end
