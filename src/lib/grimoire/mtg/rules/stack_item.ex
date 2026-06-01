defmodule Grimoire.Mtg.Rules.StackItem do
  @moduledoc """
  Stack entry for spells and later triggered or activated abilities.
  """

  @enforce_keys [:id, :type, :controller_id]
  defstruct [
    :id,
    :type,
    :controller_id,
    :owner_id,
    :object,
    :source_object_id,
    payload: %{}
  ]
end
