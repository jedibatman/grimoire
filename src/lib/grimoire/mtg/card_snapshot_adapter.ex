defmodule Grimoire.Mtg.CardSnapshotAdapter do
  @moduledoc """
  Converts catalog records into pure rules-engine card snapshots.
  """

  alias Grimoire.Catalog.{CardPresentation, OracleCard}
  alias Grimoire.Mtg.Rules.CatalogCardSnapshot

  @basic_land_mana %{
    "Plains" => "W",
    "Island" => "U",
    "Swamp" => "B",
    "Mountain" => "R",
    "Forest" => "G",
    "Wastes" => "C"
  }

  @doc """
  Builds an immutable engine-facing snapshot from an Oracle-card concept.
  """
  def from_oracle_card(%OracleCard{} = oracle_card) do
    payload = oracle_card.payload || %{}
    faces = CardPresentation.card_faces(oracle_card)
    face_oracle_texts = face_oracle_texts(faces)
    type_line = CardPresentation.type_line(oracle_card)
    type_parts = parse_type_line(type_line)
    color_identity = normalize_color_identity(CardPresentation.color_identity(oracle_card))
    basic_land? = "Basic" in type_parts.supertypes and "Land" in type_parts.card_types
    produced_mana_colors = produced_mana_colors(type_parts.subtypes, basic_land?)
    unsupported_reasons = unsupported_reasons(type_line, produced_mana_colors, basic_land?)

    %CatalogCardSnapshot{
      oracle_card_id: oracle_card.id,
      name: oracle_card.name,
      face_names: oracle_card.face_names || [],
      layout: Map.get(payload, "layout"),
      oracle_text: oracle_text(payload, face_oracle_texts),
      face_oracle_texts: face_oracle_texts,
      mana_value: normalize_mana_value(CardPresentation.mana_value(oracle_card)),
      mana_costs: mana_costs(faces),
      type_line: type_line,
      supertypes: type_parts.supertypes,
      card_types: type_parts.card_types,
      subtypes: type_parts.subtypes,
      keywords: Map.get(payload, "keywords", []),
      color_identity: color_identity,
      legalities: Map.get(payload, "legalities", %{}),
      power: Map.get(payload, "power"),
      toughness: Map.get(payload, "toughness"),
      loyalty: Map.get(payload, "loyalty"),
      defense: Map.get(payload, "defense"),
      legendary?: "Legendary" in type_parts.supertypes,
      creature?: "Creature" in type_parts.card_types,
      land?: "Land" in type_parts.card_types,
      basic_land?: basic_land?,
      commander_eligible?: commander_eligible?(type_parts, payload),
      produced_mana_colors: produced_mana_colors,
      support_status: support_status(basic_land?, unsupported_reasons),
      unsupported_reasons: unsupported_reasons
    }
  end

  defp parse_type_line(type_line) when is_binary(type_line) do
    [left, right] =
      type_line
      |> String.split(~r/\s+[—-]\s+/u, parts: 2)
      |> case do
        [left] -> [left, ""]
        [left, right] -> [left, right]
      end

    left_parts = String.split(left, ~r/\s+/, trim: true)
    card_types = Enum.filter(left_parts, &card_type?/1)
    supertypes = left_parts -- card_types
    subtypes = String.split(right, ~r/\s+/, trim: true)

    %{supertypes: supertypes, card_types: card_types, subtypes: subtypes}
  end

  defp parse_type_line(_type_line), do: %{supertypes: [], card_types: [], subtypes: []}

  defp commander_eligible?(%{supertypes: supertypes, card_types: card_types}, payload) do
    ("Legendary" in supertypes and "Creature" in card_types) or can_be_commander_text?(payload)
  end

  defp can_be_commander_text?(%{"oracle_text" => oracle_text}) when is_binary(oracle_text) do
    oracle_text
    |> String.downcase()
    |> String.contains?("can be your commander")
  end

  defp can_be_commander_text?(_payload), do: false

  defp card_type?(value) do
    value in [
      "Artifact",
      "Battle",
      "Conspiracy",
      "Creature",
      "Dungeon",
      "Enchantment",
      "Instant",
      "Kindred",
      "Land",
      "Phenomenon",
      "Plane",
      "Planeswalker",
      "Scheme",
      "Sorcery",
      "Vanguard"
    ]
  end

  defp mana_costs(faces) do
    faces
    |> Enum.map(&Map.get(&1, :mana_cost))
    |> Enum.reject(&blank?/1)
  end

  defp face_oracle_texts(faces) do
    Enum.map(faces, fn face ->
      %{
        index: Map.get(face, :index),
        name: normalize_text(Map.get(face, :name)),
        oracle_text: normalize_rules_text(Map.get(face, :oracle_text))
      }
    end)
  end

  defp oracle_text(payload, face_oracle_texts) do
    case normalize_rules_text(Map.get(payload, "oracle_text")) do
      nil ->
        face_oracle_texts
        |> Enum.map(&Map.get(&1, :oracle_text))
        |> Enum.reject(&blank?/1)
        |> Enum.join("\n\n//\n\n")
        |> normalize_rules_text()

      oracle_text ->
        oracle_text
    end
  end

  defp produced_mana_colors(subtypes, true) do
    subtypes
    |> Enum.flat_map(fn subtype ->
      case Map.fetch(@basic_land_mana, subtype) do
        {:ok, color} -> [color]
        :error -> []
      end
    end)
    |> Enum.uniq()
    |> color_sort()
  end

  defp produced_mana_colors(_subtypes, _basic_land?), do: []

  defp unsupported_reasons(nil, _produced_mana_colors, _basic_land?), do: [:missing_type_line]

  defp unsupported_reasons(_type_line, [], true), do: [:basic_land_mana_unknown]

  defp unsupported_reasons(_type_line, _produced_mana_colors, true), do: []

  defp unsupported_reasons(_type_line, _produced_mana_colors, false),
    do: [:capability_not_authored]

  defp support_status(true, []), do: :supported
  defp support_status(_basic_land?, _unsupported_reasons), do: :unsupported

  defp normalize_color_identity(colors) when is_list(colors) do
    colors
    |> Enum.filter(&(&1 in ["W", "U", "B", "R", "G", "C"]))
    |> Enum.uniq()
    |> color_sort()
  end

  defp normalize_color_identity(_colors), do: []

  defp color_sort(colors) do
    order = %{"W" => 0, "U" => 1, "B" => 2, "R" => 3, "G" => 4, "C" => 5}
    Enum.sort_by(colors, &Map.get(order, &1, 99))
  end

  defp normalize_mana_value(value) when is_integer(value) and value >= 0, do: value
  defp normalize_mana_value(value) when is_float(value) and value >= 0, do: trunc(value)
  defp normalize_mana_value(%Decimal{} = value), do: Decimal.to_integer(value)
  defp normalize_mana_value(_value), do: nil

  defp normalize_rules_text(value) when is_binary(value) do
    value
    |> String.replace("\r\n", "\n")
    |> String.replace("\r", "\n")
    |> String.split("\n", trim: false)
    |> Enum.map(&String.trim/1)
    |> trim_empty_edges()
    |> Enum.join("\n")
    |> normalize_text()
  end

  defp normalize_rules_text(_value), do: nil

  defp normalize_text(value) when is_binary(value) do
    value = String.trim(value)
    if value == "", do: nil, else: value
  end

  defp normalize_text(_value), do: nil

  defp trim_empty_edges(lines) do
    lines
    |> Enum.drop_while(&(&1 == ""))
    |> Enum.reverse()
    |> Enum.drop_while(&(&1 == ""))
    |> Enum.reverse()
  end

  defp blank?(nil), do: true
  defp blank?(value) when is_binary(value), do: String.trim(value) == ""
  defp blank?(_value), do: false
end
