defmodule Grimoire.Collection.CardSummary do
  @moduledoc """
  Grouped collection summary built from one or more identical owned copies.
  """

  @derive {Phoenix.Param, key: :id}

  defstruct [
    :id,
    :user_id,
    :game,
    :name,
    :set_code,
    :collector_number,
    :catalog_print_id,
    :catalog_print,
    :finish,
    :condition,
    :notes,
    :copy_count,
    :quantity,
    :unit_price_usd,
    :estimated_value_usd,
    :valuation_status,
    :updated_at,
    :inserted_at
  ]
end
