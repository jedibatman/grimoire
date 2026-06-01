defmodule Grimoire.Mtg.Rules.CardCapability do
  @moduledoc """
  Hand-authored or adapter-derived executable card capability metadata.

  Capabilities are deliberately explicit. Unsupported cards must stay visible to
  validation and simulation instead of being silently approximated.
  """

  @enforce_keys [:oracle_card_id, :name, :support_status]
  defstruct [
    :oracle_card_id,
    :name,
    :support_status,
    abilities: [],
    effects: [],
    unsupported_reasons: []
  ]
end
