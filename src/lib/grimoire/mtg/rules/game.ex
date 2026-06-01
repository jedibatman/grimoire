defmodule Grimoire.Mtg.Rules.Game do
  @moduledoc """
  Immutable pure game state for the first rules-engine foundation slice.
  """

  alias Grimoire.Mtg.Rules.{
    CapabilityBundle,
    CardCapability,
    Event,
    Object,
    Player,
    SnapshotBundle,
    StackItem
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
    setup: %{},
    combat: %{},
    commander_tax: %{},
    commander_damage: %{},
    rng_counter: 0,
    events: []
  ]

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
      setup: setup_state(format, seats, first_player_id),
      combat: %{phase: :none, attackers: %{}, blockers: %{}},
      commander_tax: commander_tax(players),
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

      true ->
        player = Map.fetch!(players, player_id)

        case player.zones.library do
          [object | library] ->
            object = %{object | zone: :hand}

            player =
              put_in(player.zones, %{
                player.zones
                | library: library,
                  hand: [object | player.zones.hand]
              })

            game =
              game
              |> put_in([Access.key!(:players), player_id], player)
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
      bottomed = Enum.map(bottomed, &%{&1 | zone: :library})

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
        |> update_in([Access.key!(:commander_tax), commander_designation_id], &(&1 + 2))
        |> emit(:commander_tax_increased, nil, nil, nil, %{
          commander_designation_id: commander_designation_id,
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
        game =
          game.combat[:attack_order]
          |> Enum.reduce(game, fn attacker_id, game ->
            defending_player_id = game.combat[:attackers][attacker_id]
            apply_attacker_damage(game, attacker_id, defending_player_id)
          end)
          |> put_in([Access.key!(:combat), :phase], :complete)
          |> emit(:combat_damage_assigned, game.active_player_id, nil, nil, %{})
          |> apply_commander_damage_losses()

        check_state_based_actions(game)
    end
  end

  @doc """
  Records an explicit pass-priority action.
  """
  def pass_priority(%__MODULE__{} = game, player_id) do
    cond do
      game.priority_player_id != player_id ->
        {:error, :not_priority_player}

      not Map.has_key?(game.players, player_id) ->
        {:error, :unknown_player}

      lost_player?(game, player_id) ->
        {:error, :player_lost}

      setup_open?(game) ->
        {:error, :setup_phase_open}

      true ->
        game =
          game
          |> emit(:priority_passed, player_id, nil, nil, %{})
          |> update_in([Access.key!(:priority_passes)], &append_pass(&1, player_id))

        {:ok, advance_priority_after_pass(game)}
    end
  end

  @doc """
  Casts a hand object as a stack spell when its snapshot metadata allows it.
  """
  def cast_spell(%__MODULE__{} = game, player_id, object_id) do
    cond do
      game.priority_player_id != player_id ->
        {:error, :not_priority_player}

      not Map.has_key?(game.players, player_id) ->
        {:error, :unknown_player}

      lost_player?(game, player_id) ->
        {:error, :player_lost}

      setup_open?(game) ->
        {:error, :setup_phase_open}

      true ->
        player = Map.fetch!(game.players, player_id)

        with {:ok, object, hand} <- take_object(player.zones.hand, object_id),
             :ok <- ensure_castable(object) do
          object = %{object | zone: :stack}

          stack_item = %StackItem{
            id: "stack:#{length(game.events)}:#{object.id}",
            type: :spell,
            controller_id: player_id,
            owner_id: object.owner_id,
            object: object,
            source_object_id: object.id,
            payload: %{
              card_id: object.card_id,
              capability: Map.get(object.metadata, :capability),
              effects: Map.get(object.metadata, :effects, []),
              abilities: Map.get(object.metadata, :abilities, [])
            }
          }

          player = put_in(player.zones.hand, hand)

          game =
            game
            |> put_in([Access.key!(:players), player_id], player)
            |> Map.update!(:stack, &[stack_item | &1])
            |> Map.put(:priority_passes, [])
            |> emit(:spell_cast, player_id, object.id, :stack, %{
              card_id: object.card_id,
              stack_item_id: stack_item.id
            })

          {:ok, game}
        end
    end
  end

  @doc """
  Applies the current state-based-action framework.
  """
  def check_state_based_actions(%__MODULE__{} = game) do
    losing_player_ids =
      game.players
      |> Enum.filter(fn {_id, player} -> player.life <= 0 and not player.lost? end)
      |> Enum.map(fn {id, _player} -> id end)

    game =
      Enum.reduce(losing_player_ids, game, fn player_id, game ->
        lose_player(game, player_id, :player_lost, %{})
      end)

    game =
      game
      |> maybe_finish_game()
      |> normalize_priority_after_sba()

    {:ok,
     emit(game, :state_based_actions_checked, game.active_player_id, nil, nil, %{
       applied: losing_player_ids
     })}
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
    %{
      status: game.status,
      format: game.format,
      state_hash: game.state_hash,
      stack: game.stack,
      turn: game.turn,
      setup: game.setup,
      combat: game.combat,
      commander_tax: game.commander_tax,
      commander_damage: game.commander_damage,
      priority_player_id: game.priority_player_id,
      players:
        Map.new(game.players, fn {id, player} -> {id, Player.view(player, :omniscient)} end),
      event_count: length(game.events),
      latest_event_hash: latest_event_hash(game)
    }
  end

  def view(%__MODULE__{} = game, :public) do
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
      commander_damage: game.commander_damage,
      priority_player_id: game.priority_player_id,
      players: Map.new(game.players, fn {id, player} -> {id, Player.view(player, :opponent)} end),
      event_count: length(game.events),
      latest_event_hash: latest_event_hash(game)
    }
  end

  def view(%__MODULE__{} = game, {:player, viewer_id}), do: view(game, viewer_id)

  def view(%__MODULE__{} = game, viewer_id) do
    %{
      status: game.status,
      format: game.format,
      state_hash: game.state_hash,
      stack: public_stack(game.stack),
      turn: game.turn,
      setup: public_setup(game.setup),
      combat: game.combat,
      commander_tax: game.commander_tax,
      commander_damage: game.commander_damage,
      priority_player_id: game.priority_player_id,
      players:
        Map.new(game.players, fn {id, player} ->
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
    |> Map.put_new(:abilities, capability.abilities)
    |> Map.put_new(:effects, capability.effects)
    |> Map.put_new(:castable?, castable_capability?(capability))
    |> put_creature_characteristics(capability)
  end

  defp enrich_metadata_with_capability(metadata, %CardCapability{} = capability) do
    metadata
    |> Map.put_new(:capability_support_status, capability.support_status)
    |> Map.put_new(:unsupported_reasons, capability.unsupported_reasons)
  end

  defp enrich_metadata_with_capability(metadata, _capability), do: metadata

  defp castable_capability?(%CardCapability{} = capability) do
    capability.support_status == :supported and not basic_land_capability?(capability)
  end

  defp basic_land_capability?(%CardCapability{name: name}) do
    name in ["Plains", "Island", "Swamp", "Mountain", "Forest", "Wastes"]
  end

  defp put_creature_characteristics(metadata, %CardCapability{} = capability) do
    case Enum.find(capability.effects, &(&1.type == :creature_characteristics)) do
      nil ->
        metadata

      effect ->
        metadata
        |> Map.put_new(:creature?, true)
        |> Map.put_new(:power, effect.power)
        |> Map.put_new(:toughness, effect.toughness)
    end
  end

  defp draw_opening_hand(library, count) when count <= 0, do: {library, []}

  defp draw_opening_hand(library, count) do
    {hand, library} =
      library
      |> Enum.split(min(count, length(library)))

    {library, Enum.map(hand, &%{&1 | zone: :hand})}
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
      game
      |> resolve_priority_round()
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
    emit(game, :priority_round_completed, game.active_player_id, nil, nil, %{stack_empty: true})
  end

  defp resolve_priority_round(%__MODULE__{stack: [stack_item | stack]} = game) do
    game = %{game | stack: stack}
    game = apply_stack_item_effects(game, stack_item)
    resolution_zone = stack_resolution_zone(stack_item)

    case Map.get(game.players, stack_item.owner_id) do
      %Player{} = owner ->
        object = %{stack_item.object | zone: resolution_zone}
        owner = put_object_in_zone(owner, object, resolution_zone)

        game
        |> put_in([Access.key!(:players), owner.id], owner)
        |> emit(
          :stack_item_resolved,
          stack_item.controller_id,
          stack_item.source_object_id,
          resolution_zone,
          %{
            card_id: object.card_id,
            stack_item_id: stack_item.id
          }
        )

      nil ->
        emit(
          game,
          :stack_item_resolved,
          stack_item.controller_id,
          stack_item.source_object_id,
          nil,
          %{
            stack_item_id: stack_item.id,
            resolution: :owner_missing
          }
        )
    end
  end

  defp apply_stack_item_effects(%__MODULE__{} = game, %StackItem{payload: payload} = stack_item) do
    payload
    |> Map.get(:effects, [])
    |> Enum.reduce(game, fn effect, game ->
      apply_stack_effect(game, stack_item, effect)
    end)
  end

  defp apply_stack_effect(
         %__MODULE__{} = game,
         %StackItem{} = stack_item,
         %{type: :draw_cards} = effect
       ) do
    amount = Map.get(effect, :amount, 0)
    recipient = effect_recipient(stack_item, effect)

    game
    |> draw_cards_for_effect(recipient, amount)
    |> emit(:capability_effect_applied, recipient, stack_item.source_object_id, nil, %{
      effect: :draw_cards,
      amount: amount,
      stack_item_id: stack_item.id
    })
  end

  defp apply_stack_effect(%__MODULE__{} = game, %StackItem{} = stack_item, effect) do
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

  defp effect_recipient(%StackItem{} = stack_item, %{recipient: :controller}),
    do: stack_item.controller_id

  defp effect_recipient(%StackItem{} = stack_item, _effect), do: stack_item.controller_id

  defp draw_cards_for_effect(%__MODULE__{} = game, _player_id, amount) when amount <= 0, do: game

  defp draw_cards_for_effect(%__MODULE__{} = game, player_id, amount) do
    Enum.reduce(1..amount, game, fn _index, game ->
      draw_card_for_effect(game, player_id)
    end)
  end

  defp draw_card_for_effect(%__MODULE__{} = game, player_id) do
    case Map.get(game.players, player_id) do
      %Player{zones: %{library: [object | library]}} = player ->
        object = %{object | zone: :hand}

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

  defp stack_resolution_zone(%StackItem{payload: %{capability: %CardCapability{} = capability}}) do
    if permanent_capability?(capability), do: :battlefield, else: :graveyard
  end

  defp stack_resolution_zone(_stack_item), do: :graveyard

  defp permanent_capability?(%CardCapability{name: name, abilities: [_ | _], effects: []}) do
    name in ["Sol Ring", "Arcane Signet"]
  end

  defp permanent_capability?(%CardCapability{effects: effects}) do
    Enum.any?(effects, &(&1.type == :creature_characteristics))
  end

  defp put_object_in_zone(%Player{} = player, object, :battlefield) do
    put_in(player.zones.battlefield, [object | player.zones.battlefield])
  end

  defp put_object_in_zone(%Player{} = player, object, :graveyard) do
    put_in(player.zones.graveyard, [object | player.zones.graveyard])
  end

  defp next_player_id(%__MODULE__{} = game, player_id) do
    player_ids = living_player_ids(game)
    index = Enum.find_index(player_ids, &(&1 == player_id)) || 0
    Enum.at(player_ids, rem(index + 1, length(player_ids)))
  end

  defp take_object(objects, object_id) do
    case Enum.split_with(objects, &(&1.id != object_id)) do
      {_before, []} ->
        {:error, :object_not_in_hand}

      {before, [object | after_objects]} ->
        {:ok, object, before ++ after_objects}
    end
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
         :ok <- ensure_can_attack(object) do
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

  defp ensure_can_attack(%Object{tapped?: true}), do: {:error, :attacker_tapped}
  defp ensure_can_attack(%Object{summoning_sick?: true}), do: {:error, :summoning_sick}

  defp ensure_can_attack(%Object{metadata: metadata}) do
    if creature?(metadata), do: :ok, else: {:error, :attacker_not_creature}
  end

  defp tap_attackers(%__MODULE__{} = game, player_id, attacker_ids) do
    update_in(game.players[player_id].zones.battlefield, fn battlefield ->
      Enum.map(battlefield, &tap_attacker(&1, attacker_ids))
    end)
  end

  defp tap_attacker(%Object{} = object, attacker_ids) do
    if object.id in attacker_ids, do: %{object | tapped?: true}, else: object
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
         {:ok, object} <- battlefield_object(game, blocking_player_id, blocker_id) do
      ensure_can_block(object)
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

  defp apply_attacker_damage(%__MODULE__{} = game, attacker_id, defending_player_id) do
    attacker = find_battlefield_object!(game, attacker_id)

    case blocker_ids_for_attacker(game, attacker_id) do
      [] ->
        damage = power(attacker)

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

      [blocker_id | _extra_blockers] ->
        blocker = find_battlefield_object!(game, blocker_id)
        attacker_damage = power(attacker)
        blocker_damage = power(blocker)

        game
        |> damage_battlefield_object(attacker.id, blocker_damage)
        |> damage_battlefield_object(blocker.id, attacker_damage)
        |> emit(:combat_damage_dealt, attacker.controller_id, attacker.id, nil, %{
          blocker_id: blocker.id,
          attacker_damage: attacker_damage,
          blocker_damage: blocker_damage
        })
        |> destroy_lethally_damaged_creatures()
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
    Enum.reduce(game.turn_order, game, fn player_id, game ->
      player = Map.fetch!(game.players, player_id)
      {lethal, battlefield} = Enum.split_with(player.zones.battlefield, &lethal_damage?/1)
      lethal = Enum.map(lethal, &%{&1 | zone: :graveyard})

      player =
        put_in(player.zones, %{
          player.zones
          | battlefield: battlefield,
            graveyard: lethal ++ player.zones.graveyard
        })

      put_in(game.players[player_id], player)
    end)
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

  defp battlefield_object(%__MODULE__{} = game, player_id, object_id) do
    case Enum.find(game.players[player_id].zones.battlefield, &(&1.id == object_id)) do
      nil -> {:error, :object_not_on_battlefield}
      object -> {:ok, object}
    end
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

  defp lethal_damage?(%Object{} = object),
    do: creature?(object.metadata) and object.damage >= toughness(object)

  defp creature?(metadata),
    do: Map.get(metadata, :creature?) || Map.get(metadata, "creature?") || false

  defp power(%Object{metadata: metadata}), do: numeric_metadata(metadata, :power, 0)
  defp toughness(%Object{metadata: metadata}), do: numeric_metadata(metadata, :toughness, 0)

  defp numeric_metadata(metadata, key, default) do
    metadata
    |> then(&(Map.get(&1, key) || Map.get(&1, to_string(key)) || default))
    |> case do
      value when is_integer(value) -> value
      value when is_binary(value) -> String.to_integer(value)
      _value -> default
    end
  end

  defp ensure_castable(%Object{metadata: %{castable?: true}}), do: :ok
  defp ensure_castable(%Object{metadata: %{"castable?" => true}}), do: :ok
  defp ensure_castable(_object), do: {:error, :unsupported_cast}

  defp public_stack(stack) do
    Enum.map(stack, fn %StackItem{} = stack_item ->
      %{
        id: stack_item.id,
        type: stack_item.type,
        controller_id: stack_item.controller_id,
        object: stack_item.object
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
      commander_designation_id: card_attr(card, [:commander_designation_id, :designation_id])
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
