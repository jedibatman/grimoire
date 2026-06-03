defmodule Grimoire.Mtg.Rules.Action do
  @moduledoc """
  Player-authored action accepted by the pure rules engine.

  `args` are engine-bound values generated with the legal action. `input_keys`
  names caller-supplied values that may be added when applying a legal action by
  ID, such as future target choices.
  """

  @enforce_keys [:id, :player_id, :type]
  defstruct [:id, :player_id, :type, args: %{}, input_keys: [], inputs: [], costs: []]
end
