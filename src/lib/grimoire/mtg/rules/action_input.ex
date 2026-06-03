defmodule Grimoire.Mtg.Rules.ActionInput do
  @moduledoc """
  Describes caller-supplied input accepted by a current legal action.

  `Action.input_keys` remains the compatibility contract for applying actions.
  This struct adds enough typed metadata for UI and AI callers to understand the
  expected input without guessing from action IDs or ad hoc argument names.
  """

  @type t :: %__MODULE__{
          key: atom(),
          kind: atom(),
          required?: boolean(),
          min: non_neg_integer() | nil,
          max: non_neg_integer() | nil,
          options: list(),
          visibility: :public | :controller
        }

  @enforce_keys [:key, :kind]
  defstruct [
    :key,
    :kind,
    required?: true,
    min: nil,
    max: nil,
    options: [],
    visibility: :controller
  ]

  @doc """
  Builds input metadata for a legal action.
  """
  def new!(key, kind, attrs \\ []) when is_atom(key) and is_atom(kind) do
    struct!(__MODULE__, Keyword.merge([key: key, kind: kind], attrs))
  end

  @doc """
  Serializes input metadata for browser and AI read models.
  """
  def to_map(%__MODULE__{} = input) do
    %{
      key: input.key,
      kind: input.kind,
      required?: input.required?,
      min: input.min,
      max: input.max,
      options: input.options,
      visibility: input.visibility
    }
  end
end
