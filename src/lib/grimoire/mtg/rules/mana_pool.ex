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
            generic: 0,
            restricted: []

  @doc """
  Adds mana to a pool.
  """
  def add(%__MODULE__{} = pool, mana) when is_map(mana) do
    {restricted_entries, mana} = pop_restricted_entries(mana)

    mana
    |> Enum.reduce(pool, fn {color, amount}, pool ->
      normalized_color = normalize_color(color)
      amount = normalize_amount(amount)

      if normalized_color in @colors do
        Map.update!(pool, normalized_color, &(&1 + amount))
      else
        pool
      end
    end)
    |> add_restricted_entries(restricted_entries)
  end

  @doc """
  Spends one unit of a specific mana type.
  """
  def spend(%__MODULE__{} = pool, color, spend_context \\ %{}) do
    color = normalize_color(color)

    cond do
      color in @colors and Map.fetch!(pool, color) > 0 ->
        {:ok, Map.update!(pool, color, &(&1 - 1))}

      color in @colors ->
        spend_restricted(pool, color, spend_context)

      true ->
        {:error, {:insufficient_mana, color}}
    end
  end

  @doc """
  Returns available mana for generic-cost payment.
  """
  def total(%__MODULE__{} = pool) do
    unrestricted_total(pool) + restricted_total(pool.restricted)
  end

  @doc """
  Returns mana available for payment in the supplied spend context.
  """
  def payable_total(%__MODULE__{} = pool, spend_context \\ %{}) do
    unrestricted_total(pool) +
      (pool.restricted
       |> Enum.filter(&restriction_allows?(&1.restriction, spend_context))
       |> restricted_total())
  end

  defp pop_restricted_entries(mana) do
    restricted = Map.get(mana, :restricted, Map.get(mana, "restricted", []))

    {List.wrap(restricted), Map.drop(mana, [:restricted, "restricted"])}
  end

  defp add_restricted_entries(%__MODULE__{} = pool, entries) do
    entries
    |> Enum.map(&normalize_restricted_entry/1)
    |> Enum.reject(&is_nil/1)
    |> case do
      [] -> pool
      entries -> Map.update!(pool, :restricted, &(&1 ++ entries))
    end
  end

  defp normalize_restricted_entry(entry) when is_map(entry) do
    color = entry |> Map.get(:color, Map.get(entry, "color")) |> normalize_color()
    amount = entry |> Map.get(:amount, Map.get(entry, "amount")) |> normalize_amount()
    restriction = Map.get(entry, :restriction, Map.get(entry, "restriction"))

    if color in @colors and amount > 0 and is_map(restriction) do
      %{color: color, amount: amount, restriction: normalize_restriction(restriction)}
    end
  end

  defp normalize_restricted_entry(_entry), do: nil

  defp normalize_restriction(restriction) when is_map(restriction) do
    restriction
    |> Enum.map(fn {key, value} ->
      key = normalize_restriction_key(key)
      {key, normalize_restriction_value(key, value)}
    end)
    |> Map.new()
  end

  defp normalize_restriction_key("type"), do: :type
  defp normalize_restriction_key("card_types"), do: :card_types
  defp normalize_restriction_key(key), do: key

  defp normalize_restriction_value(:type, "cast_card_type"), do: :cast_card_type
  defp normalize_restriction_value(_key, value), do: value

  defp spend_restricted(%__MODULE__{} = pool, color, spend_context) do
    case Enum.split_while(pool.restricted, fn entry ->
           entry.color != color or not restriction_allows?(entry.restriction, spend_context)
         end) do
      {_before, []} ->
        {:error, {:insufficient_mana, color}}

      {before_entries, [entry | after_entries]} ->
        entry = %{entry | amount: entry.amount - 1}
        remaining_entries = if entry.amount > 0, do: [entry | after_entries], else: after_entries
        {:ok, %{pool | restricted: before_entries ++ remaining_entries}}
    end
  end

  defp unrestricted_total(%__MODULE__{} = pool) do
    pool
    |> Map.from_struct()
    |> Map.drop([:restricted])
    |> Map.values()
    |> Enum.sum()
  end

  defp restricted_total(entries) do
    Enum.reduce(entries, 0, &(&1.amount + &2))
  end

  defp restriction_allows?(%{type: :cast_card_type, card_types: card_types}, %{
         action: :cast,
         card_types: spend_card_types
       })
       when is_list(card_types) and is_list(spend_card_types) do
    card_types
    |> MapSet.new()
    |> MapSet.disjoint?(MapSet.new(spend_card_types))
    |> Kernel.not()
  end

  defp restriction_allows?(_restriction, _spend_context), do: false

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
