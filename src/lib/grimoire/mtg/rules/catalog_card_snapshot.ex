defmodule Grimoire.Mtg.Rules.CatalogCardSnapshot do
  @moduledoc """
  Immutable, engine-facing card facts derived from catalog data.

  The pure rules engine consumes this normalized shape instead of Ecto schemas
  or provider-specific payloads.
  """

  @enforce_keys [:oracle_card_id, :name]
  defstruct [
    :oracle_card_id,
    :name,
    face_names: [],
    layout: nil,
    oracle_text: nil,
    face_oracle_texts: [],
    mana_value: nil,
    mana_costs: [],
    type_line: nil,
    supertypes: [],
    card_types: [],
    subtypes: [],
    keywords: [],
    color_identity: [],
    legalities: %{},
    power: nil,
    toughness: nil,
    loyalty: nil,
    defense: nil,
    legendary?: false,
    creature?: false,
    land?: false,
    basic_land?: false,
    commander_eligible?: false,
    produced_mana_colors: [],
    support_status: :unsupported,
    unsupported_reasons: []
  ]
end
