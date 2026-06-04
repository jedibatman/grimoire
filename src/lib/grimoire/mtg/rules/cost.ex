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

  @type t :: %__MODULE__{
          white: non_neg_integer(),
          blue: non_neg_integer(),
          black: non_neg_integer(),
          red: non_neg_integer(),
          green: non_neg_integer(),
          colorless: non_neg_integer(),
          generic: non_neg_integer()
        }

  @doc """
  Attempts to pay a cost from a mana pool.
  """
  def pay(%__MODULE__{} = cost, %ManaPool{} = pool, spend_context \\ %{}) do
    case pay_specific(cost, pool, spend_context) do
      {:ok, pool} -> pay_generic(cost.generic, pool, spend_context)
      {:error, reason} -> {:error, reason}
    end
  end

  @doc """
  Adds generic mana to a cost.
  """
  def add_generic(nil, amount) when is_integer(amount) and amount > 0,
    do: %__MODULE__{generic: amount}

  def add_generic(%__MODULE__{} = cost, amount) when is_integer(amount) and amount > 0 do
    Map.update!(cost, :generic, &(&1 + amount))
  end

  def add_generic(cost, amount) when amount in [0, nil], do: cost

  @doc """
  Reduces generic mana from a cost without going below zero.
  """
  def reduce_generic(nil, _amount), do: nil

  def reduce_generic(%__MODULE__{} = cost, amount) when is_integer(amount) and amount > 0 do
    Map.update!(cost, :generic, &max(&1 - amount, 0))
  end

  def reduce_generic(cost, amount) when amount in [0, nil], do: cost

  @doc """
  Serializes a cost for legal-action and playtester read models.
  """
  def to_map(nil), do: nil

  def to_map(%__MODULE__{} = cost) do
    %{
      white: cost.white,
      blue: cost.blue,
      black: cost.black,
      red: cost.red,
      green: cost.green,
      colorless: cost.colorless,
      generic: cost.generic
    }
  end

  defp pay_specific(%__MODULE__{} = cost, %ManaPool{} = pool, spend_context) do
    [:white, :blue, :black, :red, :green, :colorless]
    |> Enum.reduce_while({:ok, pool}, fn color, {:ok, pool} ->
      case spend_many(pool, color, Map.fetch!(cost, color), spend_context) do
        {:ok, pool} -> {:cont, {:ok, pool}}
        {:error, reason} -> {:halt, {:error, reason}}
      end
    end)
  end

  defp spend_many(%ManaPool{} = pool, _color, amount, _spend_context) when amount <= 0,
    do: {:ok, pool}

  defp spend_many(%ManaPool{} = pool, color, amount, spend_context) do
    Enum.reduce_while(1..amount, {:ok, pool}, fn _index, {:ok, pool} ->
      case ManaPool.spend(pool, color, spend_context) do
        {:ok, pool} -> {:cont, {:ok, pool}}
        {:error, reason} -> {:halt, {:error, reason}}
      end
    end)
  end

  defp pay_generic(amount, %ManaPool{} = pool, _spend_context) when amount <= 0, do: {:ok, pool}

  defp pay_generic(amount, %ManaPool{} = pool, spend_context) do
    if ManaPool.payable_total(pool, spend_context) < amount do
      {:error, {:insufficient_mana, :generic}}
    else
      {:ok, spend_generic(pool, amount, spend_context)}
    end
  end

  defp spend_generic(%ManaPool{} = pool, 0, _spend_context), do: pool

  defp spend_generic(%ManaPool{} = pool, amount, spend_context) do
    color =
      [:generic, :colorless, :white, :blue, :black, :red, :green]
      |> Enum.find(&generic_spend_color_available?(pool, &1, spend_context))

    {:ok, pool} = ManaPool.spend(pool, color, spend_context)
    spend_generic(pool, amount - 1, spend_context)
  end

  defp generic_spend_color_available?(%ManaPool{} = pool, color, spend_context) do
    case ManaPool.spend(pool, color, spend_context) do
      {:ok, _pool} -> true
      {:error, _reason} -> false
    end
  end
end
