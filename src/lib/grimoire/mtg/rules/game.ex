defmodule Grimoire.Mtg.Rules.Game do
  @moduledoc """
  Immutable pure game state for the first rules-engine foundation slice.
  """

  alias Grimoire.Mtg.Rules.{
    ActionInput,
    ActivationCostRequest,
    CapabilityBundle,
    CardCapability,
    Cost,
    CostRequest,
    Event,
    ManaPool,
    Object,
    Player,
    SnapshotBundle,
    StackItem,
    Target,
    TargetRequirement
  }

  @enforce_keys [:snapshot_bundle, :format, :seats, :seed]
  defstruct [
    :snapshot_bundle,
    :snapshot_digest,
    :format,
    :seats,
    :seed,
    :state_hash,
    status: :waiting,
    turn: nil,
    active_player_id: nil,
    players: %{},
    turn_order: [],
    priority_player_id: nil,
    priority_passes: [],
    stack: [],
    pending_triggers: [],
    state_based_actions: [],
    mana_pools: %{},
    land_plays: %{},
    setup: %{},
    combat: %{},
    commander_tax: %{},
    commander_casts: %{},
    commander_damage: %{},
    rng_counter: 0,
    events: []
  ]

  @combat_keywords [:defender, :flying, :reach, :vigilance]
  @draw_cards_effect_keys [:amount, :recipient, :type]
  @scry_effect_keys [:amount, :type]
  @exile_graveyard_effect_keys [:target, :type]
  @triggered_ability_keys [:effect, :event, :source, :type]
  @continuous_keyword_modifier_keys [:add_keywords, :applies_to, :duration, :layer, :type]
  @creature_characteristics_keys [:power, :toughness, :type]
  @continuous_pt_modifier_keys [
    :applies_to,
    :duration,
    :layer,
    :power_delta,
    :toughness_delta,
    :type
  ]
  @cost_reduction_keys [:amount, :scope, :type]
  @cost_reduction_amount_keys [:generic]
  @static_untap_keys [:scope, :timing, :type]

  @doc """
  Creates a deterministic game with shuffled player libraries.
  """
  def new(%SnapshotBundle{} = snapshot_bundle, format, seats, seed) when is_list(seats) do
    with :ok <- validate_seats(format, seats) do
      build_game(snapshot_bundle, format, seats, seed)
    end
  end

  defp build_game(%SnapshotBundle{} = snapshot_bundle, format, seats, seed) do
    players =
      seats
      |> Enum.with_index()
      |> Map.new(fn {seat, index} ->
        player_id = player_id(seat, index)

        library_objects =
          build_zone_objects(snapshot_bundle, player_id, :library, Map.get(seat, :library, []))

        command_objects =
          build_zone_objects(snapshot_bundle, player_id, :command, Map.get(seat, :commanders, []))

        battlefield_objects =
          build_zone_objects(
            snapshot_bundle,
            player_id,
            :battlefield,
            Map.get(seat, :battlefield, [])
          )

        {library, hand} =
          draw_opening_hand(
            deterministic_shuffle(library_objects, seed, player_id),
            setup_draw_count(format, seat)
          )

        player =
          %Player{
            id: player_id,
            seat_index: index,
            life: Map.get(seat, :life, default_life(format)),
            zones: %{
              library: library,
              hand: hand,
              battlefield: battlefield_objects,
              graveyard: [],
              exile: [],
              command: command_objects
            }
          }

        {player_id, player}
      end)

    turn_order =
      seats |> Enum.with_index() |> Enum.map(fn {seat, index} -> player_id(seat, index) end)

    first_player_id = List.first(turn_order)

    game = %__MODULE__{
      snapshot_bundle: snapshot_bundle,
      snapshot_digest: SnapshotBundle.digest(snapshot_bundle),
      format: format,
      seats: seats,
      seed: seed,
      turn: %{number: 1, phase: :beginning, step: :upkeep},
      active_player_id: first_player_id,
      players: players,
      turn_order: turn_order,
      priority_player_id: first_player_id,
      mana_pools: Map.new(turn_order, &{&1, %ManaPool{}}),
      land_plays: %{},
      setup: setup_state(format, seats, first_player_id),
      combat: %{phase: :none, attackers: %{}, blockers: %{}},
      commander_tax: commander_tax(players),
      commander_casts: commander_casts(players),
      commander_damage: commander_damage(players)
    }

    {:ok,
     emit(game, :game_started, first_player_id, nil, nil, %{
       format: format,
       seed: seed,
       snapshot_digest: SnapshotBundle.digest(snapshot_bundle),
       turn_order: turn_order,
       opening_hand_size: setup_draw_count(format, nil)
     })}
  end

  @doc """
  Draws one card for a player.
  """
  def draw(%__MODULE__{players: players} = game, player_id) do
    cond do
      game.priority_player_id != player_id ->
        {:error, :not_priority_player}

      not Map.has_key?(players, player_id) ->
        {:error, :unknown_player}

      lost_player?(game, player_id) ->
        {:error, :player_lost}

      setup_open?(game) ->
        {:error, :setup_phase_open}

      not draw_step_pending?(game, player_id) ->
        {:error, :not_draw_step}

      true ->
        player = Map.fetch!(players, player_id)

        case player.zones.library do
          [object | library] ->
            object = move_object_to_zone(object, :hand)

            player =
              put_in(player.zones, %{
                player.zones
                | library: library,
                  hand: [object | player.zones.hand]
              })

            game =
              game
              |> put_in([Access.key!(:players), player_id], player)
              |> mark_draw_step_drawn()
              |> Map.put(:priority_passes, [])
              |> emit(:card_drawn, player_id, object.id, :hand, %{card_id: object.card_id})

            {:ok, game}

          [] ->
            {:error, :empty_library}
        end
    end
  end

  @doc """
  Records a mulligan choice and redraws that player's opening hand.
  """
  def take_mulligan(%__MODULE__{} = game, player_id) do
    with :ok <- validate_setup_declaration(game, player_id),
         :ok <- validate_mulligan_allowed(game, player_id) do
      game =
        game
        |> put_in([Access.key!(:setup), :mulligan_declarations, player_id], :mulligan)
        |> emit(:mulligan_declared, player_id, nil, nil, %{})
        |> maybe_process_mulligan_declarations()
        |> recompute_state_hash()

      {:ok, game}
    end
  end

  @doc """
  Bottoms cards from hand after mulligans and records the setup choice.
  """
  def bottom_opening_hand_cards(%__MODULE__{} = game, player_id, object_ids)
      when is_list(object_ids) do
    with :ok <- validate_bottoming_choice(game, player_id, object_ids),
         player = Map.fetch!(game.players, player_id),
         {:ok, bottomed, hand} <- take_many_objects(player.zones.hand, object_ids) do
      bottomed = Enum.map(bottomed, &move_object_to_zone(&1, :library))

      player =
        put_in(player.zones, %{
          player.zones
          | hand: hand,
            library: player.zones.library ++ bottomed
        })

      game =
        game
        |> put_in([Access.key!(:players), player_id], player)
        |> put_in(
          [Access.key!(:setup), :bottomed_player_ids],
          append_unique(game.setup[:bottomed_player_ids], player_id)
        )
        |> emit(:opening_hand_bottomed, player_id, nil, :library, %{object_ids: object_ids})
        |> update_in(
          [Access.key!(:setup), :waiting_bottom_player_ids],
          &List.delete(&1, player_id)
        )
        |> maybe_close_mulligans()
        |> recompute_state_hash()

      {:ok, game}
    end
  end

  @doc """
  Marks a player as keeping their current opening hand.
  """
  def keep_opening_hand(%__MODULE__{} = game, player_id) do
    with :ok <- validate_setup_declaration(game, player_id) do
      game =
        game
        |> put_in(
          [Access.key!(:setup), :kept_player_ids],
          append_unique(game.setup[:kept_player_ids], player_id)
        )
        |> put_in([Access.key!(:setup), :mulligan_declarations, player_id], :keep)
        |> emit(:opening_hand_kept, player_id, nil, nil, %{})
        |> maybe_process_mulligan_declarations()
        |> recompute_state_hash()

      {:ok, game}
    end
  end

  defp validate_setup_declaration(%__MODULE__{} = game, player_id) do
    with :ok <- validate_setup_player(game, player_id),
         :ok <- validate_setup_choice_open(game, player_id) do
      validate_setup_declarer(game, player_id)
    end
  end

  defp validate_setup_player(%__MODULE__{} = game, player_id) do
    cond do
      game.format != :commander -> {:error, :unsupported_format}
      game.setup[:phase] != :mulligans -> {:error, :setup_phase_closed}
      not Map.has_key?(game.players, player_id) -> {:error, :unknown_player}
      lost_player?(game, player_id) -> {:error, :player_lost}
      true -> :ok
    end
  end

  defp validate_setup_choice_open(%__MODULE__{} = game, player_id) do
    cond do
      player_id in (game.setup[:kept_player_ids] || []) ->
        {:error, :opening_hand_already_kept}

      player_id in (game.setup[:waiting_bottom_player_ids] || []) ->
        {:error, :opening_hand_bottoming_pending}

      Map.has_key?(game.setup[:mulligan_declarations] || %{}, player_id) ->
        {:error, :mulligan_already_declared}

      waiting_for_bottom?(game) ->
        {:error, :opening_hand_bottoming_pending}

      true ->
        :ok
    end
  end

  defp validate_setup_declarer(%__MODULE__{} = game, player_id) do
    if setup_declarer_id(game) == player_id do
      :ok
    else
      {:error, :setup_declaration_out_of_order}
    end
  end

  defp validate_mulligan_allowed(%__MODULE__{} = game, player_id) do
    if mulligan_allowed?(game, player_id) do
      :ok
    else
      {:error, :mulligan_limit_reached}
    end
  end

  defp validate_bottoming_choice(%__MODULE__{} = game, player_id, object_ids) do
    with :ok <- validate_setup_player(game, player_id),
         :ok <- validate_bottom_pending(game, player_id),
         :ok <- validate_unique_bottom_cards(object_ids) do
      validate_bottom_count(game, player_id, object_ids)
    end
  end

  defp validate_bottom_pending(%__MODULE__{} = game, player_id) do
    if player_id in (game.setup[:waiting_bottom_player_ids] || []) do
      :ok
    else
      {:error, :opening_hand_bottoming_not_pending}
    end
  end

  defp validate_unique_bottom_cards(object_ids) do
    if length(Enum.uniq(object_ids)) == length(object_ids) do
      :ok
    else
      {:error, :duplicate_bottom_cards}
    end
  end

  defp validate_bottom_count(%__MODULE__{} = game, player_id, object_ids) do
    expected_count = get_in(game.setup, [:bottom_counts, player_id]) || 0

    if length(object_ids) == expected_count do
      :ok
    else
      {:error, :invalid_bottom_count}
    end
  end

  @doc """
  Increments commander tax for a designation after it is cast from the command zone.
  """
  def increment_commander_tax(%__MODULE__{} = game, commander_designation_id)
      when is_binary(commander_designation_id) do
    if Map.has_key?(game.commander_tax, commander_designation_id) do
      game =
        game
        |> update_in([Access.key!(:commander_casts), commander_designation_id], &((&1 || 0) + 1))
        |> update_in([Access.key!(:commander_tax), commander_designation_id], &(&1 + 2))
        |> emit(:commander_tax_increased, nil, nil, nil, %{
          commander_designation_id: commander_designation_id,
          casts: (game.commander_casts[commander_designation_id] || 0) + 1,
          tax: game.commander_tax[commander_designation_id] + 2
        })

      {:ok, game}
    else
      {:error, :unknown_commander_designation}
    end
  end

  @doc """
  Begins the combat phase for the active player.
  """
  def begin_combat(%__MODULE__{} = game) do
    cond do
      setup_open?(game) ->
        {:error, :setup_phase_open}

      game.status != :waiting ->
        {:error, :game_not_active}

      true ->
        game =
          game
          |> Map.put(:turn, %{game.turn | phase: :combat, step: :beginning_of_combat})
          |> Map.put(:combat, %{
            phase: :declare_attackers,
            attackers: %{},
            attack_order: [],
            blockers: %{},
            required_blocker_player_ids: [],
            declared_blocker_player_ids: []
          })
          |> emit(:combat_begun, game.active_player_id, nil, nil, %{})

        {:ok, game}
    end
  end

  @doc """
  Declares attackers against defending players.
  """
  def declare_attackers(%__MODULE__{} = game, player_id, attackers) when is_list(attackers) do
    cond do
      game.combat[:phase] != :declare_attackers ->
        {:error, :not_declaring_attackers}

      player_id != game.active_player_id ->
        {:error, :not_active_player}

      true ->
        with {:ok, attack_map} <- validate_attackers(game, player_id, attackers) do
          attack_order =
            Enum.map(attackers, &(Map.get(&1, :attacker_id) || Map.get(&1, "attacker_id")))

          required_blocker_player_ids = defending_player_ids(game, attack_order, attack_map)

          game =
            game
            |> tap_attackers(player_id, Map.keys(attack_map))
            |> put_in([Access.key!(:combat), :phase], :declare_blockers)
            |> put_in([Access.key!(:combat), :attackers], attack_map)
            |> put_in([Access.key!(:combat), :attack_order], attack_order)
            |> put_in(
              [Access.key!(:combat), :required_blocker_player_ids],
              required_blocker_player_ids
            )
            |> put_in([Access.key!(:combat), :declared_blocker_player_ids], [])
            |> emit(:attackers_declared, player_id, nil, nil, %{attackers: attack_map})

          {:ok, game}
        end
    end
  end

  @doc """
  Declares blockers for defending players.
  """
  def declare_blockers(%__MODULE__{} = game, player_id, blockers) when is_list(blockers) do
    with :ok <- validate_declaring_blockers(game, player_id),
         :ok <- validate_blockers(game, player_id, blockers) do
      block_map = block_map(blockers)

      game =
        game
        |> put_in(
          [Access.key!(:combat), :blockers],
          Map.merge(game.combat[:blockers] || %{}, block_map)
        )
        |> update_in(
          [Access.key!(:combat), :declared_blocker_player_ids],
          &append_unique(&1, player_id)
        )
        |> emit(:blockers_declared, player_id, nil, nil, %{blockers: block_map})

      {:ok, game}
    end
  end

  @doc """
  Assigns and applies combat damage using the first combat framework.
  """
  def assign_combat_damage(%__MODULE__{} = game) do
    cond do
      game.combat[:phase] != :declare_blockers ->
        {:error, :combat_damage_unavailable}

      not all_defenders_declared?(game) ->
        {:error, :blockers_not_declared}

      true ->
        with {:ok, game} <- apply_combat_damage_to_attackers(game) do
          game =
            game
            |> put_in([Access.key!(:combat), :phase], :complete)
            |> emit(:combat_damage_assigned, game.active_player_id, nil, nil, %{})
            |> apply_commander_damage_losses()

          check_state_based_actions(game)
        end
    end
  end

  @doc """
  Records an explicit pass-priority action.
  """
  def pass_priority(%__MODULE__{} = game, player_id, args \\ %{}) do
    cond do
      game.priority_player_id != player_id ->
        {:error, :not_priority_player}

      not Map.has_key?(game.players, player_id) ->
        {:error, :unknown_player}

      lost_player?(game, player_id) ->
        {:error, :player_lost}

      setup_open?(game) ->
        {:error, :setup_phase_open}

      draw_step_pending?(game, player_id) ->
        {:error, :draw_step_pending}

      combat_declaration_pending?(game) ->
        {:error, :combat_declaration_pending}

      true ->
        with {:ok, game} <- bind_priority_pass_inputs(game, player_id, args) do
          game =
            game
            |> emit(:priority_passed, player_id, nil, nil, %{})
            |> update_in([Access.key!(:priority_passes)], &append_pass(&1, player_id))

          {:ok, advance_priority_after_pass(game)}
        end
    end
  end

  defp bind_priority_pass_inputs(%__MODULE__{} = game, player_id, args) when is_map(args) do
    case pass_priority_input_mode(game, player_id) do
      :target_player ->
        bind_target_player_pass_input(game, player_id, args)

      :scry ->
        bind_scry_pass_input(game, args)

      nil ->
        if args == %{}, do: {:ok, game}, else: {:error, :unexpected_action_args}
    end
  end

  defp bind_priority_pass_inputs(%__MODULE__{}, _player_id, _args),
    do: {:error, :unexpected_action_args}

  defp pass_priority_input_mode(%__MODULE__{} = game, player_id) do
    cond do
      target_player_choice_available?(game, player_id) -> :target_player
      scry_choice_available?(game, player_id) -> :scry
      true -> nil
    end
  end

  defp bind_scry_pass_input(%__MODULE__{} = game, args) do
    if Enum.any?(Map.keys(args), fn key -> key not in [:scry_bottom, "scry_bottom"] end) do
      {:error, :unexpected_action_args}
    else
      scry_bottom = Map.get(args, :scry_bottom, Map.get(args, "scry_bottom", false))

      if is_boolean(scry_bottom) do
        {:ok, update_top_stack_item_payload(game, :scry_bottom, scry_bottom)}
      else
        {:error, :invalid_scry_choice}
      end
    end
  end

  defp bind_target_player_pass_input(%__MODULE__{} = game, player_id, args) when is_map(args) do
    if Enum.any?(Map.keys(args), fn key -> key not in [:target_player_id, "target_player_id"] end) do
      {:error, :unexpected_action_args}
    else
      case Map.get(args, :target_player_id, Map.get(args, "target_player_id")) do
        nil ->
          {:error, :target_player_required}

        target_player_id when is_binary(target_player_id) ->
          bind_target_player_pass_input(game, player_id, target_player_id)

        _target_player_id ->
          {:error, :invalid_target_player}
      end
    end
  end

  defp bind_target_player_pass_input(%__MODULE__{} = game, player_id, target_player_id) do
    if Enum.any?(target_player_options(game, player_id), &(&1.id == target_player_id)) do
      {:ok, update_top_stack_item_payload(game, :target_player_id, target_player_id)}
    else
      {:error, :invalid_target_player}
    end
  end

  defp update_top_stack_item_payload(
         %__MODULE__{stack: [%StackItem{} = item | rest]} = game,
         key,
         value
       ) do
    item = %{item | payload: Map.put(item.payload || %{}, key, value)}
    %{game | stack: [item | rest]} |> recompute_state_hash()
  end

  @doc """
  Casts a hand object as a stack spell when its snapshot metadata allows it.
  """
  def cast_spell(%__MODULE__{} = game, player_id, object_id) do
    cast_spell(game, player_id, :hand, object_id)
  end

  @doc """
  Casts an object from a supported source zone as a stack spell.
  """
  def cast_spell(%__MODULE__{} = game, player_id, source_zone, object_id, args \\ %{}) do
    cond do
      game.priority_player_id != player_id ->
        {:error, :not_priority_player}

      not Map.has_key?(game.players, player_id) ->
        {:error, :unknown_player}

      lost_player?(game, player_id) ->
        {:error, :player_lost}

      setup_open?(game) ->
        {:error, :setup_phase_open}

      draw_step_pending?(game, player_id) ->
        {:error, :draw_step_pending}

      true ->
        player = Map.fetch!(game.players, player_id)

        with {:ok, source_zone} <- normalize_cast_source_zone(source_zone),
             {:ok, object, source_objects} <-
               take_cast_source_object(player, source_zone, object_id),
             :ok <- ensure_castable(object),
             :ok <- ensure_cast_source(game, player_id, source_zone, object),
             :ok <- ensure_cast_timing(game, player_id, object),
             {:ok, targets} <- validate_cast_targets(game, player_id, object, args),
             :ok <- validate_cast_inputs(game, player_id, object, args),
             {:ok, game} <- pay_casting_cost(game, player_id, source_zone, object, args),
             {:ok, game} <- record_commander_cast(game, player_id, source_zone, object) do
          object = move_object_to_zone(object, :stack)
          serialized_targets = Enum.map(targets, &Target.to_map/1)
          selected_x_value = selected_x_value(args)

          stack_item = %StackItem{
            id: "stack:#{length(game.events)}:#{object.id}",
            type: :spell,
            controller_id: player_id,
            owner_id: object.owner_id,
            object: object,
            source_object_id: object.id,
            payload: %{
              card_id: object.card_id,
              source_zone: source_zone,
              commander_designation_id: object.commander_designation_id,
              targets: serialized_targets,
              selected_library_card_id: selected_library_card_id(args),
              x_value: selected_x_value,
              capability: Map.get(object.metadata, :capability),
              effects: Map.get(object.metadata, :effects, []),
              abilities: Map.get(object.metadata, :abilities, [])
            }
          }

          player = put_cast_source_objects(player, source_zone, source_objects)

          game =
            game
            |> put_in([Access.key!(:players), player_id], player)
            |> Map.update!(:stack, &[stack_item | &1])
            |> Map.put(:priority_passes, [])
            |> emit(:spell_cast, player_id, object.id, :stack, %{
              card_id: object.card_id,
              source_zone: source_zone,
              commander_designation_id: object.commander_designation_id,
              targets: serialized_targets,
              x_value: selected_x_value,
              stack_item_id: stack_item.id
            })

          {:ok, game}
        end
    end
  end

  @doc """
  Plays a land from hand onto the battlefield as a special action.
  """
  def play_land(%__MODULE__{} = game, player_id, object_id, args \\ %{}) do
    with :ok <- validate_land_play_window(game, player_id) do
      player = Map.fetch!(game.players, player_id)

      with {:ok, object, hand} <- take_object(player.zones.hand, object_id),
           :ok <- ensure_land(object),
           {:ok, entry_opts} <- validate_land_play_inputs(object, player, hand, args),
           {:ok, player} <- pay_land_entry_life(player, entry_opts) do
        object =
          object
          |> move_object_to_zone(:battlefield)
          |> enter_battlefield(game, player, entry_opts)

        player =
          put_in(player.zones, %{
            player.zones
            | hand: hand,
              battlefield: [object | player.zones.battlefield]
          })

        game
        |> put_in([Access.key!(:players), player_id], player)
        |> update_in([Access.key!(:land_plays), player_id], &((&1 || 0) + 1))
        |> Map.put(:priority_passes, [])
        |> maybe_emit_land_entry_reveal(player_id, object, entry_opts)
        |> maybe_emit_land_entry_life_payment(player_id, object, entry_opts)
        |> emit(:land_played, player_id, object.id, :battlefield, %{card_id: object.card_id})
        |> maybe_put_enters_battlefield_triggers_on_stack(:battlefield, object)
        |> check_state_based_actions()
      end
    end
  end

  defp validate_land_play_window(%__MODULE__{} = game, player_id) do
    cond do
      game.priority_player_id != player_id -> {:error, :not_priority_player}
      game.active_player_id != player_id -> {:error, :not_active_player}
      not main_phase?(game) -> {:error, :not_main_phase}
      setup_open?(game) -> {:error, :setup_phase_open}
      draw_step_pending?(game, player_id) -> {:error, :draw_step_pending}
      game.stack != [] -> {:error, :stack_not_empty}
      land_play_count(game, player_id) >= 1 -> {:error, :land_play_limit_reached}
      true -> :ok
    end
  end

  defp validate_land_play_inputs(%Object{} = object, %Player{} = player, hand, args)
       when is_list(hand) and is_map(args) do
    reveal_subtypes = land_entry_reveal_subtypes(object)
    life_cost = land_entry_pay_life_cost(object)
    input_args = land_play_entry_input_args(args)

    with :ok <- validate_land_play_arg_keys(input_args, reveal_subtypes, life_cost),
         {:ok, reveal_opts} <- validate_land_entry_reveal_input(hand, reveal_subtypes, input_args),
         {:ok, life_opts} <- validate_land_entry_pay_life_input(player, life_cost, input_args) do
      {:ok, reveal_opts ++ life_opts}
    end
  end

  defp validate_land_play_inputs(%Object{}, %Player{}, _hand, _args),
    do: {:error, :unexpected_action_args}

  defp land_play_entry_input_args(args) do
    Map.drop(args, [:object_id, "object_id"])
  end

  defp validate_land_play_arg_keys(args, reveal_subtypes, life_cost) do
    allowed_keys =
      []
      |> maybe_add_land_play_arg_keys(reveal_subtypes != [], [:reveal_card_id, "reveal_card_id"])
      |> maybe_add_land_play_arg_keys(life_cost > 0, [:pay_life, "pay_life"])

    if Enum.any?(Map.keys(args), fn key -> key not in allowed_keys end) do
      {:error, :unexpected_action_args}
    else
      :ok
    end
  end

  defp maybe_add_land_play_arg_keys(keys, true, new_keys), do: keys ++ new_keys
  defp maybe_add_land_play_arg_keys(keys, false, _new_keys), do: keys

  defp validate_land_entry_reveal_input(hand, [], _args) when is_list(hand), do: {:ok, []}

  defp validate_land_entry_reveal_input(hand, reveal_subtypes, args) do
    case selected_reveal_card_id(args) do
      reveal_card_id when is_binary(reveal_card_id) ->
        if Enum.any?(hand, &land_entry_reveal_card?(&1, reveal_subtypes, reveal_card_id)) do
          {:ok, [entry_reveal_satisfied?: true, revealed_card_id: reveal_card_id]}
        else
          {:error, :invalid_reveal_card_choice}
        end

      _missing ->
        {:ok, [entry_reveal_satisfied?: false]}
    end
  end

  defp validate_land_entry_pay_life_input(%Player{} = player, life_cost, args)
       when life_cost > 0 do
    case selected_pay_life(args) do
      true when player.life < life_cost ->
        {:error, :insufficient_life}

      true ->
        {:ok, [entry_life_paid?: true, life_paid: life_cost]}

      false ->
        {:ok, [entry_life_paid?: false]}

      nil ->
        {:ok, [entry_life_paid?: false]}

      _invalid ->
        {:error, :invalid_pay_life_choice}
    end
  end

  defp validate_land_entry_pay_life_input(%Player{}, _life_cost, _args), do: {:ok, []}

  defp selected_pay_life(args), do: Map.get(args, :pay_life, Map.get(args, "pay_life"))

  defp pay_land_entry_life(%Player{} = player, opts) when is_list(opts) do
    case Keyword.get(opts, :life_paid) do
      amount when is_integer(amount) and amount > 0 ->
        {:ok, %{player | life: player.life - amount}}

      _missing ->
        {:ok, player}
    end
  end

  defp pay_land_entry_life(%Player{} = player, _opts), do: {:ok, player}

  defp maybe_emit_land_entry_life_payment(
         %__MODULE__{} = game,
         player_id,
         %Object{} = object,
         opts
       )
       when is_list(opts) do
    case Keyword.get(opts, :life_paid) do
      amount when is_integer(amount) and amount > 0 ->
        emit(game, :life_paid, player_id, object.id, :battlefield, %{
          amount: amount,
          reason: :land_entry
        })

      _missing ->
        game
    end
  end

  defp maybe_emit_land_entry_life_payment(%__MODULE__{} = game, _player_id, _object, _opts),
    do: game

  defp selected_reveal_card_id(args),
    do: Map.get(args, :reveal_card_id) || Map.get(args, "reveal_card_id")

  defp maybe_emit_land_entry_reveal(%__MODULE__{} = game, player_id, %Object{} = object, opts)
       when is_list(opts) do
    case Keyword.get(opts, :revealed_card_id) do
      revealed_card_id when is_binary(revealed_card_id) ->
        emit(game, :card_revealed, player_id, revealed_card_id, :hand, %{
          reason: :land_entry,
          source_object_id: object.id
        })

      _missing ->
        game
    end
  end

  defp maybe_emit_land_entry_reveal(%__MODULE__{} = game, _player_id, _object, _opts), do: game

  @doc """
  Activates a modeled mana ability and adds produced mana to the player's pool.
  """
  def activate_mana_ability(
        %__MODULE__{} = game,
        player_id,
        object_id,
        ability_index,
        args \\ %{}
      ) do
    cond do
      game.priority_player_id != player_id ->
        {:error, :not_priority_player}

      setup_open?(game) ->
        {:error, :setup_phase_open}

      draw_step_pending?(game, player_id) ->
        {:error, :draw_step_pending}

      true ->
        player = Map.fetch!(game.players, player_id)

        with {:ok, object, battlefield} <- take_object(player.zones.battlefield, object_id),
             {:ok, ability} <- mana_ability(object, ability_index),
             {:ok, game} <- pay_mana_ability_cost(game, player_id, object, ability),
             {:ok, produced_mana} <- produced_mana_for_ability(game, player_id, ability, args) do
          object = %{object | tapped?: taps_for_cost?(ability)}
          player = Map.fetch!(game.players, player_id)
          player = put_in(player.zones.battlefield, [object | battlefield])

          game =
            game
            |> put_in([Access.key!(:players), player_id], player)
            |> update_in(
              [Access.key!(:mana_pools), player_id],
              &ManaPool.add(&1 || %ManaPool{}, produced_mana)
            )
            |> Map.put(:priority_passes, [])
            |> emit(:mana_ability_activated, player_id, object.id, :battlefield, %{
              card_id: object.card_id,
              ability_index: ability_index,
              produced: produced_mana
            })
            |> apply_mana_ability_effects(player_id, object, ability, ability_index)

          check_state_based_actions(game)
        end
    end
  end

  @doc """
  Activates a modeled non-mana activated ability and puts it on the stack.
  """
  def activate_ability(
        %__MODULE__{} = game,
        player_id,
        object_id,
        ability_index,
        args \\ %{}
      ) do
    cond do
      game.priority_player_id != player_id ->
        {:error, :not_priority_player}

      not Map.has_key?(game.players, player_id) ->
        {:error, :unknown_player}

      lost_player?(game, player_id) ->
        {:error, :player_lost}

      setup_open?(game) ->
        {:error, :setup_phase_open}

      draw_step_pending?(game, player_id) ->
        {:error, :draw_step_pending}

      true ->
        player = Map.fetch!(game.players, player_id)

        with {:ok, source_zone} <- activated_source_zone(args),
             {:ok, object, source_objects} <-
               take_activated_source_object(player, source_zone, object_id),
             {:ok, ability} <- activated_ability(object, ability_index),
             :ok <- validate_activated_ability_source_zone(ability, source_zone),
             :ok <- validate_activated_ability_inputs(game, player_id, ability, args),
             :ok <- validate_activated_ability_cost(game, player_id, object, ability),
             {:ok, game} <- pay_activated_mana_cost(game, player_id, object, ability),
             {:ok, game} <- pay_activated_life_cost(game, player_id, ability),
             {:ok, game, source_zone} <-
               pay_activated_source_cost(
                 game,
                 player_id,
                 source_zone,
                 object,
                 source_objects,
                 ability
               ) do
          stack_item =
            activated_ability_stack_item(game, player_id, object, ability, ability_index, args)

          game =
            game
            |> Map.update!(:stack, &[stack_item | &1])
            |> Map.put(:priority_passes, [])
            |> emit(:activated_ability_activated, player_id, object.id, source_zone, %{
              card_id: object.card_id,
              ability_index: ability_index,
              stack_item_id: stack_item.id
            })

          check_state_based_actions(game)
        end
    end
  end

  @doc """
  Applies the current state-based-action framework.
  """
  def check_state_based_actions(%__MODULE__{} = game) do
    with {:ok, game, creature_actions} <- destroy_lethally_damaged_creatures(game) do
      {game, pre_loss_attachment_actions} = detach_invalid_attachments(game)

      losing_player_ids =
        game.players
        |> Enum.filter(fn {_id, player} -> player.life <= 0 and not player.lost? end)
        |> Enum.map(fn {id, _player} -> id end)

      game =
        Enum.reduce(losing_player_ids, game, fn player_id, game ->
          lose_player(game, player_id, :player_lost, %{})
        end)

      {game, post_loss_attachment_actions} = detach_invalid_attachments(game)
      attachment_actions = pre_loss_attachment_actions ++ post_loss_attachment_actions

      game =
        game
        |> maybe_finish_game()
        |> normalize_priority_after_sba()

      {:ok,
       emit(game, :state_based_actions_checked, game.active_player_id, nil, nil, %{
         applied: losing_player_ids,
         creature_actions: creature_actions,
         attachment_actions: attachment_actions
       })}
    end
  end

  @doc """
  Attaches a modeled battlefield attachment object to a legal battlefield host.
  """
  def attach_object(%__MODULE__{} = game, player_id, attachment_id, host_id) do
    cond do
      not Map.has_key?(game.players, player_id) ->
        {:error, :unknown_player}

      lost_player?(game, player_id) ->
        {:error, :player_lost}

      attachment_id == host_id ->
        {:error, :attachment_self_reference}

      true ->
        with {:ok, attachment} <- battlefield_object(game, player_id, attachment_id),
             :ok <- ensure_modeled_attachment(attachment),
             {:ok, host} <- battlefield_host(game, host_id),
             :ok <- ensure_attachment_host(attachment, host) do
          game =
            game
            |> update_players_battlefield(attachment_id, &%{&1 | attached_to_id: host_id})
            |> emit(:object_attached, player_id, attachment_id, :battlefield, %{
              card_id: attachment.card_id,
              attached_to_id: host_id
            })

          {:ok, game}
        end
    end
  end

  @doc """
  Detaches a modeled battlefield attachment object.
  """
  def detach_object(%__MODULE__{} = game, player_id, attachment_id) do
    cond do
      not Map.has_key?(game.players, player_id) ->
        {:error, :unknown_player}

      lost_player?(game, player_id) ->
        {:error, :player_lost}

      true ->
        with {:ok, attachment} <- battlefield_object(game, player_id, attachment_id),
             :ok <- ensure_modeled_attachment(attachment),
             {:ok, attached_to_id} <- current_attachment_host_id(attachment) do
          game =
            game
            |> update_players_battlefield(attachment_id, &%{&1 | attached_to_id: nil})
            |> emit(:object_detached, player_id, attachment_id, :battlefield, %{
              card_id: attachment.card_id,
              attached_to_id: attached_to_id,
              reason: :manual
            })

          {:ok, game}
        end
    end
  end

  @doc """
  Returns active-player, nonactive-player order for simultaneous choices.
  """
  def apnap_order(%__MODULE__{} = game) do
    player_order = living_player_ids(game)

    case Enum.find_index(player_order, &(&1 == game.active_player_id)) do
      nil ->
        player_order

      active_index ->
        {before_active, from_active} = Enum.split(player_order, active_index)
        from_active ++ before_active
    end
  end

  @doc """
  Returns whether the active player is required to take the draw-step draw.
  """
  def draw_step_pending?(%__MODULE__{} = game, player_id) do
    game.active_player_id == player_id and
      game.turn[:phase] == :beginning and
      game.turn[:step] == :draw and
      not Map.get(game.turn, :draw_step_drawn?, false)
  end

  @doc """
  Returns whether a hand object can currently be played as a land.
  """
  def playable_land?(%__MODULE__{} = game, player_id, %Object{} = object) do
    game.status == :waiting and
      game.priority_player_id == player_id and
      game.active_player_id == player_id and
      main_phase?(game) and
      game.stack == [] and
      not setup_open?(game) and
      not draw_step_pending?(game, player_id) and
      land_play_count(game, player_id) < 1 and
      land?(object)
  end

  @doc """
  Returns action input keys for playing a land from hand.
  """
  def land_play_input_keys(%Object{} = object) do
    []
    |> maybe_add_land_play_input_key(land_entry_reveal_subtypes(object) != [], :reveal_card_id)
    |> maybe_add_land_play_input_key(land_entry_pay_life_cost(object) > 0, :pay_life)
  end

  @doc """
  Returns typed action inputs for playing a land from hand.
  """
  def land_play_inputs(%__MODULE__{} = game, player_id, %Object{} = object) do
    land_entry_reveal_inputs(game, player_id, object) ++ land_entry_pay_life_inputs(object)
  end

  defp maybe_add_land_play_input_key(keys, true, key), do: keys ++ [key]
  defp maybe_add_land_play_input_key(keys, false, _key), do: keys

  defp land_entry_reveal_inputs(%__MODULE__{} = game, player_id, %Object{} = object) do
    case land_entry_reveal_subtypes(object) do
      [] ->
        []

      subtypes ->
        [
          ActionInput.new!(:reveal_card_id, :object_id,
            required?: false,
            options: land_entry_reveal_options(game, player_id, object, subtypes),
            visibility: :controller
          )
        ]
    end
  end

  defp land_entry_pay_life_inputs(%Object{} = object) do
    case land_entry_pay_life_cost(object) do
      cost when cost > 0 ->
        [
          ActionInput.new!(:pay_life, :boolean,
            required?: false,
            options: [false, true],
            visibility: :controller
          )
        ]

      _none ->
        []
    end
  end

  @doc """
  Returns caller-supplied input keys for the current pass-priority action.
  """
  def pass_priority_input_keys(%__MODULE__{} = game, player_id) do
    case pass_priority_input_mode(game, player_id) do
      :target_player -> [:target_player_id]
      :scry -> [:scry_bottom]
      nil -> []
    end
  end

  @doc """
  Returns typed input metadata for the current pass-priority action.
  """
  def pass_priority_inputs(%__MODULE__{} = game, player_id) do
    case pass_priority_input_mode(game, player_id) do
      :target_player ->
        [
          ActionInput.new!(:target_player_id, :player,
            options: target_player_options(game, player_id),
            visibility: :controller
          )
        ]

      :scry ->
        [
          ActionInput.new!(:scry_bottom, :boolean,
            required?: false,
            options: scry_choice_options(game, player_id),
            visibility: :controller
          )
        ]

      nil ->
        []
    end
  end

  defp target_player_choice_available?(%__MODULE__{} = game, player_id) do
    match?(%StackItem{controller_id: ^player_id}, top_target_player_stack_item(game))
  end

  defp top_target_player_stack_item(%__MODULE__{stack: [%StackItem{} = stack_item | _rest]}) do
    if target_player_stack_item?(stack_item), do: stack_item
  end

  defp top_target_player_stack_item(%__MODULE__{}), do: nil

  defp target_player_stack_item?(%StackItem{type: :triggered_ability, payload: payload}) do
    payload
    |> Map.get(:effects, [])
    |> Enum.any?(&match?(%{type: :exile_graveyard, target: :player}, &1))
  end

  defp target_player_stack_item?(%StackItem{}), do: false

  defp target_player_options(%__MODULE__{} = game, _player_id) do
    game.turn_order
    |> Enum.filter(fn player_id ->
      case Map.get(game.players, player_id) do
        %Player{lost?: false} -> true
        %Player{} -> false
        nil -> false
      end
    end)
    |> Enum.map(fn player_id ->
      player = Map.fetch!(game.players, player_id)

      %{
        id: player_id,
        label: player_id,
        graveyard_count: length(player.zones.graveyard)
      }
    end)
  end

  defp scry_choice_available?(%__MODULE__{} = game, player_id) do
    match?(%StackItem{controller_id: ^player_id}, top_scry_stack_item(game)) and
      scry_top_card(game, player_id) != nil
  end

  defp top_scry_stack_item(%__MODULE__{stack: [%StackItem{} = stack_item | _rest]}) do
    if scry_stack_item?(stack_item), do: stack_item
  end

  defp top_scry_stack_item(%__MODULE__{}), do: nil

  defp scry_stack_item?(%StackItem{type: type, payload: payload})
       when type in [:triggered_ability, :activated_ability] do
    payload
    |> Map.get(:effects, [])
    |> Enum.any?(&match?(%{type: :scry, amount: 1}, &1))
  end

  defp scry_stack_item?(%StackItem{}), do: false

  defp scry_choice_options(%__MODULE__{} = game, player_id) do
    case scry_top_card(game, player_id) do
      %Object{} = object ->
        [
          %{value: false, label: "Keep on top", card: scry_card_option(object)},
          %{value: true, label: "Put on bottom", card: scry_card_option(object)}
        ]

      nil ->
        []
    end
  end

  defp scry_top_card(%__MODULE__{} = game, player_id) do
    case Map.get(game.players, player_id) do
      %Player{zones: %{library: [%Object{} = object | _rest]}} -> object
      _missing -> nil
    end
  end

  defp scry_card_option(%Object{} = object) do
    %{
      id: object.id,
      card_id: object.card_id,
      name: object.name || object.card_id,
      type_line: metadata_value(object.metadata, :type_line),
      card_types: card_types(object.metadata),
      subtypes: card_subtypes(object.metadata)
    }
  end

  defp land_entry_reveal_subtypes(%Object{metadata: metadata}) do
    case metadata_value(metadata, :enters_tapped_unless_reveals_land_subtype, []) do
      [_subtype | _rest] = subtypes -> Enum.map(subtypes, &to_string/1)
      _value -> []
    end
  end

  defp land_entry_pay_life_cost(%Object{metadata: metadata}) do
    case metadata_value(metadata, :enters_tapped_unless_pays_life, nil) do
      life when is_integer(life) and life > 0 -> life
      _value -> 0
    end
  end

  defp land_entry_reveal_options(%__MODULE__{} = game, player_id, %Object{} = land, subtypes) do
    case Map.get(game.players, player_id) do
      %Player{} = player ->
        player.zones.hand
        |> Enum.reject(&(&1.id == land.id))
        |> Enum.filter(&land_entry_reveal_card?(&1, subtypes))
        |> Enum.sort_by(& &1.id)
        |> Enum.map(&land_entry_reveal_option/1)

      _missing ->
        []
    end
  end

  defp land_entry_reveal_card?(%Object{} = object, subtypes) do
    land_object?(object) and Enum.any?(card_subtypes(object.metadata), &(&1 in subtypes))
  end

  defp land_entry_reveal_card?(%Object{} = object, subtypes, reveal_card_id) do
    object.id == reveal_card_id and land_entry_reveal_card?(object, subtypes)
  end

  defp land_entry_reveal_option(%Object{} = object) do
    %{
      id: object.id,
      card_id: object.card_id,
      name: object.name || object.card_id,
      type_line: metadata_value(object.metadata, :type_line),
      card_types: card_types(object.metadata),
      subtypes: card_subtypes(object.metadata)
    }
  end

  @doc """
  Returns legal mana ability actions for battlefield permanents controlled by a player.
  """
  def mana_ability_actions(%__MODULE__{} = game, player_id) do
    cond do
      game.status != :waiting -> []
      game.priority_player_id != player_id -> []
      setup_open?(game) -> []
      draw_step_pending?(game, player_id) -> []
      true -> mana_ability_actions_for_player(game, player_id)
    end
  end

  @doc """
  Returns legal non-mana activated ability actions for battlefield permanents
  controlled by a player.
  """
  def activated_ability_actions(%__MODULE__{} = game, player_id) do
    cond do
      game.status != :waiting -> []
      game.priority_player_id != player_id -> []
      setup_open?(game) -> []
      draw_step_pending?(game, player_id) -> []
      true -> activated_ability_actions_for_player(game, player_id)
    end
  end

  @doc """
  Returns whether a hand object is payable with the player's current mana pool.
  """
  def payable_cast?(%__MODULE__{} = game, player_id, %Object{} = object, source_zone \\ :hand) do
    case casting_cost_for_source(game, player_id, source_zone, object) do
      {:ok, nil} ->
        true

      {:ok, %Cost{} = cost} ->
        match?(
          {:ok, _pool},
          Cost.pay(cost, mana_pool(game, player_id), cast_spend_context(object))
        )

      {:error, _reason} ->
        false
    end
  end

  @doc """
  Returns the current cost request for casting an object from a source zone.
  """
  def casting_cost_request(
        %__MODULE__{} = game,
        player_id,
        %Object{} = object,
        source_zone \\ :hand
      ) do
    with {:ok, source_zone} <- normalize_cast_source_zone(source_zone),
         {:ok, base_cost} <- casting_cost(object) do
      commander_tax = commander_tax_amount(game, source_zone, object)
      tax_cost = apply_commander_tax_to_cost(base_cost, commander_tax)
      {total_cost, reductions} = apply_casting_cost_reductions(game, player_id, object, tax_cost)

      {:ok,
       CostRequest.casting!(source_zone, base_cost, total_cost,
         commander_tax: commander_tax,
         reductions: reductions,
         payable?: payable_cast_cost?(total_cost, mana_pool(game, player_id), object)
       )}
    end
  end

  @doc """
  Returns whether a hand object can currently be cast as a spell.
  """
  def cast_spell_legal?(%__MODULE__{} = game, player_id, %Object{} = object, source_zone \\ :hand) do
    cond do
      game.status != :waiting ->
        false

      game.priority_player_id != player_id ->
        false

      not Map.has_key?(game.players, player_id) ->
        false

      lost_player?(game, player_id) ->
        false

      setup_open?(game) ->
        false

      draw_step_pending?(game, player_id) ->
        false

      true ->
        with {:ok, source_zone} <- normalize_cast_source_zone(source_zone),
             :ok <- ensure_castable(object),
             :ok <- ensure_cast_source(game, player_id, source_zone, object),
             :ok <- ensure_cast_timing(game, player_id, object) do
          payable_cast?(game, player_id, object, source_zone) and
            cast_spell_inputs_available?(game, player_id, object)
        else
          _error -> false
        end
    end
  end

  @doc """
  Returns target choices for a currently castable object.

  Untargeted spells return `[nil]`. Targeted spells return one option per legal
  target. Unsupported target requirements return `[]`.
  """
  def cast_target_options(
        %__MODULE__{} = game,
        player_id,
        %Object{} = object,
        source_zone \\ :hand
      ) do
    if cast_spell_legal?(game, player_id, object, source_zone) do
      object
      |> target_requirement()
      |> case do
        nil -> [nil]
        target -> target_options(game, player_id, target)
      end
    else
      []
    end
  end

  @doc """
  Returns caller-supplied input keys for a currently castable object.
  """
  def cast_input_keys(
        %__MODULE__{} = game,
        player_id,
        %Object{} = object,
        source_zone \\ :hand
      ) do
    if cast_spell_legal?(game, player_id, object, source_zone) do
      spell_input_keys(object)
    else
      []
    end
  end

  @doc """
  Returns caller-supplied input metadata for a currently castable object.
  """
  def cast_inputs(
        %__MODULE__{} = game,
        player_id,
        %Object{} = object,
        source_zone \\ :hand
      ) do
    if cast_spell_legal?(game, player_id, object, source_zone) do
      spell_inputs(game, player_id, object)
    else
      []
    end
  end

  @doc """
  Returns the player currently required to declare during setup, if any.
  """
  def setup_declarer_id(%__MODULE__{} = game) do
    kept_player_ids = MapSet.new(game.setup[:kept_player_ids] || [])
    declarations = game.setup[:mulligan_declarations] || %{}

    Enum.find(game.turn_order, fn player_id ->
      not MapSet.member?(kept_player_ids, player_id) and not Map.has_key?(declarations, player_id)
    end)
  end

  @doc """
  Returns whether a player's next mulligan is still legal.
  """
  def mulligan_allowed?(%__MODULE__{} = game, player_id) do
    next_bottom_count =
      (get_in(game.setup, [:mulligans_taken, player_id]) || 0) + 1 -
        free_mulligan_count(game.format)

    max(next_bottom_count, 0) < (game.setup[:opening_hand_size] || 7)
  end

  @doc """
  Builds a viewer-scoped game view.
  """
  def view(%__MODULE__{} = game, :omniscient) do
    view_game = game_with_derived_battlefield(game)

    %{
      status: game.status,
      format: game.format,
      state_hash: game.state_hash,
      stack: game.stack,
      turn: game.turn,
      setup: game.setup,
      combat: game.combat,
      commander_tax: game.commander_tax,
      commander_casts: game.commander_casts,
      commander_damage: game.commander_damage,
      priority_player_id: game.priority_player_id,
      players:
        Map.new(view_game.players, fn {id, player} -> {id, Player.view(player, :omniscient)} end),
      event_count: length(game.events),
      latest_event_hash: latest_event_hash(game)
    }
  end

  def view(%__MODULE__{} = game, :public) do
    view_game = game_with_derived_battlefield(game)

    %{
      status: game.status,
      format: game.format,
      state_hash: game.state_hash,
      stack_count: length(game.stack),
      stack: public_stack(game.stack),
      turn: game.turn,
      setup: public_setup(game.setup),
      combat: game.combat,
      commander_tax: game.commander_tax,
      commander_casts: game.commander_casts,
      commander_damage: game.commander_damage,
      priority_player_id: game.priority_player_id,
      players:
        Map.new(view_game.players, fn {id, player} -> {id, Player.view(player, :opponent)} end),
      event_count: length(game.events),
      latest_event_hash: latest_event_hash(game)
    }
  end

  def view(%__MODULE__{} = game, {:player, viewer_id}), do: view(game, viewer_id)

  def view(%__MODULE__{} = game, viewer_id) do
    view_game = game_with_derived_battlefield(game)

    %{
      status: game.status,
      format: game.format,
      state_hash: game.state_hash,
      stack: public_stack(game.stack),
      turn: game.turn,
      setup: public_setup(game.setup),
      combat: game.combat,
      commander_tax: game.commander_tax,
      commander_casts: game.commander_casts,
      commander_damage: game.commander_damage,
      priority_player_id: game.priority_player_id,
      players:
        Map.new(view_game.players, fn {id, player} ->
          viewer = if id == viewer_id, do: :self, else: :opponent
          {id, Player.view(player, viewer)}
        end),
      event_count: length(game.events),
      latest_event_hash: latest_event_hash(game)
    }
  end

  @doc """
  Returns a deterministic hash of the current public engine state.
  """
  def state_hash(%__MODULE__{} = game) do
    game
    |> Map.from_struct()
    |> Map.drop([:snapshot_bundle, :seats, :state_hash])
    |> canonical_term()
    |> :erlang.term_to_binary()
    |> then(&:crypto.hash(:sha256, &1))
    |> Base.encode16(case: :lower)
  end

  defp game_with_derived_battlefield(%__MODULE__{} = game) do
    players =
      Map.new(game.players, fn {player_id, %Player{} = player} ->
        battlefield = Enum.map(player.zones.battlefield, &derived_object(game, &1))
        {player_id, put_in(player.zones.battlefield, battlefield)}
      end)

    %{game | players: players}
  end

  defp derived_object(%__MODULE__{} = game, %Object{} = object) do
    %{object | metadata: derived_metadata(game, object)}
  end

  defp derived_metadata(%__MODULE__{} = game, %Object{metadata: metadata} = object) do
    if applicable_continuous_modifiers(game, object) != [] do
      metadata
      |> put_printed_metadata(:power)
      |> put_printed_metadata(:toughness)
      |> put_printed_metadata(:keywords)
      |> Map.put(:power, power(game, object))
      |> Map.put(:toughness, toughness(game, object))
      |> Map.put(:keywords, current_keywords(game, object))
    else
      metadata
    end
  end

  defp put_printed_metadata(metadata, key) do
    case metadata_value(metadata, key) do
      nil -> metadata
      value -> Map.put_new(metadata, printed_metadata_key(key), value)
    end
  end

  defp printed_metadata_key(:power), do: :printed_power
  defp printed_metadata_key(:toughness), do: :printed_toughness
  defp printed_metadata_key(:keywords), do: :printed_keywords

  defp build_zone_objects(%SnapshotBundle{} = snapshot_bundle, player_id, zone, cards) do
    cards
    |> Enum.with_index()
    |> Enum.map(fn {card_id, index} ->
      card = normalize_card(card_id)
      capability = capability_for(snapshot_bundle, Map.fetch!(card, :card_id))

      %Object{
        id: "#{player_id}:#{zone}:#{index}",
        card_id: Map.fetch!(card, :card_id),
        name: Map.get(card, :name),
        owner_id: player_id,
        controller_id: player_id,
        zone: zone,
        commander_designation_id: commander_designation_id(zone, card, player_id, index),
        attached_to_id: initial_attached_to_id(zone, card),
        tapped?: Map.get(card, :tapped?) || Map.get(card, "tapped?") || false,
        summoning_sick?:
          Map.get(card, :summoning_sick?) || Map.get(card, "summoning_sick?") || false,
        damage: Map.get(card, :damage) || Map.get(card, "damage") || 0,
        metadata: object_metadata(card, capability)
      }
    end)
  end

  defp capability_for(%SnapshotBundle{capabilities: %CapabilityBundle{} = bundle}, card_id) do
    Map.get(bundle.cards_by_oracle_id, card_id)
  end

  defp capability_for(_snapshot_bundle, _card_id), do: nil

  defp initial_attached_to_id(:battlefield, card),
    do: Map.get(card, :attached_to_id) || Map.get(card, "attached_to_id")

  defp initial_attached_to_id(_zone, _card), do: nil

  defp object_metadata(card, capability) do
    card
    |> card_attr([:metadata])
    |> Kernel.||(%{})
    |> enrich_metadata_with_capability(capability)
  end

  defp enrich_metadata_with_capability(
         metadata,
         %CardCapability{support_status: :supported} = capability
       ) do
    metadata
    |> Map.put_new(:capability_support_status, :supported)
    |> Map.put_new(:capability, capability)
    |> Map.put_new(:type_line, capability.type_line)
    |> Map.put_new(:supertypes, capability.supertypes)
    |> Map.put_new(:card_types, capability.card_types)
    |> Map.put_new(:subtypes, capability.subtypes)
    |> Map.put_new(:color_identity, capability.color_identity)
    |> Map.put_new(:abilities, capability.abilities)
    |> Map.put_new(:effects, capability.effects)
    |> Map.put_new(:castable?, castable_capability?(capability))
    |> Map.put_new(:spell_timing, default_capability_spell_timing(capability))
    |> put_mana_cost_from_capability(capability)
    |> put_object_characteristics(capability)
  end

  defp enrich_metadata_with_capability(metadata, %CardCapability{} = capability) do
    metadata
    |> Map.put_new(:capability_support_status, capability.support_status)
    |> Map.put_new(:unsupported_reasons, capability.unsupported_reasons)
  end

  defp enrich_metadata_with_capability(metadata, _capability), do: metadata

  defp castable_capability?(%CardCapability{} = capability) do
    capability.support_status == :supported and not land_capability?(capability)
  end

  defp basic_land_capability?(%CardCapability{name: name}) do
    name in ["Plains", "Island", "Swamp", "Mountain", "Forest", "Wastes"]
  end

  defp land_capability?(%CardCapability{card_types: card_types} = capability) do
    "Land" in (card_types || []) or basic_land_capability?(capability)
  end

  defp default_capability_spell_timing(%CardCapability{card_types: card_types}) do
    if "Instant" in (card_types || []), do: :instant, else: :sorcery
  end

  defp put_mana_cost_from_capability(metadata, %CardCapability{mana_costs: [mana_cost | _rest]})
       when is_binary(mana_cost) and mana_cost != "" do
    Map.put_new(metadata, :mana_cost, mana_cost)
  end

  defp put_mana_cost_from_capability(metadata, _capability), do: metadata

  defp put_object_characteristics(metadata, %CardCapability{} = capability) do
    metadata =
      if land_capability?(capability) do
        metadata
        |> Map.put_new(:land?, true)
        |> Map.put_new(:basic_land?, basic_land_capability?(capability))
      else
        metadata
      end

    metadata =
      if "Creature" in (capability.card_types || []) do
        Map.put_new(metadata, :creature?, true)
      else
        metadata
      end

    metadata =
      put_capability_effect_flags(metadata, capability)

    metadata =
      case Enum.find(capability.effects, &(&1.type == :attachment)) do
        %{target: target} ->
          metadata
          |> Map.put_new(:attachment?, true)
          |> Map.put_new(:attachment_host, target)
          |> maybe_put_attachment_cleanup(capability)

        _effect ->
          metadata
      end

    case Enum.find(capability.effects, &(&1.type == :creature_characteristics)) do
      nil ->
        put_keyword_abilities(metadata, capability)

      effect ->
        metadata
        |> Map.put_new(:creature?, true)
        |> Map.put_new(:power, effect.power)
        |> Map.put_new(:toughness, effect.toughness)
        |> put_keyword_abilities(capability)
    end
  end

  defp put_capability_effect_flags(metadata, %CardCapability{} = capability) do
    capability.effects
    |> Enum.reduce(metadata, fn
      %{type: :enters_tapped}, metadata ->
        Map.put_new(metadata, :enters_tapped?, true)

      %{
        type: :enters_tapped_unless_controller_controls_basic_lands,
        min_lands: min_lands
      },
      metadata ->
        Map.put_new(
          metadata,
          :enters_tapped_unless_controller_controls_basic_lands,
          min_lands
        )

      %{
        type: :enters_tapped_unless_controller_controls_other_lands,
        min_lands: min_lands
      },
      metadata ->
        Map.put_new(
          metadata,
          :enters_tapped_unless_controller_controls_other_lands,
          min_lands
        )

      %{type: :enters_tapped_unless_opponents_control_lands, min_lands: min_lands}, metadata ->
        Map.put_new(metadata, :enters_tapped_unless_opponents_control_lands, min_lands)

      %{type: :enters_tapped_unless_pays_life, life: life}, metadata ->
        Map.put_new(metadata, :enters_tapped_unless_pays_life, life)

      %{
        type: :enters_tapped_unless_controller_controls_land_subtype,
        land_subtypes: land_subtypes
      },
      metadata ->
        Map.put_new(
          metadata,
          :enters_tapped_unless_controller_controls_land_subtype,
          land_subtypes
        )

      %{
        type: :enters_tapped_unless_reveals_land_subtype,
        land_subtypes: land_subtypes
      },
      metadata ->
        Map.put_new(metadata, :enters_tapped_unless_reveals_land_subtype, land_subtypes)

      %{type: :no_maximum_hand_size}, metadata ->
        Map.put_new(metadata, :no_maximum_hand_size?, true)

      %{type: :indestructible}, metadata ->
        Map.put_new(metadata, :indestructible?, true)

      _effect, metadata ->
        metadata
    end)
  end

  defp put_keyword_abilities(metadata, %CardCapability{} = capability) do
    keywords =
      capability.abilities
      |> Enum.filter(&(Map.get(&1, :type) == :keyword_ability))
      |> Enum.map(&Map.get(&1, :keyword))
      |> Enum.reject(&is_nil/1)

    if keywords == [] do
      metadata
    else
      Map.put_new(metadata, :keywords, keywords)
    end
  end

  defp maybe_put_attachment_cleanup(metadata, %CardCapability{} = capability) do
    if aura_capability?(capability) do
      Map.put_new(metadata, :attachment_cleanup, :graveyard)
    else
      metadata
    end
  end

  defp aura_capability?(%CardCapability{card_types: card_types, type_line: type_line}) do
    "Enchantment" in (card_types || []) and is_binary(type_line) and
      String.contains?(type_line, "Aura")
  end

  defp draw_opening_hand(library, count) when count <= 0, do: {library, []}

  defp draw_opening_hand(library, count) do
    {hand, library} =
      library
      |> Enum.split(min(count, length(library)))

    {library, Enum.map(hand, &move_object_to_zone(&1, :hand))}
  end

  defp deterministic_shuffle(objects, seed, player_id) do
    Enum.sort_by(objects, fn object ->
      :crypto.hash(:sha256, :erlang.term_to_binary({seed, player_id, object.id}))
    end)
  end

  defp emit(%__MODULE__{} = game, type, player_id, object_id, zone, metadata) do
    event =
      Event.build(%{
        index: length(game.events),
        type: type,
        player_id: player_id,
        object_id: object_id,
        zone: zone,
        metadata: metadata
      })

    game = %{game | events: game.events ++ [event]}
    %{game | state_hash: state_hash(game)}
  end

  defp latest_event_hash(%__MODULE__{events: []}), do: nil
  defp latest_event_hash(%__MODULE__{events: events}), do: List.last(events).hash

  defp append_pass(priority_passes, player_id) do
    if player_id in priority_passes do
      priority_passes
    else
      priority_passes ++ [player_id]
    end
  end

  defp advance_priority_after_pass(%__MODULE__{} = game) do
    living_player_ids = living_player_ids(game)

    if length(game.priority_passes) >= length(living_player_ids) do
      game = resolve_priority_round(game)

      game
      |> Map.put(:priority_player_id, living_active_player_id(game))
      |> Map.put(:priority_passes, [])
      |> recompute_state_hash()
    else
      game
      |> Map.put(:priority_player_id, next_player_id(game, game.priority_player_id))
      |> recompute_state_hash()
    end
  end

  defp resolve_priority_round(%__MODULE__{stack: []} = game) do
    game
    |> emit(:priority_round_completed, game.active_player_id, nil, nil, %{stack_empty: true})
    |> advance_empty_stack_turn_step()
  end

  defp resolve_priority_round(
         %__MODULE__{stack: [%StackItem{type: :triggered_ability} = stack_item | stack]} = game
       ) do
    game
    |> Map.put(:stack, stack)
    |> apply_stack_item_effects(stack_item)
    |> emit(
      :stack_item_resolved,
      stack_item.controller_id,
      stack_item.source_object_id,
      nil,
      %{
        card_id: Map.get(stack_item.payload, :card_id),
        resolution: :triggered_ability,
        stack_item_id: stack_item.id
      }
    )
    |> maybe_apply_stack_resolution_state_based_actions(stack_item)
  end

  defp resolve_priority_round(
         %__MODULE__{stack: [%StackItem{type: :activated_ability} = stack_item | stack]} = game
       ) do
    game
    |> Map.put(:stack, stack)
    |> apply_stack_item_effects(stack_item)
    |> emit(
      :stack_item_resolved,
      stack_item.controller_id,
      stack_item.source_object_id,
      nil,
      %{
        card_id: Map.get(stack_item.payload, :card_id),
        resolution: :activated_ability,
        stack_item_id: stack_item.id
      }
    )
    |> maybe_apply_stack_resolution_state_based_actions(stack_item)
  end

  defp resolve_priority_round(%__MODULE__{stack: [stack_item | stack]} = game) do
    game = %{game | stack: stack}
    game = apply_stack_item_effects(game, stack_item)

    {game, resolution_zone, put_zone_opts, resolution_metadata} =
      stack_resolution_destination(game, stack_item, stack_resolution_zone(stack_item))

    case Map.get(game.players, stack_item.owner_id) do
      %Player{} = owner ->
        object = stack_item.object
        resolved_object = object_for_zone(object, resolution_zone, put_zone_opts)
        owner = put_resolved_object_in_zone(game, owner, resolved_object, resolution_zone)

        game
        |> put_in([Access.key!(:players), owner.id], owner)
        |> maybe_emit_attachment_resolved(stack_item, resolution_metadata)
        |> emit(
          :stack_item_resolved,
          stack_item.controller_id,
          stack_item.source_object_id,
          resolution_zone,
          Map.merge(
            %{
              card_id: object.card_id,
              stack_item_id: stack_item.id
            },
            resolution_metadata
          )
        )
        |> maybe_apply_stack_resolution_state_based_actions(stack_item)
        |> maybe_put_enters_battlefield_triggers_on_stack(resolution_zone, resolved_object)

      nil ->
        game
        |> emit(
          :stack_item_resolved,
          stack_item.controller_id,
          stack_item.source_object_id,
          nil,
          %{
            stack_item_id: stack_item.id,
            resolution: :owner_missing
          }
        )
        |> maybe_apply_stack_resolution_state_based_actions(stack_item)
    end
  end

  defp apply_stack_item_effects(%__MODULE__{} = game, %StackItem{payload: payload} = stack_item) do
    effects = Map.get(payload, :effects, [])

    case illegal_target_resolution_effect(game, stack_item, effects) do
      nil ->
        Enum.reduce(effects, game, fn effect, game ->
          apply_stack_effect(game, stack_item, effect)
        end)

      {effect, reason} ->
        deferred_effect(game, stack_item, effect, reason, %{})

      effect ->
        deferred_target_missing(game, stack_item, effect)
    end
  end

  defp apply_stack_effect(
         %__MODULE__{} = game,
         %StackItem{} = stack_item,
         %{type: :draw_cards} = effect
       ) do
    case draw_effect_amount(stack_item, effect) do
      amount when is_integer(amount) and amount >= 0 ->
        recipient = effect_recipient(stack_item, effect)

        game
        |> draw_cards_for_effect(recipient, amount)
        |> emit(:capability_effect_applied, recipient, stack_item.source_object_id, nil, %{
          effect: :draw_cards,
          amount: amount,
          stack_item_id: stack_item.id
        })

      _amount ->
        deferred_effect(game, stack_item, :draw_cards, :x_value_missing, %{})
    end
  end

  defp apply_stack_effect(
         %__MODULE__{} = game,
         %StackItem{} = stack_item,
         %{type: :scry, amount: 1}
       ) do
    {game, moved?, top_card_id} =
      scry_one(game, stack_item.controller_id, stack_item_scry_bottom?(stack_item))

    emit(
      game,
      :capability_effect_applied,
      stack_item.controller_id,
      stack_item.source_object_id,
      nil,
      %{
        effect: :scry,
        amount: 1,
        moved_to_bottom?: moved?,
        top_card_id: top_card_id,
        stack_item_id: stack_item.id
      }
    )
  end

  defp apply_stack_effect(
         %__MODULE__{} = game,
         %StackItem{} = stack_item,
         %{type: :exile_graveyard, target: :player}
       ) do
    case Map.get(stack_item.payload, :target_player_id) do
      target_player_id when is_binary(target_player_id) ->
        exile_target_player_graveyard(game, stack_item, target_player_id)

      _missing_target ->
        deferred_effect(game, stack_item, :exile_graveyard, :target_player_missing, %{})
    end
  end

  defp apply_stack_effect(
         %__MODULE__{} = game,
         %StackItem{} = stack_item,
         %{type: :lose_life} = effect
       ) do
    amount = Map.get(effect, :amount, 0)
    recipient = effect_recipient(stack_item, effect)

    game
    |> lose_life_for_effect(recipient, amount)
    |> emit(:capability_effect_applied, recipient, stack_item.source_object_id, nil, %{
      effect: :lose_life,
      amount: amount,
      stack_item_id: stack_item.id
    })
  end

  defp apply_stack_effect(
         %__MODULE__{} = game,
         %StackItem{} = stack_item,
         %{type: :damage, target: :any_target} = effect
       ) do
    amount = Map.get(effect, :amount, 0)

    case selected_target(stack_item) do
      %{type: :player, id: player_id} ->
        if live_player_target?(game, player_id) do
          game
          |> update_in([Access.key!(:players), player_id, Access.key!(:life)], &(&1 - amount))
          |> emit(:capability_effect_applied, player_id, stack_item.source_object_id, nil, %{
            effect: :damage,
            amount: amount,
            target_id: player_id,
            target_type: :player,
            stack_item_id: stack_item.id
          })
        else
          deferred_target_missing(game, stack_item, :damage)
        end

      %{type: :object, id: object_id} ->
        if live_creature_target?(game, object_id) do
          game
          |> damage_battlefield_object(object_id, amount)
          |> emit(:capability_effect_applied, nil, stack_item.source_object_id, nil, %{
            effect: :damage,
            amount: amount,
            target_id: object_id,
            target_type: :object,
            stack_item_id: stack_item.id
          })
        else
          deferred_target_missing(game, stack_item, :damage)
        end

      _target ->
        deferred_target_missing(game, stack_item, :damage)
    end
  end

  defp apply_stack_effect(
         %__MODULE__{} = game,
         %StackItem{} = stack_item,
         %{type: :dynamic_damage, amount: :creatures_on_battlefield, scope: :all_creatures}
       ) do
    creature_ids = battlefield_creature_ids(game)
    amount = length(creature_ids)

    game =
      Enum.reduce(creature_ids, game, fn object_id, game ->
        damage_battlefield_object(game, object_id, amount)
      end)

    emit(game, :capability_effect_applied, nil, stack_item.source_object_id, nil, %{
      effect: :dynamic_damage,
      amount: amount,
      scope: :all_creatures,
      target_count: length(creature_ids),
      stack_item_id: stack_item.id
    })
  end

  defp apply_stack_effect(
         %__MODULE__{} = game,
         %StackItem{} = stack_item,
         %{type: :destroy, target: target}
       )
       when target in [:creature, :artifact_enchantment_or_planeswalker] do
    case selected_target(stack_item) do
      %{type: :object, id: object_id} ->
        apply_destroy_effect(game, stack_item, object_id, target)

      _target ->
        deferred_target_missing(game, stack_item, :destroy)
    end
  end

  defp apply_stack_effect(
         %__MODULE__{} = game,
         %StackItem{} = stack_item,
         %{type: :exile, target: target} = effect
       )
       when target in [:creature, :nonland_permanent] do
    case selected_target(stack_item) do
      %{type: :object, id: object_id} ->
        apply_exile_effect(game, stack_item, object_id, effect)

      _target ->
        deferred_target_missing(game, stack_item, :exile)
    end
  end

  defp apply_stack_effect(
         %__MODULE__{} = game,
         %StackItem{} = stack_item,
         %{type: :untap, target: :artifact}
       ) do
    case selected_target(stack_item) do
      %{type: :object, id: object_id} ->
        apply_untap_effect(game, stack_item, object_id)

      _target ->
        deferred_target_missing(game, stack_item, :untap)
    end
  end

  defp apply_stack_effect(
         %__MODULE__{} = game,
         %StackItem{} = stack_item,
         %{
           type: :destroy_all_creatures,
           scope: scope
         } = effect
       )
       when scope in [:all_creatures, :unenchanted_creatures] do
    life_gain_per_destroyed = Map.get(effect, :controller_life_gain_per_destroyed, 0)
    regeneration = Map.get(effect, :regeneration)

    case destroy_all_creatures(game, scope) do
      {:ok, game, destroyed_count} ->
        life_gained = destroyed_count * life_gain_per_destroyed

        game
        |> gain_life(stack_item.controller_id, life_gained)
        |> emit(
          :capability_effect_applied,
          stack_item.controller_id,
          stack_item.source_object_id,
          nil,
          %{
            effect: :destroy_all_creatures,
            scope: scope,
            destroyed_count: destroyed_count,
            life_gained: life_gained,
            regeneration: regeneration,
            stack_item_id: stack_item.id
          }
        )

      {:error, reason} ->
        deferred_effect(game, stack_item, :destroy_all_creatures, reason, %{})
    end
  end

  defp apply_stack_effect(
         %__MODULE__{} = game,
         %StackItem{} = stack_item,
         %{type: :counter_spell, target: :spell}
       ) do
    case selected_target(stack_item) do
      %{type: :stack_item, id: target_stack_item_id} ->
        apply_counter_spell_effect(game, stack_item, target_stack_item_id)

      _target ->
        deferred_target_missing(game, stack_item, :counter_spell)
    end
  end

  defp apply_stack_effect(
         %__MODULE__{} = game,
         %StackItem{} = stack_item,
         %{type: :search_library_to_battlefield} = effect
       ) do
    case Map.get(stack_item.payload, :selected_library_card_id) do
      object_id when is_binary(object_id) ->
        search_library_to_battlefield(game, stack_item, effect, object_id)

      _missing ->
        deferred_effect(
          game,
          stack_item,
          :search_library_to_battlefield,
          :library_card_missing,
          %{}
        )
    end
  end

  defp apply_stack_effect(%__MODULE__{} = game, %StackItem{}, %{type: :enters_tapped}) do
    game
  end

  defp apply_stack_effect(
         %__MODULE__{} = game,
         %StackItem{} = stack_item,
         %{type: :creature_characteristics} = effect
       ) do
    if creature_characteristics_effect?(effect) do
      game
    else
      apply_unmodeled_stack_effect(game, stack_item, effect)
    end
  end

  defp apply_stack_effect(%__MODULE__{} = game, %StackItem{}, %{
         type: :no_maximum_hand_size
       }) do
    game
  end

  defp apply_stack_effect(%__MODULE__{} = game, %StackItem{}, %{type: :indestructible}) do
    game
  end

  defp apply_stack_effect(
         %__MODULE__{} = game,
         %StackItem{} = stack_item,
         %{type: :cost_reduction} = effect
       ) do
    if cost_reduction_effect?(effect) do
      game
    else
      apply_unmodeled_stack_effect(game, stack_item, effect)
    end
  end

  defp apply_stack_effect(%__MODULE__{} = game, %StackItem{}, %{type: :static_untap}) do
    game
  end

  defp apply_stack_effect(%__MODULE__{} = game, %StackItem{}, %{type: :attachment}) do
    game
  end

  defp apply_stack_effect(%__MODULE__{} = game, %StackItem{}, %{type: :continuous_modifier}) do
    game
  end

  defp apply_stack_effect(%__MODULE__{} = game, %StackItem{} = stack_item, effect) do
    apply_unmodeled_stack_effect(game, stack_item, effect)
  end

  defp apply_unmodeled_stack_effect(%__MODULE__{} = game, %StackItem{} = stack_item, effect) do
    emit(
      game,
      :capability_effect_deferred,
      stack_item.controller_id,
      stack_item.source_object_id,
      nil,
      %{
        effect: Map.get(effect, :type),
        reason: :target_or_effect_not_modeled,
        stack_item_id: stack_item.id
      }
    )
  end

  defp scry_one(%__MODULE__{} = game, player_id, bottom?) do
    case Map.get(game.players, player_id) do
      %Player{zones: %{library: [%Object{} = object | rest]}} ->
        library = if bottom?, do: rest ++ [object], else: [object | rest]

        game =
          game
          |> put_in([Access.key!(:players), player_id, Access.key!(:zones), :library], library)
          |> recompute_state_hash()

        {game, bottom?, object.id}

      _missing_or_empty ->
        {game, false, nil}
    end
  end

  defp stack_item_scry_bottom?(%StackItem{payload: payload}) do
    Map.get(payload || %{}, :scry_bottom, Map.get(payload || %{}, "scry_bottom", false)) == true
  end

  defp apply_destroy_effect(
         %__MODULE__{} = game,
         %StackItem{} = stack_item,
         object_id,
         target
       ) do
    case find_battlefield_object(game, object_id) do
      nil ->
        deferred_target_missing(game, stack_item, :destroy)

      %Object{} = object ->
        apply_destroy_effect_to_object(game, stack_item, object, target)
    end
  end

  defp apply_destroy_effect_to_object(
         %__MODULE__{} = game,
         %StackItem{} = stack_item,
         %Object{} = object,
         target
       ) do
    cond do
      not destroy_target_match?(object, target) ->
        deferred_target_missing(game, stack_item, :destroy)

      indestructible?(object) ->
        emit_destroy_applied(game, stack_item, object.id, target, prevented_by: :indestructible)

      true ->
        move_destroyed_object_to_graveyard(game, stack_item, object.id, target)
    end
  end

  defp move_destroyed_object_to_graveyard(
         %__MODULE__{} = game,
         %StackItem{} = stack_item,
         object_id,
         target
       ) do
    case move_battlefield_object_to_graveyard(game, object_id) do
      {:ok, game} ->
        emit_destroy_applied(game, stack_item, object_id, target, [])

      {:error, reason} ->
        deferred_effect(game, stack_item, :destroy, reason, %{target_id: object_id})
    end
  end

  defp emit_destroy_applied(
         %__MODULE__{} = game,
         %StackItem{} = stack_item,
         object_id,
         target,
         metadata
       ) do
    metadata =
      metadata
      |> Map.new()
      |> Map.merge(%{
        effect: :destroy,
        target: target,
        target_id: object_id,
        target_type: :object,
        stack_item_id: stack_item.id
      })

    emit(game, :capability_effect_applied, nil, stack_item.source_object_id, nil, metadata)
  end

  defp apply_exile_effect(
         %__MODULE__{} = game,
         %StackItem{} = stack_item,
         object_id,
         effect
       ) do
    case find_battlefield_object(game, object_id) do
      nil ->
        deferred_target_missing(game, stack_item, :exile)

      %Object{} = object ->
        apply_exile_effect_to_object(game, stack_item, object, effect)
    end
  end

  defp apply_exile_effect_to_object(
         %__MODULE__{} = game,
         %StackItem{} = stack_item,
         %Object{} = object,
         effect
       ) do
    target = Map.fetch!(effect, :target)

    if exile_target_match?(object, target) do
      life_gained = targeted_exile_life_gain(game, object, effect)
      life_gain_player_id = object.controller_id

      case move_battlefield_object_to_exile(game, object.id) do
        {:ok, game} ->
          game
          |> gain_life(life_gain_player_id, life_gained)
          |> emit_exile_applied(stack_item, object.id, target, life_gain_player_id, life_gained)

        {:error, reason} ->
          deferred_effect(game, stack_item, :exile, reason, %{target_id: object.id})
      end
    else
      deferred_target_missing(game, stack_item, :exile)
    end
  end

  defp targeted_exile_life_gain(%__MODULE__{} = game, %Object{} = object, %{
         target_controller_gains_life: :power
       }) do
    max(power(game, object), 0)
  end

  defp targeted_exile_life_gain(%__MODULE__{}, %Object{}, _effect), do: 0

  defp emit_exile_applied(
         %__MODULE__{} = game,
         %StackItem{} = stack_item,
         object_id,
         target,
         life_gain_player_id,
         life_gained
       ) do
    emit(game, :capability_effect_applied, nil, stack_item.source_object_id, nil, %{
      effect: :exile,
      target: target,
      target_id: object_id,
      target_type: :object,
      life_gain_player_id: life_gain_player_id,
      life_gained: life_gained,
      stack_item_id: stack_item.id
    })
  end

  defp destroy_all_creatures(%__MODULE__{} = game, scope) do
    enchanted_object_ids = enchanted_object_ids(game)
    affected_creature? = &destroy_all_creatures_scope_match?(&1, scope, enchanted_object_ids)
    destroyable_creature? = &destroyable_creature?(&1, affected_creature?)

    case Enum.find(
           Enum.filter(battlefield_creatures(game), destroyable_creature?),
           &commander_object?/1
         ) do
      %Object{commander_designation_id: commander_designation_id} ->
        {:error, {:commander_replacement_required, commander_designation_id}}

      nil ->
        {players, destroyed_count} =
          Enum.map_reduce(game.players, 0, fn {player_id, %Player{} = player}, count ->
            {destroyed, battlefield} =
              Enum.split_with(player.zones.battlefield, destroyable_creature?)

            moved = Enum.map(destroyed, &move_object_to_zone(&1, :graveyard))

            player =
              put_in(player.zones, %{
                player.zones
                | battlefield: battlefield,
                  graveyard: moved ++ player.zones.graveyard
              })

            {{player_id, player}, count + length(moved)}
          end)

        {:ok, %{game | players: Map.new(players)}, destroyed_count}
    end
  end

  defp destroy_all_creatures_scope_match?(
         %Object{} = object,
         :all_creatures,
         _enchanted_object_ids
       ),
       do: creature?(object.metadata)

  defp destroy_all_creatures_scope_match?(
         %Object{} = object,
         :unenchanted_creatures,
         enchanted_object_ids
       ) do
    creature?(object.metadata) and not MapSet.member?(enchanted_object_ids, object.id)
  end

  defp destroyable_creature?(%Object{} = object, affected_creature?) do
    affected_creature?.(object) and not indestructible?(object)
  end

  defp enchanted_object_ids(%__MODULE__{} = game) do
    game
    |> battlefield_objects()
    |> Enum.filter(&aura_attached_to_object?/1)
    |> Enum.map(& &1.attached_to_id)
    |> Enum.reject(&is_nil/1)
    |> MapSet.new()
  end

  defp aura_attached_to_object?(%Object{attached_to_id: attached_to_id, metadata: metadata})
       when is_binary(attached_to_id) do
    "Aura" in card_subtypes(metadata)
  end

  defp aura_attached_to_object?(%Object{}), do: false

  defp commander_object?(%Object{commander_designation_id: commander_designation_id}),
    do: not is_nil(commander_designation_id)

  defp gain_life(%__MODULE__{} = game, _player_id, amount) when amount <= 0, do: game

  defp gain_life(%__MODULE__{} = game, player_id, amount) do
    case Map.get(game.players, player_id) do
      %Player{lost?: false} = player ->
        game
        |> put_in([Access.key!(:players), player_id, Access.key!(:life)], player.life + amount)
        |> emit(:life_gained, player_id, nil, nil, %{amount: amount})

      _player ->
        game
    end
  end

  defp lose_life_for_effect(%__MODULE__{} = game, _player_id, amount) when amount <= 0, do: game

  defp lose_life_for_effect(%__MODULE__{} = game, player_id, amount) do
    case Map.get(game.players, player_id) do
      %Player{lost?: false} = player ->
        game
        |> put_in([Access.key!(:players), player_id, Access.key!(:life)], player.life - amount)
        |> emit(:life_lost, player_id, nil, nil, %{amount: amount})

      _player ->
        game
    end
  end

  defp apply_counter_spell_effect(
         %__MODULE__{} = game,
         %StackItem{} = stack_item,
         target_stack_item_id
       ) do
    target_stack_item = Enum.find(game.stack, &(&1.id == target_stack_item_id))

    with %StackItem{} = target_stack_item <- target_stack_item,
         {:ok, game} <- put_countered_stack_item_in_graveyard(game, target_stack_item) do
      game = %{game | stack: Enum.reject(game.stack, &(&1.id == target_stack_item_id))}

      emit(
        game,
        :capability_effect_applied,
        stack_item.controller_id,
        stack_item.source_object_id,
        nil,
        %{
          effect: :counter_spell,
          target_id: target_stack_item_id,
          stack_item_id: stack_item.id
        }
      )
    else
      nil ->
        deferred_target_missing(game, stack_item, :counter_spell)

      {:error, reason} ->
        deferred_effect(game, stack_item, :counter_spell, reason, %{
          target_id: target_stack_item_id
        })
    end
  end

  defp apply_untap_effect(%__MODULE__{} = game, %StackItem{} = stack_item, object_id) do
    case find_battlefield_object(game, object_id) do
      %Object{} = object ->
        if artifact_object?(object) do
          untapped? = object.tapped?

          game
          |> update_players_battlefield(object_id, &%{&1 | tapped?: false})
          |> emit(:capability_effect_applied, nil, stack_item.source_object_id, nil, %{
            effect: :untap,
            target: :artifact,
            target_id: object_id,
            target_type: :object,
            untapped?: untapped?,
            stack_item_id: stack_item.id
          })
        else
          deferred_target_missing(game, stack_item, :untap)
        end

      nil ->
        deferred_target_missing(game, stack_item, :untap)
    end
  end

  defp effect_recipient(%StackItem{} = stack_item, %{recipient: :controller}),
    do: stack_item.controller_id

  defp effect_recipient(%StackItem{} = stack_item, %{recipient: :target_player}) do
    case selected_target(stack_item) do
      %{type: :player, id: player_id} -> player_id
      _target -> nil
    end
  end

  defp effect_recipient(%StackItem{} = stack_item, _effect), do: stack_item.controller_id

  defp draw_effect_amount(%StackItem{payload: payload}, %{amount: :x}),
    do: Map.get(payload, :x_value)

  defp draw_effect_amount(%StackItem{}, %{amount: amount}), do: amount

  defp illegal_target_resolution_effect(
         %__MODULE__{} = game,
         %StackItem{} = stack_item,
         effects
       ) do
    Enum.find_value(effects, fn effect ->
      target_resolution_failure_effect(game, stack_item, effect)
    end)
  end

  defp target_resolution_failure_effect(
         %__MODULE__{} = game,
         %StackItem{} = stack_item,
         %{type: :destroy, target: target}
       )
       when target in [:creature, :artifact_enchantment_or_planeswalker] do
    case selected_target(stack_item) do
      %{type: :object, id: object_id} ->
        cond do
          not live_destroy_target?(game, object_id, target) ->
            :destroy

          reason = commander_replacement_reason(game, object_id) ->
            {:destroy, reason}

          true ->
            nil
        end

      _target ->
        :destroy
    end
  end

  defp target_resolution_failure_effect(
         %__MODULE__{} = game,
         %StackItem{} = stack_item,
         %{type: :exile, target: target}
       )
       when target in [:creature, :nonland_permanent] do
    case selected_target(stack_item) do
      %{type: :object, id: object_id} ->
        cond do
          not live_exile_target?(game, object_id, target) ->
            :exile

          reason = commander_replacement_reason(game, object_id) ->
            {:exile, reason}

          true ->
            nil
        end

      _target ->
        :exile
    end
  end

  defp target_resolution_failure_effect(
         %__MODULE__{} = game,
         %StackItem{} = stack_item,
         %{type: :damage, target: :any_target}
       ) do
    case selected_target(stack_item) do
      %{type: :player, id: player_id} ->
        if live_player_target?(game, player_id), do: nil, else: :damage

      %{type: :object, id: object_id} ->
        if live_creature_target?(game, object_id), do: nil, else: :damage

      _target ->
        :damage
    end
  end

  defp target_resolution_failure_effect(
         %__MODULE__{} = game,
         %StackItem{} = stack_item,
         %{type: :draw_cards, recipient: :target_player, target: :opponent_player}
       ) do
    case selected_target(stack_item) do
      %{type: :player, id: player_id} ->
        if live_opponent_player_target?(game, stack_item.controller_id, player_id) do
          nil
        else
          :draw_cards
        end

      _target ->
        :draw_cards
    end
  end

  defp target_resolution_failure_effect(
         %__MODULE__{} = game,
         %StackItem{} = stack_item,
         %{type: :draw_cards, recipient: :target_player, target: :player}
       ) do
    case selected_target(stack_item) do
      %{type: :player, id: player_id} ->
        if live_player_target?(game, player_id), do: nil, else: :draw_cards

      _target ->
        :draw_cards
    end
  end

  defp target_resolution_failure_effect(
         %__MODULE__{} = game,
         %StackItem{} = stack_item,
         %{type: :counter_spell, target: :spell}
       ) do
    case selected_target(stack_item) do
      %{type: :stack_item, id: target_stack_item_id} ->
        if live_stack_item_target?(game, target_stack_item_id), do: nil, else: :counter_spell

      _target ->
        :counter_spell
    end
  end

  defp target_resolution_failure_effect(
         %__MODULE__{} = game,
         %StackItem{} = stack_item,
         %{type: :untap, target: :artifact}
       ) do
    case selected_target(stack_item) do
      %{type: :object, id: object_id} ->
        if live_artifact_target?(game, object_id), do: nil, else: :untap

      _target ->
        :untap
    end
  end

  defp target_resolution_failure_effect(%__MODULE__{}, %StackItem{}, _effect), do: nil

  defp selected_target(%StackItem{payload: %{targets: [target | _rest]}}), do: target
  defp selected_target(_stack_item), do: nil

  defp live_player_target?(%__MODULE__{} = game, player_id) do
    case Map.get(game.players, player_id) do
      %Player{lost?: false} -> true
      _player -> false
    end
  end

  defp live_opponent_player_target?(%__MODULE__{} = game, controller_id, player_id) do
    player_id != controller_id and live_player_target?(game, player_id)
  end

  defp live_creature_target?(%__MODULE__{} = game, object_id) do
    case find_battlefield_object(game, object_id) do
      %Object{} = object -> creature?(object.metadata)
      nil -> false
    end
  end

  defp live_exile_target?(%__MODULE__{} = game, object_id, target) do
    case find_battlefield_object(game, object_id) do
      %Object{} = object -> exile_target_match?(object, target)
      nil -> false
    end
  end

  defp live_destroy_target?(%__MODULE__{} = game, object_id, target) do
    case find_battlefield_object(game, object_id) do
      %Object{} = object -> destroy_target_match?(object, target)
      nil -> false
    end
  end

  defp live_artifact_target?(%__MODULE__{} = game, object_id) do
    case find_battlefield_object(game, object_id) do
      %Object{} = object -> artifact_object?(object)
      nil -> false
    end
  end

  defp live_stack_item_target?(%__MODULE__{} = game, stack_item_id) do
    Enum.any?(game.stack, &(&1.id == stack_item_id))
  end

  defp commander_replacement_reason(%__MODULE__{} = game, object_id) do
    case find_battlefield_object(game, object_id) do
      %Object{commander_designation_id: commander_designation_id}
      when not is_nil(commander_designation_id) ->
        {:commander_replacement_required, commander_designation_id}

      _object ->
        nil
    end
  end

  defp destroy_target_match?(%Object{metadata: metadata}, :creature), do: creature?(metadata)

  defp destroy_target_match?(%Object{} = object, :artifact_enchantment_or_planeswalker) do
    artifact_enchantment_or_planeswalker_object?(object)
  end

  defp exile_target_match?(%Object{metadata: metadata}, :creature), do: creature?(metadata)
  defp exile_target_match?(%Object{} = object, :nonland_permanent), do: not land_object?(object)
  defp exile_target_match?(%Object{}, _target), do: false

  defp battlefield_creature_ids(%__MODULE__{} = game) do
    game
    |> battlefield_creatures()
    |> Enum.map(& &1.id)
  end

  defp battlefield_objects(%__MODULE__{} = game) do
    game.players
    |> Map.values()
    |> Enum.flat_map(fn %Player{zones: zones} -> zones.battlefield end)
  end

  defp battlefield_creatures(%__MODULE__{} = game) do
    game
    |> battlefield_objects()
    |> Enum.filter(&creature?(&1.metadata))
  end

  defp deferred_target_missing(%__MODULE__{} = game, %StackItem{} = stack_item, effect) do
    deferred_effect(game, stack_item, effect, :target_missing, %{})
  end

  defp deferred_effect(%__MODULE__{} = game, %StackItem{} = stack_item, effect, reason, metadata) do
    emit(
      game,
      :capability_effect_deferred,
      stack_item.controller_id,
      stack_item.source_object_id,
      nil,
      Map.merge(metadata, %{
        effect: effect,
        reason: reason,
        stack_item_id: stack_item.id
      })
    )
  end

  defp maybe_apply_stack_resolution_state_based_actions(
         %__MODULE__{} = game,
         %StackItem{} =
           stack_item
       ) do
    if stack_item_requires_state_based_actions?(stack_item) do
      apply_state_based_actions_after_stack_resolution(game, stack_item)
    else
      game
    end
  end

  defp apply_state_based_actions_after_stack_resolution(
         %__MODULE__{} = game,
         %StackItem{} = stack_item
       ) do
    with {:ok, game, _actions} <- destroy_lethally_damaged_creatures(game),
         {:ok, game} <- check_state_based_actions(game) do
      game
    else
      {:error, reason} ->
        deferred_effect(game, stack_item, state_based_action_effect(stack_item), reason, %{})
    end
  end

  defp stack_item_requires_state_based_actions?(%StackItem{payload: %{effects: effects}}) do
    Enum.any?(
      effects,
      &(effect_type(&1) in [
          :attachment,
          :damage,
          :destroy,
          :destroy_all_creatures,
          :dynamic_damage,
          :exile,
          :lose_life
        ])
    )
  end

  defp stack_item_requires_state_based_actions?(_stack_item), do: false

  defp state_based_action_effect(%StackItem{payload: %{effects: effects}}) do
    Enum.find_value(effects, :state_based_actions, fn effect ->
      case effect_type(effect) do
        type
        when type in [
               :attachment,
               :damage,
               :destroy,
               :destroy_all_creatures,
               :dynamic_damage,
               :exile,
               :lose_life
             ] ->
          type

        _type ->
          nil
      end
    end)
  end

  defp state_based_action_effect(_stack_item), do: :state_based_actions

  defp effect_type(effect) when is_map(effect),
    do: Map.get(effect, :type) || Map.get(effect, "type")

  defp effect_type(_effect), do: nil

  defp draw_cards_for_effect(%__MODULE__{} = game, _player_id, amount) when amount <= 0, do: game

  defp draw_cards_for_effect(%__MODULE__{} = game, player_id, amount) do
    Enum.reduce(1..amount, game, fn _index, game ->
      draw_card_for_effect(game, player_id)
    end)
  end

  defp draw_card_for_effect(%__MODULE__{} = game, player_id) do
    case Map.get(game.players, player_id) do
      %Player{zones: %{library: [object | library]}} = player ->
        object = move_object_to_zone(object, :hand)

        player =
          put_in(player.zones, %{
            player.zones
            | library: library,
              hand: [object | player.zones.hand]
          })

        game
        |> put_in([Access.key!(:players), player_id], player)
        |> emit(:card_drawn, player_id, object.id, :hand, %{
          card_id: object.card_id,
          source: :effect
        })

      _player ->
        emit(game, :draw_effect_failed, player_id, nil, nil, %{reason: :empty_library})
    end
  end

  defp exile_target_player_graveyard(
         %__MODULE__{} = game,
         %StackItem{} = stack_item,
         target_player_id
       ) do
    case Map.get(game.players, target_player_id) do
      %Player{} = player ->
        {exiled_objects, exiled_card_ids} = exile_graveyard_objects(player.zones.graveyard)

        player =
          put_in(player.zones, %{
            player.zones
            | graveyard: [],
              exile: exiled_objects ++ player.zones.exile
          })

        game
        |> put_in([Access.key!(:players), target_player_id], player)
        |> emit(
          :capability_effect_applied,
          stack_item.controller_id,
          stack_item.source_object_id,
          nil,
          %{
            effect: :exile_graveyard,
            target_player_id: target_player_id,
            exiled_count: length(exiled_objects),
            exiled_card_ids: exiled_card_ids,
            stack_item_id: stack_item.id
          }
        )

      nil ->
        deferred_effect(game, stack_item, :exile_graveyard, :target_player_missing, %{})
    end
  end

  defp exile_graveyard_objects(graveyard) when is_list(graveyard) do
    objects = Enum.map(graveyard, &move_object_to_zone(&1, :exile))
    card_ids = Enum.map(objects, & &1.card_id)
    {objects, card_ids}
  end

  defp search_library_to_battlefield(
         %__MODULE__{} = game,
         %StackItem{} = stack_item,
         effect,
         object_id
       ) do
    player_id = stack_item.controller_id

    with %Player{} = player <- Map.get(game.players, player_id),
         {:ok, object, library} <- take_library_object(player, object_id),
         true <- search_selector_matches?(object, Map.get(effect, :selector)) do
      library =
        deterministic_shuffle(library, {game.seed, stack_item.id, :library_search}, player_id)

      object = object_for_search_battlefield(object, effect)

      player =
        player
        |> put_in([Access.key!(:zones), Access.key!(:library)], library)

      player = put_resolved_object_in_zone(game, player, object, :battlefield)

      game =
        game
        |> put_in([Access.key!(:players), player_id], player)
        |> maybe_untap_searched_object(player_id, object.id, effect)

      emit(game, :capability_effect_applied, player_id, stack_item.source_object_id, nil, %{
        effect: :search_library_to_battlefield,
        selected_object_id: object.id,
        selected_card_id: object.card_id,
        stack_item_id: stack_item.id,
        tapped?: searched_object_tapped?(game, player_id, object.id)
      })
    else
      nil ->
        deferred_effect(game, stack_item, :search_library_to_battlefield, :player_missing, %{})

      {:error, reason} ->
        deferred_effect(game, stack_item, :search_library_to_battlefield, reason, %{})

      false ->
        deferred_effect(
          game,
          stack_item,
          :search_library_to_battlefield,
          :invalid_library_card,
          %{}
        )
    end
  end

  defp take_library_object(%Player{} = player, object_id) do
    case take_object(player.zones.library, object_id) do
      {:ok, object, library} -> {:ok, object, library}
      {:error, _reason} -> {:error, :library_card_not_found}
    end
  end

  defp object_for_search_battlefield(%Object{} = object, effect) do
    object =
      case Map.get(effect, :enters) do
        :tapped -> %{object | tapped?: true}
        _enters -> %{object | tapped?: false}
      end

    object_for_zone(object, :battlefield, [])
  end

  defp maybe_untap_searched_object(%__MODULE__{} = game, player_id, object_id, %{
         untap_if: %{type: :controller_controls_lands, min_lands: min_lands}
       }) do
    case controller_controls_minimum_lands?(game, player_id, min_lands) do
      :ok -> update_battlefield_object(game, player_id, object_id, &%{&1 | tapped?: false})
      {:error, _reason} -> game
    end
  end

  defp maybe_untap_searched_object(%__MODULE__{} = game, _player_id, _object_id, _effect),
    do: game

  defp searched_object_tapped?(%__MODULE__{} = game, player_id, object_id) do
    game.players
    |> Map.fetch!(player_id)
    |> then(&Enum.find(&1.zones.battlefield, fn object -> object.id == object_id end))
    |> case do
      %Object{} = object -> object.tapped?
      nil -> nil
    end
  end

  defp update_battlefield_object(%__MODULE__{} = game, player_id, object_id, fun) do
    update_in(
      game.players[player_id].zones.battlefield,
      &Enum.map(&1, fn object -> if object.id == object_id, do: fun.(object), else: object end)
    )
  end

  defp stack_resolution_zone(%StackItem{
         object: %Object{} = object,
         payload: %{capability: %CardCapability{} = capability}
       }) do
    if permanent_object?(object) or permanent_capability?(capability),
      do: :battlefield,
      else: :graveyard
  end

  defp stack_resolution_zone(%StackItem{object: %Object{} = object}) do
    if permanent_object?(object), do: :battlefield, else: :graveyard
  end

  defp stack_resolution_zone(_stack_item), do: :graveyard

  defp stack_resolution_destination(%__MODULE__{} = game, %StackItem{} = stack_item, :battlefield) do
    if attachment_stack_item?(stack_item) do
      attachment_resolution_destination(game, stack_item)
    else
      {game, :battlefield, [], %{}}
    end
  end

  defp stack_resolution_destination(%__MODULE__{} = game, %StackItem{}, resolution_zone) do
    {game, resolution_zone, [], %{}}
  end

  defp attachment_resolution_destination(%__MODULE__{} = game, %StackItem{} = stack_item) do
    case selected_target(stack_item) do
      %{type: :object, id: object_id} ->
        attachment_resolution_destination(game, stack_item, object_id)

      _target ->
        missing_attachment_target_destination(game, stack_item)
    end
  end

  defp attachment_resolution_destination(
         %__MODULE__{} = game,
         %StackItem{} = stack_item,
         object_id
       ) do
    if live_attachment_target?(game, stack_item, object_id) do
      {game, :battlefield, [attached_to_id: object_id], %{attached_to_id: object_id}}
    else
      missing_attachment_target_destination(game, stack_item)
    end
  end

  defp missing_attachment_target_destination(%__MODULE__{} = game, %StackItem{} = stack_item) do
    {deferred_target_missing(game, stack_item, :attachment), :graveyard, [],
     %{resolution: :target_missing}}
  end

  defp attachment_stack_item?(%StackItem{payload: %{effects: effects}}) do
    Enum.any?(effects, &attachment_effect?/1)
  end

  defp attachment_stack_item?(_stack_item), do: false

  defp attachment_effect?(%{type: :attachment, target: :creature}), do: true
  defp attachment_effect?(_effect), do: false

  defp live_attachment_target?(%__MODULE__{} = game, %StackItem{} = stack_item, object_id) do
    case find_battlefield_object(game, object_id) do
      %Object{} = host ->
        ensure_attachment_host(stack_item.object, host) == :ok

      nil ->
        false
    end
  end

  defp maybe_emit_attachment_resolved(
         %__MODULE__{} = game,
         %StackItem{} = stack_item,
         %{attached_to_id: attached_to_id}
       ) do
    emit(
      game,
      :capability_effect_applied,
      stack_item.controller_id,
      stack_item.source_object_id,
      nil,
      %{
        effect: :attachment,
        target_id: attached_to_id,
        target_type: :object,
        stack_item_id: stack_item.id
      }
    )
  end

  defp maybe_emit_attachment_resolved(%__MODULE__{} = game, %StackItem{}, _metadata), do: game

  defp maybe_put_enters_battlefield_triggers_on_stack(
         %__MODULE__{} = game,
         :battlefield,
         %Object{} = object
       ) do
    object
    |> self_enters_battlefield_triggers()
    |> Enum.with_index()
    |> Enum.reverse()
    |> Enum.reduce(game, fn {ability, index}, game ->
      put_triggered_ability_on_stack(game, object, ability, index)
    end)
  end

  defp maybe_put_enters_battlefield_triggers_on_stack(%__MODULE__{} = game, _zone, _object),
    do: game

  defp self_enters_battlefield_triggers(%Object{metadata: metadata}) do
    metadata
    |> metadata_value(:abilities, [])
    |> List.wrap()
    |> Enum.filter(&self_enters_battlefield_trigger?/1)
  end

  defp self_enters_battlefield_trigger?(
         %{
           type: :triggered_ability,
           event: :enters_battlefield,
           source: :self,
           effect: %{type: :draw_cards} = effect
         } = ability
       ) do
    exact_keys?(ability, @triggered_ability_keys) and valid_trigger_draw_effect?(effect)
  end

  defp self_enters_battlefield_trigger?(
         %{
           type: :triggered_ability,
           event: :enters_battlefield,
           source: :self,
           effect: %{type: :scry} = effect
         } = ability
       ) do
    exact_keys?(ability, @triggered_ability_keys) and valid_trigger_scry_effect?(effect)
  end

  defp self_enters_battlefield_trigger?(
         %{
           type: :triggered_ability,
           event: :enters_battlefield,
           source: :self,
           effect: %{type: :exile_graveyard} = effect
         } = ability
       ) do
    exact_keys?(ability, @triggered_ability_keys) and
      valid_trigger_exile_graveyard_effect?(effect)
  end

  defp self_enters_battlefield_trigger?(_ability), do: false

  defp valid_trigger_draw_effect?(
         %{type: :draw_cards, amount: amount, recipient: :controller} = effect
       ) do
    exact_keys?(effect, @draw_cards_effect_keys) and is_integer(amount) and amount > 0
  end

  defp valid_trigger_draw_effect?(_effect), do: false

  defp valid_trigger_scry_effect?(%{type: :scry, amount: 1} = effect),
    do: exact_keys?(effect, @scry_effect_keys)

  defp valid_trigger_scry_effect?(_effect), do: false

  defp valid_trigger_exile_graveyard_effect?(%{type: :exile_graveyard, target: :player} = effect),
    do: exact_keys?(effect, @exile_graveyard_effect_keys)

  defp valid_trigger_exile_graveyard_effect?(_effect), do: false

  defp put_triggered_ability_on_stack(
         %__MODULE__{} = game,
         %Object{} = source_object,
         ability,
         ability_index
       ) do
    stack_item = %StackItem{
      id: "trigger:#{length(game.events)}:#{source_object.id}:#{ability_index}",
      type: :triggered_ability,
      controller_id: source_object.controller_id,
      owner_id: source_object.owner_id,
      object: source_object,
      source_object_id: source_object.id,
      payload: %{
        card_id: source_object.card_id,
        ability: ability,
        ability_index: ability_index,
        effects: [Map.fetch!(ability, :effect)],
        targets: [],
        trigger: %{
          event: :enters_battlefield,
          source: :self
        }
      }
    }

    game
    |> Map.update!(:stack, &[stack_item | &1])
    |> emit(
      :triggered_ability_put_on_stack,
      stack_item.controller_id,
      stack_item.source_object_id,
      nil,
      %{
        card_id: source_object.card_id,
        event: :enters_battlefield,
        stack_item_id: stack_item.id
      }
    )
  end

  defp permanent_capability?(%CardCapability{card_types: card_types}) when card_types != [] do
    not Enum.any?(card_types, &(&1 in ["Instant", "Sorcery", "Land"]))
  end

  defp permanent_capability?(%CardCapability{name: name, abilities: [_ | _], effects: []}) do
    name in ["Sol Ring", "Arcane Signet"]
  end

  defp permanent_capability?(%CardCapability{effects: effects}) do
    Enum.any?(effects, &(&1.type == :creature_characteristics))
  end

  defp put_object_in_zone(player, object, zone, opts \\ [])

  defp put_object_in_zone(%Player{} = player, object, :battlefield, opts) do
    put_resolved_object_in_zone(player, object_for_zone(object, :battlefield, opts), :battlefield)
  end

  defp put_object_in_zone(%Player{} = player, object, :graveyard, _opts) do
    put_resolved_object_in_zone(player, object_for_zone(object, :graveyard, []), :graveyard)
  end

  defp object_for_zone(%Object{} = object, :battlefield, opts) do
    object
    |> move_object_to_zone(:battlefield)
    |> maybe_restore_attached_to_id(opts)
  end

  defp object_for_zone(%Object{} = object, :graveyard, _opts) do
    move_object_to_zone(object, :graveyard)
  end

  defp put_resolved_object_in_zone(%Player{} = player, %Object{} = object, :battlefield) do
    object = enter_battlefield(object, player)

    put_in(player.zones.battlefield, [object | player.zones.battlefield])
  end

  defp put_resolved_object_in_zone(%Player{} = player, %Object{} = object, :graveyard) do
    put_in(player.zones.graveyard, [
      object | player.zones.graveyard
    ])
  end

  defp put_resolved_object_in_zone(
         %__MODULE__{} = game,
         %Player{} = player,
         %Object{} = object,
         :battlefield
       ) do
    object = enter_battlefield(object, game, player)

    put_in(player.zones.battlefield, [object | player.zones.battlefield])
  end

  defp put_resolved_object_in_zone(
         %__MODULE__{},
         %Player{} = player,
         %Object{} = object,
         zone
       ) do
    put_resolved_object_in_zone(player, object, zone)
  end

  defp maybe_restore_attached_to_id(%Object{} = object, opts) do
    case Keyword.get(opts, :attached_to_id) do
      attached_to_id when is_binary(attached_to_id) -> %{object | attached_to_id: attached_to_id}
      _value -> object
    end
  end

  defp move_object_to_zone(%Object{} = object, zone) do
    %{object | zone: zone, attached_to_id: nil}
  end

  defp enter_battlefield(%Object{} = object, %Player{} = controller) do
    enter_battlefield(object, nil, controller, [])
  end

  defp enter_battlefield(%Object{} = object, game, %Player{} = controller, opts \\ []) do
    object
    |> maybe_enter_tapped(game, controller, opts)
    |> maybe_enter_summoning_sick()
  end

  defp maybe_enter_tapped(
         %Object{metadata: metadata} = object,
         game,
         %Player{} = controller,
         opts
       ) do
    cond do
      metadata_truthy?(metadata, :enters_tapped?) ->
        %{object | tapped?: true}

      enters_tapped_unless_basic_lands?(metadata, controller) ->
        %{object | tapped?: true}

      enters_tapped_unless_other_lands?(metadata, controller) ->
        %{object | tapped?: true}

      enters_tapped_unless_opponents_lands?(metadata, game, controller) ->
        %{object | tapped?: true}

      enters_tapped_unless_paid_life?(metadata, opts) ->
        %{object | tapped?: true}

      enters_tapped_unless_land_subtype?(metadata, controller) ->
        %{object | tapped?: true}

      enters_tapped_unless_revealed_land_subtype?(metadata, opts) ->
        %{object | tapped?: true}

      true ->
        object
    end
  end

  defp enters_tapped_unless_land_subtype?(metadata, %Player{} = controller) do
    case metadata_value(metadata, :enters_tapped_unless_controller_controls_land_subtype, []) do
      [_subtype | _rest] = subtypes ->
        not controller_controls_land_subtype?(controller, subtypes)

      _value ->
        false
    end
  end

  defp enters_tapped_unless_revealed_land_subtype?(metadata, opts) do
    case metadata_value(metadata, :enters_tapped_unless_reveals_land_subtype, []) do
      [_subtype | _rest] when is_list(opts) ->
        not Keyword.get(opts, :entry_reveal_satisfied?, false)

      _value ->
        false
    end
  end

  defp enters_tapped_unless_paid_life?(metadata, opts) do
    case metadata_value(metadata, :enters_tapped_unless_pays_life, nil) do
      life when is_integer(life) and life > 0 and is_list(opts) ->
        not Keyword.get(opts, :entry_life_paid?, false)

      _value ->
        false
    end
  end

  defp enters_tapped_unless_basic_lands?(metadata, %Player{} = controller) do
    case metadata_value(metadata, :enters_tapped_unless_controller_controls_basic_lands, nil) do
      min_lands when is_integer(min_lands) and min_lands > 0 ->
        controller
        |> player_battlefield_objects()
        |> Enum.count(&basic_land_object?/1)
        |> Kernel.<(min_lands)

      _value ->
        false
    end
  end

  defp enters_tapped_unless_other_lands?(metadata, %Player{} = controller) do
    case metadata_value(metadata, :enters_tapped_unless_controller_controls_other_lands, nil) do
      min_lands when is_integer(min_lands) and min_lands > 0 ->
        controller
        |> player_battlefield_objects()
        |> Enum.count(&land_object?/1)
        |> Kernel.<(min_lands)

      _value ->
        false
    end
  end

  defp enters_tapped_unless_opponents_lands?(
         metadata,
         %__MODULE__{} = game,
         %Player{} = controller
       ) do
    case metadata_value(metadata, :enters_tapped_unless_opponents_control_lands, nil) do
      min_lands when is_integer(min_lands) and min_lands > 0 ->
        game
        |> opponent_battlefield_objects(controller.id)
        |> Enum.count(&land_object?/1)
        |> Kernel.<(min_lands)

      _value ->
        false
    end
  end

  defp enters_tapped_unless_opponents_lands?(metadata, _game, %Player{}) do
    case metadata_value(metadata, :enters_tapped_unless_opponents_control_lands, nil) do
      min_lands when is_integer(min_lands) and min_lands > 0 -> true
      _value -> false
    end
  end

  defp controller_controls_land_subtype?(%Player{} = controller, subtypes) do
    controller
    |> player_battlefield_objects()
    |> Enum.any?(fn object ->
      "Land" in card_types(object.metadata) and
        Enum.any?(card_subtypes(object.metadata), &(&1 in subtypes))
    end)
  end

  defp basic_land_object?(%Object{} = object) do
    "Land" in card_types(object.metadata) and metadata_truthy?(object.metadata, :basic_land?)
  end

  defp land_object?(%Object{} = object), do: land?(object)

  defp maybe_enter_summoning_sick(%Object{metadata: metadata} = object) do
    if creature?(metadata), do: %{object | summoning_sick?: true}, else: object
  end

  defp move_battlefield_object_to_graveyard(%__MODULE__{} = game, object_id) do
    case find_battlefield_object(game, object_id) do
      nil ->
        {:error, :target_missing}

      %Object{commander_designation_id: commander_designation_id}
      when not is_nil(commander_designation_id) ->
        {:error, {:commander_replacement_required, commander_designation_id}}

      %Object{} = object ->
        player = Map.fetch!(game.players, object.owner_id)
        {moved, battlefield} = Enum.split_with(player.zones.battlefield, &(&1.id == object_id))
        moved = Enum.map(moved, &move_object_to_zone(&1, :graveyard))

        player =
          put_in(player.zones, %{
            player.zones
            | battlefield: battlefield,
              graveyard: moved ++ player.zones.graveyard
          })

        {:ok, put_in(game.players[object.owner_id], player)}
    end
  end

  defp move_battlefield_object_to_exile(%__MODULE__{} = game, object_id) do
    case find_battlefield_object(game, object_id) do
      nil ->
        {:error, :target_missing}

      %Object{commander_designation_id: commander_designation_id}
      when not is_nil(commander_designation_id) ->
        {:error, {:commander_replacement_required, commander_designation_id}}

      %Object{} = object ->
        player = Map.fetch!(game.players, object.owner_id)
        {moved, battlefield} = Enum.split_with(player.zones.battlefield, &(&1.id == object_id))
        moved = Enum.map(moved, &move_object_to_zone(&1, :exile))

        player =
          put_in(player.zones, %{
            player.zones
            | battlefield: battlefield,
              exile: moved ++ player.zones.exile
          })

        {:ok, put_in(game.players[object.owner_id], player)}
    end
  end

  defp put_countered_stack_item_in_graveyard(%__MODULE__{} = game, %StackItem{} = stack_item) do
    case stack_item.object do
      %Object{commander_designation_id: commander_designation_id}
      when not is_nil(commander_designation_id) ->
        {:error, {:commander_replacement_required, commander_designation_id}}

      %Object{} = object ->
        object = move_object_to_zone(object, :graveyard)

        case Map.fetch(game.players, stack_item.owner_id) do
          {:ok, %Player{} = owner} ->
            owner = put_object_in_zone(owner, object, :graveyard)
            {:ok, put_in(game.players[owner.id], owner)}

          :error ->
            {:ok, game}
        end
    end
  end

  defp next_player_id(%__MODULE__{} = game, player_id) do
    player_ids = living_player_ids(game)
    index = Enum.find_index(player_ids, &(&1 == player_id)) || 0
    Enum.at(player_ids, rem(index + 1, length(player_ids)))
  end

  defp mark_draw_step_drawn(%__MODULE__{} = game) do
    put_in(game.turn[:draw_step_drawn?], true)
  end

  defp advance_empty_stack_turn_step(%__MODULE__{} = game) do
    from_turn = game.turn

    game = next_empty_stack_turn_step(game)

    if game.turn == from_turn do
      game
    else
      emit(game, :turn_step_advanced, game.active_player_id, nil, nil, %{
        from: from_turn,
        to: game.turn,
        active_player_id: game.active_player_id
      })
    end
  end

  defp next_empty_stack_turn_step(%__MODULE__{} = game) do
    case {game.turn[:phase], game.turn[:step]} do
      {:beginning, :upkeep} -> put_turn_step(game, :beginning, :draw)
      {:beginning, :draw} -> advance_draw_step_after_draw(game)
      {:main, :precombat_main} -> put_turn_step(game, :combat, :beginning_of_combat)
      {:combat, :beginning_of_combat} -> advance_beginning_of_combat(game)
      {:main, :postcombat_main} -> put_turn_step(game, :ending, :end_step)
      {:ending, :end_step} -> begin_next_turn(game)
      _other -> put_turn_step(game, :main, :precombat_main)
    end
  end

  defp advance_draw_step_after_draw(%__MODULE__{} = game) do
    if Map.get(game.turn, :draw_step_drawn?, false) do
      put_turn_step(game, :main, :precombat_main)
    else
      game
    end
  end

  defp advance_beginning_of_combat(%__MODULE__{} = game) do
    if game.combat[:phase] == :none do
      start_combat_declarations(game)
    else
      put_turn_step(game, :main, :postcombat_main)
    end
  end

  defp start_combat_declarations(%__MODULE__{} = game) do
    game
    |> Map.put(:combat, %{
      phase: :declare_attackers,
      attackers: %{},
      attack_order: [],
      blockers: %{},
      required_blocker_player_ids: [],
      declared_blocker_player_ids: []
    })
    |> emit(:combat_begun, game.active_player_id, nil, nil, %{})
  end

  defp begin_next_turn(%__MODULE__{} = game) do
    active_player_id = next_player_id(game, game.active_player_id)

    game
    |> clear_marked_damage()
    |> Map.put(:active_player_id, active_player_id)
    |> Map.put(:combat, %{phase: :none, attackers: %{}, blockers: %{}})
    |> Map.put(:land_plays, %{})
    |> untap_player_permanents(active_player_id)
    |> untap_artifacts_for_other_player_static_effects(active_player_id)
    |> put_turn_step(:beginning, :upkeep, (game.turn[:number] || 0) + 1)
  end

  defp clear_marked_damage(%__MODULE__{} = game) do
    update_in(game.players, fn players ->
      Map.new(players, fn {player_id, %Player{} = player} ->
        battlefield = Enum.map(player.zones.battlefield, &%{&1 | damage: 0})
        {player_id, put_in(player.zones.battlefield, battlefield)}
      end)
    end)
  end

  defp untap_player_permanents(%__MODULE__{} = game, player_id) do
    case Map.fetch(game.players, player_id) do
      {:ok, %Player{} = player} ->
        {battlefield, untapped_count} =
          Enum.map_reduce(player.zones.battlefield, 0, &untap_object/2)

        player = put_in(player.zones.battlefield, battlefield)

        game
        |> put_in([Access.key!(:players), player_id], player)
        |> emit_untap(player_id, untapped_count)

      :error ->
        game
    end
  end

  defp untap_artifacts_for_other_player_static_effects(%__MODULE__{} = game, active_player_id) do
    game.turn_order
    |> Enum.reject(&(&1 == active_player_id))
    |> Enum.reduce(game, fn player_id, game ->
      if controls_other_player_artifact_untap?(game, player_id) do
        untap_player_artifacts_for_static_effect(game, player_id)
      else
        game
      end
    end)
  end

  defp controls_other_player_artifact_untap?(%__MODULE__{} = game, player_id) do
    game.players
    |> Map.get(player_id)
    |> player_battlefield_objects()
    |> Enum.any?(&other_player_artifact_untap_source?/1)
  end

  defp other_player_artifact_untap_source?(%Object{} = object) do
    object.metadata
    |> metadata_value(:effects, [])
    |> List.wrap()
    |> Enum.any?(&other_player_artifact_untap_effect?/1)
  end

  defp other_player_artifact_untap_effect?(%{type: :static_untap} = effect) do
    exact_keys?(effect, @static_untap_keys) and
      Map.get(effect, :scope) == :controller_artifacts and
      Map.get(effect, :timing) == :each_other_player_untap_step
  end

  defp other_player_artifact_untap_effect?(_effect), do: false

  defp untap_player_artifacts_for_static_effect(%__MODULE__{} = game, player_id) do
    case Map.fetch(game.players, player_id) do
      {:ok, %Player{} = player} ->
        {battlefield, untapped_count} =
          Enum.map_reduce(player.zones.battlefield, 0, &untap_artifact_for_static_effect/2)

        player = put_in(player.zones.battlefield, battlefield)

        game
        |> put_in([Access.key!(:players), player_id], player)
        |> emit_static_artifact_untap(player_id, untapped_count)

      :error ->
        game
    end
  end

  defp untap_artifact_for_static_effect(%Object{tapped?: true} = object, count) do
    if artifact_object?(object) do
      {%{object | tapped?: false}, count + 1}
    else
      {object, count}
    end
  end

  defp untap_artifact_for_static_effect(%Object{} = object, count), do: {object, count}

  defp untap_object(%Object{tapped?: true} = object, count),
    do: {%{object | tapped?: false, summoning_sick?: false}, count + 1}

  defp untap_object(%Object{} = object, count), do: {%{object | summoning_sick?: false}, count}

  defp emit_untap(%__MODULE__{} = game, _player_id, 0), do: game

  defp emit_untap(%__MODULE__{} = game, player_id, untapped_count) do
    emit(game, :permanents_untapped, player_id, nil, :battlefield, %{count: untapped_count})
  end

  defp emit_static_artifact_untap(%__MODULE__{} = game, _player_id, 0), do: game

  defp emit_static_artifact_untap(%__MODULE__{} = game, player_id, untapped_count) do
    emit(game, :permanents_untapped, player_id, nil, :battlefield, %{
      count: untapped_count,
      reason: :static_untap,
      scope: :controller_artifacts
    })
  end

  defp put_turn_step(%__MODULE__{} = game, phase, step, number \\ nil) do
    turn = %{
      number: number || game.turn[:number] || 1,
      phase: phase,
      step: step
    }

    turn =
      if phase == :beginning and step == :draw do
        Map.put(turn, :draw_step_drawn?, false)
      else
        turn
      end

    game
    |> Map.put(:turn, turn)
    |> clear_mana_pools()
  end

  defp take_object(objects, object_id) do
    case Enum.split_with(objects, &(&1.id != object_id)) do
      {_before, []} ->
        {:error, :object_not_in_hand}

      {before, [object | after_objects]} ->
        {:ok, object, before ++ after_objects}
    end
  end

  defp normalize_cast_source_zone(:hand), do: {:ok, :hand}
  defp normalize_cast_source_zone("hand"), do: {:ok, :hand}
  defp normalize_cast_source_zone(:command), do: {:ok, :command}
  defp normalize_cast_source_zone("command"), do: {:ok, :command}
  defp normalize_cast_source_zone(_source_zone), do: {:error, :unsupported_cast_source_zone}

  defp take_cast_source_object(%Player{} = player, :hand, object_id) do
    take_object(player.zones.hand, object_id)
  end

  defp take_cast_source_object(%Player{} = player, :command, object_id) do
    take_object(player.zones.command, object_id)
  end

  defp put_cast_source_objects(%Player{} = player, :hand, objects) do
    put_in(player.zones.hand, objects)
  end

  defp put_cast_source_objects(%Player{} = player, :command, objects) do
    put_in(player.zones.command, objects)
  end

  defp take_many_objects(objects, object_ids) do
    object_id_set = MapSet.new(object_ids)
    {bottomed, hand} = Enum.split_with(objects, &MapSet.member?(object_id_set, &1.id))

    if length(bottomed) == MapSet.size(object_id_set) do
      {:ok, bottomed, hand}
    else
      {:error, :object_not_in_hand}
    end
  end

  defp validate_declaring_blockers(%__MODULE__{} = game, player_id) do
    cond do
      game.combat[:phase] != :declare_blockers ->
        {:error, :not_declaring_blockers}

      player_id not in (game.combat[:required_blocker_player_ids] || []) ->
        {:error, :not_defending_player}

      player_id in (game.combat[:declared_blocker_player_ids] || []) ->
        {:error, :blockers_already_declared}

      true ->
        :ok
    end
  end

  defp block_map(blockers) do
    Map.new(blockers, fn %{blocker_id: blocker_id, attacker_id: attacker_id} ->
      {blocker_id, attacker_id}
    end)
  end

  defp validate_attackers(%__MODULE__{} = game, attacking_player_id, attackers) do
    Enum.reduce_while(attackers, {:ok, %{}}, fn attacker, {:ok, acc} ->
      case validate_attacker_row(game, attacking_player_id, attacker, acc) do
        {:ok, attacker_id, defending_player_id} ->
          {:cont, {:ok, Map.put(acc, attacker_id, defending_player_id)}}

        {:error, reason} ->
          {:halt, {:error, reason}}
      end
    end)
  end

  defp validate_attacker_row(%__MODULE__{} = game, attacking_player_id, attacker, attack_map) do
    attacker_id = Map.get(attacker, :attacker_id) || Map.get(attacker, "attacker_id")

    defending_player_id =
      Map.get(attacker, :defending_player_id) || Map.get(attacker, "defending_player_id")

    with :ok <- validate_defending_player(game, attacking_player_id, defending_player_id),
         :ok <- validate_unique_attacker(attack_map, attacker_id),
         {:ok, object} <- battlefield_object(game, attacking_player_id, attacker_id),
         :ok <- ensure_can_attack(game, object) do
      {:ok, attacker_id, defending_player_id}
    end
  end

  defp validate_defending_player(%__MODULE__{} = game, attacking_player_id, defending_player_id) do
    cond do
      not Map.has_key?(game.players, defending_player_id) -> {:error, :unknown_defending_player}
      defending_player_id == attacking_player_id -> {:error, :self_attack}
      lost_player?(game, defending_player_id) -> {:error, :defending_player_lost}
      true -> :ok
    end
  end

  defp validate_unique_attacker(attack_map, attacker_id) do
    if Map.has_key?(attack_map, attacker_id) do
      {:error, :duplicate_attacker}
    else
      :ok
    end
  end

  defp ensure_can_attack(%__MODULE__{}, %Object{tapped?: true}), do: {:error, :attacker_tapped}

  defp ensure_can_attack(%__MODULE__{}, %Object{summoning_sick?: true}),
    do: {:error, :summoning_sick}

  defp ensure_can_attack(%__MODULE__{} = game, %Object{} = object) do
    cond do
      keyword?(game, object, :defender) -> {:error, :defender_cannot_attack}
      creature?(object.metadata) -> :ok
      true -> {:error, :attacker_not_creature}
    end
  end

  defp tap_attackers(%__MODULE__{} = game, player_id, attacker_ids) do
    update_in(game.players[player_id].zones.battlefield, fn battlefield ->
      Enum.map(battlefield, &tap_attacker(game, &1, attacker_ids))
    end)
  end

  defp tap_attacker(%__MODULE__{} = game, %Object{} = object, attacker_ids) do
    if object.id in attacker_ids and not keyword?(game, object, :vigilance) do
      %{object | tapped?: true}
    else
      object
    end
  end

  defp validate_blockers(%__MODULE__{} = game, blocking_player_id, blockers) do
    blocker_ids = Enum.map(blockers, &(Map.get(&1, :blocker_id) || Map.get(&1, "blocker_id")))
    attacker_ids = Enum.map(blockers, &(Map.get(&1, :attacker_id) || Map.get(&1, "attacker_id")))

    cond do
      Enum.uniq(blocker_ids) != blocker_ids ->
        {:error, :duplicate_blocker}

      Enum.uniq(attacker_ids) != attacker_ids ->
        {:error, :multiple_blockers_unsupported}

      true ->
        validate_blocker_rows(game, blocking_player_id, blockers)
    end
  end

  defp validate_blocker_rows(%__MODULE__{} = game, blocking_player_id, blockers) do
    Enum.reduce_while(blockers, :ok, fn blocker, :ok ->
      case validate_blocker_row(game, blocking_player_id, blocker) do
        :ok -> {:cont, :ok}
        {:error, reason} -> {:halt, {:error, reason}}
      end
    end)
  end

  defp validate_blocker_row(%__MODULE__{} = game, blocking_player_id, blocker) do
    blocker_id = Map.get(blocker, :blocker_id) || Map.get(blocker, "blocker_id")
    attacker_id = Map.get(blocker, :attacker_id) || Map.get(blocker, "attacker_id")

    with :ok <- validate_blocked_attacker(game, blocking_player_id, attacker_id),
         {:ok, blocker} <- battlefield_object(game, blocking_player_id, blocker_id),
         %Object{} = attacker <- find_battlefield_object(game, attacker_id),
         :ok <- ensure_can_block(blocker) do
      ensure_can_block_attacker(game, blocker, attacker)
    else
      nil -> {:error, :unknown_attacker}
      {:error, reason} -> {:error, reason}
    end
  end

  defp validate_blocked_attacker(%__MODULE__{} = game, blocking_player_id, attacker_id) do
    attackers = game.combat[:attackers] || %{}

    cond do
      not Map.has_key?(attackers, attacker_id) -> {:error, :unknown_attacker}
      attackers[attacker_id] != blocking_player_id -> {:error, :not_defending_player}
      true -> :ok
    end
  end

  defp ensure_can_block(%Object{tapped?: true}), do: {:error, :blocker_tapped}

  defp ensure_can_block(%Object{metadata: metadata}) do
    if creature?(metadata), do: :ok, else: {:error, :blocker_not_creature}
  end

  defp ensure_can_block_attacker(%__MODULE__{} = game, %Object{} = blocker, %Object{} = attacker) do
    if keyword?(game, attacker, :flying) and
         not (keyword?(game, blocker, :flying) or keyword?(game, blocker, :reach)) do
      {:error, :blocker_lacks_flying_or_reach}
    else
      :ok
    end
  end

  defp defending_player_ids(%__MODULE__{} = game, attack_order, attack_map) do
    game.turn_order
    |> Enum.filter(fn player_id ->
      player_id in Enum.map(attack_order, &Map.fetch!(attack_map, &1))
    end)
  end

  defp all_defenders_declared?(%__MODULE__{} = game) do
    required = MapSet.new(game.combat[:required_blocker_player_ids] || [])
    declared = MapSet.new(game.combat[:declared_blocker_player_ids] || [])
    MapSet.subset?(required, declared)
  end

  defp apply_combat_damage_to_attackers(%__MODULE__{} = game) do
    game.combat[:attack_order]
    |> Enum.reduce_while({:ok, game}, fn attacker_id, {:ok, game} ->
      defending_player_id = game.combat[:attackers][attacker_id]

      case apply_attacker_damage(game, attacker_id, defending_player_id) do
        {:ok, game} -> {:cont, {:ok, game}}
        {:error, reason} -> {:halt, {:error, reason}}
      end
    end)
  end

  defp apply_attacker_damage(%__MODULE__{} = game, attacker_id, defending_player_id) do
    attacker = find_battlefield_object!(game, attacker_id)

    case blocker_ids_for_attacker(game, attacker_id) do
      [] ->
        damage = power(game, attacker)

        game =
          game
          |> update_in(
            [Access.key!(:players), defending_player_id, Access.key!(:life)],
            &(&1 - damage)
          )
          |> apply_commander_damage(defending_player_id, attacker, damage)
          |> emit(:combat_damage_dealt, attacker.controller_id, attacker.id, nil, %{
            defending_player_id: defending_player_id,
            damage: damage
          })

        {:ok, game}

      [blocker_id | _extra_blockers] ->
        blocker = find_battlefield_object!(game, blocker_id)
        attacker_damage = power(game, attacker)
        blocker_damage = power(game, blocker)

        game =
          game
          |> damage_battlefield_object(attacker.id, blocker_damage)
          |> damage_battlefield_object(blocker.id, attacker_damage)
          |> emit(:combat_damage_dealt, attacker.controller_id, attacker.id, nil, %{
            blocker_id: blocker.id,
            attacker_damage: attacker_damage,
            blocker_damage: blocker_damage
          })

        with {:ok, game, _actions} <- destroy_lethally_damaged_creatures(game) do
          {:ok, game}
        end
    end
  end

  defp apply_commander_damage(
         %__MODULE__{} = game,
         defending_player_id,
         %Object{} = attacker,
         damage
       ) do
    case attacker.commander_designation_id do
      nil ->
        game

      commander_designation_id ->
        update_in(
          game.commander_damage[defending_player_id][commander_designation_id],
          &((&1 || 0) + damage)
        )
    end
  end

  defp apply_commander_damage_losses(%__MODULE__{} = game) do
    Enum.reduce(game.commander_damage, game, fn {player_id, damage_by_commander}, game ->
      Enum.reduce(damage_by_commander, game, fn {commander_designation_id, damage}, game ->
        apply_commander_damage_loss(game, player_id, commander_designation_id, damage)
      end)
    end)
  end

  defp apply_commander_damage_loss(
         %__MODULE__{} = game,
         player_id,
         commander_designation_id,
         damage
       ) do
    if damage >= 21 and not lost_player?(game, player_id) do
      game
      |> lose_player(player_id, :commander_damage_loss, %{
        commander_designation_id: commander_designation_id
      })
      |> maybe_finish_game()
      |> normalize_priority_after_sba()
    else
      game
    end
  end

  defp destroy_lethally_damaged_creatures(%__MODULE__{} = game) do
    with :ok <- ensure_no_lethal_commanders(game) do
      {game, actions} =
        Enum.reduce(game.turn_order, {game, []}, fn player_id, {game, actions} ->
          player = Map.fetch!(game.players, player_id)

          {lethal, battlefield} =
            Enum.split_with(player.zones.battlefield, &lethal_damage?(game, &1))

          new_actions = Enum.map(lethal, &creature_sba_action(game, &1))
          lethal = Enum.map(lethal, &move_object_to_zone(&1, :graveyard))

          player =
            put_in(player.zones, %{
              player.zones
              | battlefield: battlefield,
                graveyard: lethal ++ player.zones.graveyard
            })

          {put_in(game.players[player_id], player), actions ++ new_actions}
        end)

      game =
        Enum.reduce(actions, game, fn action, game ->
          game
          |> update_in([Access.key!(:state_based_actions)], &(&1 ++ [action]))
          |> emit(:state_based_action_applied, action.player_id, action.object_id, :graveyard, %{
            action: action.type,
            card_id: action.card_id
          })
        end)

      {:ok, game, actions}
    end
  end

  defp detach_invalid_attachments(%__MODULE__{} = game) do
    hosts_by_id = battlefield_objects_by_id(game)

    {players, actions} =
      game.players
      |> Enum.map(&detach_invalid_attachments_for_player(&1, hosts_by_id))
      |> Enum.reduce({%{}, []}, fn {player_id, player, player_actions}, {players, actions} ->
        {Map.put(players, player_id, player), actions ++ player_actions}
      end)

    game = %{game | players: players}

    {emit_attachment_sba_actions(game, actions), actions}
  end

  defp detach_invalid_attachments_for_player(
         {player_id, %Player{} = player},
         hosts_by_id
       ) do
    {battlefield, graveyard, actions} =
      Enum.reduce(player.zones.battlefield, {[], [], []}, fn object,
                                                             {battlefield, graveyard, actions} ->
        {object, destination, new_actions} = maybe_cleanup_invalid_attachment(object, hosts_by_id)

        case destination do
          :battlefield ->
            {[object | battlefield], graveyard, actions ++ new_actions}

          :graveyard ->
            {battlefield, [move_object_to_zone(object, :graveyard) | graveyard],
             actions ++ new_actions}
        end
      end)

    player =
      put_in(player.zones, %{
        player.zones
        | battlefield: Enum.reverse(battlefield),
          graveyard: Enum.reverse(graveyard) ++ player.zones.graveyard
      })

    {player_id, player, actions}
  end

  defp maybe_cleanup_invalid_attachment(%Object{} = object, hosts_by_id) do
    case invalid_attachment_reason(object, hosts_by_id) do
      nil ->
        {object, :battlefield, []}

      reason ->
        destination = attachment_cleanup_destination(object)
        action = attachment_sba_action(object, reason, destination)

        object =
          if destination == :battlefield do
            %{object | attached_to_id: nil}
          else
            object
          end

        {object, destination, [action]}
    end
  end

  defp emit_attachment_sba_actions(%__MODULE__{} = game, actions) do
    Enum.reduce(actions, game, fn action, game ->
      game
      |> update_in([Access.key!(:state_based_actions)], &(&1 ++ [action]))
      |> emit(
        :state_based_action_applied,
        action.player_id,
        action.object_id,
        action.destination,
        %{
          action: action.type,
          card_id: action.card_id,
          attached_to_id: action.attached_to_id,
          reason: action.reason
        }
      )
    end)
  end

  defp battlefield_objects_by_id(%__MODULE__{} = game) do
    game.players
    |> Map.values()
    |> Enum.flat_map(& &1.zones.battlefield)
    |> Map.new(&{&1.id, &1})
  end

  defp invalid_attachment_reason(%Object{attached_to_id: nil} = object, _hosts_by_id) do
    if attachment_cleanup_destination(object) == :graveyard do
      :unattached_aura
    end
  end

  defp invalid_attachment_reason(%Object{} = object, hosts_by_id) do
    cond do
      not modeled_attachment?(object) ->
        :unmodeled_attachment_state

      object.attached_to_id == object.id ->
        :attachment_self_reference

      true ->
        attachment_host_reason(object, hosts_by_id)
    end
  end

  defp attachment_host_reason(%Object{} = object, hosts_by_id) do
    case Map.get(hosts_by_id, object.attached_to_id) do
      nil -> :missing_attachment_host
      %Object{} = host -> attachment_host_legal_reason(object, host)
    end
  end

  defp attachment_host_legal_reason(%Object{} = object, %Object{} = host) do
    case ensure_attachment_host(object, host) do
      :ok -> nil
      {:error, reason} -> reason
    end
  end

  defp attachment_sba_action(%Object{} = object, reason, destination) do
    %{
      type: attachment_sba_action_type(destination),
      player_id: object.controller_id,
      object_id: object.id,
      card_id: object.card_id,
      attached_to_id: object.attached_to_id,
      destination: destination,
      reason: reason
    }
  end

  defp attachment_sba_action_type(:graveyard), do: :attachment_put_into_graveyard
  defp attachment_sba_action_type(_destination), do: :attachment_detached

  defp creature_sba_action(%__MODULE__{} = game, %Object{} = object) do
    %{
      type: creature_sba_type(game, object),
      player_id: object.owner_id,
      object_id: object.id,
      card_id: object.card_id
    }
  end

  defp creature_sba_type(%__MODULE__{} = game, %Object{} = object) do
    if toughness(game, object) <= 0 do
      :creature_zero_toughness
    else
      :creature_lethal_damage
    end
  end

  defp ensure_no_lethal_commanders(%__MODULE__{} = game) do
    game.players
    |> Map.values()
    |> Enum.flat_map(& &1.zones.battlefield)
    |> Enum.find(&(lethal_damage?(game, &1) and not is_nil(&1.commander_designation_id)))
    |> case do
      nil -> :ok
      object -> {:error, {:commander_replacement_required, object.commander_designation_id}}
    end
  end

  defp damage_battlefield_object(%__MODULE__{} = game, object_id, damage) do
    update_players_battlefield(game, object_id, &%{&1 | damage: &1.damage + damage})
  end

  defp lose_player(%__MODULE__{} = game, player_id, loss_type, metadata) do
    if lost_player?(game, player_id) do
      game
    else
      game
      |> put_in([Access.key!(:players), player_id, Access.key!(:lost?)], true)
      |> remove_lost_player_objects(player_id)
      |> remove_lost_player_stack_items(player_id)
      |> remove_lost_player_combat_assignments(player_id)
      |> update_in(
        [Access.key!(:state_based_actions)],
        &(&1 ++ [Map.merge(%{type: loss_type, player_id: player_id}, metadata)])
      )
      |> emit(
        :state_based_action_applied,
        player_id,
        nil,
        nil,
        Map.put(metadata, :action, loss_type)
      )
    end
  end

  defp remove_lost_player_objects(%__MODULE__{} = game, player_id) do
    update_in(game.players, fn players ->
      Map.new(players, fn
        {^player_id, player} ->
          {player_id, clear_player_zones(player)}

        {other_player_id, player} ->
          {other_player_id, remove_player_objects(player, player_id)}
      end)
    end)
  end

  defp clear_player_zones(%Player{} = player) do
    put_in(player.zones, %{
      library: [],
      hand: [],
      battlefield: [],
      graveyard: [],
      exile: [],
      command: []
    })
  end

  defp remove_player_objects(%Player{} = player, player_id) do
    zones =
      Map.new(player.zones, fn {zone, objects} ->
        {zone, Enum.reject(objects, &owned_or_controlled_by?(&1, player_id))}
      end)

    put_in(player.zones, zones)
  end

  defp owned_or_controlled_by?(object, player_id) do
    object.owner_id == player_id or object.controller_id == player_id
  end

  defp remove_lost_player_stack_items(%__MODULE__{} = game, player_id) do
    update_in(game.stack, fn stack ->
      Enum.reject(stack, &(&1.controller_id == player_id or &1.owner_id == player_id))
    end)
  end

  defp remove_lost_player_combat_assignments(%__MODULE__{} = game, player_id) do
    attackers =
      game.combat[:attackers]
      |> Enum.reject(fn {attacker_id, defending_player_id} ->
        defending_player_id == player_id or is_nil(find_battlefield_object(game, attacker_id))
      end)
      |> Map.new()

    attack_order = Enum.filter(game.combat[:attack_order] || [], &Map.has_key?(attackers, &1))

    blockers =
      game.combat[:blockers]
      |> Enum.reject(fn {blocker_id, attacker_id} ->
        not Map.has_key?(attackers, attacker_id) or
          is_nil(find_battlefield_object(game, blocker_id))
      end)
      |> Map.new()

    combat =
      game.combat
      |> Map.put(:attackers, attackers)
      |> Map.put(:attack_order, attack_order)
      |> Map.put(:blockers, blockers)
      |> Map.update(:required_blocker_player_ids, [], &List.delete(&1, player_id))
      |> Map.update(:declared_blocker_player_ids, [], &List.delete(&1, player_id))

    %{game | combat: combat}
  end

  defp maybe_finish_game(%__MODULE__{} = game) do
    if Enum.count(game.players, fn {_id, player} -> not player.lost? end) <= 1 do
      %{game | status: :finished}
    else
      game
    end
  end

  defp update_players_battlefield(%__MODULE__{} = game, object_id, fun) do
    update_in(game.players, fn players ->
      Map.new(players, &update_player_battlefield(&1, object_id, fun))
    end)
  end

  defp update_player_battlefield({player_id, %Player{} = player}, object_id, fun) do
    battlefield = Enum.map(player.zones.battlefield, &update_matching_object(&1, object_id, fun))
    {player_id, put_in(player.zones.battlefield, battlefield)}
  end

  defp update_matching_object(%Object{} = object, object_id, fun) do
    if object.id == object_id, do: fun.(object), else: object
  end

  defp battlefield_host(%__MODULE__{} = game, object_id) do
    case find_battlefield_object(game, object_id) do
      nil -> {:error, :attachment_host_not_found}
      %Object{} = object -> {:ok, object}
    end
  end

  defp battlefield_object(%__MODULE__{} = game, player_id, object_id) do
    case Enum.find(game.players[player_id].zones.battlefield, &(&1.id == object_id)) do
      nil -> {:error, :object_not_on_battlefield}
      object -> {:ok, object}
    end
  end

  defp ensure_modeled_attachment(%Object{} = object) do
    if modeled_attachment?(object) do
      :ok
    else
      {:error, :object_not_attachment}
    end
  end

  defp current_attachment_host_id(%Object{attached_to_id: attached_to_id})
       when is_binary(attached_to_id) and attached_to_id != "" do
    {:ok, attached_to_id}
  end

  defp current_attachment_host_id(%Object{}), do: {:error, :attachment_not_attached}

  defp modeled_attachment?(%Object{metadata: metadata}),
    do: metadata_truthy?(metadata, :attachment?)

  defp attachment_cleanup_destination(%Object{metadata: metadata}) do
    metadata
    |> metadata_value(:attachment_cleanup)
    |> normalize_attachment_cleanup_destination()
  end

  defp normalize_attachment_cleanup_destination(:graveyard), do: :graveyard
  defp normalize_attachment_cleanup_destination("graveyard"), do: :graveyard
  defp normalize_attachment_cleanup_destination(_cleanup), do: :battlefield

  defp ensure_attachment_host(%Object{} = attachment, %Object{} = host) do
    case attachment_host_kind(attachment) do
      :creature ->
        if creature?(host.metadata), do: :ok, else: {:error, :illegal_attachment_host}

      :permanent ->
        if battlefield_permanent_object?(host), do: :ok, else: {:error, :illegal_attachment_host}

      nil ->
        {:error, :unsupported_attachment_host}
    end
  end

  defp attachment_host_kind(%Object{metadata: metadata}) do
    metadata
    |> metadata_value(:attachment_host, metadata_value(metadata, :attachment_host_type))
    |> normalize_attachment_host_kind()
  end

  defp normalize_attachment_host_kind(kind) when kind in [:creature, :permanent], do: kind

  defp normalize_attachment_host_kind(kind) when is_binary(kind) do
    case String.downcase(kind) do
      "creature" -> :creature
      "permanent" -> :permanent
      _unknown -> nil
    end
  end

  defp normalize_attachment_host_kind(_kind), do: nil

  defp battlefield_permanent_object?(%Object{metadata: metadata}) do
    card_types = card_types(metadata)

    (card_types != [] and not Enum.any?(card_types, &(&1 in ["Instant", "Sorcery"]))) or
      creature?(metadata) or metadata_truthy?(metadata, :land?)
  end

  defp find_battlefield_object!(%__MODULE__{} = game, object_id) do
    find_battlefield_object(game, object_id)
  end

  defp find_battlefield_object(%__MODULE__{} = game, object_id) do
    game.players
    |> Map.values()
    |> Enum.flat_map(& &1.zones.battlefield)
    |> Enum.find(&(&1.id == object_id))
  end

  defp blocker_ids_for_attacker(%__MODULE__{} = game, attacker_id) do
    game.combat[:blockers]
    |> Enum.filter(fn {_blocker_id, blocked_attacker_id} ->
      blocked_attacker_id == attacker_id
    end)
    |> Enum.map(fn {blocker_id, _attacker_id} -> blocker_id end)
  end

  defp lethal_damage?(%__MODULE__{} = game, %Object{} = object),
    do:
      creature?(object.metadata) and
        (toughness(game, object) <= 0 or
           (object.damage >= toughness(game, object) and not indestructible?(object)))

  defp creature?(metadata),
    do: Map.get(metadata, :creature?) || Map.get(metadata, "creature?") || false

  defp indestructible?(%Object{metadata: metadata}) do
    metadata_truthy?(metadata, :indestructible?) or
      metadata_has_effect?(metadata, :indestructible)
  end

  defp metadata_has_effect?(metadata, type) do
    metadata
    |> metadata_value(:effects, [])
    |> List.wrap()
    |> Enum.any?(&(effect_type(&1) == type))
  end

  defp summoning_sick_creature?(%Object{} = object),
    do: object.summoning_sick? and creature?(object.metadata)

  defp power(%__MODULE__{} = game, %Object{metadata: metadata} = object) do
    numeric_metadata(metadata, :power, 0) + modifier_delta(game, object, :power_delta)
  end

  defp toughness(%__MODULE__{} = game, %Object{metadata: metadata} = object) do
    numeric_metadata(metadata, :toughness, 0) + modifier_delta(game, object, :toughness_delta)
  end

  defp modifier_delta(%__MODULE__{} = game, %Object{} = object, key) do
    game
    |> applicable_continuous_modifiers(object)
    |> Enum.filter(fn {_source, effect} -> Map.get(effect, :layer) == :power_toughness end)
    |> Enum.map(fn {_source, effect} -> Map.fetch!(effect, key) end)
    |> Enum.sum()
  end

  defp numeric_metadata(metadata, key, default) do
    metadata
    |> then(&(Map.get(&1, key) || Map.get(&1, to_string(key)) || default))
    |> case do
      value when is_integer(value) -> value
      value when is_binary(value) -> String.to_integer(value)
      _value -> default
    end
  end

  defp metadata_truthy?(metadata, key) do
    metadata_value(metadata, key) || false
  end

  defp keyword?(%__MODULE__{} = game, %Object{} = object, keyword) when is_atom(keyword) do
    game
    |> current_keywords(object)
    |> List.wrap()
    |> Enum.any?(&(normalize_keyword(&1) == keyword))
  end

  defp current_keywords(%__MODULE__{} = game, %Object{metadata: metadata} = object) do
    modifier_keywords =
      game
      |> applicable_continuous_modifiers(object)
      |> Enum.filter(fn {_source, effect} -> Map.get(effect, :layer) == :keyword end)
      |> Enum.flat_map(fn {_source, effect} -> Map.get(effect, :add_keywords, []) end)

    metadata
    |> metadata_value(:keywords, [])
    |> List.wrap()
    |> Kernel.++(modifier_keywords)
    |> Enum.map(&normalize_keyword/1)
    |> Enum.reject(&is_nil/1)
    |> Enum.uniq()
  end

  defp applicable_continuous_modifiers(%__MODULE__{} = game, %Object{} = object) do
    game
    |> continuous_modifiers()
    |> Enum.filter(fn {source, effect} -> modifier_applies?(source, effect, object) end)
  end

  defp continuous_modifiers(%__MODULE__{} = game) do
    game.players
    |> Map.values()
    |> Enum.flat_map(& &1.zones.battlefield)
    |> Enum.filter(&modeled_attachment?/1)
    |> Enum.flat_map(fn source ->
      source.metadata
      |> metadata_value(:effects, [])
      |> Enum.filter(&continuous_modifier?/1)
      |> Enum.map(&{source, &1})
    end)
  end

  defp continuous_modifier?(
         %{
           type: :continuous_modifier,
           duration: :static,
           applies_to: :attached_host,
           layer: :power_toughness,
           power_delta: power_delta,
           toughness_delta: toughness_delta
         } = effect
       ) do
    exact_keys?(effect, @continuous_pt_modifier_keys) and is_integer(power_delta) and
      is_integer(toughness_delta) and
      (power_delta != 0 or toughness_delta != 0)
  end

  defp continuous_modifier?(
         %{
           type: :continuous_modifier,
           duration: :static,
           applies_to: :attached_host,
           layer: :keyword,
           add_keywords: keywords
         } = effect
       ) do
    exact_keys?(effect, @continuous_keyword_modifier_keys) and
      executable_modifier_keywords?(keywords)
  end

  defp continuous_modifier?(_effect), do: false

  defp creature_characteristics_effect?(
         %{type: :creature_characteristics, power: power, toughness: toughness} = effect
       )
       when is_binary(power) and is_binary(toughness) do
    exact_keys?(effect, @creature_characteristics_keys) and
      match?({_power, ""}, Integer.parse(power)) and
      match?({_toughness, ""}, Integer.parse(toughness))
  end

  defp creature_characteristics_effect?(_effect), do: false

  defp cost_reduction_effect?(
         %{
           type: :cost_reduction,
           scope: scope,
           amount: %{generic: amount}
         } = effect
       )
       when scope in [:controller_artifact_spells, :controller_aura_spells] and
              is_integer(amount) and amount > 0 do
    exact_keys?(effect, @cost_reduction_keys) and
      exact_keys?(effect.amount, @cost_reduction_amount_keys)
  end

  defp cost_reduction_effect?(_effect), do: false

  defp executable_modifier_keywords?(keywords) when is_list(keywords) do
    keywords != [] and keywords == Enum.uniq(keywords) and
      Enum.all?(keywords, &(&1 in @combat_keywords))
  end

  defp executable_modifier_keywords?(_keywords), do: false

  defp exact_keys?(map, expected_keys) when is_map(map) do
    MapSet.new(Map.keys(map)) == MapSet.new(expected_keys)
  end

  defp modifier_applies?(%Object{} = source, effect, %Object{} = object) do
    Map.get(effect, :applies_to) == :attached_host and source.attached_to_id == object.id and
      creature?(object.metadata)
  end

  defp normalize_keyword(keyword) when is_atom(keyword), do: keyword

  defp normalize_keyword(keyword) when is_binary(keyword) do
    case String.downcase(keyword) do
      "defender" -> :defender
      "flying" -> :flying
      "reach" -> :reach
      "vigilance" -> :vigilance
      _unknown -> nil
    end
  end

  defp normalize_keyword(_keyword), do: nil

  defp metadata_value(metadata, key, default \\ nil) when is_map(metadata) do
    Map.get(metadata, key, Map.get(metadata, to_string(key), default))
  end

  defp card_types(metadata) when is_map(metadata) do
    metadata
    |> metadata_value(:card_types, [])
    |> List.wrap()
    |> Enum.map(&to_string/1)
  end

  defp card_subtypes(metadata) when is_map(metadata) do
    metadata
    |> metadata_value(:subtypes, [])
    |> List.wrap()
    |> Enum.map(&to_string/1)
  end

  defp artifact_object?(%Object{metadata: metadata}), do: "Artifact" in card_types(metadata)

  defp artifact_enchantment_or_planeswalker_object?(%Object{metadata: metadata}) do
    card_types = card_types(metadata)

    Enum.any?(card_types, &(&1 in ["Artifact", "Enchantment", "Planeswalker"]))
  end

  defp validate_cast_targets(%__MODULE__{} = game, player_id, %Object{} = object, args) do
    target_requirement = target_requirement(object)
    targets = Map.get(args, :targets, Map.get(args, "targets", []))

    validate_cast_target_list(game, player_id, target_requirement, targets)
  end

  defp validate_cast_inputs(%__MODULE__{} = game, player_id, %Object{} = object, args) do
    with :ok <- validate_x_value_input(game, player_id, object, args) do
      validate_cast_library_card_input(game, player_id, object, args)
    end
  end

  defp validate_x_value_input(%__MODULE__{} = game, player_id, %Object{} = object, args) do
    cond do
      spell_x_value_required?(object) ->
        validate_required_x_value_input(game, player_id, object, args)

      has_x_value_arg?(args) ->
        {:error, :unexpected_action_args}

      true ->
        :ok
    end
  end

  defp validate_cast_library_card_input(%__MODULE__{} = game, player_id, %Object{} = object, args) do
    case spell_search_effect(object) do
      nil -> reject_unexpected_library_card_arg(args)
      effect -> validate_library_card_input(game, player_id, Map.fetch!(effect, :selector), args)
    end
  end

  defp reject_unexpected_library_card_arg(args) do
    if has_library_card_arg?(args), do: {:error, :unexpected_action_args}, else: :ok
  end

  defp validate_required_x_value_input(%__MODULE__{} = game, player_id, %Object{} = object, args) do
    case selected_x_value(args) do
      nil ->
        {:error, :x_value_required}

      x_value when is_integer(x_value) and x_value >= 0 ->
        validate_legal_x_value(game, player_id, object, x_value)

      _x_value ->
        {:error, :invalid_x_value}
    end
  end

  defp validate_legal_x_value(%__MODULE__{} = game, player_id, %Object{} = object, x_value) do
    if legal_x_value?(game, player_id, object, x_value), do: :ok, else: {:error, :invalid_x_value}
  end

  defp legal_x_value?(%__MODULE__{} = game, player_id, %Object{} = object, x_value) do
    Enum.any?(x_value_options(game, player_id, object), &(Map.get(&1, :value) == x_value))
  end

  defp validate_cast_target_list(_game, _player_id, nil, targets) when targets in [[], nil],
    do: {:ok, []}

  defp validate_cast_target_list(_game, _player_id, nil, _targets),
    do: {:error, :unexpected_targets}

  defp validate_cast_target_list(
         _game,
         _player_id,
         %TargetRequirement{type: :unsupported},
         _targets
       ),
       do: {:error, :unsupported_target_requirement}

  defp validate_cast_target_list(_game, _player_id, _target_requirement, targets)
       when not is_list(targets) or length(targets) != 1,
       do: {:error, :target_required}

  defp validate_cast_target_list(game, player_id, target_requirement, [target]) do
    case Target.from_input(target) do
      {:ok, target} ->
        legal_targets =
          game
          |> target_options(player_id, target_requirement)
          |> Map.new(&{Target.key(&1), &1})

        case Map.fetch(legal_targets, Target.key(target)) do
          {:ok, target} -> {:ok, [target]}
          :error -> {:error, :illegal_target}
        end

      {:error, _reason} ->
        {:error, :illegal_target}
    end
  end

  defp target_requirement(%Object{metadata: metadata}) do
    metadata
    |> metadata_value(:effects, [])
    |> Enum.map(&(Map.get(&1, :target) || Map.get(&1, "target")))
    |> Enum.reject(&is_nil/1)
    |> Enum.uniq()
    |> case do
      [] ->
        nil

      [target]
      when target in [
             :any_target,
             :artifact,
             :artifact_enchantment_or_planeswalker,
             :creature,
             :nonland_permanent,
             :opponent_player,
             :player,
             :spell
           ] ->
        TargetRequirement.new(target)

      [_target] ->
        TargetRequirement.unsupported(:unsupported_target_type)

      _targets ->
        TargetRequirement.unsupported(:multiple_targets)
    end
  end

  defp target_options(%__MODULE__{} = game, player_id, %TargetRequirement{} = requirement) do
    if TargetRequirement.supported?(requirement) do
      target_options(game, player_id, requirement.type)
    else
      []
    end
  end

  defp target_options(%__MODULE__{} = game, _player_id, :any_target) do
    player_targets =
      game.players
      |> Enum.reject(fn {_player_id, player} -> player.lost? end)
      |> Enum.sort_by(fn {player_id, _player} -> player_id end)
      |> Enum.map(fn {player_id, _player} -> target!(:player, player_id) end)

    player_targets ++ target_options(game, nil, :creature)
  end

  defp target_options(%__MODULE__{} = game, player_id, :opponent_player) do
    game.players
    |> Enum.reject(fn
      {^player_id, _player} -> true
      {_player_id, player} -> player.lost?
    end)
    |> Enum.sort_by(fn {player_id, _player} -> player_id end)
    |> Enum.map(fn {player_id, _player} -> target!(:player, player_id) end)
  end

  defp target_options(%__MODULE__{} = game, _player_id, :player) do
    game.players
    |> Enum.reject(fn {_player_id, player} -> player.lost? end)
    |> Enum.sort_by(fn {player_id, _player} -> player_id end)
    |> Enum.map(fn {player_id, _player} -> target!(:player, player_id) end)
  end

  defp target_options(%__MODULE__{} = game, _player_id, :creature) do
    game.players
    |> Map.values()
    |> Enum.flat_map(& &1.zones.battlefield)
    |> Enum.filter(&creature?(&1.metadata))
    |> Enum.sort_by(& &1.id)
    |> Enum.map(&target!(:object, &1.id))
  end

  defp target_options(%__MODULE__{} = game, _player_id, :artifact) do
    game.players
    |> Map.values()
    |> Enum.flat_map(& &1.zones.battlefield)
    |> Enum.filter(&artifact_object?/1)
    |> Enum.sort_by(& &1.id)
    |> Enum.map(&target!(:object, &1.id))
  end

  defp target_options(%__MODULE__{} = game, _player_id, :artifact_enchantment_or_planeswalker) do
    game.players
    |> Map.values()
    |> Enum.flat_map(& &1.zones.battlefield)
    |> Enum.filter(&artifact_enchantment_or_planeswalker_object?/1)
    |> Enum.sort_by(& &1.id)
    |> Enum.map(&target!(:object, &1.id))
  end

  defp target_options(%__MODULE__{} = game, _player_id, :nonland_permanent) do
    game.players
    |> Map.values()
    |> Enum.flat_map(& &1.zones.battlefield)
    |> Enum.reject(&land_object?/1)
    |> Enum.sort_by(& &1.id)
    |> Enum.map(&target!(:object, &1.id))
  end

  defp target_options(%__MODULE__{} = game, _player_id, :spell) do
    game.stack
    |> Enum.sort_by(& &1.id)
    |> Enum.map(&target!(:stack_item, &1.id))
  end

  defp target_options(%__MODULE__{}, _player_id, _target), do: []

  defp target!(type, id) do
    {:ok, target} = Target.new(type, id)
    target
  end

  defp ensure_castable(%Object{} = object) do
    cond do
      land?(object) -> {:error, :not_castable_land}
      metadata_truthy?(object.metadata, :castable?) -> :ok
      true -> {:error, :unsupported_cast}
    end
  end

  defp ensure_cast_source(_game, _player_id, :hand, %Object{}), do: :ok

  defp ensure_cast_source(%__MODULE__{} = game, player_id, :command, %Object{} = object) do
    cond do
      object.owner_id != player_id ->
        {:error, :not_commander_owner}

      is_nil(object.commander_designation_id) ->
        {:error, :not_commander}

      not Map.has_key?(game.commander_tax, object.commander_designation_id) ->
        {:error, :unknown_commander_designation}

      not commander_cast_type_supported?(object) ->
        {:error, :unsupported_commander_card_type}

      true ->
        :ok
    end
  end

  defp ensure_cast_timing(%__MODULE__{} = game, player_id, %Object{} = object) do
    case spell_timing(object) do
      :instant ->
        :ok

      :sorcery ->
        cond do
          game.active_player_id != player_id -> {:error, :not_active_player}
          not main_phase?(game) -> {:error, :not_main_phase}
          game.stack != [] -> {:error, :stack_not_empty}
          true -> :ok
        end
    end
  end

  defp spell_timing(%Object{metadata: metadata}) do
    metadata
    |> metadata_value(:spell_timing, metadata_value(metadata, :timing))
    |> normalize_spell_timing()
    |> case do
      nil -> default_spell_timing(metadata)
      timing -> timing
    end
  end

  defp default_spell_timing(metadata) do
    if "Instant" in card_types(metadata), do: :instant, else: :sorcery
  end

  defp normalize_spell_timing(:instant), do: :instant
  defp normalize_spell_timing("instant"), do: :instant
  defp normalize_spell_timing(:sorcery), do: :sorcery
  defp normalize_spell_timing("sorcery"), do: :sorcery
  defp normalize_spell_timing(_timing), do: nil

  defp ensure_land(%Object{} = object) do
    if land?(object), do: :ok, else: {:error, :not_land}
  end

  defp main_phase?(%__MODULE__{turn: %{phase: :main}}), do: true
  defp main_phase?(_game), do: false

  defp land_play_count(%__MODULE__{} = game, player_id),
    do: Map.get(game.land_plays || %{}, player_id, 0)

  defp land?(%Object{metadata: metadata}) do
    metadata_truthy?(metadata, :land?) or "Land" in card_types(metadata)
  end

  defp commander_cast_type_supported?(%Object{} = object), do: permanent_object?(object)

  defp permanent_object?(%Object{metadata: metadata}) do
    card_types = card_types(metadata)

    card_types != [] and
      not Enum.any?(card_types, &(&1 in ["Instant", "Sorcery", "Land"]))
  end

  defp activated_ability_actions_for_player(%__MODULE__{} = game, player_id) do
    player =
      game.players
      |> Map.fetch!(player_id)

    activated_ability_actions_for_zone(game, player_id, player.zones.battlefield, :battlefield) ++
      activated_ability_actions_for_zone(game, player_id, player.zones.hand, :hand)
  end

  defp activated_ability_actions_for_zone(%__MODULE__{} = game, player_id, objects, source_zone) do
    objects
    |> Enum.flat_map(fn object ->
      object
      |> activated_abilities()
      |> Enum.with_index()
      |> Enum.filter(fn {ability, _index} ->
        activated_ability_activatable?(game, player_id, object, ability, source_zone)
      end)
      |> Enum.map(fn {ability, index} ->
        %Grimoire.Mtg.Rules.Action{
          id: "activate:#{object.id}:#{index}",
          player_id: player_id,
          type: :activate_ability,
          args: %{object_id: object.id, ability_index: index, source_zone: source_zone},
          input_keys: activated_ability_input_keys(ability),
          inputs: activated_ability_inputs(game, player_id, ability),
          costs: [activated_ability_cost_request(game, player_id, object, ability, index)]
        }
      end)
    end)
  end

  defp activated_abilities(%Object{metadata: metadata}) do
    metadata
    |> Map.get(:abilities, Map.get(metadata, "abilities", []))
    |> Enum.filter(&(Map.get(&1, :type) == :activated_ability))
  end

  defp activated_ability(%Object{} = object, ability_index) when is_integer(ability_index) do
    case Enum.at(activated_abilities(object), ability_index) do
      nil -> {:error, :unknown_activated_ability}
      ability -> {:ok, ability}
    end
  end

  defp activated_ability(_object, _ability_index), do: {:error, :unknown_activated_ability}

  defp activated_ability_activatable?(
         %__MODULE__{} = game,
         player_id,
         %Object{} = object,
         ability,
         source_zone
       ) do
    match?(:ok, validate_activated_ability_source_zone(ability, source_zone)) and
      match?(:ok, validate_activated_ability_cost(game, player_id, object, ability)) and
      activated_ability_inputs_available?(game, player_id, ability)
  end

  defp activated_ability_inputs_available?(%__MODULE__{} = game, player_id, ability) do
    game
    |> activated_ability_inputs(player_id, ability)
    |> Enum.all?(fn %ActionInput{options: options} -> options != [] end)
  end

  defp cast_spell_inputs_available?(%__MODULE__{} = game, player_id, %Object{} = object) do
    game
    |> spell_inputs(player_id, object)
    |> Enum.all?(fn %ActionInput{options: options} -> options != [] end)
  end

  defp spell_input_keys(%Object{} = object) do
    []
    |> maybe_add_spell_input_key(spell_x_value_required?(object), :x_value)
    |> maybe_add_spell_input_key(spell_search_effect(object), :library_card_id)
  end

  defp spell_inputs(%__MODULE__{} = game, player_id, %Object{} = object) do
    []
    |> maybe_add_spell_x_value_input(game, player_id, object)
    |> maybe_add_spell_search_input(game, player_id, spell_search_effect(object))
  end

  defp maybe_add_spell_input_key(keys, nil, _key), do: keys
  defp maybe_add_spell_input_key(keys, false, _key), do: keys
  defp maybe_add_spell_input_key(keys, _present, key), do: keys ++ [key]

  defp maybe_add_spell_x_value_input(inputs, %__MODULE__{} = game, player_id, %Object{} = object) do
    if spell_x_value_required?(object) do
      inputs ++
        [
          ActionInput.new!(:x_value, :integer,
            min: 0,
            options: x_value_options(game, player_id, object),
            visibility: :controller
          )
        ]
    else
      inputs
    end
  end

  defp maybe_add_spell_search_input(inputs, _game, _player_id, nil), do: inputs

  defp maybe_add_spell_search_input(inputs, %__MODULE__{} = game, player_id, effect) do
    inputs ++
      [
        ActionInput.new!(:library_card_id, :library_card,
          options: library_card_options(game, player_id, Map.fetch!(effect, :selector)),
          visibility: :controller
        )
      ]
  end

  defp spell_search_effect(%Object{metadata: metadata}) do
    metadata
    |> metadata_value(:effects, [])
    |> Enum.find(&search_library_to_battlefield_effect?/1)
  end

  defp spell_x_value_required?(%Object{} = object) do
    mana_cost_includes_x?(object) and
      Enum.any?(spell_effects(object), &x_draw_effect?/1)
  end

  defp spell_effects(%Object{metadata: metadata}) do
    metadata
    |> metadata_value(:effects, [])
    |> List.wrap()
  end

  defp x_draw_effect?(%{
         type: :draw_cards,
         amount: :x,
         recipient: :target_player,
         target: :player
       }),
       do: true

  defp x_draw_effect?(_effect), do: false

  defp mana_cost_includes_x?(%Object{} = object) do
    object.metadata
    |> Map.get(
      :mana_cost,
      Map.get(object.metadata, "mana_cost", first_mana_cost(object.metadata))
    )
    |> case do
      cost when is_binary(cost) -> String.contains?(cost, "{X}")
      _cost -> false
    end
  end

  defp activated_ability_input_keys(ability) do
    [
      activated_ability_target_requirement(ability) && :target_object_id,
      activated_search_effect(ability) && :library_card_id
    ]
    |> Enum.reject(&is_nil/1)
  end

  defp activated_ability_inputs(%__MODULE__{} = game, player_id, ability) do
    []
    |> maybe_add_activated_target_input(
      game,
      player_id,
      activated_ability_target_requirement(ability)
    )
    |> maybe_add_activated_search_input(game, player_id, activated_search_effect(ability))
  end

  defp maybe_add_activated_target_input(inputs, _game, _player_id, nil), do: inputs

  defp maybe_add_activated_target_input(inputs, %__MODULE__{} = game, player_id, requirement) do
    inputs ++
      [
        ActionInput.new!(:target_object_id, :object_id,
          options: target_object_options(game, player_id, requirement),
          visibility: :controller
        )
      ]
  end

  defp maybe_add_activated_search_input(inputs, _game, _player_id, nil), do: inputs

  defp maybe_add_activated_search_input(inputs, %__MODULE__{} = game, player_id, effect) do
    inputs ++
      [
        ActionInput.new!(:library_card_id, :library_card,
          options: library_card_options(game, player_id, Map.fetch!(effect, :selector)),
          visibility: :controller
        )
      ]
  end

  defp activated_ability_target_requirement(ability) do
    ability
    |> activated_ability_effects()
    |> Enum.map(&(Map.get(&1, :target) || Map.get(&1, "target")))
    |> Enum.reject(&is_nil/1)
    |> Enum.uniq()
    |> case do
      [] ->
        nil

      [target] when target == :artifact ->
        TargetRequirement.new(target)

      [_target] ->
        TargetRequirement.unsupported(:unsupported_target_type)

      _targets ->
        TargetRequirement.unsupported(:multiple_targets)
    end
  end

  defp activated_search_effect(ability) do
    ability
    |> activated_ability_effects()
    |> Enum.find(&search_library_to_battlefield_effect?/1)
  end

  defp search_library_to_battlefield_effect?(effect) when is_map(effect),
    do: Map.get(effect, :type, Map.get(effect, "type")) == :search_library_to_battlefield

  defp search_library_to_battlefield_effect?(_effect), do: false

  defp activated_ability_effects(ability),
    do: Map.get(ability, :effects) || Map.get(ability, "effects") || []

  defp library_card_options(%__MODULE__{} = game, player_id, selector) do
    game.players
    |> Map.get(player_id)
    |> case do
      %Player{} = player -> player.zones.library
      _missing -> []
    end
    |> Enum.filter(&search_selector_matches?(&1, selector))
    |> Enum.sort_by(& &1.id)
    |> Enum.map(&library_card_option/1)
  end

  defp library_card_option(%Object{} = object) do
    %{
      id: object.id,
      card_id: object.card_id,
      name: object.name || object.card_id,
      type_line: metadata_value(object.metadata, :type_line),
      card_types: card_types(object.metadata),
      subtypes: card_subtypes(object.metadata)
    }
  end

  defp target_object_options(%__MODULE__{} = game, player_id, %TargetRequirement{} = requirement) do
    game
    |> target_options(player_id, requirement)
    |> Enum.map(fn target -> target_object_option(game, target.id) end)
    |> Enum.reject(&is_nil/1)
  end

  defp target_object_option(%__MODULE__{} = game, object_id) do
    case find_battlefield_object(game, object_id) do
      %Object{} = object ->
        %{
          id: object.id,
          card_id: object.card_id,
          name: object.name || object.card_id,
          type_line: metadata_value(object.metadata, :type_line),
          card_types: card_types(object.metadata),
          subtypes: card_subtypes(object.metadata),
          controller_id: object.controller_id,
          tapped?: object.tapped?
        }

      nil ->
        nil
    end
  end

  defp validate_activated_ability_inputs(%__MODULE__{} = game, player_id, ability, args) do
    with :ok <- validate_activated_search_input(game, player_id, ability, args) do
      validate_activated_target_input(game, player_id, ability, args)
    end
  end

  defp validate_activated_search_input(%__MODULE__{} = game, player_id, ability, args) do
    case activated_search_effect(ability) do
      nil ->
        if has_library_card_arg?(args), do: {:error, :unexpected_action_args}, else: :ok

      effect ->
        validate_library_card_input(game, player_id, Map.fetch!(effect, :selector), args)
    end
  end

  defp validate_activated_target_input(%__MODULE__{} = game, player_id, ability, args) do
    case activated_ability_target_requirement(ability) do
      nil ->
        if has_target_object_arg?(args), do: {:error, :unexpected_action_args}, else: :ok

      %TargetRequirement{type: :unsupported} ->
        {:error, :unsupported_target_requirement}

      %TargetRequirement{} = requirement ->
        validate_target_object_input(game, player_id, requirement, args)
    end
  end

  defp has_library_card_arg?(args),
    do: Map.has_key?(args, :library_card_id) or Map.has_key?(args, "library_card_id")

  defp has_x_value_arg?(args),
    do: Map.has_key?(args, :x_value) or Map.has_key?(args, "x_value")

  defp selected_x_value(args) do
    args
    |> Map.get(:x_value, Map.get(args, "x_value"))
    |> normalize_x_value()
  end

  defp normalize_x_value(value) when is_integer(value) and value >= 0, do: value

  defp normalize_x_value(value) when is_binary(value) do
    case Integer.parse(value) do
      {integer, ""} when integer >= 0 -> integer
      _invalid -> value
    end
  end

  defp normalize_x_value(value), do: value

  defp selected_library_card_id(args),
    do: Map.get(args, :library_card_id) || Map.get(args, "library_card_id")

  defp has_target_object_arg?(args),
    do: Map.has_key?(args, :target_object_id) or Map.has_key?(args, "target_object_id")

  defp selected_target_object_id(args),
    do: Map.get(args, :target_object_id) || Map.get(args, "target_object_id")

  defp selected_activated_targets(args) do
    case selected_target_object_id(args) do
      object_id when is_binary(object_id) ->
        [Target.to_map(target!(:object, object_id))]

      _object_id ->
        []
    end
  end

  defp validate_target_object_input(
         %__MODULE__{} = game,
         player_id,
         %TargetRequirement{} = requirement,
         args
       ) do
    case selected_target_object_id(args) do
      object_id when is_binary(object_id) ->
        target = target!(:object, object_id)

        legal_targets =
          game
          |> target_options(player_id, requirement)
          |> Map.new(&{Target.key(&1), &1})

        if Map.has_key?(legal_targets, Target.key(target)) do
          :ok
        else
          {:error, :illegal_target}
        end

      nil ->
        {:error, :target_required}

      _object_id ->
        {:error, :illegal_target}
    end
  end

  defp validate_library_card_input(%__MODULE__{} = game, player_id, selector, args) do
    case Map.get(args, :library_card_id) || Map.get(args, "library_card_id") do
      object_id when is_binary(object_id) ->
        if library_card_choice_valid?(game, player_id, selector, object_id) do
          :ok
        else
          {:error, :invalid_library_card_choice}
        end

      _missing ->
        {:error, :library_card_choice_required}
    end
  end

  defp library_card_choice_valid?(%__MODULE__{} = game, player_id, selector, object_id) do
    game.players
    |> Map.get(player_id)
    |> case do
      %Player{} = player -> Enum.find(player.zones.library, &(&1.id == object_id))
      _missing -> nil
    end
    |> case do
      %Object{} = object -> search_selector_matches?(object, selector)
      nil -> false
    end
  end

  defp validate_activated_ability_cost(
         %__MODULE__{} = game,
         player_id,
         %Object{} = object,
         ability
       ) do
    cond do
      not activated_tap_cost_payable?(object, ability) ->
        activated_tap_cost_error(object)

      activated_ability_life_cost(game, player_id, ability) >
          Map.fetch!(game.players, player_id).life ->
        {:error, :insufficient_life}

      not activated_mana_cost_payable?(game, player_id, object, ability) ->
        {:error, :insufficient_mana}

      true ->
        :ok
    end
  end

  defp activated_tap_cost_payable?(%Object{} = object, ability) do
    cond do
      not activated_taps_for_cost?(ability) -> true
      object.tapped? -> false
      summoning_sick_creature?(object) -> false
      true -> true
    end
  end

  defp activated_tap_cost_error(%Object{tapped?: true}), do: {:error, :object_tapped}
  defp activated_tap_cost_error(%Object{}), do: {:error, :summoning_sick}

  defp activated_mana_cost_payable?(%__MODULE__{} = game, player_id, %Object{} = object, ability) do
    case activated_ability_mana_cost(ability) do
      {:ok, nil} ->
        true

      {:ok, %Cost{} = cost} ->
        match?(
          {:ok, _pool},
          Cost.pay(cost, mana_pool(game, player_id), activated_ability_spend_context(object))
        )

      {:error, _reason} ->
        false
    end
  end

  defp pay_activated_mana_cost(%__MODULE__{} = game, player_id, %Object{} = object, ability) do
    case activated_ability_mana_cost(ability) do
      {:ok, nil} ->
        {:ok, game}

      {:ok, %Cost{} = cost} ->
        with {:ok, pool} <-
               Cost.pay(cost, mana_pool(game, player_id), activated_ability_spend_context(object)) do
          {:ok, put_in(game.mana_pools[player_id], pool)}
        end

      {:error, reason} ->
        {:error, reason}
    end
  end

  defp pay_activated_life_cost(%__MODULE__{} = game, player_id, ability) do
    life_cost = activated_ability_life_cost(game, player_id, ability)

    if life_cost == 0 do
      {:ok, game}
    else
      game =
        game
        |> update_in([Access.key!(:players), player_id, Access.key!(:life)], &(&1 - life_cost))
        |> emit(:life_paid, player_id, nil, nil, %{amount: life_cost})

      {:ok, game}
    end
  end

  defp pay_activated_source_cost(
         %__MODULE__{} = game,
         player_id,
         :battlefield,
         %Object{} = object,
         battlefield,
         ability
       ) do
    object = %{object | tapped?: activated_taps_for_cost?(ability)}
    player = Map.fetch!(game.players, player_id)

    if activated_sacrifices_self?(ability) do
      object = move_object_to_zone(object, :graveyard)

      player =
        put_in(player.zones, %{
          player.zones
          | battlefield: battlefield,
            graveyard: [object | player.zones.graveyard]
        })

      {:ok, put_in(game.players[player_id], player), :graveyard}
    else
      player = put_in(player.zones.battlefield, [object | battlefield])
      {:ok, put_in(game.players[player_id], player), :battlefield}
    end
  end

  defp pay_activated_source_cost(
         %__MODULE__{} = game,
         player_id,
         :hand,
         %Object{} = object,
         hand,
         ability
       ) do
    if activated_discards_self?(ability) do
      object = move_object_to_zone(object, :graveyard)

      player =
        game.players
        |> Map.fetch!(player_id)
        |> put_in([Access.key!(:zones), Access.key!(:hand)], hand)
        |> update_in([Access.key!(:zones), Access.key!(:graveyard)], &[object | &1])

      {:ok, put_in(game.players[player_id], player), :graveyard}
    else
      {:error, :unsupported_activated_source_cost}
    end
  end

  defp activated_ability_stack_item(
         %__MODULE__{} = game,
         player_id,
         %Object{} = object,
         ability,
         ability_index,
         args
       ) do
    %StackItem{
      id: "ability:#{length(game.events)}:#{object.id}:#{ability_index}",
      type: :activated_ability,
      controller_id: player_id,
      owner_id: object.owner_id,
      object: nil,
      source_object_id: object.id,
      payload: %{
        card_id: object.card_id,
        ability: ability,
        ability_index: ability_index,
        effects: activated_ability_effects(ability),
        selected_library_card_id: selected_library_card_id(args),
        source_zone: activated_ability_zone(ability),
        targets: selected_activated_targets(args)
      }
    }
  end

  defp activated_ability_cost_request(
         %__MODULE__{} = game,
         player_id,
         %Object{} = object,
         ability,
         ability_index
       ) do
    {:ok, mana_cost} = activated_ability_mana_cost(ability)

    ActivationCostRequest.activation!(object.id, ability_index,
      tap?: activated_taps_for_cost?(ability),
      sacrifice_self?: activated_sacrifices_self?(ability),
      discard_self?: activated_discards_self?(ability),
      mana: mana_cost,
      life: activated_ability_life_cost(game, player_id, ability),
      payable?: true
    )
  end

  defp activated_taps_for_cost?(ability) do
    ability
    |> activated_ability_cost()
    |> then(&(Map.get(&1, :tap) || Map.get(&1, "tap") || false))
  end

  defp activated_sacrifices_self?(ability) do
    ability
    |> activated_ability_cost()
    |> then(&(Map.get(&1, :sacrifice_self) || Map.get(&1, "sacrifice_self") || false))
  end

  defp activated_discards_self?(ability) do
    ability
    |> activated_ability_cost()
    |> then(&(Map.get(&1, :discard_self) || Map.get(&1, "discard_self") || false))
  end

  defp activated_source_zone(args) do
    args
    |> Map.get(:source_zone, Map.get(args, "source_zone", :battlefield))
    |> normalize_activated_source_zone()
  end

  defp normalize_activated_source_zone(:battlefield), do: {:ok, :battlefield}
  defp normalize_activated_source_zone("battlefield"), do: {:ok, :battlefield}
  defp normalize_activated_source_zone(:hand), do: {:ok, :hand}
  defp normalize_activated_source_zone("hand"), do: {:ok, :hand}

  defp normalize_activated_source_zone(_source_zone),
    do: {:error, :unsupported_activated_source_zone}

  defp take_activated_source_object(%Player{} = player, :battlefield, object_id),
    do: take_object(player.zones.battlefield, object_id)

  defp take_activated_source_object(%Player{} = player, :hand, object_id),
    do: take_object(player.zones.hand, object_id)

  defp validate_activated_ability_source_zone(ability, source_zone) do
    cond do
      activated_ability_zone(ability) != source_zone ->
        {:error, :invalid_activated_source_zone}

      source_zone == :hand and activated_taps_for_cost?(ability) ->
        {:error, :unsupported_activated_source_cost}

      true ->
        :ok
    end
  end

  defp activated_ability_zone(ability) do
    Map.get(ability, :zone, Map.get(ability, "zone", :battlefield))
  end

  defp activated_ability_mana_cost(ability) do
    ability
    |> activated_ability_cost()
    |> Map.get(:mana, Map.get(activated_ability_cost(ability), "mana"))
    |> normalize_casting_cost()
  end

  defp activated_ability_life_cost(%__MODULE__{} = game, player_id, ability) do
    ability
    |> activated_ability_cost()
    |> activated_life_cost_value()
    |> evaluate_activated_life_cost(game, player_id)
  end

  defp activated_ability_cost(ability),
    do: Map.get(ability, :cost) || Map.get(ability, "cost") || %{}

  defp activated_life_cost_value(cost),
    do: Map.get(cost, :life) || Map.get(cost, "life") || 0

  defp evaluate_activated_life_cost(
         :commander_color_identity_count,
         %__MODULE__{} = game,
         player_id
       ) do
    game
    |> commander_color_identity(player_id)
    |> MapSet.size()
  end

  defp evaluate_activated_life_cost(amount, %__MODULE__{}, _player_id),
    do: normalize_mana_amount(amount)

  defp search_selector_matches?(%Object{} = object, %{type: :basic_land}) do
    metadata_truthy?(object.metadata, :basic_land?) or
      ("Basic" in metadata_value(object.metadata, :supertypes, []) and
         "Land" in card_types(object.metadata))
  end

  defp search_selector_matches?(%Object{} = object, %{
         type: :land_subtype,
         land_subtypes: subtypes
       }) do
    "Land" in card_types(object.metadata) and
      Enum.any?(card_subtypes(object.metadata), &(&1 in subtypes))
  end

  defp search_selector_matches?(%Object{}, _selector), do: false

  defp mana_ability_actions_for_player(%__MODULE__{} = game, player_id) do
    game.players
    |> Map.fetch!(player_id)
    |> Map.get(:zones)
    |> Map.fetch!(:battlefield)
    |> Enum.flat_map(fn object ->
      object
      |> mana_abilities()
      |> Enum.with_index()
      |> Enum.filter(fn {ability, _index} ->
        mana_ability_activatable?(game, player_id, object, ability)
      end)
      |> Enum.map(fn {ability, index} ->
        %Grimoire.Mtg.Rules.Action{
          id: "activate_mana:#{object.id}:#{index}",
          player_id: player_id,
          type: :activate_mana_ability,
          args: %{object_id: object.id, ability_index: index},
          input_keys: mana_ability_input_keys(ability),
          inputs: mana_ability_inputs(game, player_id, ability),
          costs: [mana_ability_cost_request(object, ability, index)]
        }
      end)
    end)
  end

  defp mana_abilities(%Object{metadata: metadata}) do
    metadata
    |> Map.get(:abilities, Map.get(metadata, "abilities", []))
    |> Enum.filter(&(Map.get(&1, :type) == :mana_ability || Map.get(&1, "type") == :mana_ability))
  end

  defp mana_ability(%Object{} = object, ability_index) when is_integer(ability_index) do
    case Enum.at(mana_abilities(object), ability_index) do
      nil -> {:error, :unknown_mana_ability}
      ability -> {:ok, ability}
    end
  end

  defp mana_ability(_object, _ability_index), do: {:error, :unknown_mana_ability}

  defp mana_ability_activatable?(%__MODULE__{} = game, player_id, %Object{} = object, ability) do
    match?({:ok, _game}, pay_mana_ability_cost(game, player_id, object, ability)) and
      mana_ability_inputs_available?(game, player_id, ability)
  end

  defp mana_ability_inputs_available?(%__MODULE__{} = game, player_id, ability) do
    not mana_color_choice_required?(ability) or
      not Enum.empty?(mana_color_choice_options(game, player_id, ability))
  end

  defp pay_mana_ability_cost(%__MODULE__{} = game, player_id, %Object{} = object, ability) do
    with :ok <- mana_ability_condition_met?(game, player_id, ability),
         :ok <- pay_tap_mana_ability_cost(game, object, ability),
         {:ok, game} <- pay_pool_mana_ability_cost(game, player_id, object, ability) do
      pay_life_mana_ability_cost(game, player_id, ability)
    end
  end

  defp mana_ability_condition_met?(%__MODULE__{} = game, player_id, ability) do
    case Map.get(ability, :condition, Map.get(ability, "condition")) do
      nil ->
        :ok

      %{type: :controller_controls_lands, min_lands: min_lands}
      when is_integer(min_lands) and min_lands > 0 ->
        controller_controls_minimum_lands?(game, player_id, min_lands)

      %{"type" => "controller_controls_lands", "min_lands" => min_lands}
      when is_integer(min_lands) and min_lands > 0 ->
        controller_controls_minimum_lands?(game, player_id, min_lands)

      _condition ->
        {:error, :unsupported_mana_ability_condition}
    end
  end

  defp controller_controls_minimum_lands?(%__MODULE__{} = game, player_id, min_lands) do
    controlled_lands =
      game.players
      |> Map.get(player_id)
      |> player_battlefield_objects()
      |> Enum.count(&("Land" in card_types(&1.metadata)))

    if controlled_lands >= min_lands do
      :ok
    else
      {:error, {:condition_not_met, :controller_controls_lands}}
    end
  end

  defp pay_tap_mana_ability_cost(%__MODULE__{}, %Object{} = object, ability) do
    cond do
      not taps_for_cost?(ability) ->
        :ok

      object.tapped? ->
        {:error, :object_tapped}

      summoning_sick_creature?(object) ->
        {:error, :summoning_sick}

      true ->
        :ok
    end
  end

  defp pay_pool_mana_ability_cost(%__MODULE__{} = game, player_id, %Object{} = object, ability) do
    case mana_ability_mana_cost(ability) do
      {:ok, nil} ->
        {:ok, game}

      {:ok, %Cost{} = cost} ->
        with {:ok, pool} <-
               Cost.pay(
                 cost,
                 mana_pool(game, player_id),
                 activation_spend_context(object)
               ) do
          {:ok, put_in(game.mana_pools[player_id], pool)}
        end

      {:error, reason} ->
        {:error, reason}
    end
  end

  defp pay_life_mana_ability_cost(%__MODULE__{} = game, player_id, ability) do
    life_cost = mana_ability_life_cost(ability)
    player = Map.fetch!(game.players, player_id)

    cond do
      life_cost == 0 ->
        {:ok, game}

      player.life < life_cost ->
        {:error, :insufficient_life}

      true ->
        game =
          game
          |> put_in(
            [Access.key!(:players), player_id, Access.key!(:life)],
            player.life - life_cost
          )
          |> emit(:life_paid, player_id, nil, nil, %{amount: life_cost})

        {:ok, game}
    end
  end

  defp taps_for_cost?(ability) do
    cost = mana_ability_cost(ability)
    Map.get(cost, :tap) || Map.get(cost, "tap") || false
  end

  defp mana_ability_cost_request(%Object{} = object, ability, ability_index) do
    {:ok, mana_cost} = mana_ability_mana_cost(ability)

    ActivationCostRequest.activation!(object.id, ability_index,
      tap?: taps_for_cost?(ability),
      mana: mana_cost,
      life: mana_ability_life_cost(ability),
      payable?: true
    )
  end

  defp mana_ability_mana_cost(ability) do
    ability
    |> mana_ability_cost()
    |> Map.get(:mana, Map.get(mana_ability_cost(ability), "mana"))
    |> normalize_casting_cost()
  end

  defp mana_ability_life_cost(ability) do
    ability
    |> mana_ability_cost()
    |> then(&(Map.get(&1, :life) || Map.get(&1, "life") || 0))
    |> normalize_mana_amount()
  end

  defp mana_ability_cost(ability), do: Map.get(ability, :cost) || Map.get(ability, "cost") || %{}

  defp apply_mana_ability_effects(
         %__MODULE__{} = game,
         player_id,
         %Object{} = object,
         ability,
         ability_index
       ) do
    ability
    |> mana_ability_effects()
    |> Enum.reduce(game, &apply_mana_ability_effect(&2, player_id, object, ability_index, &1))
  end

  defp mana_ability_effects(ability),
    do: Map.get(ability, :effects) || Map.get(ability, "effects") || []

  defp apply_mana_ability_effect(
         %__MODULE__{} = game,
         player_id,
         %Object{} = object,
         ability_index,
         %{type: :damage, recipient: :controller} = effect
       ) do
    amount = effect |> Map.get(:amount, Map.get(effect, "amount", 0)) |> normalize_mana_amount()

    game
    |> update_in([Access.key!(:players), player_id, Access.key!(:life)], &(&1 - amount))
    |> emit(:mana_ability_effect_applied, player_id, object.id, :battlefield, %{
      ability_index: ability_index,
      amount: amount,
      card_id: object.card_id,
      effect: :damage,
      recipient: :controller
    })
  end

  defp apply_mana_ability_effect(
         %__MODULE__{} = game,
         _player_id,
         _object,
         _ability_index,
         _effect
       ),
       do: game

  defp mana_ability_input_keys(ability) do
    if mana_color_choice_required?(ability), do: [:color], else: []
  end

  defp mana_ability_inputs(%__MODULE__{} = game, player_id, ability) do
    if :color in mana_ability_input_keys(ability) do
      [
        ActionInput.new!(:color, :mana_color,
          options: mana_color_choice_options(game, player_id, ability),
          visibility: :controller
        )
      ]
    else
      []
    end
  end

  defp mana_color_choice_required?(ability) do
    ability
    |> produced_mana_entries()
    |> Enum.any?(fn entry ->
      Map.get(entry, :color) in [
        :commander_identity_choice,
        :choice,
        :opponent_land_choice
      ]
    end)
  end

  defp mana_color_choice_options(%__MODULE__{} = game, player_id, ability) do
    ability
    |> produced_mana_entries()
    |> Enum.flat_map(&mana_entry_color_choice_options(game, player_id, &1))
    |> Enum.uniq()
  end

  defp mana_entry_color_choice_options(%__MODULE__{} = game, player_id, %{
         color: :commander_identity_choice
       }) do
    commander_color_options(game, player_id)
  end

  defp mana_entry_color_choice_options(%__MODULE__{} = game, player_id, %{
         color: :opponent_land_choice
       }) do
    opponent_land_mana_color_options(game, player_id)
  end

  defp mana_entry_color_choice_options(_game, _player_id, %{color: :choice} = entry) do
    entry
    |> Map.get(:choices, [])
    |> Enum.map(&normalize_mana_color/1)
    |> Enum.reject(&is_nil/1)
  end

  defp mana_entry_color_choice_options(_game, _player_id, _entry), do: []

  defp commander_color_options(%__MODULE__{} = game, player_id) do
    commander_colors = commander_color_identity(game, player_id)

    [:white, :blue, :black, :red, :green]
    |> Enum.filter(&MapSet.member?(commander_colors, &1))
  end

  defp opponent_land_mana_color_options(%__MODULE__{} = game, player_id) do
    opponent_land_mana_color_options(game, player_id, MapSet.new())
  end

  defp opponent_land_mana_color_options(%__MODULE__{} = game, player_id, visited_player_ids) do
    if MapSet.member?(visited_player_ids, player_id) do
      []
    else
      opponent_land_mana_color_options_unvisited(
        game,
        player_id,
        MapSet.put(visited_player_ids, player_id)
      )
    end
  end

  defp opponent_land_mana_color_options_unvisited(
         %__MODULE__{} = game,
         player_id,
         visited_player_ids
       ) do
    color_set =
      game
      |> opponent_battlefield_objects(player_id)
      |> Enum.filter(&land_object?/1)
      |> Enum.flat_map(&land_mana_colors(game, &1, visited_player_ids))
      |> Enum.reject(&(&1 in [nil, :colorless]))
      |> MapSet.new()

    [:white, :blue, :black, :red, :green]
    |> Enum.filter(&MapSet.member?(color_set, &1))
  end

  defp land_mana_colors(%__MODULE__{} = game, %Object{} = land, visited_player_ids) do
    land
    |> mana_abilities()
    |> Enum.flat_map(
      &mana_ability_producible_colors(game, land.controller_id, &1, visited_player_ids)
    )
  end

  defp mana_ability_producible_colors(
         %__MODULE__{} = game,
         controller_id,
         ability,
         visited_player_ids
       ) do
    ability
    |> produced_mana_entries()
    |> Enum.flat_map(&mana_entry_producible_colors(game, controller_id, &1, visited_player_ids))
  end

  defp mana_entry_producible_colors(
         %__MODULE__{} = game,
         controller_id,
         entry,
         visited_player_ids
       ) do
    case Map.get(entry, :color) || Map.get(entry, "color") do
      :choice ->
        entry
        |> Map.get(:choices, [])
        |> Enum.map(&normalize_mana_color/1)

      :commander_identity_choice ->
        commander_color_options(game, controller_id)

      :opponent_land_choice ->
        opponent_land_mana_color_options(game, controller_id, visited_player_ids)

      color ->
        [normalize_mana_color(color)]
    end
  end

  defp produced_mana_for_ability(%__MODULE__{} = game, player_id, ability, args) do
    commander_colors = commander_color_identity(game, player_id)
    opponent_land_colors = opponent_land_mana_color_options(game, player_id) |> MapSet.new()

    ability
    |> produced_mana_entries()
    |> Enum.reduce_while({:ok, %{}}, fn entry, {:ok, mana} ->
      case produced_mana_entry(entry, args, commander_colors, opponent_land_colors) do
        {:ok, color, amount, restriction} ->
          {:cont, {:ok, add_produced_mana(mana, color, amount, restriction)}}

        {:error, reason} ->
          {:halt, {:error, reason}}
      end
    end)
  end

  defp produced_mana_entries(ability),
    do: Map.get(ability, :produces) || Map.get(ability, "produces") || []

  defp produced_mana_entry(entry, args, commander_colors, opponent_land_colors) do
    amount = Map.get(entry, :amount) || Map.get(entry, "amount") || 0
    color = Map.get(entry, :color) || Map.get(entry, "color")

    case color do
      :choice ->
        choices =
          entry
          |> Map.get(:choices, [])
          |> Enum.map(&normalize_mana_color/1)
          |> Enum.reject(&is_nil/1)
          |> MapSet.new()

        validate_mana_choice(
          args,
          amount,
          choices,
          :mana_color_not_in_choices,
          mana_entry_restriction(entry)
        )

      :opponent_land_choice ->
        validate_mana_choice(
          args,
          amount,
          opponent_land_colors,
          :mana_color_not_in_opponent_land_choices,
          mana_entry_restriction(entry)
        )

      _color ->
        produced_mana_entry_for_color(color, amount, args, commander_colors, entry)
    end
  end

  defp produced_mana_entry_for_color(
         :commander_identity_choice,
         amount,
         args,
         commander_colors,
         entry
       ) do
    validate_mana_choice(
      args,
      amount,
      commander_colors,
      :mana_color_not_in_commander_identity,
      mana_entry_restriction(entry)
    )
  end

  defp produced_mana_entry_for_color(color, amount, _args, _commander_colors, entry) do
    case normalize_mana_color(color) do
      nil -> {:error, :invalid_mana_color}
      color -> {:ok, color, normalize_mana_amount(amount), mana_entry_restriction(entry)}
    end
  end

  defp validate_mana_choice(args, amount, allowed_colors, disallowed_reason, restriction) do
    case Map.get(args, :color) || Map.get(args, "color") do
      nil ->
        {:error, :mana_color_choice_required}

      color ->
        validate_mana_color_choice(color, amount, allowed_colors, disallowed_reason, restriction)
    end
  end

  defp validate_mana_color_choice(color, amount, allowed_colors, disallowed_reason, restriction) do
    case normalize_mana_color(color) do
      nil ->
        {:error, :invalid_mana_color}

      :colorless ->
        {:error, :invalid_mana_color}

      color ->
        if MapSet.member?(allowed_colors, color) do
          {:ok, color, normalize_mana_amount(amount), restriction}
        else
          {:error, disallowed_reason}
        end
    end
  end

  defp commander_color_identity(%__MODULE__{} = game, player_id) do
    case Map.fetch(game.players, player_id) do
      {:ok, _player} ->
        game
        |> commander_objects_for_player(player_id)
        |> Enum.flat_map(&card_color_identity/1)
        |> Enum.map(&normalize_mana_color/1)
        |> Enum.reject(&(&1 in [nil, :colorless]))
        |> MapSet.new()

      :error ->
        MapSet.new()
    end
  end

  defp commander_objects_for_player(%__MODULE__{} = game, player_id) do
    player = Map.fetch!(game.players, player_id)
    commander_designation_ids = MapSet.new(Map.keys(game.commander_tax || %{}))

    zone_objects =
      player.zones
      |> Map.take([:command, :battlefield, :graveyard, :exile])
      |> Map.values()
      |> List.flatten()

    stack_objects =
      game.stack
      |> Enum.map(& &1.object)
      |> Enum.filter(&(&1.owner_id == player_id))

    (zone_objects ++ stack_objects)
    |> Enum.filter(fn object ->
      not is_nil(object.commander_designation_id) and
        MapSet.member?(commander_designation_ids, object.commander_designation_id)
    end)
  end

  defp card_color_identity(%Object{metadata: metadata}) do
    metadata
    |> metadata_value(:color_identity, [])
    |> List.wrap()
  end

  defp normalize_mana_color(:white), do: :white
  defp normalize_mana_color(:blue), do: :blue
  defp normalize_mana_color(:black), do: :black
  defp normalize_mana_color(:red), do: :red
  defp normalize_mana_color(:green), do: :green
  defp normalize_mana_color(:colorless), do: :colorless
  defp normalize_mana_color("W"), do: :white
  defp normalize_mana_color("U"), do: :blue
  defp normalize_mana_color("B"), do: :black
  defp normalize_mana_color("R"), do: :red
  defp normalize_mana_color("G"), do: :green
  defp normalize_mana_color("C"), do: :colorless
  defp normalize_mana_color("white"), do: :white
  defp normalize_mana_color("blue"), do: :blue
  defp normalize_mana_color("black"), do: :black
  defp normalize_mana_color("red"), do: :red
  defp normalize_mana_color("green"), do: :green
  defp normalize_mana_color("colorless"), do: :colorless
  defp normalize_mana_color(_color), do: nil

  defp normalize_mana_amount(amount) when is_integer(amount) and amount > 0, do: amount
  defp normalize_mana_amount(_amount), do: 0

  defp add_produced_mana(mana, color, amount, nil),
    do: Map.update(mana, color, amount, &(&1 + amount))

  defp add_produced_mana(mana, color, amount, restriction) do
    entry = %{color: color, amount: amount, restriction: restriction}
    Map.update(mana, :restricted, [entry], &(&1 ++ [entry]))
  end

  defp mana_entry_restriction(entry),
    do: Map.get(entry, :restriction, Map.get(entry, "restriction"))

  defp mana_pool(%__MODULE__{} = game, player_id),
    do: Map.get(game.mana_pools || %{}, player_id, %ManaPool{})

  defp clear_mana_pools(%__MODULE__{} = game) do
    Map.put(game, :mana_pools, Map.new(game.turn_order, &{&1, %ManaPool{}}))
  end

  defp pay_casting_cost(%__MODULE__{} = game, player_id, source_zone, %Object{} = object, args) do
    case casting_cost_for_source(game, player_id, source_zone, object, cast_x_value(object, args)) do
      {:ok, nil} ->
        {:ok, game}

      {:ok, %Cost{} = cost} ->
        with {:ok, pool} <- Cost.pay(cost, mana_pool(game, player_id), cast_spend_context(object)) do
          {:ok, put_in(game.mana_pools[player_id], pool)}
        end

      {:error, reason} ->
        {:error, reason}
    end
  end

  defp casting_cost_for_source(
         %__MODULE__{} = game,
         player_id,
         source_zone,
         %Object{} = object,
         x_value \\ 0
       ) do
    with {:ok, source_zone} <- normalize_cast_source_zone(source_zone),
         {:ok, cost} <- casting_cost(object) do
      cost = Cost.add_generic(cost, x_value)
      cost = apply_commander_tax_to_cost(cost, commander_tax_amount(game, source_zone, object))
      {cost, _reductions} = apply_casting_cost_reductions(game, player_id, object, cost)
      {:ok, cost}
    end
  end

  defp cast_x_value(%Object{} = object, args) do
    if spell_x_value_required?(object), do: selected_x_value(args), else: 0
  end

  defp apply_commander_tax_to_cost(cost, tax), do: Cost.add_generic(cost, tax)

  defp apply_casting_cost_reductions(
         %__MODULE__{} = game,
         player_id,
         %Object{} = object,
         cost
       ) do
    game
    |> casting_cost_reduction_effects(player_id, object)
    |> Enum.reduce({cost, []}, &apply_casting_cost_reduction/2)
  end

  defp casting_cost_reduction_effects(%__MODULE__{} = game, player_id, %Object{} = object) do
    game.players
    |> Map.get(player_id)
    |> player_battlefield_objects()
    |> Enum.flat_map(&object_cost_reduction_effects/1)
    |> Enum.filter(&cost_reduction_applies_to_object?(&1, object))
  end

  defp player_battlefield_objects(%Player{} = player), do: player.zones.battlefield
  defp player_battlefield_objects(_player), do: []

  defp opponent_battlefield_objects(%__MODULE__{} = game, controller_id) do
    game.players
    |> Enum.reject(fn {player_id, _player} -> player_id == controller_id end)
    |> Enum.flat_map(fn {_player_id, player} -> player_battlefield_objects(player) end)
  end

  defp object_cost_reduction_effects(%Object{} = object) do
    object.metadata
    |> metadata_value(:effects, [])
    |> List.wrap()
    |> Enum.filter(&cost_reduction_effect?/1)
    |> Enum.map(&{object, &1})
  end

  defp apply_casting_cost_reduction(
         {%Object{} = source, %{amount: %{generic: amount}, scope: scope}},
         {%Cost{} = cost, reductions}
       )
       when scope in [:controller_artifact_spells, :controller_aura_spells] do
    applied = min(cost.generic, amount)
    cost = Cost.reduce_generic(cost, applied)

    if applied > 0 do
      {cost, reductions ++ [cost_reduction_request(source, applied, scope)]}
    else
      {cost, reductions}
    end
  end

  defp apply_casting_cost_reduction(_effect, {cost, reductions}), do: {cost, reductions}

  defp cost_reduction_applies_to_object?(
         {_source, %{scope: :controller_artifact_spells}},
         %Object{metadata: metadata}
       ) do
    "Artifact" in card_types(metadata)
  end

  defp cost_reduction_applies_to_object?(
         {_source, %{scope: :controller_aura_spells}},
         %Object{metadata: metadata}
       ) do
    "Aura" in card_subtypes(metadata)
  end

  defp cost_reduction_applies_to_object?(_effect, _object), do: false

  defp cost_reduction_request(%Object{} = source, amount, scope) do
    %{
      type: :cost_reduction,
      scope: scope,
      source_object_id: source.id,
      source_card_id: source.card_id,
      generic: amount
    }
  end

  defp payable_cast_cost?(nil, %ManaPool{}, %Object{}), do: true

  defp payable_cast_cost?(%Cost{} = cost, %ManaPool{} = pool, %Object{} = object),
    do: match?({:ok, _pool}, Cost.pay(cost, pool, cast_spend_context(object)))

  defp x_value_options(%__MODULE__{} = game, player_id, %Object{} = object) do
    case max_x_value(game, player_id, object) do
      max when is_integer(max) and max >= 0 ->
        Enum.map(0..max, &%{value: &1, label: "X = #{&1}"})

      _max ->
        []
    end
  end

  defp max_x_value(%__MODULE__{} = game, player_id, %Object{} = object) do
    pool = mana_pool(game, player_id)
    spend_context = cast_spend_context(object)
    upper_bound = ManaPool.payable_total(pool, spend_context)

    Enum.find(Enum.reverse(0..upper_bound), fn x_value ->
      with {:ok, %Cost{} = cost} <-
             casting_cost_for_source(game, player_id, :hand, object, x_value),
           {:ok, _pool} <- Cost.pay(cost, pool, spend_context) do
        true
      else
        _error -> false
      end
    end)
  end

  defp cast_spend_context(%Object{} = object),
    do: %{action: :cast, card_types: card_types(object.metadata)}

  defp activation_spend_context(%Object{} = object),
    do: %{action: :activate_mana_ability, card_types: card_types(object.metadata)}

  defp activated_ability_spend_context(%Object{} = object),
    do: %{action: :activate_ability, card_types: card_types(object.metadata)}

  defp commander_tax_amount(%__MODULE__{} = game, :command, %Object{
         commander_designation_id: commander_designation_id
       })
       when is_binary(commander_designation_id) do
    Map.get(game.commander_tax, commander_designation_id, 0)
  end

  defp commander_tax_amount(%__MODULE__{}, _source_zone, %Object{}), do: 0

  defp record_commander_cast(%__MODULE__{} = game, player_id, :command, %Object{
         commander_designation_id: commander_designation_id
       })
       when is_binary(commander_designation_id) do
    casts = (Map.get(game.commander_casts, commander_designation_id, 0) || 0) + 1
    tax = (Map.get(game.commander_tax, commander_designation_id, 0) || 0) + 2

    game =
      game
      |> put_in([Access.key!(:commander_casts), commander_designation_id], casts)
      |> put_in([Access.key!(:commander_tax), commander_designation_id], tax)
      |> emit(:commander_cast_recorded, player_id, nil, nil, %{
        commander_designation_id: commander_designation_id,
        casts: casts,
        tax: tax
      })

    {:ok, game}
  end

  defp record_commander_cast(%__MODULE__{} = game, _player_id, _source_zone, %Object{}),
    do: {:ok, game}

  defp casting_cost(%Object{metadata: metadata}) do
    metadata
    |> Map.get(
      :mana_cost,
      Map.get(
        metadata,
        "mana_cost",
        first_mana_cost(metadata) || Map.get(metadata, :cost, Map.get(metadata, "cost"))
      )
    )
    |> normalize_casting_cost()
  end

  defp first_mana_cost(metadata) do
    metadata
    |> metadata_value(:mana_costs, [])
    |> List.wrap()
    |> Enum.find(&(is_binary(&1) and &1 != ""))
  end

  defp normalize_casting_cost(nil), do: {:ok, nil}
  defp normalize_casting_cost(%Cost{} = cost), do: {:ok, cost}

  defp normalize_casting_cost(cost) when is_map(cost) do
    {:ok,
     struct(
       Cost,
       cost
       |> Enum.map(fn {key, value} -> {normalize_cost_key(key), normalize_cost_amount(value)} end)
       |> Enum.filter(fn {key, _value} ->
         key in [:white, :blue, :black, :red, :green, :colorless, :generic]
       end)
     )}
  end

  defp normalize_casting_cost(cost) when is_binary(cost), do: parse_mana_cost(cost)
  defp normalize_casting_cost(_cost), do: {:error, :unsupported_mana_cost}

  defp parse_mana_cost(cost) do
    Regex.scan(~r/\{([^}]+)\}/, cost)
    |> Enum.map(fn [_token, symbol] -> symbol end)
    |> Enum.reduce_while({:ok, %Cost{}}, fn symbol, {:ok, cost} ->
      case apply_mana_symbol(cost, symbol) do
        {:ok, cost} -> {:cont, {:ok, cost}}
        {:error, reason} -> {:halt, {:error, reason}}
      end
    end)
  end

  defp apply_mana_symbol(%Cost{} = cost, symbol) do
    cond do
      Regex.match?(~r/^\d+$/, symbol) ->
        {:ok, Map.update!(cost, :generic, &(&1 + String.to_integer(symbol)))}

      symbol == "X" ->
        {:ok, cost}

      symbol in ["W", "U", "B", "R", "G", "C"] ->
        {:ok, Map.update!(cost, mana_symbol_key(symbol), &(&1 + 1))}

      true ->
        {:error, :unsupported_mana_cost}
    end
  end

  defp normalize_cost_key("white"), do: :white
  defp normalize_cost_key("blue"), do: :blue
  defp normalize_cost_key("black"), do: :black
  defp normalize_cost_key("red"), do: :red
  defp normalize_cost_key("green"), do: :green
  defp normalize_cost_key("colorless"), do: :colorless
  defp normalize_cost_key("generic"), do: :generic
  defp normalize_cost_key(key), do: key

  defp normalize_cost_amount(amount) when is_integer(amount) and amount >= 0, do: amount
  defp normalize_cost_amount(_amount), do: 0

  defp mana_symbol_key("W"), do: :white
  defp mana_symbol_key("U"), do: :blue
  defp mana_symbol_key("B"), do: :black
  defp mana_symbol_key("R"), do: :red
  defp mana_symbol_key("G"), do: :green
  defp mana_symbol_key("C"), do: :colorless

  defp public_stack(stack) do
    Enum.map(stack, fn %StackItem{} = stack_item ->
      %{
        id: stack_item.id,
        type: stack_item.type,
        controller_id: stack_item.controller_id,
        object: stack_item.object,
        targets: Map.get(stack_item.payload, :targets, [])
      }
    end)
  end

  defp public_setup(setup) do
    Map.drop(setup, [:mulligans_taken])
  end

  defp maybe_process_mulligan_declarations(%__MODULE__{} = game) do
    cond do
      waiting_for_bottom?(game) ->
        game

      not mulligan_declaration_round_complete?(game) ->
        game

      true ->
        process_completed_mulligan_round(game)
    end
  end

  defp process_completed_mulligan_round(%__MODULE__{} = game) do
    case mulligan_player_ids(game) do
      [] ->
        game
        |> put_in([Access.key!(:setup), :mulligan_declarations], %{})
        |> maybe_close_mulligans()

      mulligan_player_ids ->
        {game, waiting_bottom_player_ids} = apply_player_mulligans(game, mulligan_player_ids)

        game
        |> put_in([Access.key!(:setup), :mulligan_declarations], %{})
        |> put_in([Access.key!(:setup), :waiting_bottom_player_ids], waiting_bottom_player_ids)
    end
  end

  defp mulligan_player_ids(%__MODULE__{} = game) do
    (game.setup[:mulligan_declarations] || %{})
    |> Enum.filter(fn {_player_id, declaration} -> declaration == :mulligan end)
    |> Enum.map(fn {player_id, _declaration} -> player_id end)
  end

  defp apply_player_mulligans(%__MODULE__{} = game, player_ids) do
    Enum.reduce(player_ids, {game, []}, fn player_id, {game, waiting} ->
      {game, bottom_count} = apply_player_mulligan(game, player_id)
      {game, maybe_append_waiting_player(waiting, player_id, bottom_count)}
    end)
  end

  defp maybe_append_waiting_player(waiting, player_id, bottom_count) do
    if bottom_count > 0, do: append_unique(waiting, player_id), else: waiting
  end

  defp mulligan_declaration_round_complete?(%__MODULE__{} = game) do
    declarations = game.setup[:mulligan_declarations] || %{}
    kept_player_ids = MapSet.new(game.setup[:kept_player_ids] || [])

    game.turn_order
    |> Enum.reject(&MapSet.member?(kept_player_ids, &1))
    |> Enum.all?(&Map.has_key?(declarations, &1))
  end

  defp apply_player_mulligan(%__MODULE__{} = game, player_id) do
    player = Map.fetch!(game.players, player_id)
    mulligan_count = (get_in(game.setup, [:mulligans_taken, player_id]) || 0) + 1
    bottom_count = max(mulligan_count - free_mulligan_count(game.format), 0)
    returned_library = Enum.reverse(player.zones.hand) ++ player.zones.library

    shuffled_library =
      deterministic_shuffle(
        returned_library,
        game.seed,
        "#{player_id}:mulligan:#{mulligan_count}"
      )

    {library, hand} = draw_opening_hand(shuffled_library, 7)
    player = put_in(player.zones, %{player.zones | library: library, hand: hand})

    game =
      game
      |> put_in([Access.key!(:players), player_id], player)
      |> put_in([Access.key!(:setup), :mulligans_taken, player_id], mulligan_count)
      |> put_in([Access.key!(:setup), :bottom_counts, player_id], bottom_count)
      |> emit(:mulligan_taken, player_id, nil, nil, %{
        mulligans_taken: mulligan_count,
        bottom_count: bottom_count
      })

    {game, bottom_count}
  end

  defp maybe_close_mulligans(%__MODULE__{} = game) do
    kept_player_ids = MapSet.new(game.setup[:kept_player_ids] || [])

    complete? =
      not waiting_for_bottom?(game) and
        Enum.all?(game.turn_order, &MapSet.member?(kept_player_ids, &1))

    if complete? do
      %{game | setup: %{game.setup | phase: :complete}}
    else
      game
    end
  end

  defp waiting_for_bottom?(%__MODULE__{} = game),
    do: (game.setup[:waiting_bottom_player_ids] || []) != []

  defp free_mulligan_count(:commander), do: 1
  defp free_mulligan_count(_format), do: 0

  defp living_player_ids(%__MODULE__{} = game) do
    Enum.filter(game.turn_order, fn player_id ->
      case Map.get(game.players, player_id) do
        %Player{lost?: false} -> true
        _player -> false
      end
    end)
  end

  defp living_active_player_id(%__MODULE__{} = game) do
    living_player_ids(game)
    |> case do
      [] ->
        nil

      player_ids ->
        Enum.find(player_ids, &(&1 == game.active_player_id)) || List.first(player_ids)
    end
  end

  defp normalize_priority_after_sba(%__MODULE__{} = game) do
    living_player_ids = living_player_ids(game)

    priority_player_id =
      cond do
        living_player_ids == [] -> nil
        game.priority_player_id in living_player_ids -> game.priority_player_id
        true -> List.first(living_player_ids)
      end

    priority_passes = Enum.filter(game.priority_passes, &(&1 in living_player_ids))

    %{game | priority_player_id: priority_player_id, priority_passes: priority_passes}
  end

  defp lost_player?(%__MODULE__{} = game, player_id) do
    match?(%Player{lost?: true}, Map.get(game.players, player_id))
  end

  defp combat_declaration_pending?(%__MODULE__{} = game) do
    game.combat[:phase] in [:declare_attackers, :declare_blockers]
  end

  defp setup_open?(%__MODULE__{format: :commander, setup: %{phase: :mulligans}}), do: true
  defp setup_open?(_game), do: false

  defp recompute_state_hash(%__MODULE__{} = game), do: %{game | state_hash: state_hash(game)}

  defp player_id(seat, index), do: Map.get(seat, :player_id) || "p#{index + 1}"

  defp validate_seats(:commander, seats) do
    with :ok <- validate_commander_seat_count(seats),
         :ok <- validate_unique_seat_player_ids(seats),
         :ok <- validate_unique_commander_designation_ids(seats) do
      validate_no_commander_library_overlap(seats)
    end
  end

  defp validate_seats(_format, _seats), do: :ok

  defp validate_no_commander_library_overlap(seats) do
    duplicate =
      seats
      |> Enum.with_index()
      |> Enum.find_value(fn {seat, index} ->
        library_card_ids =
          seat
          |> Map.get(:library, [])
          |> Enum.map(&normalize_card/1)
          |> Enum.map(&Map.fetch!(&1, :card_id))
          |> MapSet.new()

        commander_card_ids =
          seat
          |> Map.get(:commanders, [])
          |> Enum.map(&normalize_card/1)
          |> Enum.map(&Map.fetch!(&1, :card_id))

        duplicate = Enum.find(commander_card_ids, &MapSet.member?(library_card_ids, &1))

        if duplicate do
          {:commander_in_library, player_id(seat, index), duplicate}
        end
      end)

    case duplicate do
      nil -> :ok
      error -> {:error, error}
    end
  end

  defp validate_commander_seat_count(seats) when length(seats) == 4, do: :ok

  defp validate_commander_seat_count(seats),
    do: {:error, {:invalid_commander_seat_count, length(seats)}}

  defp validate_unique_seat_player_ids(seats) do
    player_ids =
      seats
      |> Enum.with_index()
      |> Enum.map(fn {seat, index} -> player_id(seat, index) end)

    if Enum.uniq(player_ids) == player_ids do
      :ok
    else
      {:error, :duplicate_player_id}
    end
  end

  defp validate_unique_commander_designation_ids(seats) do
    designation_ids =
      seats
      |> Enum.with_index()
      |> Enum.flat_map(fn {seat, seat_index} ->
        seat
        |> Map.get(:commanders, [])
        |> Enum.with_index()
        |> Enum.map(fn {card, commander_index} ->
          card = normalize_card(card)
          commander_designation_id(:command, card, player_id(seat, seat_index), commander_index)
        end)
      end)

    if Enum.uniq(designation_ids) == designation_ids do
      :ok
    else
      {:error, :duplicate_commander_designation_id}
    end
  end

  defp setup_state(:commander, seats, first_player_id) do
    %{
      phase: :mulligans,
      starting_player_id: first_player_id,
      opening_hand_size: 7,
      multiplayer_first_draw_skipped?: false,
      mulligans_taken:
        seats
        |> Enum.with_index()
        |> Map.new(fn {seat, index} -> {player_id(seat, index), 0} end),
      bottom_counts:
        seats
        |> Enum.with_index()
        |> Map.new(fn {seat, index} -> {player_id(seat, index), 0} end),
      mulligan_declarations: %{},
      kept_player_ids: [],
      bottomed_player_ids: [],
      waiting_bottom_player_ids: []
    }
  end

  defp setup_state(_format, _seats, first_player_id) do
    %{phase: :complete, starting_player_id: first_player_id, opening_hand_size: 0}
  end

  defp setup_draw_count(:commander, _seat), do: 7
  defp setup_draw_count(_format, _seat), do: 0

  defp commander_tax(players) do
    players
    |> commander_designation_ids()
    |> Map.new(&{&1, 0})
  end

  defp commander_casts(players), do: commander_tax(players)

  defp commander_damage(players) do
    designation_ids = commander_designation_ids(players)

    Map.new(players, fn {player_id, _player} ->
      {player_id, Map.new(designation_ids, &{&1, 0})}
    end)
  end

  defp commander_designation_ids(players) do
    players
    |> Map.values()
    |> Enum.flat_map(fn player ->
      Enum.map(player.zones.command, & &1.commander_designation_id)
    end)
    |> Enum.reject(&is_nil/1)
    |> Enum.sort()
  end

  defp default_life(:commander), do: 40
  defp default_life(_format), do: 20

  defp append_unique(values, value) when is_list(values) do
    if value in values, do: values, else: values ++ [value]
  end

  defp append_unique(_values, value), do: [value]

  defp normalize_card(%_struct{} = card), do: card |> Map.from_struct() |> normalize_card()

  defp normalize_card(card_id) when is_binary(card_id), do: %{card_id: card_id}

  defp normalize_card(card) when is_map(card) do
    %{
      card_id: card_attr(card, [:card_id, :oracle_card_id, :id]),
      name: card_attr(card, [:name]),
      metadata: card_attr(card, [:metadata]) || %{},
      commander_designation_id: card_attr(card, [:commander_designation_id, :designation_id]),
      attached_to_id: card_attr(card, [:attached_to_id])
    }
  end

  defp card_attr(card, keys) do
    Enum.find_value(keys, fn key ->
      Map.get(card, key) || Map.get(card, to_string(key))
    end)
  end

  defp commander_designation_id(:command, card, player_id, index) do
    Map.get(card, :commander_designation_id) || "#{player_id}:commander:#{index}"
  end

  defp commander_designation_id(_zone, card, _player_id, _index) do
    Map.get(card, :commander_designation_id)
  end

  defp canonical_term(%_struct{} = value), do: value |> Map.from_struct() |> canonical_term()

  defp canonical_term(value) when is_map(value) do
    value
    |> Enum.sort_by(fn {key, _value} -> to_string(key) end)
    |> Enum.map(fn {key, value} -> {key, canonical_term(value)} end)
  end

  defp canonical_term(values) when is_list(values), do: Enum.map(values, &canonical_term/1)
  defp canonical_term(value), do: value
end
