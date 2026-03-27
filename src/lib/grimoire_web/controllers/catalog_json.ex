defmodule GrimoireWeb.CatalogJSON do
  @moduledoc """
  JSON serializers for the local MTG catalog.
  """

  alias Grimoire.Catalog.{OracleCard, Print}

  @doc """
  Renders paginated MTG Oracle-card search results.
  """
  def index(%{result: result}) do
    %{
      data: Enum.map(result.entries, &oracle_summary/1),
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
  def show(%{oracle_card: oracle_card}) do
    %{data: oracle_detail(oracle_card)}
  end

  @doc """
  Renders grouped MTG prints for a single Oracle card.
  """
  def prints(%{oracle_card: oracle_card, grouped_prints: grouped_prints}) do
    %{
      data: %{
        oracle_card_id: oracle_card.id,
        featured_print_id: oracle_card.featured_print_id,
        standard_family_prints: Enum.map(grouped_prints.standard_family_prints, &print_summary/1),
        other_prints: Enum.map(grouped_prints.other_prints, &print_summary/1),
        special_prints: Enum.map(grouped_prints.special_prints, &print_summary/1)
      }
    }
  end

  @doc """
  Renders a single MTG print.
  """
  def print_show(%{print: print}) do
    %{data: print_detail(print)}
  end

  defp oracle_summary(%OracleCard{} = oracle_card) do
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
      mana_cost: Map.get(oracle_card.payload, "mana_cost"),
      mana_value: Map.get(oracle_card.payload, "cmc"),
      type_line: Map.get(oracle_card.payload, "type_line"),
      oracle_text: Map.get(oracle_card.payload, "oracle_text"),
      keywords: Map.get(oracle_card.payload, "keywords", []),
      color_identity: Map.get(oracle_card.payload, "color_identity", [])
    }
  end

  defp oracle_detail(%OracleCard{} = oracle_card) do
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
      mana_cost: Map.get(oracle_card.payload, "mana_cost"),
      mana_value: Map.get(oracle_card.payload, "cmc"),
      type_line: Map.get(oracle_card.payload, "type_line"),
      oracle_text: Map.get(oracle_card.payload, "oracle_text"),
      keywords: Map.get(oracle_card.payload, "keywords", []),
      color_identity: Map.get(oracle_card.payload, "color_identity", []),
      payload: oracle_card.payload
    }
  end

  defp print_summary(%Print{} = print) do
    %{
      id: print.id,
      oracle_card_id: print.oracle_card_id,
      name: print.name,
      face_names: print.face_names,
      set_code: print.set_code,
      set_name: print.set_name,
      collector_number: print.collector_number,
      released_at: print.released_at,
      set_type: print.set_type,
      parent_set_code: print.parent_set_code,
      standard_release_root_code: print.standard_release_root_code,
      type_line: Map.get(print.payload, "type_line"),
      thumbnail_uri: print_thumbnail_uri(print),
      layout: print.layout,
      rarity: print.rarity,
      image_uri: print.image_uri,
      icon_svg_uri: print.icon_svg_uri,
      scryfall_uri: print.scryfall_uri,
      is_standard_family_print: print.is_standard_family_print,
      is_special_print: special_print?(print)
    }
  end

  defp print_detail(%Print{} = print) do
    print
    |> print_summary()
    |> Map.put(:payload, print.payload)
  end

  defp featured_image_uri(%OracleCard{} = oracle_card) do
    case Map.get(oracle_card.payload, "image_uris") do
      %{"normal" => uri} -> uri
      %{"large" => uri} -> uri
      _ -> first_face_image_uri(oracle_card.payload)
    end
  end

  defp featured_thumbnail_uri(%OracleCard{} = oracle_card) do
    case Map.get(oracle_card.payload, "image_uris") do
      %{"small" => uri} -> uri
      %{"normal" => uri} -> uri
      _ -> first_face_thumbnail_uri(oracle_card.payload)
    end
  end

  defp featured_scryfall_uri(%OracleCard{} = oracle_card) do
    Map.get(oracle_card.payload, "scryfall_uri")
  end

  defp first_face_image_uri(%{"card_faces" => faces}) when is_list(faces) do
    Enum.find_value(faces, fn face ->
      get_in(face, ["image_uris", "normal"]) || get_in(face, ["image_uris", "large"])
    end)
  end

  defp first_face_image_uri(_payload), do: nil

  defp first_face_thumbnail_uri(%{"card_faces" => faces}) when is_list(faces) do
    Enum.find_value(faces, fn face ->
      get_in(face, ["image_uris", "small"]) || get_in(face, ["image_uris", "normal"])
    end)
  end

  defp first_face_thumbnail_uri(_payload), do: nil

  defp print_thumbnail_uri(%Print{} = print) do
    case Map.get(print.payload, "image_uris") do
      %{"small" => uri} -> uri
      %{"normal" => uri} -> uri
      _ -> first_face_thumbnail_uri(print.payload)
    end
  end

  defp special_print?(%Print{} = print) do
    set_name = print.set_name || ""

    print.set_type in ["memorabilia", "art_series"] or
      print.layout in ["art_series"] or String.contains?(String.downcase(set_name), "art series")
  end
end
