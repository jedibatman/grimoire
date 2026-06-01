defmodule Grimoire.Mtg.Rules.Format do
  @moduledoc """
  Engine-facing MTG format contract.

  The runtime currently implements Commander as the first concrete format. The
  struct keeps public callers from depending on ad hoc atoms while still letting
  the internal kernel use compact normalized format keys.
  """

  @enforce_keys [:name]
  defstruct [:name, player_count: nil, starting_life: nil, deck_size: nil]

  @doc """
  Returns the Commander free-for-all format contract.
  """
  def commander do
    %__MODULE__{name: :commander, player_count: 4, starting_life: 40, deck_size: 100}
  end

  @doc """
  Normalizes a public format value into the internal engine format key.
  """
  def normalize!(%__MODULE__{name: name}), do: normalize!(name)
  def normalize!(:commander), do: :commander
  def normalize!("commander"), do: :commander
end
