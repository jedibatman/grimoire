defmodule Grimoire.Mtg.Rules.Object do
  @moduledoc """
  Engine object identity for cards and later tokens/spells/permanents.
  """

  @enforce_keys [:id, :card_id, :owner_id, :controller_id]
  defstruct [
    :id,
    :card_id,
    :owner_id,
    :controller_id,
    :name,
    :zone,
    :commander_designation_id,
    :attached_to_id,
    tapped?: false,
    summoning_sick?: false,
    damage: 0,
    counters: %{},
    metadata: %{}
  ]
end
