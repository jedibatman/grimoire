defmodule Grimoire.Catalog.Dataset do
  @moduledoc """
  Shared helpers for selecting and decoding MTG catalog payloads from Scryfall bulk files.
  """

  alias Grimoire.Catalog.SetFamily

  @doc """
  Streams payload objects from a plain JSON or `.json.gz` bulk file.
  """
  def payload_stream(path) do
    if String.ends_with?(path, ".gz") do
      gzip_file_stream(path)
    else
      File.stream!(path, [], 64_000)
    end
    |> Jaxon.Stream.from_enumerable()
    |> Jaxon.Stream.query([:root, :all])
  end

  @doc """
  Collects the selected MTG oracle ids for a given source kind.
  """
  def selected_oracle_ids(path, source_kind, set_rows_by_code \\ %{}) do
    payload_stream(path)
    |> Enum.reduce(MapSet.new(), fn payload, acc ->
      if payload_valid?(payload) and selection_candidate?(payload, source_kind, set_rows_by_code) do
        MapSet.put(acc, payload["oracle_id"])
      else
        acc
      end
    end)
  end

  @doc """
  Returns true when the payload belongs to the selected oracle-card baseline.
  """
  def selection_candidate?(payload, source_kind, set_rows_by_code \\ %{})

  def selection_candidate?(payload, source_kind, _set_rows_by_code)
      when source_kind in [:seed, "seed"] do
    payload_valid?(payload)
  end

  def selection_candidate?(payload, source_kind, set_rows_by_code)
      when source_kind in [:snapshot, "snapshot"] do
    payload_valid?(payload) and standard_family_print?(payload, set_rows_by_code)
  end

  @doc """
  Returns true when the payload belongs to a parent-aware Standard release family.
  """
  def standard_family_print?(payload, set_rows_by_code) do
    payload
    |> Map.get("set")
    |> SetFamily.normalize_code()
    |> then(fn code ->
      case set_rows_by_code[code] do
        %{is_standard_release_member: true} -> true
        _ -> false
      end
    end)
  end

  @doc """
  Returns the required-field validation result for a print payload.
  """
  def payload_valid?(payload), do: missing_required_fields(payload) == []

  @doc """
  Returns a list of missing required fields for a print payload.
  """
  def missing_required_fields(payload) do
    [
      required_field(payload, "id"),
      required_field(payload, "oracle_id"),
      required_field(payload, "name"),
      required_field(payload, "set"),
      required_field(payload, "collector_number")
    ]
    |> Enum.reject(&is_nil/1)
  end

  @doc """
  Extracts the list of visible card-face names for a print payload.
  """
  def face_names(%{"card_faces" => faces}) when is_list(faces) do
    faces
    |> Enum.map(&Map.get(&1, "name"))
    |> Enum.reject(&is_nil/1)
    |> Enum.uniq()
  end

  def face_names(_payload), do: []

  @doc """
  Picks the best available image URI for a print payload.
  """
  def image_uri(%{"image_uris" => %{"normal" => uri}}), do: uri

  def image_uri(%{"card_faces" => faces}) when is_list(faces) do
    faces
    |> Enum.find_value(fn face ->
      get_in(face, ["image_uris", "normal"])
    end)
  end

  def image_uri(_payload), do: nil

  @doc """
  Builds a normalized search string from a name and optional face names.
  """
  def search_text(name, face_names) do
    [name | face_names]
    |> Enum.join(" ")
    |> String.downcase()
    |> String.trim()
  end

  @doc """
  Parses a Scryfall-style ISO date string into a `Date`.
  """
  def parse_date(nil), do: nil

  def parse_date(value) when is_binary(value) do
    case Date.from_iso8601(value) do
      {:ok, date} -> date
      _ -> nil
    end
  end

  defp required_field(payload, field) do
    case Map.get(payload, field) do
      value when is_binary(value) and value != "" -> nil
      _ -> field
    end
  end

  defp gzip_file_stream(path) do
    gzip_executable =
      System.find_executable("gzip") ||
        raise "A `gzip` executable is required to read compressed catalog files."

    Stream.resource(
      fn ->
        Port.open(
          {:spawn_executable, gzip_executable},
          [:binary, :exit_status, args: ["-dc", path]]
        )
      end,
      fn port ->
        receive do
          {^port, {:data, data}} ->
            {[data], port}

          {^port, {:exit_status, 0}} ->
            {:halt, port}

          {^port, {:exit_status, status}} ->
            raise "gzip exited with status #{status} while reading #{path}"
        after
          30_000 ->
            raise "Timed out while reading gzip data from #{path}"
        end
      end,
      fn port ->
        if Port.info(port) != nil do
          Port.close(port)
        end
      end
    )
  end
end
