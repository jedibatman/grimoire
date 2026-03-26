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
        total_pages: result.total_pages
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
        standard_family_prints: Enum.map(grouped_prints.standard_family_prints, &print_summary/1),
        other_prints: Enum.map(grouped_prints.other_prints, &print_summary/1)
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
      scryfall_uri: featured_scryfall_uri(oracle_card)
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
      scryfall_uri: featured_scryfall_uri(oracle_card),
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
      layout: print.layout,
      rarity: print.rarity,
      image_uri: print.image_uri,
      icon_svg_uri: print.icon_svg_uri,
      scryfall_uri: print.scryfall_uri,
      is_standard_family_print: print.is_standard_family_print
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
      _ -> first_face_image_uri(oracle_card.payload)
    end
  end

  defp featured_scryfall_uri(%OracleCard{} = oracle_card) do
    Map.get(oracle_card.payload, "scryfall_uri")
  end

  defp first_face_image_uri(%{"card_faces" => faces}) when is_list(faces) do
    Enum.find_value(faces, fn face ->
      get_in(face, ["image_uris", "normal"])
    end)
  end

  defp first_face_image_uri(_payload), do: nil
end
