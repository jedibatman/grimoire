defmodule Grimoire.Decks.Playtest.ActionLogEntry do
  @moduledoc """
  Redactable action-log entry for playtest sessions.

  Public metadata is visible to every viewer. Private metadata is keyed by
  player ID and only appears in that player's read model.
  """

  @enforce_keys [:index, :player_id, :action_id, :action_type]
  defstruct [
    :index,
    :player_id,
    :action_id,
    :action_type,
    :state_hash_before,
    :state_hash_after,
    engine_input: %{},
    public: %{},
    private_by_player_id: %{}
  ]

  @doc """
  Builds an action-log entry from plain attributes.
  """
  def new(index, attrs) when is_integer(index) and is_map(attrs) do
    %__MODULE__{
      index: index,
      player_id: map_value(attrs, :player_id),
      action_id: map_value(attrs, :action_id),
      action_type: map_value(attrs, :action_type),
      state_hash_before: map_value(attrs, :state_hash_before),
      state_hash_after: map_value(attrs, :state_hash_after),
      engine_input: map_value(attrs, :engine_input) || %{},
      public: map_value(attrs, :public) || %{},
      private_by_player_id: map_value(attrs, :private_by_player_id) || %{}
    }
  end

  @doc """
  Returns a viewer-redacted action-log entry.
  """
  def view(%__MODULE__{} = entry, nil), do: redacted_view(entry, %{})

  def view(%__MODULE__{} = entry, viewer_id) do
    redacted_view(entry, Map.get(entry.private_by_player_id, viewer_id, %{}))
  end

  defp redacted_view(%__MODULE__{} = entry, private) do
    %{
      index: entry.index,
      player_id: entry.player_id,
      action_id: entry.action_id,
      action_type: entry.action_type,
      state_hash_before: entry.state_hash_before,
      state_hash_after: entry.state_hash_after,
      public: entry.public,
      private: private
    }
  end

  defp map_value(map, key) when is_map(map), do: Map.get(map, key) || Map.get(map, to_string(key))
end
