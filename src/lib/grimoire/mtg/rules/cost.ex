defmodule Grimoire.Mtg.Rules.Cost do
  @moduledoc """
  Pure mana-cost payment primitive.

  This intentionally models payment accounting only. Cost modification,
  alternate costs, additional costs, and replacement effects are layered later.
  """

  alias Grimoire.Mtg.Rules.ManaPool

  @enforce_keys []
  defstruct white: 0,
            blue: 0,
            black: 0,
            red: 0,
            green: 0,
            colorless: 0,
            generic: 0

  @doc """
  Attempts to pay a cost from a mana pool.
  """
  def pay(%__MODULE__{} = cost, %ManaPool{} = pool) do
    case pay_specific(cost, pool) do
      {:ok, pool} -> pay_generic(cost.generic, pool)
      {:error, reason} -> {:error, reason}
    end
  end

  defp pay_specific(%__MODULE__{} = cost, %ManaPool{} = pool) do
    [:white, :blue, :black, :red, :green, :colorless]
    |> Enum.reduce_while({:ok, pool}, fn color, {:ok, pool} ->
      case spend_many(pool, color, Map.fetch!(cost, color)) do
        {:ok, pool} -> {:cont, {:ok, pool}}
        {:error, reason} -> {:halt, {:error, reason}}
      end
    end)
  end

  defp spend_many(%ManaPool{} = pool, _color, amount) when amount <= 0, do: {:ok, pool}

  defp spend_many(%ManaPool{} = pool, color, amount) do
    Enum.reduce_while(1..amount, {:ok, pool}, fn _index, {:ok, pool} ->
      case ManaPool.spend(pool, color) do
        {:ok, pool} -> {:cont, {:ok, pool}}
        {:error, reason} -> {:halt, {:error, reason}}
      end
    end)
  end

  defp pay_generic(amount, %ManaPool{} = pool) when amount <= 0, do: {:ok, pool}

  defp pay_generic(amount, %ManaPool{} = pool) do
    if ManaPool.total(pool) < amount do
      {:error, {:insufficient_mana, :generic}}
    else
      {:ok, spend_generic(pool, amount)}
    end
  end

  defp spend_generic(%ManaPool{} = pool, 0), do: pool

  defp spend_generic(%ManaPool{} = pool, amount) do
    color =
      [:generic, :colorless, :white, :blue, :black, :red, :green]
      |> Enum.find(&(Map.fetch!(pool, &1) > 0))

    {:ok, pool} = ManaPool.spend(pool, color)
    spend_generic(pool, amount - 1)
  end
end
