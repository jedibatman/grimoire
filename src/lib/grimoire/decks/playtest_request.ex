defmodule Grimoire.Decks.PlaytestRequest do
  @moduledoc """
  Decks-owned request contract for starting a Commander playtest table.

  This is intentionally a persisted-deck boundary object. Later slices convert
  it into pure rules-engine seats only after readiness checks pass.
  """

  @enforce_keys [:human_deck_id, :opponent_deck_ids, :seed, :policy_settings]
  defstruct [:human_deck_id, :opponent_deck_ids, :seed, :policy_settings]
end
