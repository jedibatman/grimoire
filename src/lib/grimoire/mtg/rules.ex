defmodule Grimoire.Mtg.Rules do
  @moduledoc """
  Pure deterministic MTG rules-engine facade.

  This boundary consumes immutable snapshot data and returns immutable game
  states. It does not access Repo, Ecto schemas, application config, or external
  services.
  """

  alias Grimoire.Mtg.Rules.{Action, Event, Format, Game, Replay, SnapshotBundle}

  @doc """
  Creates a deterministic game from immutable snapshots, seats, and a seed.
  """
  def new_game(%SnapshotBundle{} = snapshot_bundle, format, seats, seed) when is_list(seats) do
    Game.new(snapshot_bundle, Format.normalize!(format), seats, seed)
  end

  @doc """
  Returns a viewer-scoped game view.
  """
  def view(%Game{} = game, viewer), do: Game.view(game, viewer)

  @doc """
  Returns stable legal actions for a player/viewer pair.
  """
  def legal_actions(%Game{} = game, player_id, _viewer) do
    cond do
      game.status != :waiting ->
        []

      not Map.has_key?(game.players, player_id) ->
        []

      game.players[player_id].lost? ->
        []

      game.format == :commander and game.setup[:phase] == :mulligans ->
        setup_actions(game, player_id)

      game.priority_player_id != player_id ->
        []

      true ->
        player = Map.fetch!(game.players, player_id)

        draw_actions =
          if player.zones.library == [] do
            []
          else
            [%Action{id: "draw", player_id: player_id, type: :draw}]
          end

        cast_actions =
          player.zones.hand
          |> Enum.filter(&castable?/1)
          |> Enum.sort_by(& &1.id)
          |> Enum.map(fn object ->
            %Action{
              id: "cast:#{object.id}",
              player_id: player_id,
              type: :cast_spell,
              args: %{object_id: object.id}
            }
          end)

        draw_actions ++
          cast_actions ++
          [%Action{id: "pass_priority", player_id: player_id, type: :pass_priority}]
    end
  end

  @doc """
  Applies one legal action and returns the updated game.
  """
  def apply_action(%Game{} = game, %Action{} = action) do
    case action.type do
      :draw ->
        Game.draw(game, action.player_id)

      :cast_spell ->
        Game.cast_spell(game, action.player_id, Map.get(action.args, :object_id))

      :mulligan ->
        Game.take_mulligan(game, action.player_id)

      :keep_hand ->
        Game.keep_opening_hand(game, action.player_id)

      :bottom_hand ->
        Game.bottom_opening_hand_cards(
          game,
          action.player_id,
          Map.get(action.args, :object_ids, [])
        )

      :pass_priority ->
        Game.pass_priority(game, action.player_id)

      _type ->
        {:error, :unsupported_action}
    end
  end

  @doc """
  Increments commander tax for a commander designation.
  """
  def increment_commander_tax(%Game{} = game, commander_designation_id) do
    Game.increment_commander_tax(game, commander_designation_id)
  end

  @doc """
  Begins combat for the active player.
  """
  def begin_combat(%Game{} = game), do: Game.begin_combat(game)

  @doc """
  Declares attackers for the active player.
  """
  def declare_attackers(%Game{} = game, player_id, attackers),
    do: Game.declare_attackers(game, player_id, attackers)

  @doc """
  Declares blockers for a defending player.
  """
  def declare_blockers(%Game{} = game, player_id, blockers),
    do: Game.declare_blockers(game, player_id, blockers)

  @doc """
  Assigns and applies combat damage.
  """
  def assign_combat_damage(%Game{} = game), do: Game.assign_combat_damage(game)

  @doc """
  Applies the current state-based-action framework.
  """
  def check_state_based_actions(%Game{} = game), do: Game.check_state_based_actions(game)

  @doc """
  Returns APNAP order for simultaneous choices.
  """
  def apnap_order(%Game{} = game), do: Game.apnap_order(game)

  @doc """
  Advances deterministic automation until the next choice or step budget limit.
  """
  def advance_until_choice(%Game{} = game, opts \\ []) do
    step_budget = Keyword.get(opts, :step_budget, 100)

    cond do
      step_budget <= 0 -> {:error, :step_budget_exhausted}
      game.status == :finished -> {:ok, game}
      true -> {:ok, %{game | status: :waiting}}
    end
  end

  @doc """
  Replays an action trace from the same immutable snapshot bundle.
  """
  def replay(%Replay{} = replay, %SnapshotBundle{} = snapshot_bundle) do
    with :ok <- verify_snapshot_digest(replay, snapshot_bundle),
         {:ok, game} <-
           new_game(snapshot_bundle, replay.format, replay.seats, replay.seed) do
      apply_replay_actions(game, replay.actions)
    end
  end

  @doc """
  Builds a replay payload from an existing game and actions.
  """
  def replay_from_game(%Game{} = game, actions) when is_list(actions) do
    %Replay{
      format: game.format,
      seats: game.seats,
      seed: game.seed,
      snapshot_digest: game.snapshot_digest,
      actions: actions
    }
  end

  @doc """
  Creates a canonical event hash for trace assertions.
  """
  def event_hash(%Event{} = event), do: Event.hash(event)

  defp apply_replay_actions(%Game{} = game, actions) do
    Enum.reduce_while(actions, {:ok, game}, fn action, {:ok, current_game} ->
      case apply_action(current_game, action) do
        {:ok, next_game} -> {:cont, {:ok, next_game}}
        {:error, reason} -> {:halt, {:error, reason}}
      end
    end)
  end

  defp castable?(%{metadata: %{castable?: true}}), do: true
  defp castable?(%{metadata: %{"castable?" => true}}), do: true
  defp castable?(_object), do: false

  defp setup_actions(%Game{} = game, player_id) do
    kept? = player_id in (game.setup[:kept_player_ids] || [])
    waiting_bottom_player_ids = game.setup[:waiting_bottom_player_ids] || []
    bottom_count = get_in(game.setup, [:bottom_counts, player_id]) || 0

    cond do
      player_id in waiting_bottom_player_ids ->
        [
          %Action{
            id: "bottom_hand",
            player_id: player_id,
            type: :bottom_hand,
            args: %{required_count: bottom_count}
          }
        ]

      waiting_bottom_player_ids != [] ->
        []

      setup_choice_unavailable?(game, player_id, kept?) ->
        []

      true ->
        keep_or_mulligan_actions(game, player_id)
    end
  end

  defp setup_choice_unavailable?(%Game{} = game, player_id, kept?) do
    declared? = Map.has_key?(game.setup[:mulligan_declarations] || %{}, player_id)

    declared? or kept? or Game.setup_declarer_id(game) != player_id
  end

  defp keep_or_mulligan_actions(%Game{} = game, player_id) do
    keep_action = %Action{id: "keep_hand", player_id: player_id, type: :keep_hand}

    if Game.mulligan_allowed?(game, player_id) do
      [keep_action, %Action{id: "mulligan", player_id: player_id, type: :mulligan}]
    else
      [keep_action]
    end
  end

  defp verify_snapshot_digest(%Replay{} = replay, %SnapshotBundle{} = snapshot_bundle) do
    if replay.snapshot_digest == SnapshotBundle.digest(snapshot_bundle) do
      :ok
    else
      {:error, :snapshot_digest_mismatch}
    end
  end
end
