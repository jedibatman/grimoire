defmodule Grimoire.Mtg.Rules.Player do
  @moduledoc """
  Pure player state for deterministic rules-engine simulations.
  """

  defstruct [
    :id,
    :seat_index,
    life: 20,
    lost?: false,
    zones: %{
      library: [],
      hand: [],
      battlefield: [],
      graveyard: [],
      exile: [],
      command: []
    }
  ]

  @doc """
  Returns a viewer-scoped player view.
  """
  def view(%__MODULE__{} = player, :omniscient), do: omniscient_view(player)

  def view(%__MODULE__{} = player, :self) do
    %{
      id: player.id,
      seat_index: player.seat_index,
      life: player.life,
      lost?: player.lost?,
      zones: %{
        library_count: length(player.zones.library),
        hand: player.zones.hand,
        battlefield: player.zones.battlefield,
        graveyard: player.zones.graveyard,
        exile: player.zones.exile,
        command: player.zones.command
      }
    }
  end

  def view(%__MODULE__{} = player, :opponent) do
    %{
      id: player.id,
      seat_index: player.seat_index,
      life: player.life,
      lost?: player.lost?,
      zones: %{
        library_count: length(player.zones.library),
        hand_count: length(player.zones.hand),
        battlefield: player.zones.battlefield,
        graveyard: player.zones.graveyard,
        exile: player.zones.exile,
        command: player.zones.command
      }
    }
  end

  defp omniscient_view(%__MODULE__{} = player) do
    %{
      id: player.id,
      seat_index: player.seat_index,
      life: player.life,
      lost?: player.lost?,
      zones: %{
        library: player.zones.library,
        hand: player.zones.hand,
        battlefield: player.zones.battlefield,
        graveyard: player.zones.graveyard,
        exile: player.zones.exile,
        command: player.zones.command
      }
    }
  end
end
