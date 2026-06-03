defmodule Grimoire.Mtg.Rules.CostRequest do
  @moduledoc """
  Describes the cost currently required by a legal action.

  The first contract is descriptive: current casting still pays automatically
  from the player's mana pool once the action is legal. The request shape gives
  UI and AI callers a stable place to understand base costs, commander tax, and
  the final payable total before later slices add alternate costs, X choices,
  reductions, and spending restrictions.
  """

  alias Grimoire.Mtg.Rules.Cost

  @type t :: %__MODULE__{
          type: :casting_cost,
          source_zone: atom(),
          base: Cost.t() | nil,
          additions: list(map()),
          reductions: list(map()),
          total: Cost.t() | nil,
          payment: :mana_pool,
          payable?: boolean()
        }

  @enforce_keys [:source_zone]
  defstruct type: :casting_cost,
            source_zone: nil,
            base: nil,
            additions: [],
            reductions: [],
            total: nil,
            payment: :mana_pool,
            payable?: true

  @doc """
  Builds a casting-cost request from the computed cost pieces.
  """
  def casting!(source_zone, base, total, attrs \\ []) when is_atom(source_zone) do
    commander_tax = Keyword.get(attrs, :commander_tax, 0) || 0
    attrs = Keyword.drop(attrs, [:commander_tax])

    additions =
      attrs
      |> Keyword.get(:additions, [])
      |> maybe_add_commander_tax(commander_tax)

    struct!(
      __MODULE__,
      Keyword.merge(attrs,
        source_zone: source_zone,
        base: base,
        additions: additions,
        total: total
      )
    )
  end

  @doc """
  Serializes cost metadata for browser and AI read models.
  """
  def to_map(%__MODULE__{} = request) do
    %{
      type: request.type,
      source_zone: request.source_zone,
      base: Cost.to_map(request.base),
      additions: request.additions,
      reductions: request.reductions,
      total: Cost.to_map(request.total),
      payment: request.payment,
      payable?: request.payable?
    }
  end

  defp maybe_add_commander_tax(additions, amount) when amount > 0 do
    additions ++ [%{type: :commander_tax, generic: amount}]
  end

  defp maybe_add_commander_tax(additions, _amount), do: additions
end
