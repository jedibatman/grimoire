defmodule Grimoire.Mtg.Rules.Action do
  @moduledoc """
  Player-authored action accepted by the pure rules engine.
  """

  @enforce_keys [:id, :player_id, :type]
  defstruct [:id, :player_id, :type, args: %{}]
end
