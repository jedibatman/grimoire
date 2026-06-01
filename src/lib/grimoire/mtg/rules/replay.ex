defmodule Grimoire.Mtg.Rules.Replay do
  @moduledoc """
  Replay payload for deterministic rules-engine traces.
  """

  @enforce_keys [:format, :seats, :seed, :snapshot_digest, :actions]
  defstruct [:format, :seats, :seed, :snapshot_digest, actions: []]
end
