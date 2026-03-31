defmodule Grimoire.Catalog.CardPresentation do
  @moduledoc """
  UI-oriented helpers for MTG Oracle-card and print payloads.

  These helpers normalize card faces, imagery, mana symbols, and display-ready
  metadata from the imported Scryfall payloads so LiveViews and JSON serializers
  can share one consistent interpretation of the catalog data.
  """

  alias Grimoire.Catalog.Symbology

  @legality_formats [
    {"standard", "Standard"},
    {"alchemy", "Alchemy"},
    {"pioneer", "Pioneer"},
    {"historic", "Historic"},
    {"modern", "Modern"},
    {"brawl", "Brawl"},
    {"legacy", "Legacy"},
    {"timeless", "Timeless"},
    {"vintage", "Vintage"},
    {"pauper", "Pauper"},
    {"commander", "Commander"},
    {"penny", "Penny"},
    {"oathbreaker", "Oathbreaker"}
  ]

  @doc """
  Returns normalized card-face maps for an Oracle-card or print payload.
  """
  def card_faces(record_or_payload) do
    payload = payload(record_or_payload)

    case Map.get(payload, "card_faces") do
      faces when is_list(faces) and faces != [] ->
        faces
        |> Enum.with_index()
        |> Enum.map(&build_face(&1, payload))

      _ ->
        [build_payload_face(payload)]
    end
  end

  @doc """
  Returns the number of card faces represented by the payload.
  """
  def face_count(record_or_payload) do
    Enum.count(card_faces(record_or_payload))
  end

  @doc """
  Returns true when the payload represents a multi-face card.
  """
  def multiple_faces?(record_or_payload) do
    face_count(record_or_payload) > 1
  end

  @doc """
  Returns the normalized face map at the requested index, defaulting to the front face.
  """
  def face(record_or_payload, index \\ 0) do
    faces = card_faces(record_or_payload)
    Enum.at(faces, normalize_face_index(index, faces)) || List.first(faces)
  end

  @doc """
  Returns a display image URI for the requested face.
  """
  def image_uri(record_or_payload, face_index \\ 0) do
    face(record_or_payload, face_index).image_uri
  end

  @doc """
  Returns an enlarged display image URI for the requested face.
  """
  def modal_image_uri(record_or_payload, face_index \\ 0) do
    face(record_or_payload, face_index).modal_image_uri
  end

  @doc """
  Returns a thumbnail image URI for the requested face.
  """
  def thumbnail_uri(record_or_payload, face_index \\ 0) do
    face(record_or_payload, face_index).thumbnail_uri
  end

  @doc """
  Returns the visible card name for the requested face.
  """
  def face_name(record_or_payload, face_index \\ 0) do
    face(record_or_payload, face_index).name
  end

  @doc """
  Returns the mana-cost string for the requested face.
  """
  def mana_cost(record_or_payload, face_index \\ 0) do
    face(record_or_payload, face_index).mana_cost
  end

  @doc """
  Returns a UI-ready mana-symbol list for the requested face.
  """
  def mana_symbols(record_or_payload, face_index \\ 0) do
    face(record_or_payload, face_index).mana_symbols
  end

  @doc """
  Returns the type line for the requested face.
  """
  def type_line(record_or_payload, face_index \\ 0) do
    face(record_or_payload, face_index).type_line
  end

  @doc """
  Returns the Oracle text paragraphs for the requested face.
  """
  def oracle_text_paragraphs(record_or_payload, face_index \\ 0) do
    record_or_payload
    |> face(face_index)
    |> Map.get(:oracle_text, "")
    |> to_string()
    |> String.split("\n", trim: true)
  end

  @doc """
  Returns Oracle text lines split into inline text and symbol segments.
  """
  def oracle_text_segments(record_or_payload, face_index \\ 0) do
    record_or_payload
    |> oracle_text_lines(face_index)
    |> Enum.map(&Map.get(&1, :segments, []))
  end

  @doc """
  Returns Oracle text as ordered display lines with inline symbol segments.
  """
  def oracle_text_lines(record_or_payload, face_index \\ 0) do
    record_or_payload
    |> face(face_index)
    |> Map.get(:oracle_text, "")
    |> to_string()
    |> String.split("\n", trim: false)
    |> trim_empty_edges()
    |> Enum.map(fn line ->
      %{
        blank?: String.trim(line) == "",
        text: line,
        segments: if(String.trim(line) == "", do: [], else: Symbology.inline_segments(line))
      }
    end)
  end

  @doc """
  Returns the color identity from the payload.
  """
  def color_identity(record_or_payload) do
    record_or_payload
    |> payload()
    |> Map.get("color_identity", [])
  end

  @doc """
  Returns UI-ready symbol metadata for the card's color identity.
  """
  def color_identity_symbols(record_or_payload) do
    case color_identity(record_or_payload) do
      [] -> [Symbology.token("{C}")]
      colors -> Enum.map(colors, &Symbology.token("{#{&1}}"))
    end
  end

  @doc """
  Returns printed rules text when the payload provides it.
  """
  def printed_text(record_or_payload) do
    record_or_payload
    |> payload()
    |> Map.get("printed_text")
  end

  @doc """
  Returns flavor text when the payload provides it.
  """
  def flavor_text(record_or_payload) do
    record_or_payload
    |> payload()
    |> Map.get("flavor_text")
  end

  @doc """
  Returns the print-specific flavor name when the payload provides it.
  """
  def flavor_name(record_or_payload) do
    record_or_payload
    |> payload()
    |> Map.get("flavor_name")
    |> normalize_optional_text()
  end

  @doc """
  Returns normalized market prices extracted from the print record.
  """
  def market_prices(%{price_usd: _} = record) do
    prices = %{
      usd: record.price_usd,
      usd_foil: record.price_usd_foil,
      usd_etched: record.price_usd_etched,
      eur: record.price_eur,
      eur_foil: record.price_eur_foil,
      tix: record.price_tix
    }

    if Enum.any?(Map.values(prices), &(!is_nil(&1))) do
      prices
    else
      market_prices(payload(record))
    end
  end

  def market_prices(record_or_payload) do
    prices =
      record_or_payload
      |> payload()
      |> Map.get("prices", %{})

    %{
      usd: parse_decimal(Map.get(prices, "usd")),
      usd_foil: parse_decimal(Map.get(prices, "usd_foil")),
      usd_etched: parse_decimal(Map.get(prices, "usd_etched")),
      eur: parse_decimal(Map.get(prices, "eur")),
      eur_foil: parse_decimal(Map.get(prices, "eur_foil")),
      tix: parse_decimal(Map.get(prices, "tix"))
    }
  end

  @doc """
  Returns the available physical finishes for the print record.
  """
  def available_finishes(
        %{
          is_nonfoil_available: nonfoil?,
          is_foil_available: foil?,
          is_etched_available: etched?
        } = record
      ) do
    finishes =
      []
      |> maybe_append_finish(nonfoil?, "nonfoil")
      |> maybe_append_finish(foil?, "foil")
      |> maybe_append_finish(etched?, "etched")

    if finishes == [] do
      available_finishes(payload(record))
    else
      finishes
    end
  end

  def available_finishes(record_or_payload) do
    payload = payload(record_or_payload)
    finishes = Map.get(payload, "finishes", [])

    []
    |> maybe_append_finish("nonfoil" in finishes or Map.get(payload, "nonfoil", false), "nonfoil")
    |> maybe_append_finish("foil" in finishes or Map.get(payload, "foil", false), "foil")
    |> maybe_append_finish("etched" in finishes or Map.get(payload, "etched", false), "etched")
  end

  @doc """
  Returns purchase links when Scryfall provides them.
  """
  def purchase_links(record_or_payload) do
    record_or_payload
    |> payload()
    |> Map.get("purchase_uris", %{})
  end

  @doc """
  Returns the mana value from the payload.
  """
  def mana_value(record_or_payload) do
    record_or_payload
    |> payload()
    |> Map.get("cmc")
  end

  @doc """
  Returns the release date for the record or payload.
  """
  def release_date(record_or_payload) do
    case record_or_payload do
      %{released_at: %Date{} = released_at} -> released_at
      _ -> payload(record_or_payload)["released_at"] |> parse_date()
    end
  end

  @doc """
  Returns true when the record or payload is released as of today.
  """
  def released?(record_or_payload, today \\ Date.utc_today()) do
    case release_date(record_or_payload) do
      %Date{} = released_at -> Date.compare(released_at, today) != :gt
      _ -> false
    end
  end

  @doc """
  Returns an ordered legality row list for the record payload.
  """
  def legality_rows(record_or_payload) do
    legalities =
      record_or_payload
      |> payload()
      |> Map.get("legalities", %{})

    Enum.map(@legality_formats, fn {key, label} ->
      value = Map.get(legalities, key, "not_legal")

      %{
        key: key,
        label: label,
        status: value,
        display_status: legality_display_status(value)
      }
    end)
  end

  defp normalize_optional_text(nil), do: nil
  defp normalize_optional_text(""), do: nil
  defp normalize_optional_text(value), do: value

  defp parse_decimal(nil), do: nil
  defp parse_decimal(""), do: nil
  defp parse_decimal(value), do: Decimal.new(to_string(value))

  @doc """
  Returns keyword mechanics from the payload.
  """
  def keywords(record_or_payload) do
    record_or_payload
    |> payload()
    |> Map.get("keywords", [])
  end

  @doc """
  Returns display chips that help distinguish similar print treatments.
  """
  def treatment_labels(record_or_payload) do
    payload = payload(record_or_payload)

    [
      promo_label(payload),
      frame_effect_label(payload),
      finish_label(payload),
      layout_label(payload)
    ]
    |> Enum.reject(&is_nil/1)
    |> Enum.uniq()
  end

  defp payload(%{payload: payload}) when is_map(payload), do: payload
  defp payload(payload) when is_map(payload), do: payload

  defp maybe_append_finish(finishes, true, finish), do: finishes ++ [finish]
  defp maybe_append_finish(finishes, false, _finish), do: finishes

  defp trim_empty_edges(lines) do
    lines
    |> Enum.drop_while(&(String.trim(&1) == ""))
    |> Enum.reverse()
    |> Enum.drop_while(&(String.trim(&1) == ""))
    |> Enum.reverse()
  end

  defp normalize_face_index(index, faces) when is_integer(index) and index >= 0 do
    min(index, max(length(faces) - 1, 0))
  end

  defp normalize_face_index(_index, _faces), do: 0

  defp build_face({face_payload, index}, payload) do
    mana_cost = face_field(face_payload, payload, "mana_cost")

    %{
      index: index,
      name: face_field(face_payload, payload, "name"),
      mana_cost: mana_cost,
      type_line: face_field(face_payload, payload, "type_line"),
      oracle_text: face_field(face_payload, payload, "oracle_text"),
      image_uri: image_uri_from_sources([face_payload, payload], :normal),
      modal_image_uri: image_uri_from_sources([face_payload, payload], :large),
      thumbnail_uri: image_uri_from_sources([face_payload, payload], :small),
      mana_symbols: Symbology.mana_symbols(mana_cost)
    }
  end

  defp build_payload_face(payload), do: build_face({%{}, 0}, payload)

  defp face_field(face_payload, payload, field) do
    Map.get(face_payload, field) || Map.get(payload, field)
  end

  defp image_uri_from_sources(payloads, size) do
    Enum.find_value(payloads, &image_uri_from_payload(&1, size))
  end

  defp image_uri_from_payload(%{"image_uris" => uris}, size) when is_map(uris) do
    size
    |> image_uri_keys()
    |> Enum.find_value(&Map.get(uris, &1))
  end

  defp image_uri_from_payload(_payload, _size), do: nil

  defp image_uri_keys(:small), do: ["small", "normal", "large"]
  defp image_uri_keys(:normal), do: ["normal", "large", "small"]
  defp image_uri_keys(:large), do: ["large", "normal", "small"]

  defp promo_label(%{"promo_types" => promo_types})
       when is_list(promo_types) and promo_types != [] do
    promo_types
    |> List.first()
    |> humanize()
  end

  defp promo_label(_payload), do: nil

  defp frame_effect_label(%{"frame_effects" => effects})
       when is_list(effects) and effects != [] do
    effects
    |> List.first()
    |> humanize()
  end

  defp frame_effect_label(_payload), do: nil

  defp finish_label(%{"finishes" => finishes}) when is_list(finishes) and finishes != [] do
    case Enum.uniq(finishes) do
      [single] -> humanize(single)
      values -> Enum.map_join(values, " / ", &humanize/1)
    end
  end

  defp finish_label(_payload), do: nil

  defp layout_label(%{"layout" => layout})
       when is_binary(layout) and layout not in ["normal", "transform"] do
    humanize(layout)
  end

  defp layout_label(_payload), do: nil

  defp humanize(value) when is_binary(value) do
    value
    |> String.replace("_", " ")
    |> String.split(~r/\s+/, trim: true)
    |> Enum.map_join(" ", &String.capitalize/1)
  end

  defp parse_date(nil), do: nil

  defp parse_date(%Date{} = value), do: value

  defp parse_date(value) when is_binary(value) do
    case Date.from_iso8601(value) do
      {:ok, date} -> date
      _ -> nil
    end
  end

  defp parse_date(_value), do: nil

  defp legality_display_status("legal"), do: "Legal"
  defp legality_display_status("not_legal"), do: "Not legal"
  defp legality_display_status("restricted"), do: "Restricted"
  defp legality_display_status("banned"), do: "Banned"
  defp legality_display_status(value) when is_binary(value), do: humanize(value)
  defp legality_display_status(_value), do: "Not legal"
end
