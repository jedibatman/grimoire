defmodule Grimoire.Mtg.Rules.CardCapability do
  @moduledoc """
  Hand-authored or adapter-derived executable card capability metadata.

  Capabilities are deliberately explicit. Unsupported cards must stay visible to
  validation and simulation instead of being silently approximated.
  """

  @type t :: %__MODULE__{
          oracle_card_id: binary(),
          name: binary(),
          support_status: :supported | :unsupported | atom(),
          type_line: binary() | nil,
          supertypes: [binary()],
          card_types: [binary()],
          subtypes: [binary()],
          mana_costs: [binary()],
          color_identity: [binary()],
          abilities: [map()],
          effects: [map()],
          unsupported_reasons: [atom()]
        }

  @enforce_keys [:oracle_card_id, :name, :support_status]
  defstruct [
    :oracle_card_id,
    :name,
    :support_status,
    type_line: nil,
    supertypes: [],
    card_types: [],
    subtypes: [],
    mana_costs: [],
    color_identity: [],
    abilities: [],
    effects: [],
    unsupported_reasons: []
  ]
end
