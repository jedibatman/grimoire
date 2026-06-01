defmodule Grimoire.Mtg.Rules.DeckCommander do
  @moduledoc """
  Engine-facing commander designation.

  Deck persistence owns `deck_commanders`; the pure engine consumes this compact
  immutable designation shape in scenario seats and snapshot fixtures.
  """

  @enforce_keys [:card_id, :commander_designation_id]
  defstruct [
    :card_id,
    :commander_designation_id,
    :name,
    :role,
    :position,
    metadata: %{}
  ]

  @doc """
  Builds a commander designation from a map with atom or string keys.
  """
  def new(attrs) when is_map(attrs) do
    %__MODULE__{
      card_id: attr(attrs, :card_id) || attr(attrs, :oracle_card_id) || attr(attrs, :id),
      commander_designation_id:
        attr(attrs, :commander_designation_id) || attr(attrs, :designation_id),
      name: attr(attrs, :name),
      role: attr(attrs, :role),
      position: attr(attrs, :position),
      metadata: attr(attrs, :metadata) || %{}
    }
  end

  defp attr(attrs, key), do: Map.get(attrs, key) || Map.get(attrs, to_string(key))
end
