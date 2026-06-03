defmodule Grimoire.Mtg.Rules.Target do
  @moduledoc """
  Engine target identity selected by a spell or ability.

  Targets are intentionally identity-only. Legality is checked against the
  current game state when the target is chosen and again when the effect
  resolves.
  """

  @type target_type :: :player | :object | :stack_item
  @type t :: %__MODULE__{id: binary(), type: target_type()}

  @enforce_keys [:id, :type]
  defstruct [:id, :type]

  @valid_types [:player, :object, :stack_item]

  @doc """
  Creates a target identity.
  """
  def new(type, id) when is_binary(id) do
    case normalize_type(type) do
      {:ok, type} -> {:ok, %__MODULE__{id: id, type: type}}
      {:error, reason} -> {:error, reason}
    end
  end

  @doc """
  Normalizes caller or engine target input into a target identity.
  """
  def from_input(%__MODULE__{} = target), do: {:ok, target}

  def from_input(target) when is_map(target) do
    id = Map.get(target, :id, Map.get(target, "id"))
    type = Map.get(target, :type, Map.get(target, "type"))

    if is_binary(id) do
      new(type, id)
    else
      {:error, :invalid_target_id}
    end
  end

  def from_input(_target), do: {:error, :invalid_target_shape}

  @doc """
  Returns the stable key used to compare target identities.
  """
  def key(%__MODULE__{id: id, type: type}), do: {type, id}

  @doc """
  Serializes a target for event and stack payloads.
  """
  def to_map(%__MODULE__{id: id, type: type}), do: %{id: id, type: type}

  defp normalize_type(type) when type in @valid_types, do: {:ok, type}
  defp normalize_type("player"), do: {:ok, :player}
  defp normalize_type("object"), do: {:ok, :object}
  defp normalize_type("stack_item"), do: {:ok, :stack_item}
  defp normalize_type(_type), do: {:error, :invalid_target_type}
end
