defmodule Grimoire.Collection.Stats do
  @moduledoc """
  Aggregated collection metrics derived from grouped collection summaries.
  """

  alias Decimal, as: D

  defstruct total_value_usd: D.new("0"),
            total_copies: 0,
            unique_cards: 0,
            priced_groups: 0,
            missing_finish_groups: 0,
            missing_price_groups: 0
end
