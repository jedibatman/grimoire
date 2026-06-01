defmodule Grimoire.Mtg.Rules.SnapshotBundle do
  @moduledoc """
  Immutable input bundle for pure rules-engine simulations.
  """

  @enforce_keys [:ruleset, :banlist, :catalog, :capabilities]
  defstruct [
    :ruleset,
    :banlist,
    :catalog,
    :capabilities,
    engine_version: "m4-foundation-v1",
    rng_algorithm: "sha256-sort-v1"
  ]

  @doc """
  Returns a canonical digest binding a simulation to its immutable inputs.
  """
  def digest(%__MODULE__{} = bundle) do
    bundle
    |> canonical_term()
    |> :erlang.term_to_binary()
    |> then(&:crypto.hash(:sha256, &1))
    |> Base.encode16(case: :lower)
  end

  defp canonical_term(%_struct{} = value) do
    value
    |> Map.from_struct()
    |> Map.put(:__struct__, inspect(value.__struct__))
    |> canonical_term()
  end

  defp canonical_term(value) when is_map(value) do
    value
    |> Enum.sort_by(fn {key, _value} -> to_string(key) end)
    |> Enum.map(fn {key, value} -> {key, canonical_term(value)} end)
  end

  defp canonical_term(values) when is_list(values), do: Enum.map(values, &canonical_term/1)

  defp canonical_term(values) when is_tuple(values),
    do: values |> Tuple.to_list() |> canonical_term()

  defp canonical_term(value), do: value
end
