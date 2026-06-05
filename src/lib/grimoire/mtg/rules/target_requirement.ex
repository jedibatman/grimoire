defmodule Grimoire.Mtg.Rules.TargetRequirement do
  @moduledoc """
  Target requirement for current executable spell/effect targets.

  This deliberately supports only the single-target shapes the rules engine can
  resolve today. Multi-target, modal, optional, and variable target requirements
  must use new explicit shapes before cards depending on them can be supported.
  """

  @type requirement_type ::
          :any_target
          | :artifact
          | :artifact_enchantment_or_planeswalker
          | :creature
          | :nonland_permanent
          | :opponent_player
          | :player
          | :spell
          | :unsupported
  @type t :: %__MODULE__{
          type: requirement_type(),
          min: non_neg_integer(),
          max: non_neg_integer(),
          reason: atom() | nil
        }

  @enforce_keys [:type]
  defstruct [:type, min: 1, max: 1, reason: nil]

  @supported_types [
    :any_target,
    :artifact,
    :artifact_enchantment_or_planeswalker,
    :creature,
    :nonland_permanent,
    :opponent_player,
    :player,
    :spell
  ]

  @doc """
  Builds a supported single-target requirement.
  """
  def new(type) when type in @supported_types, do: %__MODULE__{type: type}

  @doc """
  Builds an explicit unsupported target requirement.
  """
  def unsupported(reason), do: %__MODULE__{type: :unsupported, min: 0, max: 0, reason: reason}

  @doc """
  Returns whether this requirement is currently executable.
  """
  def supported?(%__MODULE__{type: type}), do: type in @supported_types
end
