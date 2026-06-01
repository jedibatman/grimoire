defmodule Grimoire.Mtg.Rules.Event do
  @moduledoc """
  Canonical event emitted by the pure rules engine.
  """

  @enforce_keys [:index, :type]
  defstruct [:index, :type, player_id: nil, object_id: nil, zone: nil, metadata: %{}, hash: nil]

  @doc """
  Builds an event and attaches a deterministic state-independent event hash.
  """
  def build(attrs) when is_map(attrs) do
    event = struct!(__MODULE__, attrs)
    %{event | hash: hash(event)}
  end

  @doc """
  Hashes canonical event content.
  """
  def hash(%__MODULE__{} = event) do
    event
    |> Map.from_struct()
    |> Map.drop([:hash])
    |> canonical_term()
    |> :erlang.term_to_binary()
    |> then(&:crypto.hash(:sha256, &1))
    |> Base.encode16(case: :lower)
  end

  defp canonical_term(value) when is_map(value) do
    value
    |> Enum.sort_by(fn {key, _value} -> to_string(key) end)
    |> Enum.map(fn {key, value} -> {key, canonical_term(value)} end)
  end

  defp canonical_term(values) when is_list(values), do: Enum.map(values, &canonical_term/1)
  defp canonical_term(value), do: value
end
