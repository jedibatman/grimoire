defmodule Grimoire.Mtg.Rules.Scenario do
  @moduledoc """
  Deterministic scenario runner for playtesting and engine regression fixtures.
  """

  alias Grimoire.Mtg.Rules
  alias Grimoire.Mtg.Rules.{Action, CapabilityBundle, Game, Replay, SnapshotBundle}

  @enforce_keys [:snapshot_bundle, :format, :seats, :seed]
  defstruct [
    :snapshot_bundle,
    :format,
    :seats,
    :seed,
    actions: [],
    policy: :scripted,
    metadata: %{}
  ]

  @doc """
  Runs a scripted scenario and returns a deterministic summary.
  """
  def run(%__MODULE__{} = scenario) do
    with {:ok, initial_game} <-
           Rules.new_game(
             scenario.snapshot_bundle,
             scenario.format,
             scenario.seats,
             scenario.seed
           ),
         replay = Rules.replay_from_game(initial_game, scenario.actions),
         {:ok, game} <- apply_actions(initial_game, scenario.actions),
         {:ok, replayed_game} <- Rules.replay(replay, scenario.snapshot_bundle) do
      {:ok, summary(scenario, game, replayed_game, replay)}
    end
  end

  @doc """
  Builds a fixed-seed scenario from plain attributes.
  """
  def new(attrs) when is_map(attrs) do
    struct!(__MODULE__, attrs)
  end

  defp apply_actions(%Game{} = game, actions) do
    Enum.reduce_while(actions, {:ok, game}, fn
      %Action{} = action, {:ok, game} ->
        case Rules.apply_action(game, action) do
          {:ok, game} -> {:cont, {:ok, game}}
          {:error, reason} -> {:halt, {:error, {:action_failed, action.id, reason}}}
        end

      action, {:ok, _game} ->
        {:halt, {:error, {:invalid_action, action}}}
    end)
  end

  defp summary(
         %__MODULE__{} = scenario,
         %Game{} = game,
         %Game{} = replayed_game,
         %Replay{} = replay
       ) do
    %{
      status: game.status,
      format: game.format,
      seed: game.seed,
      policy: scenario.policy,
      action_count: length(scenario.actions),
      event_count: length(game.events),
      state_hash: game.state_hash,
      replay_state_hash: replayed_game.state_hash,
      replay_verified?: replayed_game.state_hash == game.state_hash,
      snapshot_digest: game.snapshot_digest,
      replay_snapshot_digest: replay.snapshot_digest,
      versions: versions(scenario.snapshot_bundle),
      unsupported: unsupported(scenario),
      players: player_summary(game),
      metadata: scenario.metadata
    }
  end

  defp versions(%SnapshotBundle{} = bundle) do
    %{
      engine: bundle.engine_version,
      rng: bundle.rng_algorithm,
      capabilities: version(bundle.capabilities),
      ruleset: version(bundle.ruleset),
      banlist: version(bundle.banlist),
      catalog: version(bundle.catalog)
    }
  end

  defp version(%{version: version}), do: version
  defp version(%{source_version: version}), do: version
  defp version(%{rules_version: version}), do: version
  defp version(_value), do: nil

  defp unsupported(
         %__MODULE__{
           snapshot_bundle: %SnapshotBundle{capabilities: %CapabilityBundle{} = bundle}
         } = scenario
       ) do
    seat_card_ids = seat_card_ids(scenario.seats)
    known_card_ids = Map.keys(bundle.cards_by_oracle_id) |> MapSet.new()

    missing_card_ids =
      seat_card_ids
      |> Enum.reject(&MapSet.member?(known_card_ids, &1))
      |> Enum.sort()

    unsupported_card_ids =
      seat_card_ids
      |> Enum.filter(&(&1 in bundle.unsupported_card_ids))
      |> Enum.sort()

    %{
      card_ids: (unsupported_card_ids ++ missing_card_ids) |> Enum.uniq() |> Enum.sort(),
      missing_card_ids: missing_card_ids,
      rules: unsupported_rules(scenario),
      catalog_insufficient?: missing_card_ids != []
    }
  end

  defp unsupported(%__MODULE__{} = scenario) do
    %{
      card_ids: seat_card_ids(scenario.seats),
      missing_card_ids: seat_card_ids(scenario.seats),
      rules: unsupported_rules(scenario),
      catalog_insufficient?: true
    }
  end

  defp unsupported_rules(%__MODULE__{metadata: metadata}) do
    Map.get(metadata, :unsupported_rules) || Map.get(metadata, "unsupported_rules") || []
  end

  defp seat_card_ids(seats) do
    seats
    |> Enum.flat_map(fn seat ->
      []
      |> Kernel.++(Map.get(seat, :library, []))
      |> Kernel.++(Map.get(seat, :commanders, []))
      |> Kernel.++(Map.get(seat, :battlefield, []))
    end)
    |> Enum.map(&card_id/1)
    |> Enum.reject(&is_nil/1)
    |> Enum.uniq()
    |> Enum.sort()
  end

  defp card_id(%_struct{} = card), do: card |> Map.from_struct() |> card_id()
  defp card_id(card_id) when is_binary(card_id), do: card_id

  defp card_id(card) when is_map(card) do
    Map.get(card, :card_id) || Map.get(card, :oracle_card_id) || Map.get(card, :id) ||
      Map.get(card, "card_id") || Map.get(card, "oracle_card_id") || Map.get(card, "id")
  end

  defp card_id(_card), do: nil

  defp player_summary(%Game{} = game) do
    game.players
    |> Enum.map(fn {player_id, player} ->
      {player_id,
       %{
         life: player.life,
         lost?: player.lost?,
         library_count: length(player.zones.library),
         hand_count: length(player.zones.hand),
         battlefield_count: length(player.zones.battlefield),
         graveyard_count: length(player.zones.graveyard),
         command_count: length(player.zones.command)
       }}
    end)
    |> Map.new()
  end
end
