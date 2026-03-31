defmodule Grimoire.Collection.Valuation do
  @moduledoc """
  Finish- and condition-aware collection valuation helpers.
  """

  alias Decimal, as: D
  alias Grimoire.Catalog.Print

  @type valuation_status :: :priced | :missing_finish | :missing_price

  @doc """
  Returns the configured condition multiplier for the given condition.
  """
  def condition_multiplier(condition) when is_binary(condition) do
    condition
    |> String.to_existing_atom()
    |> condition_multiplier()
  rescue
    ArgumentError -> nil
  end

  def condition_multiplier(condition) when is_atom(condition) do
    configured_condition_multipliers()
    |> Map.get(condition)
  end

  @doc """
  Returns the normalized USD base price for the given finish.
  """
  def base_price_usd(%Print{} = print, :nonfoil), do: print.price_usd
  def base_price_usd(%Print{} = print, :foil), do: print.price_usd_foil || print.price_usd

  def base_price_usd(%Print{} = print, :etched) do
    print.price_usd_etched || print.price_usd_foil || print.price_usd
  end

  def base_price_usd(%Print{}, :unknown), do: nil
  def base_price_usd(_print, _finish), do: nil

  @doc """
  Returns valuation metadata for a grouped collection summary.
  """
  def valuation(copy_count, finish, condition, %Print{} = print)
      when is_integer(copy_count) and copy_count > 0 do
    with false <- finish == :unknown,
         %D{} = unit_price <- base_price_usd(print, finish),
         %D{} = multiplier <- condition_multiplier(condition) do
      %{
        valuation_status: :priced,
        unit_price_usd: unit_price,
        estimated_value_usd: D.mult(unit_price, D.mult(int_decimal(copy_count), multiplier))
      }
    else
      true ->
        missing_finish()

      nil ->
        missing_price()
    end
  end

  def valuation(_copy_count, _finish, _condition, _print), do: missing_price()

  defp missing_finish do
    %{valuation_status: :missing_finish, unit_price_usd: nil, estimated_value_usd: nil}
  end

  defp missing_price do
    %{valuation_status: :missing_price, unit_price_usd: nil, estimated_value_usd: nil}
  end

  defp configured_condition_multipliers do
    Application.get_env(:grimoire, __MODULE__, [])
    |> Keyword.get(:condition_multipliers, %{})
    |> Enum.into(%{}, fn {condition, multiplier} ->
      {condition, decimal(multiplier)}
    end)
  end

  defp decimal(%D{} = value), do: value
  defp decimal(value) when is_float(value), do: D.from_float(value)
  defp decimal(value) when is_integer(value), do: D.new(value)
  defp decimal(value) when is_binary(value), do: D.new(value)

  defp int_decimal(value), do: D.new(value)
end
