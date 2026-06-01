defmodule Grimoire.Mtg.Rules.ManaPool do
  @moduledoc """
  Pure mana pool used by payment and casting primitives.
  """

  @colors [:white, :blue, :black, :red, :green, :colorless, :generic]

  @enforce_keys []
  defstruct white: 0,
            blue: 0,
            black: 0,
            red: 0,
            green: 0,
            colorless: 0,
            generic: 0

  @doc """
  Adds mana to a pool.
  """
  def add(%__MODULE__{} = pool, mana) when is_map(mana) do
    Enum.reduce(mana, pool, fn {color, amount}, pool ->
      normalized_color = normalize_color(color)
      amount = normalize_amount(amount)

      if normalized_color in @colors do
        Map.update!(pool, normalized_color, &(&1 + amount))
      else
        pool
      end
    end)
  end

  @doc """
  Spends one unit of a specific mana type.
  """
  def spend(%__MODULE__{} = pool, color) do
    color = normalize_color(color)

    if color in @colors and Map.fetch!(pool, color) > 0 do
      {:ok, Map.update!(pool, color, &(&1 - 1))}
    else
      {:error, {:insufficient_mana, color}}
    end
  end

  @doc """
  Returns available mana for generic-cost payment.
  """
  def total(%__MODULE__{} = pool) do
    pool
    |> Map.from_struct()
    |> Map.values()
    |> Enum.sum()
  end

  defp normalize_color("W"), do: :white
  defp normalize_color("U"), do: :blue
  defp normalize_color("B"), do: :black
  defp normalize_color("R"), do: :red
  defp normalize_color("G"), do: :green
  defp normalize_color("C"), do: :colorless

  defp normalize_color(color) when is_binary(color),
    do: color |> String.downcase() |> String.to_atom()

  defp normalize_color(color), do: color

  defp normalize_amount(amount) when is_integer(amount) and amount > 0, do: amount
  defp normalize_amount(_amount), do: 0
end
