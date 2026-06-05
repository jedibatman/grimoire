defmodule Grimoire.Mtg.Rules do
  @moduledoc """
  Pure deterministic MTG rules-engine facade.

  This boundary consumes immutable snapshot data and returns immutable game
  states. It does not access Repo, Ecto schemas, application config, or external
  services.
  """

  alias Grimoire.Mtg.Rules.{
    Action,
    ActionInput,
    Event,
    Format,
    Game,
    Replay,
    SnapshotBundle,
    Target
  }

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
  def legal_actions(%Game{} = game, player_id, viewer) do
    cond do
      authorize_action_viewer(player_id, viewer) != :ok ->
        []

      game.status != :waiting ->
        []

      not Map.has_key?(game.players, player_id) ->
        []

      game.players[player_id].lost? ->
        []

      game.format == :commander and game.setup[:phase] == :mulligans ->
        setup_actions(game, player_id)

      true ->
        legal_gameplay_actions(game, player_id)
    end
  end

  defp legal_gameplay_actions(%Game{} = game, player_id) do
    case combat_declaration_actions(game, player_id) do
      [] -> priority_actions(game, player_id)
      actions -> actions
    end
  end

  defp priority_actions(%Game{} = game, player_id) do
    cond do
      combat_declaration_open?(game) ->
        []

      game.priority_player_id != player_id ->
        []

      Game.draw_step_pending?(game, player_id) ->
        [%Action{id: "draw", player_id: player_id, type: :draw}]

      true ->
        player_priority_actions(game, player_id)
    end
  end

  defp player_priority_actions(%Game{} = game, player_id) do
    player = Map.fetch!(game.players, player_id)

    land_actions(game, player_id, player) ++
      Game.mana_ability_actions(game, player_id) ++
      Game.activated_ability_actions(game, player_id) ++
      commander_cast_actions(game, player_id, player) ++
      hand_cast_actions(game, player_id, player) ++
      [pass_priority_action(game, player_id)]
  end

  defp pass_priority_action(%Game{} = game, player_id) do
    %Action{
      id: "pass_priority",
      player_id: player_id,
      type: :pass_priority,
      args: %{},
      input_keys: Game.pass_priority_input_keys(game, player_id),
      inputs: Game.pass_priority_inputs(game, player_id)
    }
  end

  defp land_actions(%Game{} = game, player_id, player) do
    player.zones.hand
    |> Enum.filter(&Game.playable_land?(game, player_id, &1))
    |> Enum.sort_by(& &1.id)
    |> Enum.map(fn object ->
      %Action{
        id: "play_land:#{object.id}",
        player_id: player_id,
        type: :play_land,
        args: %{object_id: object.id},
        input_keys: Game.land_play_input_keys(object),
        inputs: Game.land_play_inputs(game, player_id, object)
      }
    end)
  end

  defp commander_cast_actions(%Game{} = game, player_id, player) do
    player.zones.command
    |> Enum.filter(&Game.cast_spell_legal?(game, player_id, &1, :command))
    |> Enum.sort_by(& &1.id)
    |> Enum.flat_map(&cast_actions_for_object(game, player_id, &1, :command, "cast_commander"))
  end

  defp hand_cast_actions(%Game{} = game, player_id, player) do
    player.zones.hand
    |> Enum.filter(&Game.cast_spell_legal?(game, player_id, &1))
    |> Enum.sort_by(& &1.id)
    |> Enum.flat_map(&cast_actions_for_object(game, player_id, &1, :hand, "cast"))
  end

  @doc """
  Applies one legal action and returns the updated game.
  """
  def apply_action(%Game{} = game, %Action{} = action) do
    apply_action_by_type(action.type, game, action)
  end

  defp apply_action_by_type(:draw, game, action), do: Game.draw(game, action.player_id)

  defp apply_action_by_type(:cast_spell, game, action) do
    Game.cast_spell(
      game,
      action.player_id,
      Map.get(action.args, :source_zone, Map.get(action.args, "source_zone", :hand)),
      Map.get(action.args, :object_id),
      action.args
    )
  end

  defp apply_action_by_type(:play_land, game, action),
    do: Game.play_land(game, action.player_id, Map.get(action.args, :object_id), action.args)

  defp apply_action_by_type(:activate_mana_ability, game, action) do
    Game.activate_mana_ability(
      game,
      action.player_id,
      Map.get(action.args, :object_id),
      Map.get(action.args, :ability_index),
      action.args
    )
  end

  defp apply_action_by_type(:activate_ability, game, action) do
    Game.activate_ability(
      game,
      action.player_id,
      Map.get(action.args, :object_id),
      Map.get(action.args, :ability_index),
      action.args
    )
  end

  defp apply_action_by_type(:begin_combat, game, _action), do: Game.begin_combat(game)

  defp apply_action_by_type(:declare_attackers, game, action) do
    Game.declare_attackers(
      game,
      action.player_id,
      Map.get(action.args, :attackers, [])
    )
  end

  defp apply_action_by_type(:declare_blockers, game, action) do
    Game.declare_blockers(
      game,
      action.player_id,
      Map.get(action.args, :blockers, [])
    )
  end

  defp apply_action_by_type(:assign_combat_damage, game, _action),
    do: Game.assign_combat_damage(game)

  defp apply_action_by_type(:mulligan, game, action),
    do: Game.take_mulligan(game, action.player_id)

  defp apply_action_by_type(:keep_hand, game, action),
    do: Game.keep_opening_hand(game, action.player_id)

  defp apply_action_by_type(:bottom_hand, game, action) do
    Game.bottom_opening_hand_cards(
      game,
      action.player_id,
      Map.get(action.args, :object_ids, [])
    )
  end

  defp apply_action_by_type(:pass_priority, game, action),
    do: Game.pass_priority(game, action.player_id, action.args)

  defp apply_action_by_type(_type, _game, _action), do: {:error, :unsupported_action}

  @doc """
  Applies a current legal action by stable action ID.

  Browser/session/AI callers should use this contract instead of submitting
  action structs directly. Replay and internal tests may still use
  `apply_action/2` when they already own a trusted trace.
  """
  def apply_legal_action(
        %Game{} = game,
        player_id,
        viewer,
        action_id,
        expected_state_hash,
        args \\ %{}
      )
      when is_binary(player_id) and is_binary(action_id) and is_binary(expected_state_hash) and
             is_map(args) do
    with :ok <- authorize_action_viewer(player_id, viewer),
         :ok <- verify_action_state(game, expected_state_hash),
         {:ok, action} <- current_legal_action(game, player_id, viewer, action_id),
         {:ok, action} <- bind_caller_args(action, args) do
      apply_action(game, action)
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
  Attaches a modeled battlefield attachment object to a legal battlefield host.
  """
  def attach_object(%Game{} = game, player_id, attachment_id, host_id) do
    Game.attach_object(game, player_id, attachment_id, host_id)
  end

  @doc """
  Detaches a modeled battlefield attachment object.
  """
  def detach_object(%Game{} = game, player_id, attachment_id) do
    Game.detach_object(game, player_id, attachment_id)
  end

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

  defp cast_actions_for_object(%Game{} = game, player_id, object, source_zone, id_prefix) do
    game
    |> Game.cast_target_options(player_id, object, source_zone)
    |> Enum.map(fn target_option ->
      target_suffix =
        case target_option do
          nil -> ""
          %{id: target_id} -> ":target:#{target_id}"
        end

      args = %{object_id: object.id, source_zone: source_zone}

      args =
        case target_option do
          nil -> args
          target -> Map.put(args, :targets, [Target.to_map(target)])
        end

      %Action{
        id: "#{id_prefix}:#{object.id}#{target_suffix}",
        player_id: player_id,
        type: :cast_spell,
        args: args,
        input_keys: Game.cast_input_keys(game, player_id, object, source_zone),
        inputs: Game.cast_inputs(game, player_id, object, source_zone),
        costs: cast_cost_requests(game, player_id, object, source_zone)
      }
    end)
  end

  defp cast_cost_requests(%Game{} = game, player_id, object, source_zone) do
    {:ok, cost_request} = Game.casting_cost_request(game, player_id, object, source_zone)
    [cost_request]
  end

  defp combat_declaration_actions(%Game{} = game, player_id) do
    cond do
      declare_attackers_available?(game, player_id) ->
        declare_attackers_actions(game, player_id)

      declare_blockers_available?(game, player_id) ->
        declare_blockers_actions(game, player_id)

      assign_combat_damage_available?(game, player_id) ->
        [
          %Action{
            id: "assign_combat_damage",
            player_id: player_id,
            type: :assign_combat_damage
          }
        ]

      true ->
        []
    end
  end

  defp declare_attackers_available?(%Game{} = game, player_id) do
    game.active_player_id == player_id and game.combat[:phase] == :declare_attackers
  end

  defp declare_blockers_available?(%Game{} = game, player_id) do
    game.combat[:phase] == :declare_blockers and
      player_id in (game.combat[:required_blocker_player_ids] || []) and
      player_id not in (game.combat[:declared_blocker_player_ids] || [])
  end

  defp assign_combat_damage_available?(%Game{} = game, player_id) do
    game.active_player_id == player_id and
      game.combat[:phase] == :declare_blockers and
      combat_defenders_declared?(game)
  end

  defp combat_declaration_open?(%Game{} = game) do
    game.combat[:phase] in [:declare_attackers, :declare_blockers]
  end

  defp declare_attackers_actions(%Game{}, player_id) do
    [
      %Action{
        id: "declare_attackers",
        player_id: player_id,
        type: :declare_attackers,
        input_keys: [:attackers],
        inputs: [
          ActionInput.new!(:attackers, :attackers,
            required?: false,
            visibility: :public
          )
        ]
      }
    ]
  end

  defp declare_blockers_actions(%Game{}, player_id) do
    [
      %Action{
        id: "declare_blockers",
        player_id: player_id,
        type: :declare_blockers,
        input_keys: [:blockers],
        inputs: [
          ActionInput.new!(:blockers, :blockers,
            required?: false,
            visibility: :public
          )
        ]
      }
    ]
  end

  defp combat_defenders_declared?(%Game{} = game) do
    required = MapSet.new(game.combat[:required_blocker_player_ids] || [])
    declared = MapSet.new(game.combat[:declared_blocker_player_ids] || [])
    MapSet.subset?(required, declared)
  end

  defp authorize_action_viewer(player_id, player_id), do: :ok
  defp authorize_action_viewer(player_id, {:player, player_id}), do: :ok
  defp authorize_action_viewer(_player_id, _viewer), do: {:error, :unauthorized_viewer}

  defp verify_action_state(%Game{state_hash: state_hash}, state_hash), do: :ok
  defp verify_action_state(%Game{}, _expected_state_hash), do: {:error, :stale_game_state}

  defp current_legal_action(%Game{} = game, player_id, viewer, action_id) do
    game
    |> legal_actions(player_id, viewer)
    |> Enum.find(&(&1.id == action_id))
    |> case do
      %Action{} = action -> {:ok, action}
      nil -> {:error, :illegal_action_id}
    end
  end

  defp bind_caller_args(%Action{args: action_args, input_keys: input_keys} = action, args) do
    action_args = action_args || %{}

    with {:ok, args} <- normalize_caller_args(args, action_args, input_keys) do
      arg_keys = Map.keys(args)

      cond do
        Enum.any?(arg_keys, &Map.has_key?(action_args, &1)) ->
          {:error, :engine_bound_action_arg}

        not Enum.all?(arg_keys, &(&1 in input_keys)) ->
          {:error, :unexpected_action_args}

        true ->
          {:ok, %{action | args: Map.merge(action_args, args)}}
      end
    end
  end

  defp normalize_caller_args(args, action_args, input_keys) do
    key_lookup =
      (Map.keys(action_args || %{}) ++ (input_keys || []))
      |> Enum.filter(&is_atom/1)
      |> Map.new(&{Atom.to_string(&1), &1})

    Enum.reduce_while(args, {:ok, %{}}, fn {key, value}, {:ok, normalized_args} ->
      case normalize_caller_arg_key(key, key_lookup) do
        {:ok, normalized_key} ->
          put_normalized_caller_arg(normalized_args, normalized_key, value)

        :error ->
          {:halt, {:error, :unexpected_action_args}}
      end
    end)
  end

  defp put_normalized_caller_arg(normalized_args, normalized_key, value) do
    if Map.has_key?(normalized_args, normalized_key) do
      {:halt, {:error, :unexpected_action_args}}
    else
      {:cont, {:ok, Map.put(normalized_args, normalized_key, value)}}
    end
  end

  defp normalize_caller_arg_key(key, _key_lookup) when is_atom(key), do: {:ok, key}

  defp normalize_caller_arg_key(key, key_lookup) when is_binary(key) do
    case Map.fetch(key_lookup, key) do
      {:ok, normalized_key} -> {:ok, normalized_key}
      :error -> :error
    end
  end

  defp normalize_caller_arg_key(_key, _key_lookup), do: :error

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
            args: %{required_count: bottom_count},
            input_keys: [:object_ids],
            inputs: [
              ActionInput.new!(:object_ids, :object_ids,
                min: bottom_count,
                max: bottom_count,
                visibility: :controller
              )
            ]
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
