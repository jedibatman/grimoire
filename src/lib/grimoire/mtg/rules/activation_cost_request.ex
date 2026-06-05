defmodule Grimoire.Mtg.Rules.ActivationCostRequest do
  @moduledoc """
  Describes the cost currently required by an activated ability legal action.
  """

  alias Grimoire.Mtg.Rules.Cost

  @type t :: %__MODULE__{
          type: :activation_cost,
          object_id: binary(),
          ability_index: non_neg_integer(),
          tap?: boolean(),
          sacrifice_self?: boolean(),
          discard_self?: boolean(),
          mana: Cost.t() | nil,
          life: non_neg_integer(),
          payment: :mana_pool,
          payable?: boolean()
        }

  @enforce_keys [:object_id, :ability_index]
  defstruct type: :activation_cost,
            object_id: nil,
            ability_index: nil,
            tap?: false,
            sacrifice_self?: false,
            discard_self?: false,
            mana: nil,
            life: 0,
            payment: :mana_pool,
            payable?: true

  @doc """
  Builds an activation-cost request for legal-action and playtester read models.
  """
  def activation!(object_id, ability_index, attrs \\ [])
      when is_binary(object_id) and is_integer(ability_index) and ability_index >= 0 do
    struct!(__MODULE__, Keyword.merge(attrs, object_id: object_id, ability_index: ability_index))
  end

  @doc """
  Serializes activation-cost metadata for browser and AI callers.
  """
  def to_map(%__MODULE__{} = request) do
    %{
      type: request.type,
      object_id: request.object_id,
      ability_index: request.ability_index,
      tap?: request.tap?,
      sacrifice_self?: request.sacrifice_self?,
      discard_self?: request.discard_self?,
      mana: Cost.to_map(request.mana),
      life: request.life,
      payment: request.payment,
      payable?: request.payable?
    }
  end
end
