defmodule Grimoire.Mtg.Rules.CapabilityRequirement do
  @moduledoc """
  A non-executable capability requirement detected from a card snapshot.

  Requirements are inventory and planning data. They describe mechanics the
  playtester must model before a card can be safely marked supported; they do
  not grant support on their own.
  """

  @enforce_keys [:code, :category]
  defstruct [
    :code,
    :category,
    confidence: :medium,
    source: nil,
    text: nil,
    details: %{}
  ]

  @type t :: %__MODULE__{
          code: atom(),
          category: atom(),
          confidence: :high | :medium | :low,
          source: atom() | nil,
          text: String.t() | nil,
          details: map()
        }

  @doc """
  Builds a normalized requirement struct.
  """
  def new(code, category, opts \\ []) when is_atom(code) and is_atom(category) do
    %__MODULE__{
      code: code,
      category: category,
      confidence: Keyword.get(opts, :confidence, :medium),
      source: Keyword.get(opts, :source),
      text: Keyword.get(opts, :text),
      details: Map.new(Keyword.get(opts, :details, %{}))
    }
  end
end
