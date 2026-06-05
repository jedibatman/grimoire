defmodule Grimoire.Mtg.RulesTest do
  use ExUnit.Case, async: true

  alias Grimoire.Mtg.Rules

  alias Grimoire.Mtg.Rules.{
    Action,
    ActionInput,
    ActivationCostRequest,
    CapabilityBundle,
    CatalogCardSnapshot,
    Cost,
    CostRequest,
    Format,
    Game,
    ManaPool,
    Object,
    SnapshotBundle,
    Target
  }

  defmodule Snapshot do
    defstruct [:version]
  end

  test "new_game/4 creates deterministic hidden and omniscient views" do
    snapshot_bundle = snapshot_bundle()
    seats = seats()

    assert {:ok, first_game} = Rules.new_game(snapshot_bundle, :commander, seats, "seed-1")
    assert {:ok, second_game} = Rules.new_game(snapshot_bundle, :commander, seats, "seed-1")

    assert first_game.events == second_game.events
    assert first_game.players["p1"].zones.library == second_game.players["p1"].zones.library

    public_view = Rules.view(first_game, :public)
    scoped_view = Rules.view(first_game, {:player, "p2"})
    own_view = Rules.view(first_game, "p1")
    omniscient_view = Rules.view(first_game, :omniscient)

    assert public_view.players["p1"].zones.library_count == 3
    assert public_view.players["p1"].zones.hand_count == 7
    refute Map.has_key?(public_view.players["p1"].zones, :library)
    refute Map.has_key?(scoped_view.players["p1"].zones, :library)

    assert own_view.players["p1"].zones.library_count == 3
    assert length(own_view.players["p1"].zones.hand) == 7
    refute Map.has_key?(own_view.players["p1"].zones, :library)
    assert length(omniscient_view.players["p1"].zones.library) == 3

    assert [%{commander_designation_id: "p1:commander:0", zone: :command}] =
             omniscient_view.players["p1"].zones.command

    assert is_binary(first_game.state_hash)
    assert public_view.state_hash == first_game.state_hash
    assert public_view.latest_event_hash == List.last(first_game.events).hash
  end

  test "new_game/4 requires four Commander seats and initializes setup bookkeeping" do
    assert {:error, {:invalid_commander_seat_count, 2}} =
             Rules.new_game(
               snapshot_bundle(),
               :commander,
               [
                 %{player_id: "p1", library: [], commanders: []},
                 %{player_id: "p2", library: [], commanders: []}
               ],
               "seed-short"
             )

    assert {:ok, game} = Rules.new_game(snapshot_bundle(), :commander, seats(), "seed-setup")

    assert game.setup.phase == :mulligans
    assert game.setup.starting_player_id == "p1"
    assert game.setup.multiplayer_first_draw_skipped? == false
    assert map_size(game.commander_tax) == 4
    assert Map.keys(game.commander_damage) == ["p1", "p2", "p3", "p4"]
    assert length(game.players["p1"].zones.hand) == 7
    assert length(game.players["p1"].zones.library) == 3
    assert Enum.map(Rules.legal_actions(game, "p1", "p1"), & &1.id) == ["keep_hand", "mulligan"]
    assert Rules.legal_actions(game, "p2", "p2") == []

    assert {:error, :setup_declaration_out_of_order} =
             Rules.apply_action(game, %Action{id: "keep_hand", player_id: "p2", type: :keep_hand})
  end

  test "new_game/4 accepts the format contract and capabilities drive no-target spell effects" do
    assert {:ok, game} =
             Rules.new_game(
               capability_snapshot_bundle(),
               Format.commander(),
               divination_seats(),
               "seed-capabilities"
             )

    game =
      game
      |> complete_setup()
      |> advance_to_precombat_main!()

    cast =
      game
      |> Rules.legal_actions("p1", "p1")
      |> Enum.find(&(&1.type == :cast_spell))

    assert %Action{} = cast
    assert {:ok, game} = Rules.apply_action(game, cast)
    assert length(game.stack) == 1

    game =
      apply_actions!(game, [
        %Action{id: "pass-p1", player_id: "p1", type: :pass_priority},
        %Action{id: "pass-p2", player_id: "p2", type: :pass_priority},
        %Action{id: "pass-p3", player_id: "p3", type: :pass_priority},
        %Action{id: "pass-p4", player_id: "p4", type: :pass_priority}
      ])

    assert game.stack == []
    assert length(game.players["p1"].zones.hand) == 9
    assert [%{card_id: "divination"}] = game.players["p1"].zones.graveyard
    assert Enum.any?(game.events, &(&1.type == :capability_effect_applied))
  end

  test "ETB draw triggers go on the stack and resolve without moving the source permanent" do
    assert {:ok, game} =
             Rules.new_game(
               etb_draw_snapshot_bundle(),
               Format.commander(),
               etb_draw_seats(),
               "seed-etb-draw"
             )

    game =
      game
      |> complete_setup()
      |> advance_to_precombat_main!()
      |> put_player_card_in_hand("p1", "enter-draw-artifact")

    hand_count_before_cast = length(game.players["p1"].zones.hand)
    library_count_before_cast = length(game.players["p1"].zones.library)

    draw_artifact =
      Enum.find(game.players["p1"].zones.hand, &(&1.card_id == "enter-draw-artifact"))

    assert %Object{metadata: %{abilities: [%{type: :triggered_ability}]}} = draw_artifact
    assert {:ok, game} = Rules.apply_action(game, cast_action(draw_artifact))

    assert length(game.stack) == 1
    assert [%{type: :spell, object: %{card_id: "enter-draw-artifact"}}] = game.stack

    game = pass_priority_round!(game)

    assert [
             %{
               type: :triggered_ability,
               source_object_id: source_object_id,
               payload: %{effects: [%{type: :draw_cards, amount: 1}]}
             }
           ] = game.stack

    assert [%{card_id: "enter-draw-artifact", id: ^source_object_id, zone: :battlefield}] =
             game.players["p1"].zones.battlefield

    assert hand_count_before_cast - 1 == length(game.players["p1"].zones.hand)
    assert Enum.any?(game.events, &(&1.type == :triggered_ability_put_on_stack))

    game = pass_priority_round!(game)

    assert game.stack == []

    assert [%{card_id: "enter-draw-artifact", id: ^source_object_id, zone: :battlefield}] =
             game.players["p1"].zones.battlefield

    assert game.players["p1"].zones.graveyard == []
    assert length(game.players["p1"].zones.hand) == hand_count_before_cast
    assert length(game.players["p1"].zones.library) == library_count_before_cast - 1

    assert Enum.any?(
             game.events,
             &(&1.type == :stack_item_resolved and
                 Map.get(&1.metadata, :resolution) == :triggered_ability)
           )
  end

  test "malformed ETB draw trigger metadata does not create a trigger stack item" do
    assert {:ok, game} =
             Rules.new_game(
               snapshot_bundle(),
               Format.commander(),
               etb_draw_seats(),
               "seed-bad-etb"
             )

    game =
      game
      |> complete_setup()
      |> advance_to_precombat_main!()
      |> put_test_hand("p1", [
        %{
          card_id: "malformed-trigger",
          name: "Malformed Trigger",
          metadata: %{
            castable?: true,
            card_types: ["Artifact"],
            mana_cost: "{0}",
            abilities: [
              %{
                type: :triggered_ability,
                event: :enters_battlefield,
                source: :self,
                effect: %{type: :draw_cards, amount: 1}
              }
            ]
          }
        }
      ])

    [object] = game.players["p1"].zones.hand
    hand_count_before_cast = length(game.players["p1"].zones.hand)
    library_count_before_cast = length(game.players["p1"].zones.library)

    assert {:ok, game} = Rules.apply_action(game, cast_action(object))
    game = pass_priority_round!(game)

    assert game.stack == []

    assert [%{card_id: "malformed-trigger", zone: :battlefield}] =
             game.players["p1"].zones.battlefield

    assert length(game.players["p1"].zones.hand) == hand_count_before_cast - 1
    assert length(game.players["p1"].zones.library) == library_count_before_cast
    refute Enum.any?(game.events, &(&1.type == :triggered_ability_put_on_stack))
  end

  test "advance_until_choice/2 keeps finished games finished" do
    assert {:ok, game} = Rules.new_game(snapshot_bundle(), :commander, seats(), "seed-finished")
    finished_game = %{game | status: :finished}

    assert {:ok, ^finished_game} = Rules.advance_until_choice(finished_game, step_budget: 10)
    assert Rules.legal_actions(finished_game, "p1", "p1") == []
    assert {:error, :step_budget_exhausted} = Rules.advance_until_choice(game, step_budget: 0)
  end

  test "apply_action/2 draws cards and produces replayable events" do
    snapshot_bundle = snapshot_bundle()
    seats = seats()
    assert {:ok, game} = Rules.new_game(snapshot_bundle, :commander, seats, "seed-2")

    draw = %Action{id: "draw", player_id: "p1", type: :draw}
    assert {:error, :setup_phase_open} = Rules.apply_action(game, draw)

    setup_actions =
      Enum.map(
        ["p1", "p2", "p3", "p4"],
        &%Action{id: "keep_hand", player_id: &1, type: :keep_hand}
      )

    game = apply_actions!(game, setup_actions)

    assert {:error, :not_draw_step} = Rules.apply_action(game, draw)
    upkeep_pass_actions = pass_priority_actions(game)
    game = apply_actions!(game, upkeep_pass_actions)

    assert {:ok, drawn_game} = Rules.apply_action(game, draw)
    assert length(drawn_game.players["p1"].zones.hand) == 8
    assert length(drawn_game.players["p1"].zones.library) == 2
    assert length(Rules.view(drawn_game, "p1").players["p1"].zones.hand) == 8
    refute Map.has_key?(Rules.view(drawn_game, "p1").players["p1"].zones, :library)
    refute drawn_game.state_hash == game.state_hash
    assert List.last(drawn_game.events).type == :card_drawn
    assert is_binary(Rules.event_hash(List.last(drawn_game.events)))

    replay = Rules.replay_from_game(game, setup_actions ++ upkeep_pass_actions ++ [draw])
    assert {:ok, replayed_game} = Rules.replay(replay, snapshot_bundle)
    assert replayed_game.players["p1"].zones.hand == drawn_game.players["p1"].zones.hand
    assert replayed_game.state_hash == drawn_game.state_hash
    assert Enum.map(replayed_game.events, & &1.hash) == Enum.map(drawn_game.events, & &1.hash)

    assert {:error, :snapshot_digest_mismatch} =
             replay
             |> Map.put(:snapshot_digest, String.duplicate("0", 64))
             |> Rules.replay(snapshot_bundle)
  end

  test "apply_action/2 rejects actions from players without priority" do
    assert {:ok, game} = Rules.new_game(snapshot_bundle(), :commander, seats(), "seed-3")

    game =
      game
      |> complete_setup()
      |> advance_to_precombat_main!()
      |> put_test_hand("p1", [
        %{card_id: "bolt", name: "Lightning Bolt", metadata: target_card_metadata(:bolt)},
        %{card_id: "murder", name: "Murder", metadata: target_card_metadata(:murder)}
      ])
      |> put_test_hand("p1", [
        %{
          card_id: "counterspell",
          name: "Counterspell",
          metadata: target_card_metadata(:counterspell)
        },
        %{card_id: "divination", name: "Divination", metadata: target_card_metadata(:divination)}
      ])

    assert [] = Rules.legal_actions(game, "p2", "p2")

    assert {:error, :not_priority_player} =
             Rules.apply_action(game, %Action{
               id: "pass_priority",
               player_id: "p2",
               type: :pass_priority
             })

    assert {:error, :not_priority_player} =
             Rules.apply_action(game, %Action{id: "draw", player_id: "p2", type: :draw})
  end

  test "apply_legal_action/5 applies only current player-viewer legal action IDs" do
    assert {:ok, game} =
             Rules.new_game(snapshot_bundle(), :commander, seats(), "seed-safe-action")

    assert {:error, :unauthorized_viewer} =
             Rules.apply_legal_action(game, "p1", "p2", "keep_hand", game.state_hash)

    assert {:error, :illegal_action_id} =
             Rules.apply_legal_action(game, "p1", "p1", "forged_action", game.state_hash)

    assert {:error, :illegal_action_id} =
             Rules.apply_legal_action(game, "p2", "p2", "keep_hand", game.state_hash)

    assert {:ok, game} = Rules.apply_legal_action(game, "p1", "p1", "keep_hand", game.state_hash)

    assert {:error, :illegal_action_id} =
             Rules.apply_legal_action(game, "p1", "p1", "keep_hand", game.state_hash)

    assert {:ok, _game} =
             Rules.apply_legal_action(game, "p2", {:player, "p2"}, "keep_hand", game.state_hash)
  end

  test "apply_legal_action/5 rejects stale action IDs after state changes" do
    assert {:ok, game} =
             Rules.new_game(snapshot_bundle(), :commander, seats(), "seed-stale-action")

    stale_state_hash =
      game
      |> complete_setup()
      |> Map.fetch!(:state_hash)

    game =
      game
      |> complete_setup()
      |> advance_upkeep_to_draw!()

    assert [%Action{id: "draw"}] = Rules.legal_actions(game, "p1", "p1")
    assert {:ok, game} = Rules.apply_legal_action(game, "p1", "p1", "draw", game.state_hash)

    assert {:error, :stale_game_state} =
             Rules.apply_legal_action(game, "p1", "p1", "pass_priority", stale_state_hash)

    assert {:error, :illegal_action_id} =
             Rules.apply_legal_action(game, "p1", "p1", "draw", game.state_hash)

    assert {:ok, _game} =
             Rules.apply_legal_action(game, "p1", "p1", "pass_priority", game.state_hash)
  end

  test "apply_legal_action/5 prevents caller args from overriding legal action identity" do
    assert {:ok, game} =
             Rules.new_game(
               capability_snapshot_bundle(),
               Format.commander(),
               divination_seats(),
               "seed-safe-cast"
             )

    game =
      game
      |> complete_setup()
      |> advance_to_precombat_main!()
      |> put_test_hand("p1", [
        %{card_id: "divination", name: "Divination", metadata: target_card_metadata(:divination)},
        %{card_id: "divination", name: "Divination", metadata: target_card_metadata(:divination)}
      ])

    [first_cast, second_cast | _rest] =
      game
      |> Rules.legal_actions("p1", "p1")
      |> Enum.filter(&(&1.type == :cast_spell))

    assert first_cast.args.source_zone == :hand
    assert second_cast.args.source_zone == :hand
    assert Rules.legal_actions(game, "p1", "p2") == []

    assert {:error, :engine_bound_action_arg} =
             Rules.apply_legal_action(game, "p1", "p1", first_cast.id, game.state_hash, %{
               object_id: second_cast.args.object_id
             })

    assert {:error, :engine_bound_action_arg} =
             Rules.apply_legal_action(game, "p1", "p1", first_cast.id, game.state_hash, %{
               "object_id" => second_cast.args.object_id
             })

    assert {:error, :unexpected_action_args} =
             Rules.apply_legal_action(game, "p1", "p1", first_cast.id, game.state_hash, %{
               target_id: "p2"
             })

    assert {:error, :unexpected_action_args} =
             Rules.apply_legal_action(game, "p1", "p1", first_cast.id, game.state_hash, %{
               costs: [],
               payment: :manual
             })

    assert {:ok, _game} =
             Rules.apply_legal_action(game, "p1", "p1", first_cast.id, game.state_hash)
  end

  test "new_game/4 uses Commander life defaults and stable action ordering" do
    seats =
      four_player_seats_with_libraries([
        ["island", "plains", "swamp", "forest", "mountain", "wastes", "tower", "sol-ring"],
        [],
        [],
        []
      ])

    assert {:ok, game} = Rules.new_game(snapshot_bundle(), :commander, seats, "seed-4")

    assert game.players["p1"].life == 40
    assert Enum.map(Rules.legal_actions(game, "p1", "p1"), & &1.id) == ["keep_hand", "mulligan"]
    game = complete_setup(game)
    assert Enum.map(Rules.legal_actions(game, "p1", "p1"), & &1.id) == ["pass_priority"]

    game = advance_upkeep_to_draw!(game)
    assert Enum.map(Rules.legal_actions(game, "p1", "p1"), & &1.id) == ["draw"]

    assert {:ok, drawn_game} =
             Rules.apply_action(game, %Action{id: "draw", player_id: "p1", type: :draw})

    assert Enum.map(Rules.legal_actions(drawn_game, "p1", "p1"), & &1.id) == ["pass_priority"]
  end

  test "empty-stack priority advances through draw step and into the next turn" do
    seats =
      four_player_seats_with_libraries([
        ["island", "plains", "swamp", "forest", "mountain", "wastes", "tower", "sol-ring"],
        ["forest", "plains", "swamp", "mountain", "island", "forest-2", "plains-2", "swamp-2"],
        [],
        []
      ])

    assert {:ok, game} = Rules.new_game(snapshot_bundle(), :commander, seats, "seed-turn")
    game = complete_setup(game)

    assert game.turn == %{number: 1, phase: :beginning, step: :upkeep}
    assert Enum.map(Rules.legal_actions(game, "p1", "p1"), & &1.id) == ["pass_priority"]

    game = advance_upkeep_to_draw!(game)
    assert game.turn == %{number: 1, phase: :beginning, step: :draw, draw_step_drawn?: false}
    assert game.priority_player_id == "p1"
    assert Enum.map(Rules.legal_actions(game, "p1", "p1"), & &1.id) == ["draw"]

    assert {:error, :draw_step_pending} =
             Rules.apply_action(game, %Action{
               id: "pass_priority",
               player_id: "p1",
               type: :pass_priority
             })

    assert {:ok, game} =
             Rules.apply_action(game, %Action{id: "draw", player_id: "p1", type: :draw})

    assert game.turn.draw_step_drawn?
    assert Enum.map(Rules.legal_actions(game, "p1", "p1"), & &1.id) == ["pass_priority"]

    game = pass_priority_round!(game)
    assert game.turn == %{number: 1, phase: :main, step: :precombat_main}
    assert game.priority_player_id == "p1"

    game = pass_priority_round!(game)
    assert game.turn == %{number: 1, phase: :combat, step: :beginning_of_combat}

    game = pass_priority_round!(game)
    assert game.combat.phase == :declare_attackers

    assert {:error, :combat_declaration_pending} =
             Rules.apply_action(game, %Action{
               id: "pass_priority",
               player_id: "p1",
               type: :pass_priority
             })

    assert {:ok, game} = Rules.declare_attackers(game, "p1", [])
    assert {:ok, game} = Rules.assign_combat_damage(game)

    game =
      game
      |> pass_priority_round!()
      |> pass_priority_round!()
      |> pass_priority_round!()

    assert game.turn == %{number: 2, phase: :beginning, step: :upkeep}
    assert game.active_player_id == "p2"
    assert game.priority_player_id == "p2"
    assert Enum.map(Rules.legal_actions(game, "p2", "p2"), & &1.id) == ["pass_priority"]
  end

  test "new_game/4 rejects Commander seats that duplicate commanders in libraries" do
    invalid_seats =
      four_player_seats_with_libraries([
        ["island", "niv"],
        ["forest"],
        [],
        []
      ])

    assert {:error, {:commander_in_library, "p1", "niv"}} =
             Rules.new_game(snapshot_bundle(), :commander, invalid_seats, "seed-5")
  end

  test "priority passes move around APNAP order and resolve stack LIFO" do
    seats = [
      %{
        player_id: "p1",
        library: [
          %{
            card_id: "opt",
            name: "Opt",
            metadata: %{castable?: true, card_types: ["Instant"]}
          }
        ],
        commanders: ["niv"]
      },
      %{player_id: "p2", library: ["forest"], commanders: ["tymna"]},
      %{player_id: "p3", library: [], commanders: []},
      %{player_id: "p4", library: [], commanders: []}
    ]

    assert {:ok, game} = Rules.new_game(snapshot_bundle(), :commander, seats, "seed-6")
    game = complete_setup(game)
    assert Rules.apnap_order(game) == ["p1", "p2", "p3", "p4"]

    [cast, pass] = Rules.legal_actions(game, "p1", "p1")
    assert cast.type == :cast_spell
    assert {:ok, game} = Rules.apply_action(game, cast)
    assert length(game.stack) == 1

    assert {:ok, game} = Rules.apply_action(game, pass)
    assert game.priority_player_id == "p2"
    assert game.state_hash == Game.state_hash(game)

    assert {:ok, game} =
             Rules.apply_action(game, %Action{
               id: "pass_priority",
               player_id: "p2",
               type: :pass_priority
             })

    assert game.priority_player_id == "p3"
    assert game.state_hash == Game.state_hash(game)
    assert length(game.stack) == 1

    assert {:ok, game} =
             Rules.apply_action(game, %Action{
               id: "pass_priority",
               player_id: "p3",
               type: :pass_priority
             })

    assert game.priority_player_id == "p4"
    assert length(game.stack) == 1

    assert {:ok, game} =
             Rules.apply_action(game, %Action{
               id: "pass_priority",
               player_id: "p4",
               type: :pass_priority
             })

    assert game.priority_player_id == "p1"
    assert game.stack == []
    assert game.state_hash == Game.state_hash(game)
    assert [%{card_id: "opt", zone: :graveyard}] = game.players["p1"].zones.graveyard
    assert List.last(game.events).type == :stack_item_resolved
  end

  test "priority passes ignore lost players and non-pass actions reset pass streaks" do
    seats =
      four_player_seats_with_libraries([
        ["island"],
        ["forest", "plains", "swamp", "mountain", "island", "forest-2", "plains-2", "swamp-2"],
        ["swamp"],
        []
      ])

    assert {:ok, game} = Rules.new_game(snapshot_bundle(), :commander, seats, "seed-8")
    game = complete_setup(game)

    assert {:ok, game} =
             Rules.apply_action(game, %Action{
               id: "pass_priority",
               player_id: "p1",
               type: :pass_priority
             })

    assert game.priority_player_id == "p2"

    [castable | hand] = game.players["p2"].zones.hand

    castable =
      %{
        castable
        | metadata:
            castable.metadata |> Map.put(:castable?, true) |> Map.put(:card_types, ["Instant"])
      }

    game = put_in(game.players["p2"].zones.hand, [castable | hand])

    assert {:ok, game} =
             Rules.apply_action(game, %Action{
               id: "cast:#{castable.id}",
               player_id: "p2",
               type: :cast_spell,
               args: %{object_id: castable.id}
             })

    assert game.priority_passes == []

    game = put_in(game.players["p3"].life, 0)
    assert {:ok, game} = Rules.check_state_based_actions(game)

    assert Rules.apnap_order(game) == ["p1", "p2", "p4"]
    assert [] = Rules.legal_actions(%{game | priority_player_id: "p3"}, "p3", "p3")

    assert {:ok, game} =
             Rules.apply_action(game, %Action{
               id: "pass_priority",
               player_id: "p2",
               type: :pass_priority
             })

    assert game.priority_player_id == "p4"
    assert game.state_hash == Game.state_hash(game)
  end

  test "state-based actions normalize priority away from lost players" do
    seats = four_player_seats_with_libraries([["island"], ["forest"], ["swamp"], []])

    assert {:ok, game} = Rules.new_game(snapshot_bundle(), :commander, seats, "seed-9")

    game =
      game
      |> put_in([Access.key!(:priority_player_id)], "p2")
      |> put_in([Access.key!(:priority_passes)], ["p1", "p2"])
      |> put_in([Access.key!(:players), "p2", Access.key!(:life)], 0)

    assert {:ok, game} = Rules.check_state_based_actions(game)

    assert game.priority_player_id == "p1"
    assert game.priority_passes == ["p1"]

    assert {:error, :not_priority_player} =
             Rules.apply_action(game, %Action{id: "draw", player_id: "p2", type: :draw})

    stale_lost_priority_game = %{game | priority_player_id: "p2"}

    assert {:error, :player_lost} =
             Rules.apply_action(stale_lost_priority_game, %Action{
               id: "draw",
               player_id: "p2",
               type: :draw
             })

    assert {:error, :player_lost} =
             Rules.apply_action(stale_lost_priority_game, %Action{
               id: "pass_priority",
               player_id: "p2",
               type: :pass_priority
             })
  end

  test "state-based actions mark zero-life players as lost" do
    assert {:ok, game} = Rules.new_game(snapshot_bundle(), :commander, seats(), "seed-7")
    game = put_in(game.players["p2"].life, 0)

    assert {:ok, checked_game} = Rules.check_state_based_actions(game)

    assert checked_game.players["p2"].lost?

    assert Enum.any?(
             checked_game.state_based_actions,
             &(&1 == %{type: :player_lost, player_id: "p2"})
           )

    assert checked_game.state_hash == Game.state_hash(checked_game)
  end

  test "state-based actions move lethally damaged and zero-toughness creatures" do
    assert {:ok, game} =
             Rules.new_game(snapshot_bundle(), :commander, seats(), "seed-creature-sba")

    game =
      game
      |> complete_setup()
      |> put_test_battlefield("p1", [
        %{card_id: "damaged-creature", metadata: %{creature?: true, power: 2, toughness: 2}},
        %{card_id: "zero-toughness", metadata: %{creature?: true, power: 1, toughness: 0}},
        %{card_id: "survivor", metadata: %{creature?: true, power: 2, toughness: 3}}
      ])
      |> update_in(
        [Access.key!(:players), "p1", Access.key!(:zones), Access.key!(:battlefield)],
        fn [damaged, zero_toughness, survivor] ->
          [%{damaged | damage: 2}, zero_toughness, %{survivor | damage: 2}]
        end
      )
      |> refresh_state_hash()

    assert {:ok, checked_game} = Rules.check_state_based_actions(game)

    assert [%{card_id: "survivor", damage: 2}] = checked_game.players["p1"].zones.battlefield

    assert [%{zone: :graveyard}] =
             Enum.filter(
               checked_game.players["p1"].zones.graveyard,
               &(&1.card_id == "damaged-creature")
             )

    assert [%{zone: :graveyard}] =
             Enum.filter(
               checked_game.players["p1"].zones.graveyard,
               &(&1.card_id == "zero-toughness")
             )

    assert %{
             type: :creature_lethal_damage,
             player_id: "p1",
             object_id: "p1:battlefield:0",
             card_id: "damaged-creature"
           } in checked_game.state_based_actions

    assert %{
             type: :creature_zero_toughness,
             player_id: "p1",
             object_id: "p1:battlefield:1",
             card_id: "zero-toughness"
           } in checked_game.state_based_actions

    assert Enum.any?(
             checked_game.events,
             &(&1.type == :state_based_action_applied and
                 &1.object_id == "p1:battlefield:0" and
                 &1.metadata.action == :creature_lethal_damage)
           )

    assert checked_game.state_hash == Game.state_hash(checked_game)

    cleanup_game =
      checked_game
      |> Map.put(:turn, %{number: 1, phase: :ending, step: :end_step})
      |> Map.put(:priority_player_id, "p1")
      |> Map.put(:priority_passes, [])
      |> refresh_state_hash()
      |> pass_priority_round!()

    assert cleanup_game.turn == %{number: 2, phase: :beginning, step: :upkeep}
    assert [%{card_id: "survivor", damage: 0}] = cleanup_game.players["p1"].zones.battlefield
  end

  test "state-based actions preserve commander replacement blockers" do
    assert {:ok, game} =
             Rules.new_game(snapshot_bundle(), :commander, seats(), "seed-commander-sba")

    game =
      game
      |> put_test_battlefield("p1", [
        %{
          card_id: "niv",
          commander_designation_id: "p1:commander:0",
          metadata: %{creature?: true, power: 2, toughness: 2}
        },
        %{
          card_id: "damaged-creature",
          metadata: %{creature?: true, power: 2, toughness: 2}
        }
      ])
      |> update_in(
        [Access.key!(:players), "p1", Access.key!(:zones), Access.key!(:battlefield)],
        fn [commander, creature] -> [%{commander | damage: 2}, %{creature | damage: 2}] end
      )
      |> refresh_state_hash()

    assert {:error, {:commander_replacement_required, "p1:commander:0"}} =
             Rules.check_state_based_actions(game)

    assert [
             %{card_id: "niv", zone: :battlefield, damage: 2},
             %{card_id: "damaged-creature", zone: :battlefield, damage: 2}
           ] =
             game.players["p1"].zones.battlefield

    assert [] = game.players["p1"].zones.graveyard
  end

  test "attach and detach object state is deterministic and public on battlefield objects" do
    assert {:ok, game} =
             Rules.new_game(snapshot_bundle(), :commander, seats(), "seed-attachment")

    game =
      game
      |> complete_setup()
      |> put_test_battlefield("p1", [
        %{
          card_id: "test-aura",
          metadata: %{attachment?: true, attachment_host: :creature}
        }
      ])
      |> put_test_battlefield("p2", [
        %{card_id: "host-creature", metadata: %{creature?: true, power: 2, toughness: 2}}
      ])

    assert {:ok, attached_game} =
             Rules.attach_object(game, "p1", "p1:battlefield:0", "p2:battlefield:0")

    assert [%{card_id: "test-aura", attached_to_id: "p2:battlefield:0"}] =
             attached_game.players["p1"].zones.battlefield

    assert [%{attached_to_id: "p2:battlefield:0"}] =
             Rules.view(attached_game, :public).players["p1"].zones.battlefield

    assert Enum.any?(
             attached_game.events,
             &(&1.type == :object_attached and
                 &1.object_id == "p1:battlefield:0" and
                 &1.metadata.attached_to_id == "p2:battlefield:0")
           )

    assert attached_game.state_hash == Game.state_hash(attached_game)

    assert {:ok, detached_game} = Rules.detach_object(attached_game, "p1", "p1:battlefield:0")

    assert [%{card_id: "test-aura", attached_to_id: nil}] =
             detached_game.players["p1"].zones.battlefield

    assert Enum.any?(
             detached_game.events,
             &(&1.type == :object_detached and
                 &1.object_id == "p1:battlefield:0" and
                 &1.metadata.reason == :manual)
           )

    assert detached_game.state_hash == Game.state_hash(detached_game)
  end

  test "attachment relations are cleared outside battlefield state" do
    seats = [
      %{
        player_id: "p1",
        library:
          List.duplicate("blank", 7) ++
            [%{card_id: "stale-library-aura", attached_to_id: "p2:battlefield:0"}],
        commanders: []
      },
      %{player_id: "p2", library: [], commanders: []},
      %{player_id: "p3", library: [], commanders: []},
      %{player_id: "p4", library: [], commanders: []}
    ]

    assert {:ok, game} =
             Rules.new_game(snapshot_bundle(), :commander, seats, "seed-attachment-zone")

    assert Enum.all?(game.players["p1"].zones.hand, &is_nil(&1.attached_to_id))
    assert Enum.all?(game.players["p1"].zones.library, &is_nil(&1.attached_to_id))

    game =
      game
      |> complete_setup()
      |> put_test_battlefield("p1", [
        %{
          card_id: "animated-aura",
          attached_to_id: "p1:battlefield:1",
          metadata: %{
            attachment?: true,
            attachment_host: :creature,
            creature?: true,
            power: 1,
            toughness: 1
          }
        },
        %{card_id: "host-creature", metadata: %{creature?: true, power: 2, toughness: 2}}
      ])
      |> update_in(
        [Access.key!(:players), "p1", Access.key!(:zones), Access.key!(:battlefield)],
        fn [attachment, host] -> [%{attachment | damage: 1}, host] end
      )
      |> refresh_state_hash()

    assert {:ok, checked_game} = Rules.check_state_based_actions(game)

    assert [%{card_id: "animated-aura", zone: :graveyard, attached_to_id: nil}] =
             Enum.filter(
               checked_game.players["p1"].zones.graveyard,
               &(&1.card_id == "animated-aura")
             )
  end

  test "permanent attachment host accepts land battlefield objects" do
    assert {:ok, game} =
             Rules.new_game(snapshot_bundle(), :commander, seats(), "seed-permanent-attachment")

    game =
      game
      |> complete_setup()
      |> put_test_battlefield("p1", [
        %{
          card_id: "test-fortification",
          metadata: %{attachment?: true, attachment_host: :permanent}
        }
      ])
      |> put_test_battlefield("p2", [
        %{card_id: "test-land", metadata: %{card_types: ["Land"], land?: true}}
      ])

    assert {:ok, attached_game} =
             Rules.attach_object(game, "p1", "p1:battlefield:0", "p2:battlefield:0")

    assert [%{card_id: "test-fortification", attached_to_id: "p2:battlefield:0"}] =
             attached_game.players["p1"].zones.battlefield
  end

  test "attach object rejects hidden-zone, illegal, unmarked, and self attachment attempts" do
    assert {:ok, game} =
             Rules.new_game(snapshot_bundle(), :commander, seats(), "seed-attachment-invalid")

    game =
      game
      |> complete_setup()
      |> put_test_battlefield("p1", [
        %{card_id: "not-attachment", metadata: %{}},
        %{card_id: "test-aura", metadata: %{attachment?: true, attachment_host: :creature}},
        %{card_id: "artifact-host", metadata: %{card_types: ["Artifact"]}}
      ])
      |> put_test_hand("p1", [
        %{card_id: "hidden-host", metadata: %{creature?: true, power: 2, toughness: 2}}
      ])

    assert {:error, :object_not_attachment} =
             Rules.attach_object(game, "p1", "p1:battlefield:0", "p1:battlefield:2")

    assert {:error, :attachment_self_reference} =
             Rules.attach_object(game, "p1", "p1:battlefield:1", "p1:battlefield:1")

    assert {:error, :attachment_host_not_found} =
             Rules.attach_object(game, "p1", "p1:battlefield:1", "p1:hand:0")

    assert {:error, :illegal_attachment_host} =
             Rules.attach_object(game, "p1", "p1:battlefield:1", "p1:battlefield:2")
  end

  test "state-based actions detach modeled attachments when their hosts leave" do
    assert {:ok, game} =
             Rules.new_game(snapshot_bundle(), :commander, seats(), "seed-attachment-sba")

    game =
      game
      |> complete_setup()
      |> put_test_battlefield("p1", [
        %{
          card_id: "test-aura",
          attached_to_id: "p1:battlefield:1",
          metadata: %{attachment?: true, attachment_host: :creature}
        },
        %{card_id: "host-creature", metadata: %{creature?: true, power: 2, toughness: 2}}
      ])
      |> update_in(
        [Access.key!(:players), "p1", Access.key!(:zones), Access.key!(:battlefield)],
        fn [attachment, host] -> [attachment, %{host | damage: 2}] end
      )
      |> refresh_state_hash()

    assert {:ok, checked_game} = Rules.check_state_based_actions(game)

    assert [%{card_id: "test-aura", attached_to_id: nil}] =
             checked_game.players["p1"].zones.battlefield

    assert [%{card_id: "host-creature", zone: :graveyard}] =
             checked_game.players["p1"].zones.graveyard

    assert %{
             type: :attachment_detached,
             player_id: "p1",
             object_id: "p1:battlefield:0",
             card_id: "test-aura",
             attached_to_id: "p1:battlefield:1",
             destination: :battlefield,
             reason: :missing_attachment_host
           } in checked_game.state_based_actions

    assert Enum.any?(
             checked_game.events,
             &(&1.type == :state_based_action_applied and
                 &1.object_id == "p1:battlefield:0" and
                 &1.metadata.action == :attachment_detached and
                 &1.metadata.reason == :missing_attachment_host)
           )

    assert checked_game.state_hash == Game.state_hash(checked_game)
  end

  test "state-based actions detach surviving attachments after player loss removes hosts" do
    assert {:ok, game} =
             Rules.new_game(snapshot_bundle(), :commander, seats(), "seed-attachment-loss")

    game =
      game
      |> complete_setup()
      |> put_test_battlefield("p1", [
        %{
          card_id: "test-aura",
          attached_to_id: "p2:battlefield:0",
          metadata: %{attachment?: true, attachment_host: :creature}
        }
      ])
      |> put_test_battlefield("p2", [
        %{card_id: "host-creature", metadata: %{creature?: true, power: 2, toughness: 2}}
      ])
      |> put_in([Access.key!(:players), "p2", Access.key!(:life)], 0)
      |> refresh_state_hash()

    assert {:ok, checked_game} = Rules.check_state_based_actions(game)

    assert checked_game.players["p2"].lost?
    assert checked_game.players["p2"].zones.battlefield == []

    assert [%{card_id: "test-aura", attached_to_id: nil}] =
             checked_game.players["p1"].zones.battlefield

    assert Enum.any?(
             checked_game.state_based_actions,
             &(&1.type == :attachment_detached and
                 &1.object_id == "p1:battlefield:0" and
                 &1.attached_to_id == "p2:battlefield:0" and
                 &1.reason == :missing_attachment_host)
           )
  end

  test "state-based actions put Aura attachments into graveyard when their hosts leave" do
    assert {:ok, game} =
             Rules.new_game(snapshot_bundle(), :commander, seats(), "seed-aura-sba-cleanup")

    game =
      game
      |> complete_setup()
      |> put_test_battlefield("p1", [
        %{
          card_id: "test-aura",
          attached_to_id: "p2:battlefield:0",
          metadata: %{
            attachment?: true,
            attachment_host: :creature,
            attachment_cleanup: :graveyard,
            effects: []
          }
        }
      ])
      |> put_test_battlefield("p2", [
        %{card_id: "host-creature", metadata: %{creature?: true, power: 2, toughness: 2}}
      ])
      |> update_in(
        [Access.key!(:players), "p2", Access.key!(:zones), Access.key!(:battlefield)],
        fn [host] -> [%{host | damage: 2}] end
      )
      |> refresh_state_hash()

    assert {:ok, checked_game} = Rules.check_state_based_actions(game)

    assert checked_game.players["p1"].zones.battlefield == []

    assert [%{card_id: "test-aura", zone: :graveyard, attached_to_id: nil}] =
             checked_game.players["p1"].zones.graveyard

    assert [%{card_id: "host-creature", zone: :graveyard}] =
             checked_game.players["p2"].zones.graveyard

    assert Enum.any?(
             checked_game.state_based_actions,
             &(&1.type == :attachment_put_into_graveyard and
                 &1.object_id == "p1:battlefield:0" and
                 &1.attached_to_id == "p2:battlefield:0" and
                 &1.destination == :graveyard and
                 &1.reason == :missing_attachment_host)
           )
  end

  test "destroy spell resolution applies attachment cleanup before priority resumes" do
    assert {:ok, game} =
             Rules.new_game(
               target_snapshot_bundle(),
               :commander,
               targeted_spell_seats(),
               "seed-attachment-destroy-sba"
             )

    game =
      game
      |> complete_setup()
      |> advance_to_precombat_main!()
      |> put_test_hand("p1", [
        %{card_id: "murder", name: "Murder", metadata: target_card_metadata(:murder)}
      ])
      |> put_test_battlefield("p2", [
        %{
          card_id: "test-aura",
          attached_to_id: "p2:battlefield:1",
          metadata: %{attachment?: true, attachment_host: :creature}
        },
        %{card_id: "host-creature", metadata: %{creature?: true, power: 2, toughness: 2}}
      ])

    assert {:ok, game} =
             Rules.apply_legal_action(
               game,
               "p1",
               "p1",
               "cast:p1:hand:0:target:p2:battlefield:1",
               game.state_hash
             )

    game = pass_priority_round!(game)

    assert [%{card_id: "test-aura", attached_to_id: nil}] =
             game.players["p2"].zones.battlefield

    assert [%{card_id: "host-creature", zone: :graveyard}] =
             Enum.filter(game.players["p2"].zones.graveyard, &(&1.card_id == "host-creature"))

    assert Enum.any?(
             game.state_based_actions,
             &(&1.type == :attachment_detached and
                 &1.object_id == "p2:battlefield:0" and
                 &1.attached_to_id == "p2:battlefield:1" and
                 &1.reason == :missing_attachment_host)
           )
  end

  test "attached continuous modifiers derive public host characteristics without mutating base state" do
    assert {:ok, game} =
             Rules.new_game(snapshot_bundle(), :commander, seats(), "seed-attached-modifier-view")

    game =
      game
      |> complete_setup()
      |> put_test_battlefield("p1", [
        %{
          card_id: "test-aura",
          metadata:
            modifier_attachment_metadata([
              attached_host_pt_modifier(2, 2),
              attached_host_keyword_modifier([:flying])
            ])
        }
      ])
      |> put_test_battlefield("p2", [
        %{card_id: "host-creature", metadata: %{creature?: true, power: 2, toughness: 3}}
      ])

    assert {:ok, attached_game} =
             Rules.attach_object(game, "p1", "p1:battlefield:0", "p2:battlefield:0")

    [base_host] = attached_game.players["p2"].zones.battlefield
    assert base_host.metadata.power == 2
    assert base_host.metadata.toughness == 3
    refute Map.has_key?(base_host.metadata, :printed_power)

    [public_host] = Rules.view(attached_game, :public).players["p2"].zones.battlefield
    assert public_host.metadata.power == 4
    assert public_host.metadata.toughness == 5
    assert public_host.metadata.printed_power == 2
    assert public_host.metadata.printed_toughness == 3
    assert public_host.metadata.keywords == [:flying]

    assert {:ok, detached_game} = Rules.detach_object(attached_game, "p1", "p1:battlefield:0")
    [detached_public_host] = Rules.view(detached_game, :public).players["p2"].zones.battlefield
    assert detached_public_host.metadata.power == 2
    assert detached_public_host.metadata.toughness == 3
    assert Map.get(detached_public_host.metadata, :keywords, []) == []
  end

  test "derived public views preserve unmodified creature metadata" do
    assert {:ok, game} =
             Rules.new_game(snapshot_bundle(), :commander, seats(), "seed-unmodified-view")

    game =
      game
      |> complete_setup()
      |> put_test_battlefield("p1", [
        %{
          card_id: "unmodified-creature",
          metadata: %{creature?: true, power: "2", toughness: "3", keywords: ["mystery"]}
        }
      ])

    [public_creature] = Rules.view(game, :public).players["p1"].zones.battlefield
    assert public_creature.metadata.power == "2"
    assert public_creature.metadata.toughness == "3"
    assert public_creature.metadata.keywords == ["mystery"]
    refute Map.has_key?(public_creature.metadata, :printed_power)
    refute Map.has_key?(public_creature.metadata, :printed_toughness)
    refute Map.has_key?(public_creature.metadata, :printed_keywords)
  end

  test "malformed runtime modifier metadata is ignored safely" do
    assert {:ok, game} =
             Rules.new_game(snapshot_bundle(), :commander, seats(), "seed-malformed-modifier")

    game =
      game
      |> complete_setup()
      |> put_test_battlefield("p1", [
        %{
          card_id: "malformed-aura",
          metadata: %{
            attachment?: true,
            attachment_host: :creature,
            effects: [
              %{
                type: :continuous_modifier,
                layer: :power_toughness,
                duration: :static,
                applies_to: :attached_host
              },
              %{
                type: :continuous_modifier,
                layer: :keyword,
                duration: :static,
                applies_to: :attached_host,
                add_keywords: [:flying],
                condition: :while_tapped
              }
            ]
          }
        },
        %{card_id: "host-creature", metadata: %{creature?: true, power: 2, toughness: 2}}
      ])

    assert {:ok, game} =
             Rules.attach_object(game, "p1", "p1:battlefield:0", "p1:battlefield:1")

    [_, public_host] = Rules.view(game, :public).players["p1"].zones.battlefield
    assert public_host.metadata.power == 2
    assert public_host.metadata.toughness == 2
    assert Map.get(public_host.metadata, :keywords, []) == []

    assert {:ok, checked_game} = Rules.check_state_based_actions(game)

    assert [%{card_id: "malformed-aura"}, %{card_id: "host-creature"}] =
             checked_game.players["p1"].zones.battlefield
  end

  test "combat damage uses attached continuous power modifiers" do
    assert {:ok, game} =
             Rules.new_game(snapshot_bundle(), :commander, combat_seats(), "seed-attached-power")

    game =
      game
      |> complete_setup()
      |> put_test_battlefield("p1", [
        %{
          card_id: "test-equipment",
          metadata: modifier_attachment_metadata([attached_host_pt_modifier(2, 0)])
        },
        %{card_id: "modified-attacker", metadata: %{creature?: true, power: 2, toughness: 2}}
      ])

    assert {:ok, game} =
             Rules.attach_object(game, "p1", "p1:battlefield:0", "p1:battlefield:1")

    assert {:ok, game} = Rules.begin_combat(game)

    assert {:ok, game} =
             Rules.declare_attackers(game, "p1", [
               %{attacker_id: "p1:battlefield:1", defending_player_id: "p2"}
             ])

    assert {:ok, game} = Rules.declare_blockers(game, "p2", [])
    assert {:ok, game} = Rules.assign_combat_damage(game)

    assert game.players["p2"].life == 36
  end

  test "attached continuous keyword modifiers affect combat legality" do
    assert {:ok, game} =
             Rules.new_game(
               snapshot_bundle(),
               :commander,
               combat_seats(),
               "seed-attached-keyword"
             )

    game =
      game
      |> complete_setup()
      |> put_test_battlefield("p1", [
        %{
          card_id: "flying-attacker",
          metadata: %{creature?: true, power: 2, toughness: 2, keywords: [:flying]}
        }
      ])
      |> put_test_battlefield("p2", [
        %{
          card_id: "test-aura",
          metadata: modifier_attachment_metadata([attached_host_keyword_modifier([:reach])])
        },
        %{card_id: "modified-blocker", metadata: %{creature?: true, power: 2, toughness: 2}}
      ])

    assert {:ok, game} = Rules.begin_combat(game)

    assert {:ok, game} =
             Rules.declare_attackers(game, "p1", [
               %{attacker_id: "p1:battlefield:0", defending_player_id: "p2"}
             ])

    assert {:error, :blocker_lacks_flying_or_reach} =
             Rules.declare_blockers(game, "p2", [
               %{blocker_id: "p2:battlefield:1", attacker_id: "p1:battlefield:0"}
             ])

    assert {:ok, game} =
             Rules.attach_object(game, "p2", "p2:battlefield:0", "p2:battlefield:1")

    assert {:ok, _game} =
             Rules.declare_blockers(game, "p2", [
               %{blocker_id: "p2:battlefield:1", attacker_id: "p1:battlefield:0"}
             ])
  end

  test "state-based actions use attached continuous toughness modifiers" do
    assert {:ok, game} =
             Rules.new_game(
               snapshot_bundle(),
               :commander,
               seats(),
               "seed-attached-zero-toughness"
             )

    game =
      game
      |> complete_setup()
      |> put_test_battlefield("p1", [
        %{
          card_id: "test-curse",
          metadata: modifier_attachment_metadata([attached_host_pt_modifier(0, -2)])
        },
        %{card_id: "host-creature", metadata: %{creature?: true, power: 2, toughness: 2}}
      ])

    assert {:ok, game} =
             Rules.attach_object(game, "p1", "p1:battlefield:0", "p1:battlefield:1")

    assert {:ok, checked_game} = Rules.check_state_based_actions(game)

    assert [%{card_id: "test-curse", attached_to_id: nil}] =
             checked_game.players["p1"].zones.battlefield

    assert [%{card_id: "host-creature", zone: :graveyard}] =
             Enum.filter(
               checked_game.players["p1"].zones.graveyard,
               &(&1.card_id == "host-creature")
             )

    assert Enum.any?(
             checked_game.state_based_actions,
             &(&1.type == :creature_zero_toughness and &1.object_id == "p1:battlefield:1")
           )

    assert Enum.any?(
             checked_game.state_based_actions,
             &(&1.type == :attachment_detached and
                 &1.object_id == "p1:battlefield:0" and
                 &1.reason == :missing_attachment_host)
           )
  end

  test "mana cost payment spends colored and generic mana deterministically" do
    pool = ManaPool.add(%ManaPool{}, %{white: 1, colorless: 2})
    cost = %Cost{white: 1, generic: 2}

    assert {:ok, paid_pool} = Cost.pay(cost, pool)
    assert ManaPool.total(paid_pool) == 0

    assert {:error, {:insufficient_mana, :blue}} =
             Cost.pay(%Cost{blue: 1}, %ManaPool{white: 1})
  end

  test "restricted mana payment requires a matching spend context" do
    pool =
      ManaPool.add(%ManaPool{}, %{
        colorless: 1,
        restricted: [
          %{
            color: "C",
            amount: 1,
            restriction: %{type: :cast_card_type, card_types: ["Artifact"]}
          }
        ]
      })

    cost = %Cost{generic: 2}

    assert {:error, {:insufficient_mana, :generic}} =
             Cost.pay(cost, pool, %{action: :cast, card_types: ["Creature"]})

    assert {:ok, paid_pool} = Cost.pay(cost, pool, %{action: :cast, card_types: ["Artifact"]})
    assert ManaPool.total(paid_pool) == 0
    assert paid_pool.restricted == []
  end

  test "main phase land play and mana activation feed payable casting" do
    assert {:ok, game} = Rules.new_game(snapshot_bundle(), :commander, seats(), "seed-mana")

    game =
      game
      |> complete_setup()
      |> advance_to_precombat_main!()
      |> put_test_hand("p1", [
        %{
          card_id: "test-island",
          name: "Test Island",
          metadata: %{
            land?: true,
            abilities: [
              %{
                type: :mana_ability,
                timing: :mana,
                cost: %{tap: true},
                produces: [%{color: "U", amount: 1}]
              }
            ]
          }
        },
        %{
          card_id: "test-spell",
          name: "Test Spell",
          metadata: %{castable?: true, mana_cost: "{U}"}
        }
      ])

    assert Enum.map(Rules.legal_actions(game, "p1", "p1"), & &1.id) == [
             "play_land:p1:hand:0",
             "pass_priority"
           ]

    assert {:ok, game} =
             Rules.apply_legal_action(
               game,
               "p1",
               "p1",
               "play_land:p1:hand:0",
               game.state_hash
             )

    assert [%{id: "p1:hand:0", tapped?: false}] = game.players["p1"].zones.battlefield

    assert Enum.map(Rules.legal_actions(game, "p1", "p1"), & &1.id) == [
             "activate_mana:p1:hand:0:0",
             "pass_priority"
           ]

    assert {:ok, game} =
             Rules.apply_legal_action(
               game,
               "p1",
               "p1",
               "activate_mana:p1:hand:0:0",
               game.state_hash
             )

    assert [%{id: "p1:hand:0", tapped?: true}] = game.players["p1"].zones.battlefield
    assert game.mana_pools["p1"].blue == 1

    assert Enum.map(Rules.legal_actions(game, "p1", "p1"), & &1.id) == [
             "cast:p1:hand:1",
             "pass_priority"
           ]

    assert %Action{
             id: "cast:p1:hand:1",
             args: %{object_id: "p1:hand:1", source_zone: :hand},
             costs: [
               %CostRequest{
                 source_zone: :hand,
                 base: %Cost{blue: 1},
                 additions: [],
                 reductions: [],
                 total: %Cost{blue: 1},
                 payment: :mana_pool,
                 payable?: true
               }
             ]
           } = Enum.find(Rules.legal_actions(game, "p1", "p1"), &(&1.id == "cast:p1:hand:1"))

    assert {:ok, game} =
             Rules.apply_legal_action(game, "p1", "p1", "cast:p1:hand:1", game.state_hash)

    assert game.mana_pools["p1"].blue == 0
    assert [%{source_object_id: "p1:hand:1"}] = game.stack
  end

  test "mana ability activation costs gate legal actions and spend before production" do
    assert {:ok, game} =
             Rules.new_game(snapshot_bundle(), :commander, seats(), "seed-activation-cost")

    game =
      game
      |> complete_setup()
      |> advance_to_precombat_main!()
      |> put_test_battlefield("p1", [
        %{
          card_id: "test-filter-rock",
          name: "Test Filter Rock",
          metadata: %{
            abilities: [
              %{
                type: :mana_ability,
                timing: :mana,
                cost: %{tap: true, mana: %{generic: 1}},
                produces: [%{color: :choice, choices: ["W", "U"], amount: 1}]
              }
            ]
          }
        }
      ])

    refute Enum.any?(Rules.legal_actions(game, "p1", "p1"), &(&1.type == :activate_mana_ability))

    assert {:error, {:insufficient_mana, :generic}} =
             Rules.apply_action(game, %Action{
               id: "activate_mana:p1:battlefield:0:0",
               player_id: "p1",
               type: :activate_mana_ability,
               args: %{object_id: "p1:battlefield:0", ability_index: 0, color: "U"}
             })

    assert [%{tapped?: false}] = game.players["p1"].zones.battlefield
    assert ManaPool.total(game.mana_pools["p1"]) == 0

    game =
      game
      |> put_in([Access.key!(:mana_pools), "p1"], %ManaPool{colorless: 1})
      |> refresh_state_hash()

    assert %Action{
             input_keys: [:color],
             costs: [
               %ActivationCostRequest{
                 type: :activation_cost,
                 object_id: "p1:battlefield:0",
                 ability_index: 0,
                 tap?: true,
                 mana: %Cost{generic: 1},
                 life: 0,
                 payment: :mana_pool,
                 payable?: true
               }
             ]
           } =
             Enum.find(
               Rules.legal_actions(game, "p1", "p1"),
               &(&1.type == :activate_mana_ability)
             )

    assert {:ok, game} =
             Rules.apply_legal_action(
               game,
               "p1",
               "p1",
               "activate_mana:p1:battlefield:0:0",
               game.state_hash,
               %{"color" => "U"}
             )

    assert [%{tapped?: true}] = game.players["p1"].zones.battlefield
    assert game.mana_pools["p1"].colorless == 0
    assert game.mana_pools["p1"].blue == 1
  end

  test "life-cost mana abilities apply life payment and state-based loss" do
    assert {:ok, game} =
             Rules.new_game(snapshot_bundle(), :commander, seats(), "seed-pain-source")

    game =
      game
      |> complete_setup()
      |> advance_to_precombat_main!()
      |> put_test_battlefield("p1", [
        %{
          card_id: "test-pain-source",
          name: "Test Pain Source",
          metadata: %{
            abilities: [
              %{
                type: :mana_ability,
                timing: :mana,
                cost: %{tap: true},
                produces: [%{color: "C", amount: 1}]
              },
              %{
                type: :mana_ability,
                timing: :mana,
                cost: %{tap: true, life: 1},
                produces: [%{color: :choice, choices: ["W", "B"], amount: 1}]
              }
            ]
          }
        }
      ])

    assert {:ok, colorless_game} =
             Rules.apply_legal_action(
               game,
               "p1",
               "p1",
               "activate_mana:p1:battlefield:0:0",
               game.state_hash
             )

    assert colorless_game.players["p1"].life == 40
    assert colorless_game.mana_pools["p1"].colorless == 1
    refute Enum.any?(colorless_game.events, &(&1.type == :life_paid))

    assert {:ok, colored_game} =
             Rules.apply_legal_action(
               game,
               "p1",
               "p1",
               "activate_mana:p1:battlefield:0:1",
               game.state_hash,
               %{color: "W"}
             )

    assert colored_game.players["p1"].life == 39
    assert colored_game.mana_pools["p1"].white == 1
    assert Enum.any?(colored_game.events, &(&1.type == :life_paid and &1.metadata.amount == 1))

    game =
      game
      |> put_in([Access.key!(:players), "p1", Access.key!(:life)], 1)
      |> refresh_state_hash()

    assert {:ok, game} =
             Rules.apply_legal_action(
               game,
               "p1",
               "p1",
               "activate_mana:p1:battlefield:0:1",
               game.state_hash,
               %{color: "B"}
             )

    assert game.players["p1"].lost?
    assert %{type: :player_lost, player_id: "p1"} in game.state_based_actions
    assert Rules.legal_actions(game, "p1", "p1") == []
  end

  test "restricted produced mana gates cast legality and payment" do
    assert {:ok, game} = Rules.new_game(snapshot_bundle(), :commander, seats(), "seed-restricted")

    game =
      game
      |> complete_setup()
      |> advance_to_precombat_main!()
      |> put_test_battlefield("p1", [
        %{
          card_id: "test-restricted-source",
          name: "Test Restricted Source",
          metadata: %{
            abilities: [
              %{
                type: :mana_ability,
                timing: :mana,
                cost: %{tap: true},
                produces: [
                  %{
                    color: "C",
                    amount: 1,
                    restriction: %{type: :cast_card_type, card_types: ["Artifact"]}
                  }
                ]
              }
            ]
          }
        }
      ])
      |> put_test_hand("p1", [
        %{
          card_id: "test-artifact",
          name: "Test Artifact",
          metadata: %{castable?: true, mana_cost: "{1}", card_types: ["Artifact"]}
        },
        %{
          card_id: "test-creature",
          name: "Test Creature",
          metadata: %{castable?: true, mana_cost: "{1}", card_types: ["Creature"]}
        }
      ])

    assert {:ok, game} =
             Rules.apply_legal_action(
               game,
               "p1",
               "p1",
               "activate_mana:p1:battlefield:0:0",
               game.state_hash
             )

    assert ManaPool.total(game.mana_pools["p1"]) == 1

    legal_action_ids = Enum.map(Rules.legal_actions(game, "p1", "p1"), & &1.id)
    assert "cast:p1:hand:0" in legal_action_ids
    refute "cast:p1:hand:1" in legal_action_ids

    artifact = Enum.find(game.players["p1"].zones.hand, &(&1.id == "p1:hand:0"))
    creature = Enum.find(game.players["p1"].zones.hand, &(&1.id == "p1:hand:1"))

    assert {:ok, %CostRequest{payable?: true}} =
             Game.casting_cost_request(game, "p1", artifact, :hand)

    assert {:ok, %CostRequest{payable?: false}} =
             Game.casting_cost_request(game, "p1", creature, :hand)

    assert {:ok, game} =
             Rules.apply_legal_action(game, "p1", "p1", "cast:p1:hand:0", game.state_hash)

    assert ManaPool.total(game.mana_pools["p1"]) == 0
    assert [%{source_object_id: "p1:hand:0"}] = game.stack
  end

  test "static artifact cost reducers gate cast legality and payment" do
    assert {:ok, game} = Rules.new_game(snapshot_bundle(), :commander, seats(), "seed-reducer")

    reducer_effect = %{
      type: :cost_reduction,
      scope: :controller_artifact_spells,
      amount: %{generic: 1}
    }

    game =
      game
      |> complete_setup()
      |> advance_to_precombat_main!()
      |> put_test_battlefield("p1", [
        %{
          card_id: "etherium-sculptor",
          name: "Etherium Sculptor",
          metadata: %{
            card_types: ["Artifact", "Creature"],
            creature?: true,
            effects: [reducer_effect],
            power: 1,
            toughness: 2
          }
        }
      ])
      |> put_test_battlefield("p2", [
        %{
          card_id: "opponent-sculptor",
          name: "Opponent Sculptor",
          metadata: %{effects: [reducer_effect]}
        }
      ])
      |> put_test_hand("p1", [
        %{
          card_id: "test-artifact",
          name: "Test Artifact",
          metadata: %{castable?: true, mana_cost: "{3}", card_types: ["Artifact"]}
        },
        %{
          card_id: "test-creature",
          name: "Test Creature",
          metadata: %{castable?: true, mana_cost: "{3}", card_types: ["Creature"]}
        }
      ])
      |> put_in([Access.key!(:mana_pools), "p1"], ManaPool.add(%ManaPool{}, %{colorless: 2}))

    legal_action_ids = Enum.map(Rules.legal_actions(game, "p1", "p1"), & &1.id)
    assert "cast:p1:hand:0" in legal_action_ids
    refute "cast:p1:hand:1" in legal_action_ids

    artifact = Enum.find(game.players["p1"].zones.hand, &(&1.id == "p1:hand:0"))
    creature = Enum.find(game.players["p1"].zones.hand, &(&1.id == "p1:hand:1"))

    assert {:ok,
            %CostRequest{
              base: %Cost{generic: 3},
              reductions: [
                %{
                  type: :cost_reduction,
                  scope: :controller_artifact_spells,
                  source_object_id: "p1:battlefield:0",
                  source_card_id: "etherium-sculptor",
                  generic: 1
                }
              ],
              total: %Cost{generic: 2},
              payable?: true
            }} = Game.casting_cost_request(game, "p1", artifact, :hand)

    assert {:ok,
            %CostRequest{
              base: %Cost{generic: 3},
              reductions: [],
              total: %Cost{generic: 3},
              payable?: false
            }} = Game.casting_cost_request(game, "p1", creature, :hand)

    assert {:ok, game} =
             Rules.apply_legal_action(game, "p1", "p1", "cast:p1:hand:0", game.state_hash)

    assert ManaPool.total(game.mana_pools["p1"]) == 0
    assert [%{source_object_id: "p1:hand:0"}] = game.stack
  end

  test "static Aura cost reducers gate cast legality and payment" do
    assert {:ok, game} =
             Rules.new_game(snapshot_bundle(), :commander, seats(), "seed-aura-reducer")

    reducer_effect = %{
      type: :cost_reduction,
      scope: :controller_aura_spells,
      amount: %{generic: 1}
    }

    game =
      game
      |> complete_setup()
      |> advance_to_precombat_main!()
      |> put_test_battlefield("p1", [
        %{
          card_id: "transcendent-envoy",
          name: "Transcendent Envoy",
          metadata: %{
            card_types: ["Enchantment", "Creature"],
            creature?: true,
            effects: [reducer_effect],
            power: 1,
            toughness: 2
          }
        }
      ])
      |> put_test_battlefield("p2", [
        %{
          card_id: "opponent-envoy",
          name: "Opponent Envoy",
          metadata: %{effects: [reducer_effect]}
        }
      ])
      |> put_test_hand("p1", [
        %{
          card_id: "test-aura",
          name: "Test Aura",
          metadata: %{
            castable?: true,
            mana_cost: "{3}",
            card_types: ["Enchantment"],
            subtypes: ["Aura"]
          }
        },
        %{
          card_id: "test-enchantment",
          name: "Test Enchantment",
          metadata: %{castable?: true, mana_cost: "{3}", card_types: ["Enchantment"]}
        },
        %{
          card_id: "test-artifact",
          name: "Test Artifact",
          metadata: %{castable?: true, mana_cost: "{3}", card_types: ["Artifact"]}
        }
      ])
      |> put_in([Access.key!(:mana_pools), "p1"], ManaPool.add(%ManaPool{}, %{colorless: 2}))

    legal_action_ids = Enum.map(Rules.legal_actions(game, "p1", "p1"), & &1.id)
    assert "cast:p1:hand:0" in legal_action_ids
    refute "cast:p1:hand:1" in legal_action_ids
    refute "cast:p1:hand:2" in legal_action_ids

    aura = Enum.find(game.players["p1"].zones.hand, &(&1.id == "p1:hand:0"))
    enchantment = Enum.find(game.players["p1"].zones.hand, &(&1.id == "p1:hand:1"))
    artifact = Enum.find(game.players["p1"].zones.hand, &(&1.id == "p1:hand:2"))

    assert {:ok,
            %CostRequest{
              base: %Cost{generic: 3},
              reductions: [
                %{
                  type: :cost_reduction,
                  scope: :controller_aura_spells,
                  source_object_id: "p1:battlefield:0",
                  source_card_id: "transcendent-envoy",
                  generic: 1
                }
              ],
              total: %Cost{generic: 2},
              payable?: true
            }} = Game.casting_cost_request(game, "p1", aura, :hand)

    assert {:ok,
            %CostRequest{
              base: %Cost{generic: 3},
              reductions: [],
              total: %Cost{generic: 3},
              payable?: false
            }} = Game.casting_cost_request(game, "p1", enchantment, :hand)

    assert {:ok,
            %CostRequest{
              base: %Cost{generic: 3},
              reductions: [],
              total: %Cost{generic: 3},
              payable?: false
            }} = Game.casting_cost_request(game, "p1", artifact, :hand)

    assert {:ok, game} =
             Rules.apply_legal_action(game, "p1", "p1", "cast:p1:hand:0", game.state_hash)

    assert ManaPool.total(game.mana_pools["p1"]) == 0
    assert [%{source_object_id: "p1:hand:0"}] = game.stack
  end

  test "capability-derived Enthusiastic Mechanaut flies and reduces artifact spells" do
    assert {:ok, game} =
             Rules.new_game(
               enthusiastic_mechanaut_snapshot_bundle(),
               :commander,
               enthusiastic_mechanaut_seats(),
               "seed-enthusiastic-mechanaut"
             )

    game =
      game
      |> complete_setup()
      |> advance_to_precombat_main!()
      |> put_in([Access.key!(:mana_pools), "p1"], %ManaPool{blue: 1, red: 1})
      |> refresh_state_hash()

    assert %Action{id: cast_id} =
             Enum.find(Rules.legal_actions(game, "p1", "p1"), &(&1.type == :cast_spell))

    assert {:ok, game} =
             Rules.apply_legal_action(game, "p1", "p1", cast_id, game.state_hash)

    game = pass_priority_round!(game)

    assert [
             %{
               card_id: "enthusiastic-mechanaut",
               metadata: %{
                 abilities: [%{type: :keyword_ability, keyword: :flying}],
                 capability: %{name: "Enthusiastic Mechanaut"},
                 creature?: true,
                 effects: [
                   %{type: :creature_characteristics, power: "2", toughness: "2"},
                   %{
                     type: :cost_reduction,
                     scope: :controller_artifact_spells,
                     amount: %{generic: 1}
                   }
                 ],
                 keywords: [:flying],
                 power: "2",
                 toughness: "2"
               }
             }
           ] = game.players["p1"].zones.battlefield

    refute Enum.any?(game.events, &(&1.type == :capability_effect_deferred))

    game =
      game
      |> put_test_hand("p1", [
        %{
          card_id: "test-artifact",
          name: "Test Artifact",
          metadata: %{castable?: true, mana_cost: "{2}", card_types: ["Artifact"]}
        },
        %{
          card_id: "test-creature",
          name: "Test Creature",
          metadata: %{castable?: true, mana_cost: "{2}", card_types: ["Creature"]}
        }
      ])
      |> put_in([Access.key!(:mana_pools), "p1"], %ManaPool{colorless: 1})
      |> refresh_state_hash()

    legal_action_ids = Enum.map(Rules.legal_actions(game, "p1", "p1"), & &1.id)
    assert "cast:p1:hand:0" in legal_action_ids
    refute "cast:p1:hand:1" in legal_action_ids

    artifact = Enum.find(game.players["p1"].zones.hand, &(&1.id == "p1:hand:0"))
    creature = Enum.find(game.players["p1"].zones.hand, &(&1.id == "p1:hand:1"))

    assert {:ok,
            %CostRequest{
              reductions: [
                %{
                  type: :cost_reduction,
                  scope: :controller_artifact_spells,
                  source_object_id: "p1:library:0",
                  source_card_id: "enthusiastic-mechanaut",
                  generic: 1
                }
              ],
              total: %Cost{generic: 1},
              payable?: true
            }} = Game.casting_cost_request(game, "p1", artifact, :hand)

    assert {:ok,
            %CostRequest{
              reductions: [],
              total: %Cost{generic: 2},
              payable?: false
            }} = Game.casting_cost_request(game, "p1", creature, :hand)
  end

  test "capability-derived Transcendent Envoy flies and reduces Aura spells" do
    assert {:ok, game} =
             Rules.new_game(
               transcendent_envoy_snapshot_bundle(),
               :commander,
               transcendent_envoy_seats(),
               "seed-transcendent-envoy"
             )

    game =
      game
      |> complete_setup()
      |> advance_to_precombat_main!()
      |> put_in([Access.key!(:mana_pools), "p1"], %ManaPool{white: 1, colorless: 1})
      |> refresh_state_hash()

    assert %Action{id: cast_id} =
             Enum.find(Rules.legal_actions(game, "p1", "p1"), &(&1.type == :cast_spell))

    assert {:ok, game} =
             Rules.apply_legal_action(game, "p1", "p1", cast_id, game.state_hash)

    game = pass_priority_round!(game)

    assert [
             %{
               card_id: "transcendent-envoy",
               metadata: %{
                 abilities: [%{type: :keyword_ability, keyword: :flying}],
                 capability: %{name: "Transcendent Envoy"},
                 creature?: true,
                 effects: [
                   %{type: :creature_characteristics, power: "1", toughness: "2"},
                   %{
                     type: :cost_reduction,
                     scope: :controller_aura_spells,
                     amount: %{generic: 1}
                   }
                 ],
                 keywords: [:flying],
                 power: "1",
                 toughness: "2"
               }
             }
           ] = game.players["p1"].zones.battlefield

    refute Enum.any?(game.events, &(&1.type == :capability_effect_deferred))

    game =
      game
      |> put_player_card_in_hand("p1", "simple-aura")
      |> put_in([Access.key!(:mana_pools), "p1"], %ManaPool{colorless: 1})
      |> refresh_state_hash()

    aura = Enum.find(game.players["p1"].zones.hand, &(&1.card_id == "simple-aura"))

    assert %{
             metadata: %{
               capability: %{name: "Simple Aura"},
               card_types: ["Enchantment"],
               subtypes: ["Aura"],
               effects: [
                 %{type: :attachment, target: :creature},
                 %{type: :continuous_modifier, layer: :power_toughness},
                 %{type: :continuous_modifier, layer: :keyword, add_keywords: [:flying]}
               ]
             }
           } = aura

    legal_action_ids = Enum.map(Rules.legal_actions(game, "p1", "p1"), & &1.id)
    assert Enum.any?(legal_action_ids, &String.starts_with?(&1, "cast:#{aura.id}:target:"))

    assert {:ok,
            %CostRequest{
              reductions: [
                %{
                  type: :cost_reduction,
                  scope: :controller_aura_spells,
                  source_card_id: "transcendent-envoy",
                  generic: 1
                }
              ],
              total: %Cost{generic: 1},
              payable?: true
            }} = Game.casting_cost_request(game, "p1", aura, :hand)
  end

  test "mana pools clear on step advancement" do
    assert {:ok, game} = Rules.new_game(snapshot_bundle(), :commander, seats(), "seed-pool-clear")

    game =
      game
      |> complete_setup()
      |> advance_to_precombat_main!()
      |> put_test_battlefield("p1", [
        %{
          card_id: "test-rock",
          name: "Test Rock",
          metadata: %{
            abilities: [
              %{
                type: :mana_ability,
                timing: :mana,
                cost: %{tap: true},
                produces: [%{color: "C", amount: 2}]
              }
            ]
          }
        }
      ])

    assert {:ok, game} =
             Rules.apply_legal_action(
               game,
               "p1",
               "p1",
               "activate_mana:p1:battlefield:0:0",
               game.state_hash
             )

    assert game.mana_pools["p1"].colorless == 2

    game = pass_priority_round!(game)

    assert game.turn == %{number: 1, phase: :combat, step: :beginning_of_combat}
    assert ManaPool.total(game.mana_pools["p1"]) == 0
  end

  test "capability-derived basic lands tap for mana once in the current turn" do
    assert {:ok, game} =
             Rules.new_game(
               basic_land_snapshot_bundle(),
               :commander,
               basic_land_seats(),
               "seed-island"
             )

    game = complete_setup(game)

    assert Enum.map(Rules.legal_actions(game, "p1", "p1"), & &1.id) == [
             "activate_mana:p1:battlefield:0:0",
             "pass_priority"
           ]

    assert {:ok, game} =
             Rules.apply_legal_action(
               game,
               "p1",
               "p1",
               "activate_mana:p1:battlefield:0:0",
               game.state_hash
             )

    assert game.mana_pools["p1"].blue == 1
    assert [%{id: "p1:battlefield:0", tapped?: true}] = game.players["p1"].zones.battlefield
    assert Enum.map(Rules.legal_actions(game, "p1", "p1"), & &1.id) == ["pass_priority"]

    assert {:error, :object_tapped} =
             Rules.apply_action(game, %Action{
               id: "activate_mana:p1:battlefield:0:0",
               player_id: "p1",
               type: :activate_mana_ability,
               args: %{object_id: "p1:battlefield:0", ability_index: 0}
             })
  end

  test "lands with entered-tapped metadata enter tapped and cannot activate immediately" do
    assert {:ok, game} = Rules.new_game(snapshot_bundle(), :commander, seats(), "seed-etb-tapped")

    game =
      game
      |> complete_setup()
      |> advance_to_precombat_main!()
      |> put_test_hand("p1", [
        %{
          card_id: "test-tapped-land",
          name: "Test Tapped Land",
          metadata: %{
            land?: true,
            enters_tapped?: true,
            abilities: [
              %{
                type: :mana_ability,
                timing: :mana,
                cost: %{tap: true},
                produces: [%{color: "U", amount: 1}]
              }
            ]
          }
        }
      ])

    assert {:ok, game} =
             Rules.apply_legal_action(
               game,
               "p1",
               "p1",
               "play_land:p1:hand:0",
               game.state_hash
             )

    assert [%{id: "p1:hand:0", tapped?: true}] = game.players["p1"].zones.battlefield
    assert Enum.map(Rules.legal_actions(game, "p1", "p1"), & &1.id) == ["pass_priority"]

    assert {:error, :object_tapped} =
             Rules.apply_action(game, %Action{
               id: "activate_mana:p1:hand:0:0",
               player_id: "p1",
               type: :activate_mana_ability,
               args: %{object_id: "p1:hand:0", ability_index: 0}
             })
  end

  test "capability-derived Haunted Mire enters tapped and later produces selected mana" do
    assert {:ok, game} =
             Rules.new_game(
               haunted_mire_snapshot_bundle(),
               :commander,
               haunted_mire_seats(),
               "seed-haunted-mire"
             )

    game =
      game
      |> complete_setup()
      |> advance_to_precombat_main!()
      |> put_player_card_in_hand("p1", "haunted-mire")

    haunted_hand_id = hand_object_id(game, "p1", "haunted-mire")

    assert %Action{id: play_land_id, type: :play_land} =
             Enum.find(
               Rules.legal_actions(game, "p1", "p1"),
               &(&1.id == "play_land:#{haunted_hand_id}")
             )

    assert {:ok, game} =
             Rules.apply_legal_action(game, "p1", "p1", play_land_id, game.state_hash)

    assert [
             %{
               card_id: "haunted-mire",
               id: haunted_mire_id,
               tapped?: true,
               metadata: %{
                 effects: [%{type: :enters_tapped}],
                 land?: true
               }
             }
           ] = game.players["p1"].zones.battlefield

    refute Enum.any?(Rules.legal_actions(game, "p1", "p1"), &(&1.type == :activate_mana_ability))

    assert {:error, :object_tapped} =
             Rules.apply_action(game, %Action{
               id: "activate_mana:#{haunted_mire_id}:0",
               player_id: "p1",
               type: :activate_mana_ability,
               args: %{object_id: haunted_mire_id, ability_index: 0}
             })

    game =
      game
      |> Map.put(:turn, %{number: 1, phase: :ending, step: :end_step})
      |> Map.put(:active_player_id, "p4")
      |> Map.put(:priority_player_id, "p4")
      |> Map.put(:priority_passes, [])
      |> pass_priority_round!()

    assert game.turn == %{number: 2, phase: :beginning, step: :upkeep}
    assert game.active_player_id == "p1"
    assert [%{id: ^haunted_mire_id, tapped?: false}] = game.players["p1"].zones.battlefield

    assert %Action{
             id: activate_id,
             type: :activate_mana_ability,
             input_keys: [:color],
             inputs: [
               %ActionInput{
                 key: :color,
                 kind: :mana_color,
                 options: [:black, :green],
                 visibility: :controller
               }
             ]
           } =
             Enum.find(
               Rules.legal_actions(game, "p1", "p1"),
               &(&1.type == :activate_mana_ability)
             )

    assert {:ok, game} =
             Rules.apply_legal_action(game, "p1", "p1", activate_id, game.state_hash, %{
               color: "G"
             })

    assert game.mana_pools["p1"].green == 1
    assert [%{id: ^haunted_mire_id, tapped?: true}] = game.players["p1"].zones.battlefield
  end

  test "capability-derived selected typed duals enter tapped and later produce selected mana" do
    for {card_id, expected_options, chosen_color, mana_key} <- [
          {"sunlit-marsh", [:white, :black], "W", :white},
          {"tangled-islet", [:green, :blue], "U", :blue}
        ] do
      assert {:ok, game} =
               Rules.new_game(
                 haunted_mire_snapshot_bundle(),
                 :commander,
                 haunted_mire_seats(),
                 "seed-typed-tapped-#{card_id}"
               )

      game =
        game
        |> complete_setup()
        |> advance_to_precombat_main!()
        |> put_player_card_in_hand("p1", card_id)

      hand_id = hand_object_id(game, "p1", card_id)

      assert %Action{id: play_land_id, type: :play_land} =
               Enum.find(
                 Rules.legal_actions(game, "p1", "p1"),
                 &(&1.id == "play_land:#{hand_id}")
               )

      assert {:ok, game} =
               Rules.apply_legal_action(game, "p1", "p1", play_land_id, game.state_hash)

      assert %{
               id: land_id,
               tapped?: true,
               metadata: %{effects: [%{type: :enters_tapped}], land?: true}
             } = Enum.find(game.players["p1"].zones.battlefield, &(&1.card_id == card_id))

      refute Enum.any?(
               Rules.legal_actions(game, "p1", "p1"),
               &(&1.type == :activate_mana_ability)
             )

      refute Enum.any?(game.events, &(&1.type == :capability_effect_deferred))

      assert {:error, :object_tapped} =
               Rules.apply_action(game, %Action{
                 id: "activate_mana:#{land_id}:0",
                 player_id: "p1",
                 type: :activate_mana_ability,
                 args: %{object_id: land_id, ability_index: 0}
               })

      game =
        game
        |> Map.put(:turn, %{number: 1, phase: :ending, step: :end_step})
        |> Map.put(:active_player_id, "p4")
        |> Map.put(:priority_player_id, "p4")
        |> Map.put(:priority_passes, [])
        |> pass_priority_round!()

      assert [%{id: ^land_id, tapped?: false}] = game.players["p1"].zones.battlefield

      assert %Action{
               id: activate_id,
               type: :activate_mana_ability,
               input_keys: [:color],
               inputs: [
                 %ActionInput{
                   key: :color,
                   kind: :mana_color,
                   options: ^expected_options,
                   visibility: :controller
                 }
               ]
             } =
               Enum.find(
                 Rules.legal_actions(game, "p1", "p1"),
                 &(&1.type == :activate_mana_ability)
               )

      assert {:ok, game} =
               Rules.apply_legal_action(game, "p1", "p1", activate_id, game.state_hash, %{
                 color: chosen_color
               })

      assert Map.fetch!(game.mana_pools["p1"], mana_key) == 1
      assert [%{id: ^land_id, tapped?: true}] = game.players["p1"].zones.battlefield
    end
  end

  test "capability-derived Llanowar Wastes produces colorless without damage" do
    assert {:ok, game} =
             Rules.new_game(
               llanowar_wastes_snapshot_bundle(),
               :commander,
               llanowar_wastes_seats(),
               "seed-llanowar-wastes-colorless"
             )

    game =
      game
      |> complete_setup()
      |> advance_to_precombat_main!()
      |> put_player_card_in_hand("p1", "llanowar-wastes")

    assert %Action{id: play_land_id, type: :play_land} =
             Enum.find(Rules.legal_actions(game, "p1", "p1"), &(&1.type == :play_land))

    assert {:ok, game} =
             Rules.apply_legal_action(game, "p1", "p1", play_land_id, game.state_hash)

    assert [%{card_id: "llanowar-wastes", id: llanowar_wastes_id, tapped?: false}] =
             game.players["p1"].zones.battlefield

    assert %Action{
             id: activate_id,
             type: :activate_mana_ability,
             input_keys: [],
             inputs: []
           } =
             Enum.find(
               Rules.legal_actions(game, "p1", "p1"),
               &(&1.id == "activate_mana:#{llanowar_wastes_id}:0")
             )

    assert {:ok, game} =
             Rules.apply_legal_action(game, "p1", "p1", activate_id, game.state_hash)

    assert game.mana_pools["p1"].colorless == 1
    assert game.players["p1"].life == 40
    refute game.players["p1"].lost?
    assert [%{id: ^llanowar_wastes_id, tapped?: true}] = game.players["p1"].zones.battlefield
    refute Enum.any?(game.events, &(&1.type == :mana_ability_effect_applied))
  end

  test "capability-derived Llanowar Wastes colored mana deals controller damage" do
    assert {:ok, game} =
             Rules.new_game(
               llanowar_wastes_snapshot_bundle(),
               :commander,
               llanowar_wastes_seats(),
               "seed-llanowar-wastes-colored"
             )

    game =
      game
      |> complete_setup()
      |> advance_to_precombat_main!()
      |> put_player_card_in_hand("p1", "llanowar-wastes")

    assert %Action{id: play_land_id, type: :play_land} =
             Enum.find(Rules.legal_actions(game, "p1", "p1"), &(&1.type == :play_land))

    assert {:ok, game} =
             Rules.apply_legal_action(game, "p1", "p1", play_land_id, game.state_hash)

    assert [%{card_id: "llanowar-wastes", id: llanowar_wastes_id, tapped?: false}] =
             game.players["p1"].zones.battlefield

    assert %Action{
             id: activate_id,
             type: :activate_mana_ability,
             input_keys: [:color],
             inputs: [
               %ActionInput{
                 key: :color,
                 kind: :mana_color,
                 options: [:black, :green],
                 visibility: :controller
               }
             ]
           } =
             Enum.find(
               Rules.legal_actions(game, "p1", "p1"),
               &(&1.id == "activate_mana:#{llanowar_wastes_id}:1")
             )

    assert {:ok, game} =
             Rules.apply_legal_action(game, "p1", "p1", activate_id, game.state_hash, %{
               color: "B"
             })

    assert game.mana_pools["p1"].black == 1
    assert game.players["p1"].life == 39
    refute game.players["p1"].lost?

    assert Enum.any?(
             game.events,
             &(&1.type == :mana_ability_effect_applied and &1.metadata.effect == :damage and
                 &1.metadata.amount == 1 and &1.metadata.recipient == :controller)
           )
  end

  test "capability-derived selected pain lands preserve color-pair damage choices" do
    assert {:ok, game} =
             Rules.new_game(
               adarkar_wastes_snapshot_bundle(),
               :commander,
               adarkar_wastes_seats(),
               "seed-adarkar-wastes-colored"
             )

    game =
      game
      |> complete_setup()
      |> advance_to_precombat_main!()
      |> put_player_card_in_hand("p1", "adarkar-wastes")

    assert %Action{id: play_land_id, type: :play_land} =
             Enum.find(Rules.legal_actions(game, "p1", "p1"), &(&1.type == :play_land))

    assert {:ok, game} =
             Rules.apply_legal_action(game, "p1", "p1", play_land_id, game.state_hash)

    assert [%{card_id: "adarkar-wastes", id: adarkar_wastes_id, tapped?: false}] =
             game.players["p1"].zones.battlefield

    assert %Action{
             id: activate_id,
             type: :activate_mana_ability,
             input_keys: [:color],
             inputs: [
               %ActionInput{
                 key: :color,
                 kind: :mana_color,
                 options: [:white, :blue],
                 visibility: :controller
               }
             ]
           } =
             Enum.find(
               Rules.legal_actions(game, "p1", "p1"),
               &(&1.id == "activate_mana:#{adarkar_wastes_id}:1")
             )

    assert {:ok, game} =
             Rules.apply_legal_action(game, "p1", "p1", activate_id, game.state_hash, %{
               color: "U"
             })

    assert game.mana_pools["p1"].blue == 1
    assert game.players["p1"].life == 39
    refute game.players["p1"].lost?

    assert Enum.any?(
             game.events,
             &(&1.type == :mana_ability_effect_applied and &1.metadata.effect == :damage and
                 &1.metadata.amount == 1 and &1.metadata.recipient == :controller)
           )
  end

  test "capability-derived Llanowar Wastes damage can cause player loss" do
    assert {:ok, game} =
             Rules.new_game(
               llanowar_wastes_snapshot_bundle(),
               :commander,
               llanowar_wastes_seats(),
               "seed-llanowar-wastes-loss"
             )

    game =
      game
      |> complete_setup()
      |> advance_to_precombat_main!()
      |> put_player_card_in_hand("p1", "llanowar-wastes")

    assert %Action{id: play_land_id, type: :play_land} =
             Enum.find(Rules.legal_actions(game, "p1", "p1"), &(&1.type == :play_land))

    assert {:ok, game} =
             Rules.apply_legal_action(game, "p1", "p1", play_land_id, game.state_hash)

    game =
      game
      |> put_in([Access.key!(:players), "p1", Access.key!(:life)], 1)
      |> refresh_state_hash()

    assert [%{id: llanowar_wastes_id}] = game.players["p1"].zones.battlefield

    assert {:ok, game} =
             Rules.apply_legal_action(
               game,
               "p1",
               "p1",
               "activate_mana:#{llanowar_wastes_id}:1",
               game.state_hash,
               %{color: "G"}
             )

    assert game.mana_pools["p1"].green == 1
    assert game.players["p1"].life == 0
    assert game.players["p1"].lost?

    assert Enum.any?(
             game.events,
             &(&1.type == :state_based_action_applied and &1.player_id == "p1" and
                 &1.metadata.action == :player_lost)
           )
  end

  test "permanent spells with entered-tapped metadata resolve tapped without deferred effects" do
    assert {:ok, game} =
             Rules.new_game(snapshot_bundle(), :commander, seats(), "seed-tapped-permanent")

    game =
      game
      |> complete_setup()
      |> advance_to_precombat_main!()
      |> put_test_hand("p1", [
        %{
          card_id: "test-rock",
          name: "Test Rock",
          metadata: %{
            castable?: true,
            card_types: ["Artifact"],
            enters_tapped?: true,
            effects: [%{type: :enters_tapped}],
            abilities: [
              %{
                type: :mana_ability,
                timing: :mana,
                cost: %{tap: true},
                produces: [%{color: "C", amount: 1}]
              }
            ]
          }
        }
      ])

    assert {:ok, game} =
             Rules.apply_legal_action(game, "p1", "p1", "cast:p1:hand:0", game.state_hash)

    game = pass_priority_round!(game)

    assert [%{id: "p1:hand:0", zone: :battlefield, tapped?: true}] =
             game.players["p1"].zones.battlefield

    refute Enum.any?(game.events, &(&1.type == :capability_effect_deferred))
  end

  test "new turns untap the new active player's tapped permanents" do
    assert {:ok, game} =
             Rules.new_game(snapshot_bundle(), :commander, seats(), "seed-turn-untap")

    game =
      game
      |> complete_setup()
      |> put_test_battlefield("p1", [
        %{
          card_id: "old-active-rock",
          name: "Old Active Rock",
          tapped?: true,
          metadata: %{}
        }
      ])
      |> put_test_battlefield("p2", [
        %{
          card_id: "test-rock",
          name: "Test Rock",
          tapped?: true,
          metadata: %{
            abilities: [
              %{
                type: :mana_ability,
                timing: :mana,
                cost: %{tap: true},
                produces: [%{color: "C", amount: 1}]
              }
            ]
          }
        }
      ])
      |> Map.put(:turn, %{number: 1, phase: :ending, step: :end_step})
      |> Map.put(:active_player_id, "p1")
      |> Map.put(:priority_player_id, "p1")
      |> Map.put(:priority_passes, [])

    assert [%{tapped?: true}] = game.players["p1"].zones.battlefield
    assert [%{tapped?: true}] = game.players["p2"].zones.battlefield

    game = pass_priority_round!(game)

    assert game.turn == %{number: 2, phase: :beginning, step: :upkeep}
    assert game.active_player_id == "p2"
    assert game.priority_player_id == "p2"
    assert [%{tapped?: true}] = game.players["p1"].zones.battlefield
    assert [%{tapped?: false}] = game.players["p2"].zones.battlefield
    assert Enum.any?(game.events, &(&1.type == :permanents_untapped and &1.player_id == "p2"))
  end

  test "static artifact untap effects untap controller artifacts on other players' turns" do
    assert {:ok, game} =
             Rules.new_game(snapshot_bundle(), :commander, seats(), "seed-static-artifact-untap")

    static_untap_effect = %{
      type: :static_untap,
      scope: :controller_artifacts,
      timing: :each_other_player_untap_step
    }

    game =
      game
      |> complete_setup()
      |> put_test_battlefield("p1", [
        %{
          card_id: "unwinding-clock",
          name: "Unwinding Clock",
          tapped?: true,
          metadata: %{card_types: ["Artifact"], effects: [static_untap_effect]}
        },
        %{
          card_id: "artifact-creature",
          name: "Artifact Creature",
          tapped?: true,
          summoning_sick?: true,
          metadata: %{card_types: ["Artifact", "Creature"]}
        },
        %{
          card_id: "nonartifact-creature",
          name: "Nonartifact Creature",
          tapped?: true,
          metadata: %{card_types: ["Creature"]}
        }
      ])
      |> put_test_battlefield("p2", [
        %{
          card_id: "active-player-rock",
          name: "Active Player Rock",
          tapped?: true,
          metadata: %{card_types: ["Artifact"]}
        }
      ])
      |> Map.put(:turn, %{number: 1, phase: :ending, step: :end_step})
      |> Map.put(:active_player_id, "p1")
      |> Map.put(:priority_player_id, "p1")
      |> Map.put(:priority_passes, [])

    game = pass_priority_round!(game)

    assert game.turn == %{number: 2, phase: :beginning, step: :upkeep}
    assert game.active_player_id == "p2"

    assert [
             %{card_id: "unwinding-clock", tapped?: false},
             %{card_id: "artifact-creature", tapped?: false, summoning_sick?: true},
             %{card_id: "nonartifact-creature", tapped?: true}
           ] = game.players["p1"].zones.battlefield

    assert [%{card_id: "active-player-rock", tapped?: false}] =
             game.players["p2"].zones.battlefield

    assert Enum.any?(
             game.events,
             &(&1.type == :permanents_untapped and &1.player_id == "p1" and
                 &1.metadata == %{count: 2, reason: :static_untap, scope: :controller_artifacts})
           )

    assert Enum.any?(
             game.events,
             &(&1.type == :permanents_untapped and &1.player_id == "p2" and
                 &1.metadata == %{count: 1})
           )
  end

  test "capability-derived Unwinding Clock resolves without deferred effects and untaps artifacts" do
    assert {:ok, game} =
             Rules.new_game(
               unwinding_clock_snapshot_bundle(),
               :commander,
               unwinding_clock_seats(),
               "seed-unwinding-clock"
             )

    game =
      game
      |> complete_setup()
      |> advance_to_precombat_main!()
      |> put_in([Access.key!(:mana_pools), "p1"], %ManaPool{colorless: 4})
      |> refresh_state_hash()

    cast_action = Enum.find(Rules.legal_actions(game, "p1", "p1"), &(&1.type == :cast_spell))

    assert {:ok, game} =
             Rules.apply_legal_action(game, "p1", "p1", cast_action.id, game.state_hash)

    game = pass_priority_round!(game)

    refute Enum.any?(game.events, &(&1.type == :capability_effect_deferred))

    assert [
             %{
               card_id: "unwinding-clock",
               metadata: %{
                 capability: %{name: "Unwinding Clock"},
                 effects: [
                   %{
                     type: :static_untap,
                     scope: :controller_artifacts,
                     timing: :each_other_player_untap_step
                   }
                 ]
               }
             } = clock
           ] = game.players["p1"].zones.battlefield

    battlefield =
      [
        %{clock | tapped?: true},
        %Object{
          id: "p1:test:artifact",
          card_id: "artifact",
          owner_id: "p1",
          controller_id: "p1",
          zone: :battlefield,
          tapped?: true,
          metadata: %{card_types: ["Artifact"]}
        },
        %Object{
          id: "p1:test:creature",
          card_id: "creature",
          owner_id: "p1",
          controller_id: "p1",
          zone: :battlefield,
          tapped?: true,
          metadata: %{card_types: ["Creature"]}
        }
      ]

    game =
      game
      |> put_in(
        [Access.key!(:players), "p1", Access.key!(:zones), Access.key!(:battlefield)],
        battlefield
      )
      |> Map.put(:turn, %{number: 1, phase: :ending, step: :end_step})
      |> Map.put(:active_player_id, "p1")
      |> Map.put(:priority_player_id, "p1")
      |> Map.put(:priority_passes, [])
      |> refresh_state_hash()

    game = pass_priority_round!(game)

    assert [
             %{card_id: "unwinding-clock", tapped?: false},
             %{card_id: "artifact", tapped?: false},
             %{card_id: "creature", tapped?: true}
           ] = game.players["p1"].zones.battlefield

    assert Enum.any?(
             game.events,
             &(&1.type == :permanents_untapped and &1.player_id == "p1" and
                 &1.metadata == %{count: 2, reason: :static_untap, scope: :controller_artifacts})
           )
  end

  test "capability-derived Voltaic Key targets and untaps an artifact" do
    assert {:ok, game} =
             Rules.new_game(
               voltaic_key_snapshot_bundle(),
               :commander,
               voltaic_key_seats(),
               "seed-voltaic-key"
             )

    game =
      game
      |> complete_setup()
      |> advance_to_precombat_main!()
      |> put_player_card_on_battlefield("p1", "voltaic-key")
      |> put_player_card_on_battlefield("p1", "target-artifact", tapped?: true)
      |> put_player_card_on_battlefield("p1", "target-creature", tapped?: true)
      |> put_in([Access.key!(:mana_pools), "p1"], %ManaPool{colorless: 1})
      |> refresh_state_hash()

    voltaic_id = battlefield_object(game, "p1", "voltaic-key").id
    target_artifact_id = battlefield_object(game, "p1", "target-artifact").id
    target_creature_id = battlefield_object(game, "p1", "target-creature").id

    assert %Action{
             id: activate_id,
             type: :activate_ability,
             input_keys: [:target_object_id],
             inputs: [
               %ActionInput{
                 key: :target_object_id,
                 kind: :object_id,
                 options: options,
                 visibility: :controller
               }
             ],
             costs: [
               %ActivationCostRequest{
                 mana: %Cost{generic: 1},
                 payment: :mana_pool,
                 tap?: true
               }
             ]
           } =
             Enum.find(
               Rules.legal_actions(game, "p1", "p1"),
               &(&1.id == "activate:#{voltaic_id}:0")
             )

    option_ids = Enum.map(options, & &1.id)
    assert target_artifact_id in option_ids
    assert voltaic_id in option_ids
    refute target_creature_id in option_ids
    assert Enum.find(options, &(&1.id == target_artifact_id)).tapped? == true

    assert {:error, :target_required} =
             Rules.apply_legal_action(game, "p1", "p1", activate_id, game.state_hash)

    assert {:error, :illegal_target} =
             Rules.apply_legal_action(game, "p1", "p1", activate_id, game.state_hash, %{
               target_object_id: target_creature_id
             })

    assert {:ok, game} =
             Rules.apply_legal_action(game, "p1", "p1", activate_id, game.state_hash, %{
               "target_object_id" => target_artifact_id
             })

    assert [%{card_id: "voltaic-key", id: ^voltaic_id, tapped?: true}] =
             Enum.filter(game.players["p1"].zones.battlefield, &(&1.card_id == "voltaic-key"))

    assert [
             %{
               type: :activated_ability,
               controller_id: "p1",
               source_object_id: ^voltaic_id,
               payload: %{
                 effects: [%{type: :untap, target: :artifact}],
                 targets: [%{type: :object, id: ^target_artifact_id}]
               }
             }
           ] = game.stack

    assert [%{id: public_stack_id, targets: [%{id: ^target_artifact_id, type: :object}]}] =
             Rules.view(game, :public).stack

    assert public_stack_id == hd(game.stack).id

    game = pass_priority_round_via_legal!(game)

    assert battlefield_object(game, "p1", "target-artifact").tapped? == false
    assert battlefield_object(game, "p1", "voltaic-key").tapped? == true
    assert ManaPool.total(game.mana_pools["p1"]) == 0
    refute Enum.any?(game.events, &(&1.type == :capability_effect_deferred))

    assert Enum.any?(
             game.events,
             &(&1.type == :capability_effect_applied and &1.metadata.effect == :untap and
                 &1.metadata.target_id == target_artifact_id and &1.metadata.untapped? == true)
           )
  end

  test "capability-derived Voltaic Key handles already-untapped and illegal resolution targets" do
    assert {:ok, game} =
             Rules.new_game(
               voltaic_key_snapshot_bundle(),
               :commander,
               voltaic_key_seats(),
               "seed-voltaic-key-resolution"
             )

    game =
      game
      |> complete_setup()
      |> advance_to_precombat_main!()
      |> put_player_card_on_battlefield("p1", "voltaic-key")
      |> put_player_card_on_battlefield("p1", "target-artifact")
      |> put_in([Access.key!(:mana_pools), "p1"], %ManaPool{colorless: 2})
      |> refresh_state_hash()

    voltaic_id = battlefield_object(game, "p1", "voltaic-key").id
    target_artifact_id = battlefield_object(game, "p1", "target-artifact").id
    activate_id = "activate:#{voltaic_id}:0"

    assert {:ok, game} =
             Rules.apply_legal_action(game, "p1", "p1", activate_id, game.state_hash, %{
               target_object_id: target_artifact_id
             })

    game = pass_priority_round_via_legal!(game)

    assert Enum.any?(
             game.events,
             &(&1.type == :capability_effect_applied and &1.metadata.effect == :untap and
                 &1.metadata.target_id == target_artifact_id and &1.metadata.untapped? == false)
           )

    game =
      game
      |> put_in([Access.key!(:mana_pools), "p1"], %ManaPool{colorless: 1})
      |> update_in(
        [Access.key!(:players), "p1", Access.key!(:zones), Access.key!(:battlefield)],
        &Enum.map(&1, fn object ->
          if object.id == voltaic_id, do: %{object | tapped?: false}, else: object
        end)
      )
      |> refresh_state_hash()

    assert {:ok, game} =
             Rules.apply_legal_action(game, "p1", "p1", activate_id, game.state_hash, %{
               target_object_id: target_artifact_id
             })

    game =
      game
      |> update_in(
        [Access.key!(:players), "p1", Access.key!(:zones), Access.key!(:battlefield)],
        &Enum.map(&1, fn object ->
          if object.id == target_artifact_id do
            %{object | metadata: %{card_types: ["Creature"], type_line: "Creature"}}
          else
            object
          end
        end)
      )
      |> refresh_state_hash()

    game = pass_priority_round_via_legal!(game)

    assert Enum.any?(
             game.events,
             &(&1.type == :capability_effect_deferred and &1.metadata.effect == :untap and
                 &1.metadata.reason == :target_missing)
           )
  end

  test "sorcery speed spells and land plays require empty-stack main phase" do
    assert {:ok, game} = Rules.new_game(snapshot_bundle(), :commander, seats(), "seed-timing")

    game =
      game
      |> complete_setup()
      |> advance_to_precombat_main!()
      |> put_test_hand("p1", [
        %{card_id: "test-land", name: "Test Land", metadata: %{land?: true}},
        %{card_id: "test-sorcery", name: "Test Sorcery", metadata: %{castable?: true}},
        %{
          card_id: "test-instant",
          name: "Test Instant",
          metadata: %{castable?: true, card_types: ["Instant"]}
        },
        %{
          card_id: "test-second-sorcery",
          name: "Test Second Sorcery",
          metadata: %{castable?: true}
        }
      ])

    assert Enum.map(Rules.legal_actions(game, "p1", "p1"), & &1.id) == [
             "play_land:p1:hand:0",
             "cast:p1:hand:1",
             "cast:p1:hand:2",
             "cast:p1:hand:3",
             "pass_priority"
           ]

    assert {:ok, game} =
             Rules.apply_legal_action(game, "p1", "p1", "cast:p1:hand:1", game.state_hash)

    assert Enum.map(Rules.legal_actions(game, "p1", "p1"), & &1.id) == [
             "cast:p1:hand:2",
             "pass_priority"
           ]

    assert {:error, :stack_not_empty} =
             Rules.apply_action(game, %Action{
               id: "play_land:p1:hand:0",
               player_id: "p1",
               type: :play_land,
               args: %{object_id: "p1:hand:0"}
             })

    assert {:error, :stack_not_empty} =
             Rules.apply_action(game, %Action{
               id: "cast:p1:hand:3",
               player_id: "p1",
               type: :cast_spell,
               args: %{object_id: "p1:hand:3"}
             })

    combat_game =
      game
      |> Map.put(:stack, [])
      |> Map.put(:turn, %{number: 1, phase: :combat, step: :beginning_of_combat})
      |> Map.put(:priority_passes, [])

    assert Enum.map(Rules.legal_actions(combat_game, "p1", "p1"), & &1.id) == [
             "cast:p1:hand:2",
             "pass_priority"
           ]

    assert {:error, :not_main_phase} =
             Rules.apply_action(combat_game, %Action{
               id: "cast:p1:hand:3",
               player_id: "p1",
               type: :cast_spell,
               args: %{object_id: "p1:hand:3"}
             })
  end

  test "commander identity mana choices are validated" do
    assert {:ok, game} =
             Rules.new_game(snapshot_bundle(), :commander, seats(), "seed-color-choice")

    game =
      game
      |> complete_setup()
      |> advance_to_precombat_main!()
      |> put_test_command("p1", [
        %{
          card_id: "test-commander",
          name: "Test Commander",
          commander_designation_id: "p1:commander:0",
          metadata: %{color_identity: ["U", "R"]}
        }
      ])
      |> put_test_battlefield("p1", [
        %{
          card_id: "test-signet",
          name: "Test Signet",
          metadata: %{
            abilities: [
              %{
                type: :mana_ability,
                timing: :mana,
                cost: %{tap: true},
                produces: [%{color: :commander_identity_choice, amount: 1}]
              }
            ]
          }
        }
      ])

    action =
      Enum.find(Rules.legal_actions(game, "p1", "p1"), &(&1.type == :activate_mana_ability))

    assert %Action{
             id: "activate_mana:p1:battlefield:0:0",
             input_keys: [:color],
             inputs: [
               %ActionInput{
                 key: :color,
                 kind: :mana_color,
                 required?: true,
                 options: [:blue, :red],
                 visibility: :controller
               }
             ]
           } = action

    assert {:error, :mana_color_choice_required} =
             Rules.apply_legal_action(
               game,
               "p1",
               "p1",
               "activate_mana:p1:battlefield:0:0",
               game.state_hash
             )

    assert {:error, :mana_color_not_in_commander_identity} =
             Rules.apply_legal_action(
               game,
               "p1",
               "p1",
               "activate_mana:p1:battlefield:0:0",
               game.state_hash,
               %{color: "G"}
             )

    assert {:error, :invalid_mana_color} =
             Rules.apply_legal_action(
               game,
               "p1",
               "p1",
               "activate_mana:p1:battlefield:0:0",
               game.state_hash,
               %{color: "purple"}
             )

    assert {:ok, game} =
             Rules.apply_legal_action(
               game,
               "p1",
               "p1",
               "activate_mana:p1:battlefield:0:0",
               game.state_hash,
               %{"color" => "U"}
             )

    assert game.mana_pools["p1"].blue == 1
    assert [%{id: "p1:battlefield:0", tapped?: true}] = game.players["p1"].zones.battlefield
  end

  test "finite mana color choices produce exactly one selected color" do
    assert {:ok, game} =
             Rules.new_game(snapshot_bundle(), :commander, seats(), "seed-finite-color-choice")

    game =
      game
      |> complete_setup()
      |> advance_to_precombat_main!()
      |> put_test_battlefield("p1", [
        %{
          card_id: "test-dual",
          name: "Test Dual",
          metadata: %{
            abilities: [
              %{
                type: :mana_ability,
                timing: :mana,
                cost: %{tap: true},
                produces: [%{color: :choice, choices: ["W", "U"], amount: 1}]
              }
            ]
          }
        }
      ])

    action =
      Enum.find(Rules.legal_actions(game, "p1", "p1"), &(&1.type == :activate_mana_ability))

    assert %Action{
             id: "activate_mana:p1:battlefield:0:0",
             input_keys: [:color],
             inputs: [
               %ActionInput{
                 key: :color,
                 kind: :mana_color,
                 options: [:white, :blue],
                 visibility: :controller
               }
             ]
           } = action

    assert {:error, :mana_color_choice_required} =
             Rules.apply_legal_action(
               game,
               "p1",
               "p1",
               "activate_mana:p1:battlefield:0:0",
               game.state_hash
             )

    assert {:error, :mana_color_not_in_choices} =
             Rules.apply_legal_action(
               game,
               "p1",
               "p1",
               "activate_mana:p1:battlefield:0:0",
               game.state_hash,
               %{color: "G"}
             )

    assert {:ok, game} =
             Rules.apply_legal_action(
               game,
               "p1",
               "p1",
               "activate_mana:p1:battlefield:0:0",
               game.state_hash,
               %{"color" => "U"}
             )

    assert game.mana_pools["p1"].white == 0
    assert game.mana_pools["p1"].blue == 1
    assert [%{id: "p1:battlefield:0", tapped?: true}] = game.players["p1"].zones.battlefield
  end

  test "opponent-land mana choices derive colors from supported opponent lands" do
    assert {:ok, game} =
             Rules.new_game(
               opponent_land_mana_source_snapshot_bundle(),
               :commander,
               opponent_land_mana_source_seats(),
               "seed-opponent-land-choice"
             )

    game =
      game
      |> complete_setup()
      |> advance_to_precombat_main!()
      |> put_test_battlefield("p1", [
        %{
          card_id: "controller-forest",
          name: "Controller Forest",
          metadata: %{
            card_types: ["Land"],
            abilities: [
              %{
                type: :mana_ability,
                timing: :mana,
                cost: %{tap: true},
                produces: [%{color: "G", amount: 1}]
              }
            ]
          }
        }
      ])
      |> put_test_battlefield("p2", [
        %{
          card_id: "opponent-island",
          name: "Opponent Island",
          metadata: %{
            card_types: ["Land"],
            abilities: [
              %{
                type: :mana_ability,
                timing: :mana,
                cost: %{tap: true},
                produces: [%{color: "U", amount: 1}]
              }
            ]
          }
        },
        %{
          card_id: "opponent-dual",
          name: "Opponent Dual",
          metadata: %{
            card_types: ["Land"],
            abilities: [
              %{
                type: :mana_ability,
                timing: :mana,
                cost: %{tap: true},
                produces: [%{color: :choice, choices: ["W", "B"], amount: 1}]
              }
            ]
          }
        },
        %{
          card_id: "opponent-orchard",
          name: "Opponent Exotic Orchard",
          metadata: %{
            card_types: ["Land"],
            abilities: [
              %{
                type: :mana_ability,
                timing: :mana,
                cost: %{tap: true},
                produces: [%{color: :opponent_land_choice, amount: 1}]
              }
            ]
          }
        },
        %{
          card_id: "opponent-colorless",
          name: "Opponent Colorless Land",
          metadata: %{
            card_types: ["Land"],
            abilities: [
              %{
                type: :mana_ability,
                timing: :mana,
                cost: %{tap: true},
                produces: [%{color: "C", amount: 1}]
              }
            ]
          }
        }
      ])
      |> put_test_battlefield("p3", [
        %{
          card_id: "opponent-artifact",
          name: "Opponent Artifact",
          metadata: %{
            card_types: ["Artifact"],
            abilities: [
              %{
                type: :mana_ability,
                timing: :mana,
                cost: %{tap: true},
                produces: [%{color: "G", amount: 1}]
              }
            ]
          }
        }
      ])

    orchard_hand_id = hand_object_id(game, "p1", "exotic-orchard")

    assert %Action{id: play_land_id, type: :play_land} =
             Enum.find(
               Rules.legal_actions(game, "p1", "p1"),
               &(&1.id == "play_land:#{orchard_hand_id}")
             )

    assert {:ok, game} =
             Rules.apply_legal_action(game, "p1", "p1", play_land_id, game.state_hash)

    assert %{
             id: orchard_id,
             metadata: %{abilities: [%{produces: [%{color: :opponent_land_choice}]}]}
           } =
             Enum.find(game.players["p1"].zones.battlefield, &(&1.card_id == "exotic-orchard"))

    assert %Action{
             id: activate_orchard_id,
             type: :activate_mana_ability,
             input_keys: [:color],
             inputs: [
               %ActionInput{
                 key: :color,
                 kind: :mana_color,
                 options: [:white, :blue, :black, :green],
                 visibility: :controller
               }
             ]
           } =
             Enum.find(
               Rules.legal_actions(game, "p1", "p1"),
               &(&1.id == "activate_mana:#{orchard_id}:0")
             )

    assert {:error, :mana_color_choice_required} =
             Rules.apply_legal_action(game, "p1", "p1", activate_orchard_id, game.state_hash)

    assert {:error, :mana_color_not_in_opponent_land_choices} =
             Rules.apply_legal_action(
               game,
               "p1",
               "p1",
               activate_orchard_id,
               game.state_hash,
               %{color: "R"}
             )

    assert {:ok, game} =
             Rules.apply_legal_action(
               game,
               "p1",
               "p1",
               activate_orchard_id,
               game.state_hash,
               %{color: "B"}
             )

    assert game.mana_pools["p1"].black == 1

    assert %{tapped?: true} =
             Enum.find(game.players["p1"].zones.battlefield, &(&1.id == orchard_id))

    game =
      game
      |> put_in([Access.key!(:mana_pools), "p1"], %ManaPool{colorless: 2})
      |> refresh_state_hash()

    assert %Action{id: cast_stone_id, type: :cast_spell} =
             Enum.find(Rules.legal_actions(game, "p1", "p1"), fn
               %Action{type: :cast_spell, args: %{object_id: object_id}} ->
                 object_id == hand_object_id(game, "p1", "fellwar-stone")

               _action ->
                 false
             end)

    assert {:ok, game} =
             Rules.apply_legal_action(game, "p1", "p1", cast_stone_id, game.state_hash)

    game = pass_priority_round!(game)

    assert %{id: stone_id, card_id: "fellwar-stone", tapped?: false} =
             Enum.find(game.players["p1"].zones.battlefield, &(&1.card_id == "fellwar-stone"))

    assert %Action{
             id: activate_stone_id,
             inputs: [%ActionInput{options: [:white, :blue, :black, :green]}]
           } =
             Enum.find(
               Rules.legal_actions(game, "p1", "p1"),
               &(&1.id == "activate_mana:#{stone_id}:0")
             )

    assert {:ok, game} =
             Rules.apply_legal_action(game, "p1", "p1", activate_stone_id, game.state_hash, %{
               color: "W"
             })

    assert game.mana_pools["p1"].white == 1

    assert %{tapped?: true} =
             Enum.find(game.players["p1"].zones.battlefield, &(&1.id == stone_id))
  end

  test "opponent-land mana choices are unavailable without colored opponent land production" do
    assert {:ok, game} =
             Rules.new_game(
               snapshot_bundle(),
               :commander,
               seats(),
               "seed-no-opponent-land-colors"
             )

    game =
      game
      |> complete_setup()
      |> advance_to_precombat_main!()
      |> put_test_battlefield("p1", [
        %{
          card_id: "test-orchard",
          name: "Test Orchard",
          metadata: %{
            card_types: ["Land"],
            abilities: [
              %{
                type: :mana_ability,
                timing: :mana,
                cost: %{tap: true},
                produces: [%{color: :opponent_land_choice, amount: 1}]
              }
            ]
          }
        }
      ])
      |> put_test_battlefield("p2", [
        %{
          card_id: "opponent-colorless",
          name: "Opponent Colorless Land",
          metadata: %{
            card_types: ["Land"],
            abilities: [
              %{
                type: :mana_ability,
                timing: :mana,
                cost: %{tap: true},
                produces: [%{color: "C", amount: 1}]
              }
            ]
          }
        },
        %{
          card_id: "opponent-artifact",
          name: "Opponent Artifact",
          metadata: %{
            card_types: ["Artifact"],
            abilities: [
              %{
                type: :mana_ability,
                timing: :mana,
                cost: %{tap: true},
                produces: [%{color: "G", amount: 1}]
              }
            ]
          }
        }
      ])

    refute Enum.any?(
             Rules.legal_actions(game, "p1", "p1"),
             &(&1.id == "activate_mana:p1:battlefield:0:0")
           )

    assert {:error, :mana_color_not_in_opponent_land_choices} =
             Game.activate_mana_ability(
               game,
               "p1",
               "p1:battlefield:0",
               0,
               %{color: "U"}
             )
  end

  test "creature tap mana abilities respect summoning sickness" do
    assert {:ok, game} =
             Rules.new_game(snapshot_bundle(), :commander, seats(), "seed-creature-mana-sick")

    game =
      game
      |> complete_setup()
      |> advance_to_precombat_main!()
      |> put_test_hand("p1", [
        %{
          card_id: "test-mana-creature",
          name: "Test Mana Creature",
          metadata: %{
            castable?: true,
            card_types: ["Creature"],
            creature?: true,
            keywords: [:haste],
            mana_cost: "{0}",
            power: "1",
            toughness: "1",
            abilities: [
              %{
                type: :mana_ability,
                timing: :mana,
                cost: %{tap: true},
                produces: [%{color: "G", amount: 1}]
              }
            ]
          }
        }
      ])

    assert {:ok, game} =
             Rules.apply_legal_action(game, "p1", "p1", "cast:p1:hand:0", game.state_hash)

    game = pass_priority_round!(game)

    assert [%{id: "p1:hand:0", summoning_sick?: true, tapped?: false}] =
             game.players["p1"].zones.battlefield

    refute Enum.any?(Rules.legal_actions(game, "p1", "p1"), &(&1.type == :activate_mana_ability))

    assert {:error, :summoning_sick} =
             Rules.apply_action(game, %Action{
               id: "activate_mana:p1:hand:0:0",
               player_id: "p1",
               type: :activate_mana_ability,
               args: %{object_id: "p1:hand:0", ability_index: 0}
             })

    game =
      game
      |> Map.put(:turn, %{number: 1, phase: :ending, step: :end_step})
      |> Map.put(:active_player_id, "p4")
      |> Map.put(:priority_player_id, "p4")
      |> Map.put(:priority_passes, [])
      |> pass_priority_round!()

    assert game.active_player_id == "p1"
    assert [%{summoning_sick?: false, tapped?: false}] = game.players["p1"].zones.battlefield

    assert %Action{id: activate_id} =
             Enum.find(
               Rules.legal_actions(game, "p1", "p1"),
               &(&1.type == :activate_mana_ability)
             )

    assert {:ok, game} =
             Rules.apply_legal_action(
               game,
               "p1",
               "p1",
               activate_id,
               game.state_hash
             )

    assert game.mana_pools["p1"].green == 1
    assert [%{tapped?: true}] = game.players["p1"].zones.battlefield
  end

  test "capability-derived Elvish Mystic cannot tap on the turn it resolves" do
    assert {:ok, game} =
             Rules.new_game(
               elvish_mystic_snapshot_bundle(),
               :commander,
               elvish_mystic_seats(),
               "seed-elvish-mystic"
             )

    game =
      game
      |> complete_setup()
      |> advance_to_precombat_main!()
      |> put_in([Access.key!(:mana_pools), "p1"], %ManaPool{green: 1})
      |> refresh_state_hash()

    cast_action = Enum.find(Rules.legal_actions(game, "p1", "p1"), &(&1.type == :cast_spell))

    assert {:ok, game} =
             Rules.apply_legal_action(game, "p1", "p1", cast_action.id, game.state_hash)

    game = pass_priority_round!(game)

    assert [
             %{
               card_id: "elvish-mystic",
               summoning_sick?: true,
               metadata: %{
                 abilities: [%{type: :mana_ability, produces: [%{color: "G", amount: 1}]}],
                 capability: %{name: "Elvish Mystic"},
                 creature?: true
               }
             }
           ] = game.players["p1"].zones.battlefield

    refute Enum.any?(Rules.legal_actions(game, "p1", "p1"), &(&1.type == :activate_mana_ability))
  end

  test "capability-derived Thought Vessel resolves with inert hand-size metadata and taps for mana" do
    assert {:ok, game} =
             Rules.new_game(
               thought_vessel_snapshot_bundle(),
               :commander,
               thought_vessel_seats(),
               "seed-thought-vessel"
             )

    game =
      game
      |> complete_setup()
      |> advance_to_precombat_main!()
      |> put_in([Access.key!(:mana_pools), "p1"], %ManaPool{colorless: 2})
      |> refresh_state_hash()

    cast_action = Enum.find(Rules.legal_actions(game, "p1", "p1"), &(&1.type == :cast_spell))

    assert {:ok, game} =
             Rules.apply_legal_action(game, "p1", "p1", cast_action.id, game.state_hash)

    game = pass_priority_round!(game)

    assert [
             %{
               card_id: "thought-vessel",
               metadata: %{
                 abilities: [%{type: :mana_ability, produces: [%{color: "C", amount: 1}]}],
                 capability: %{name: "Thought Vessel"},
                 effects: [%{type: :no_maximum_hand_size}],
                 no_maximum_hand_size?: true
               },
               tapped?: false
             }
           ] = game.players["p1"].zones.battlefield

    refute Enum.any?(game.events, &(&1.type == :capability_effect_deferred))

    assert %Action{id: activate_id} =
             Enum.find(
               Rules.legal_actions(game, "p1", "p1"),
               &(&1.type == :activate_mana_ability)
             )

    assert {:ok, game} =
             Rules.apply_legal_action(
               game,
               "p1",
               "p1",
               activate_id,
               game.state_hash
             )

    assert game.mana_pools["p1"].colorless == 1
    assert [%{tapped?: true}] = game.players["p1"].zones.battlefield
  end

  test "capability-derived Talisman of Hierarchy produces colorless without damage" do
    assert {:ok, game} =
             Rules.new_game(
               talisman_of_hierarchy_snapshot_bundle(),
               :commander,
               talisman_of_hierarchy_seats(),
               "seed-talisman-colorless"
             )

    game =
      game
      |> complete_setup()
      |> advance_to_precombat_main!()
      |> put_in([Access.key!(:mana_pools), "p1"], %ManaPool{colorless: 2})
      |> refresh_state_hash()

    cast_action = Enum.find(Rules.legal_actions(game, "p1", "p1"), &(&1.type == :cast_spell))

    assert {:ok, game} =
             Rules.apply_legal_action(game, "p1", "p1", cast_action.id, game.state_hash)

    game = pass_priority_round!(game)

    assert [
             %{
               card_id: "talisman-of-hierarchy",
               id: talisman_id,
               metadata: %{
                 abilities: [
                   %{type: :mana_ability, produces: [%{color: "C", amount: 1}]},
                   %{
                     type: :mana_ability,
                     produces: [%{color: :choice, choices: ["W", "B"], amount: 1}],
                     effects: [%{type: :damage, amount: 1, recipient: :controller}]
                   }
                 ],
                 capability: %{name: "Talisman of Hierarchy"}
               },
               tapped?: false
             }
           ] = game.players["p1"].zones.battlefield

    refute Enum.any?(game.events, &(&1.type == :capability_effect_deferred))

    assert {:ok, game} =
             Rules.apply_legal_action(
               game,
               "p1",
               "p1",
               "activate_mana:#{talisman_id}:0",
               game.state_hash
             )

    assert game.mana_pools["p1"].colorless == 1
    assert game.players["p1"].life == 40
    assert [%{id: ^talisman_id, tapped?: true}] = game.players["p1"].zones.battlefield
    refute Enum.any?(game.events, &(&1.type == :mana_ability_effect_applied))
  end

  test "capability-derived Talisman of Hierarchy colored mana deals controller damage" do
    assert {:ok, game} =
             Rules.new_game(
               talisman_of_hierarchy_snapshot_bundle(),
               :commander,
               talisman_of_hierarchy_seats(),
               "seed-talisman-colored"
             )

    game =
      game
      |> complete_setup()
      |> advance_to_precombat_main!()
      |> put_in([Access.key!(:mana_pools), "p1"], %ManaPool{colorless: 2})
      |> refresh_state_hash()

    cast_action = Enum.find(Rules.legal_actions(game, "p1", "p1"), &(&1.type == :cast_spell))

    assert {:ok, game} =
             Rules.apply_legal_action(game, "p1", "p1", cast_action.id, game.state_hash)

    game = pass_priority_round!(game)

    assert [%{card_id: "talisman-of-hierarchy", id: talisman_id, tapped?: false}] =
             game.players["p1"].zones.battlefield

    assert %Action{
             id: activate_id,
             type: :activate_mana_ability,
             input_keys: [:color],
             inputs: [
               %ActionInput{
                 key: :color,
                 kind: :mana_color,
                 options: [:white, :black],
                 visibility: :controller
               }
             ]
           } =
             Enum.find(
               Rules.legal_actions(game, "p1", "p1"),
               &(&1.id == "activate_mana:#{talisman_id}:1")
             )

    assert {:ok, game} =
             Rules.apply_legal_action(game, "p1", "p1", activate_id, game.state_hash, %{
               color: "B"
             })

    assert game.mana_pools["p1"].black == 1
    assert game.players["p1"].life == 39
    assert [%{id: ^talisman_id, tapped?: true}] = game.players["p1"].zones.battlefield

    assert Enum.any?(
             game.events,
             &(&1.type == :mana_ability_effect_applied and &1.metadata.effect == :damage and
                 &1.metadata.amount == 1 and &1.metadata.recipient == :controller)
           )
  end

  test "capability-derived Reliquary Tower enters with inert hand-size metadata and taps for mana" do
    assert {:ok, game} =
             Rules.new_game(
               reliquary_tower_snapshot_bundle(),
               :commander,
               reliquary_tower_seats(),
               "seed-reliquary-tower"
             )

    game =
      game
      |> complete_setup()
      |> advance_to_precombat_main!()
      |> put_player_card_in_hand("p1", "reliquary-tower")

    assert %Action{id: play_land_id, type: :play_land} =
             Enum.find(Rules.legal_actions(game, "p1", "p1"), &(&1.type == :play_land))

    assert {:ok, game} =
             Rules.apply_legal_action(game, "p1", "p1", play_land_id, game.state_hash)

    assert [
             %{
               card_id: "reliquary-tower",
               id: reliquary_tower_id,
               metadata: %{
                 abilities: [%{type: :mana_ability, produces: [%{color: "C", amount: 1}]}],
                 capability: %{name: "Reliquary Tower"},
                 effects: [%{type: :no_maximum_hand_size}],
                 no_maximum_hand_size?: true
               },
               tapped?: false
             }
           ] = game.players["p1"].zones.battlefield

    refute Enum.any?(game.events, &(&1.type == :capability_effect_deferred))

    assert %Action{id: activate_id, type: :activate_mana_ability} =
             Enum.find(
               Rules.legal_actions(game, "p1", "p1"),
               &(&1.id == "activate_mana:#{reliquary_tower_id}:0")
             )

    assert {:ok, game} =
             Rules.apply_legal_action(game, "p1", "p1", activate_id, game.state_hash)

    assert game.mana_pools["p1"].colorless == 1
    assert [%{id: ^reliquary_tower_id, tapped?: true}] = game.players["p1"].zones.battlefield
  end

  test "capability-derived filter land pays colored activation cost and produces selected pair" do
    assert {:ok, game} =
             Rules.new_game(
               filter_land_snapshot_bundle(),
               :commander,
               filter_land_seats(),
               "seed-filter-land"
             )

    game =
      game
      |> complete_setup()
      |> advance_to_precombat_main!()
      |> put_player_card_in_hand("p1", "cascade-bluffs")

    assert %Action{id: play_land_id, type: :play_land} =
             Enum.find(Rules.legal_actions(game, "p1", "p1"), &(&1.type == :play_land))

    assert {:ok, game} =
             Rules.apply_legal_action(game, "p1", "p1", play_land_id, game.state_hash)

    assert [
             %{
               card_id: "cascade-bluffs",
               id: cascade_bluffs_id,
               metadata: %{
                 abilities: [
                   %{type: :mana_ability, produces: [%{color: "C", amount: 1}]}
                   | filter_abilities
                 ],
                 capability: %{name: "Cascade Bluffs"}
               },
               tapped?: false
             }
           ] = game.players["p1"].zones.battlefield

    assert length(filter_abilities) == 6
    refute Enum.any?(game.events, &(&1.type == :capability_effect_deferred))

    legal_ids = game |> Rules.legal_actions("p1", "p1") |> Enum.map(& &1.id) |> MapSet.new()

    assert MapSet.member?(legal_ids, "activate_mana:#{cascade_bluffs_id}:0")
    refute MapSet.member?(legal_ids, "activate_mana:#{cascade_bluffs_id}:5")

    game =
      game
      |> put_in([Access.key!(:mana_pools), "p1"], %ManaPool{red: 1})
      |> refresh_state_hash()

    assert %Action{
             id: activate_id,
             type: :activate_mana_ability,
             input_keys: [],
             costs: [
               %ActivationCostRequest{
                 tap?: true,
                 mana: %Cost{red: 1},
                 payable?: true
               }
             ]
           } =
             Enum.find(
               Rules.legal_actions(game, "p1", "p1"),
               &(&1.id == "activate_mana:#{cascade_bluffs_id}:5")
             )

    assert {:ok, game} =
             Rules.apply_legal_action(game, "p1", "p1", activate_id, game.state_hash)

    assert game.mana_pools["p1"].blue == 1
    assert game.mana_pools["p1"].red == 1
    assert [%{id: ^cascade_bluffs_id, tapped?: true}] = game.players["p1"].zones.battlefield
  end

  test "capability-derived check land enters tapped without a controller subtype land" do
    assert {:ok, game} =
             Rules.new_game(
               check_land_snapshot_bundle(),
               :commander,
               check_land_seats(),
               "seed-check-land-tapped"
             )

    game =
      game
      |> complete_setup()
      |> advance_to_precombat_main!()
      |> put_player_card_in_hand("p1", "glacial-fortress")

    assert %Action{id: play_land_id, type: :play_land} =
             Enum.find(Rules.legal_actions(game, "p1", "p1"), &(&1.type == :play_land))

    assert {:ok, game} =
             Rules.apply_legal_action(game, "p1", "p1", play_land_id, game.state_hash)

    assert %{
             id: glacial_fortress_id,
             tapped?: true,
             metadata: %{
               effects: [
                 %{
                   type: :enters_tapped_unless_controller_controls_land_subtype,
                   land_subtypes: ["Plains", "Island"]
                 }
               ],
               land?: true
             }
           } =
             Enum.find(game.players["p1"].zones.battlefield, &(&1.card_id == "glacial-fortress"))

    refute Enum.any?(game.events, &(&1.type == :capability_effect_deferred))

    refute Enum.any?(
             Rules.legal_actions(game, "p1", "p1"),
             &(&1.id == "activate_mana:#{glacial_fortress_id}:0")
           )

    assert {:error, :object_tapped} =
             Rules.apply_action(game, %Action{
               id: "activate_mana:#{glacial_fortress_id}:0",
               player_id: "p1",
               type: :activate_mana_ability,
               args: %{object_id: glacial_fortress_id, ability_index: 0}
             })
  end

  test "capability-derived check land enters untapped with own basic subtype land" do
    assert {:ok, game} =
             Rules.new_game(
               check_land_snapshot_bundle(),
               :commander,
               check_land_seats(),
               "seed-check-land-basic"
             )

    game =
      game
      |> complete_setup()
      |> advance_to_precombat_main!()
      |> put_test_battlefield("p1", [subtype_land("support-plains", ["Plains"])])
      |> put_player_card_in_hand("p1", "glacial-fortress")

    assert %Action{id: play_land_id, type: :play_land} =
             Enum.find(Rules.legal_actions(game, "p1", "p1"), &(&1.type == :play_land))

    assert {:ok, game} =
             Rules.apply_legal_action(game, "p1", "p1", play_land_id, game.state_hash)

    assert %{
             id: glacial_fortress_id,
             tapped?: false
           } =
             Enum.find(game.players["p1"].zones.battlefield, &(&1.card_id == "glacial-fortress"))

    assert %Action{
             id: activate_id,
             type: :activate_mana_ability,
             input_keys: [:color],
             inputs: [
               %ActionInput{
                 key: :color,
                 kind: :mana_color,
                 options: [:white, :blue],
                 visibility: :controller
               }
             ]
           } =
             Enum.find(
               Rules.legal_actions(game, "p1", "p1"),
               &(&1.id == "activate_mana:#{glacial_fortress_id}:0")
             )

    assert {:error, :mana_color_not_in_choices} =
             Rules.apply_legal_action(game, "p1", "p1", activate_id, game.state_hash, %{
               color: "R"
             })

    assert {:ok, game} =
             Rules.apply_legal_action(game, "p1", "p1", activate_id, game.state_hash, %{
               color: "U"
             })

    assert game.mana_pools["p1"].blue == 1

    assert %{tapped?: true} =
             Enum.find(game.players["p1"].zones.battlefield, &(&1.id == glacial_fortress_id))

    refute Enum.any?(game.events, &(&1.type == :capability_effect_deferred))
  end

  test "capability-derived check land counts own typed nonbasic subtype land" do
    assert {:ok, game} =
             Rules.new_game(
               check_land_snapshot_bundle(),
               :commander,
               check_land_seats(),
               "seed-check-land-nonbasic"
             )

    game =
      game
      |> complete_setup()
      |> advance_to_precombat_main!()
      |> put_test_battlefield("p1", [subtype_land("hallowed-fountain", ["Plains", "Island"])])
      |> put_player_card_in_hand("p1", "glacial-fortress")

    assert %Action{id: play_land_id, type: :play_land} =
             Enum.find(Rules.legal_actions(game, "p1", "p1"), &(&1.type == :play_land))

    assert {:ok, game} =
             Rules.apply_legal_action(game, "p1", "p1", play_land_id, game.state_hash)

    assert %{tapped?: false} =
             Enum.find(game.players["p1"].zones.battlefield, &(&1.card_id == "glacial-fortress"))
  end

  test "capability-derived check land ignores opponent subtype lands" do
    assert {:ok, game} =
             Rules.new_game(
               check_land_snapshot_bundle(),
               :commander,
               check_land_seats(),
               "seed-check-land-opponent"
             )

    game =
      game
      |> complete_setup()
      |> advance_to_precombat_main!()
      |> put_test_battlefield("p2", [subtype_land("opponent-island", ["Island"])])
      |> put_player_card_in_hand("p1", "glacial-fortress")

    assert %Action{id: play_land_id, type: :play_land} =
             Enum.find(Rules.legal_actions(game, "p1", "p1"), &(&1.type == :play_land))

    assert {:ok, game} =
             Rules.apply_legal_action(game, "p1", "p1", play_land_id, game.state_hash)

    assert %{tapped?: true} =
             Enum.find(game.players["p1"].zones.battlefield, &(&1.card_id == "glacial-fortress"))
  end

  test "capability-derived reveal land exposes reveal input and enters untapped when revealed" do
    assert {:ok, game} =
             Rules.new_game(
               reveal_land_snapshot_bundle(),
               :commander,
               reveal_land_seats(),
               "seed-reveal-land-untapped"
             )

    game =
      game
      |> complete_setup()
      |> advance_to_precombat_main!()
      |> put_player_card_in_hand("p1", "basic-island")
      |> put_player_card_in_hand("p1", "basic-plains")
      |> put_player_card_in_hand("p1", "vineglimmer-snarl")

    snarl_hand_id = hand_object_id(game, "p1", "vineglimmer-snarl")
    island_hand_id = hand_object_id(game, "p1", "basic-island")
    plains_hand_id = hand_object_id(game, "p1", "basic-plains")

    assert %Action{
             id: play_land_id,
             type: :play_land,
             input_keys: [:reveal_card_id],
             inputs: [
               %ActionInput{
                 key: :reveal_card_id,
                 kind: :object_id,
                 required?: false,
                 visibility: :controller,
                 options: reveal_options
               }
             ]
           } =
             Enum.find(
               Rules.legal_actions(game, "p1", "p1"),
               &(&1.id == "play_land:#{snarl_hand_id}")
             )

    assert Enum.any?(
             reveal_options,
             &(&1.id == island_hand_id and &1.card_id == "basic-island" and
                 &1.subtypes == ["Island"])
           )

    assert Enum.any?(
             reveal_options,
             &(&1.card_id == "basic-forest" and &1.subtypes == ["Forest"])
           )

    refute Enum.any?(reveal_options, &(&1.id == plains_hand_id))

    assert {:ok, game} =
             Rules.apply_legal_action(game, "p1", "p1", play_land_id, game.state_hash, %{
               reveal_card_id: island_hand_id
             })

    assert %{
             id: snarl_id,
             tapped?: false,
             metadata: %{
               effects: [
                 %{
                   type: :enters_tapped_unless_reveals_land_subtype,
                   land_subtypes: ["Forest", "Island"]
                 }
               ],
               land?: true
             }
           } =
             Enum.find(game.players["p1"].zones.battlefield, &(&1.card_id == "vineglimmer-snarl"))

    assert Enum.any?(
             game.events,
             &(&1.type == :card_revealed and &1.object_id == island_hand_id and
                 &1.zone == :hand and
                 &1.metadata == %{reason: :land_entry, source_object_id: snarl_id})
           )

    assert %Action{
             id: activate_id,
             type: :activate_mana_ability,
             input_keys: [:color],
             inputs: [
               %ActionInput{
                 key: :color,
                 kind: :mana_color,
                 options: [:green, :blue],
                 visibility: :controller
               }
             ]
           } =
             Enum.find(
               Rules.legal_actions(game, "p1", "p1"),
               &(&1.id == "activate_mana:#{snarl_id}:0")
             )

    assert {:ok, game} =
             Rules.apply_legal_action(game, "p1", "p1", activate_id, game.state_hash, %{
               color: "U"
             })

    assert game.mana_pools["p1"].blue == 1
  end

  test "capability-derived reveal land enters tapped without a reveal and rejects invalid reveals" do
    assert {:ok, game} =
             Rules.new_game(
               reveal_land_snapshot_bundle(),
               :commander,
               reveal_land_seats(),
               "seed-reveal-land-tapped"
             )

    game =
      game
      |> complete_setup()
      |> advance_to_precombat_main!()
      |> put_player_card_in_hand("p1", "basic-plains")
      |> put_player_card_in_hand("p1", "vineglimmer-snarl")

    snarl_hand_id = hand_object_id(game, "p1", "vineglimmer-snarl")
    plains_hand_id = hand_object_id(game, "p1", "basic-plains")

    assert %Action{id: play_land_id, type: :play_land} =
             Enum.find(
               Rules.legal_actions(game, "p1", "p1"),
               &(&1.id == "play_land:#{snarl_hand_id}")
             )

    assert {:error, :invalid_reveal_card_choice} =
             Rules.apply_legal_action(game, "p1", "p1", play_land_id, game.state_hash, %{
               reveal_card_id: plains_hand_id
             })

    assert {:error, :invalid_reveal_card_choice} =
             Rules.apply_legal_action(game, "p1", "p1", play_land_id, game.state_hash, %{
               reveal_card_id: snarl_hand_id
             })

    assert {:ok, game} =
             Rules.apply_legal_action(game, "p1", "p1", play_land_id, game.state_hash)

    assert %{id: snarl_id, tapped?: true} =
             Enum.find(game.players["p1"].zones.battlefield, &(&1.card_id == "vineglimmer-snarl"))

    refute Enum.any?(game.events, &(&1.type == :card_revealed))

    refute Enum.any?(
             Rules.legal_actions(game, "p1", "p1"),
             &(&1.id == "activate_mana:#{snarl_id}:0")
           )
  end

  test "capability-derived shock land enters tapped by default and rejects invalid pay-life input" do
    assert {:ok, game} =
             Rules.new_game(
               shock_land_snapshot_bundle(),
               :commander,
               shock_land_seats(),
               "seed-shock-land-tapped"
             )

    game =
      game
      |> complete_setup()
      |> advance_to_precombat_main!()
      |> put_player_card_in_hand("p1", "hallowed-fountain")

    fountain_hand_id = hand_object_id(game, "p1", "hallowed-fountain")

    assert %Action{
             id: play_land_id,
             type: :play_land,
             input_keys: [:pay_life],
             inputs: [
               %ActionInput{
                 key: :pay_life,
                 kind: :boolean,
                 required?: false,
                 options: [false, true],
                 visibility: :controller
               }
             ]
           } =
             Enum.find(
               Rules.legal_actions(game, "p1", "p1"),
               &(&1.id == "play_land:#{fountain_hand_id}")
             )

    assert {:error, :invalid_pay_life_choice} =
             Rules.apply_legal_action(game, "p1", "p1", play_land_id, game.state_hash, %{
               pay_life: "yes"
             })

    assert {:ok, game} =
             Rules.apply_legal_action(game, "p1", "p1", play_land_id, game.state_hash)

    assert game.players["p1"].life == 40

    assert %{id: fountain_id, tapped?: true} =
             Enum.find(game.players["p1"].zones.battlefield, &(&1.card_id == "hallowed-fountain"))

    refute Enum.any?(game.events, &(&1.type == :life_paid))

    refute Enum.any?(
             Rules.legal_actions(game, "p1", "p1"),
             &(&1.id == "activate_mana:#{fountain_id}:0")
           )
  end

  test "capability-derived shock land can pay life to enter untapped" do
    assert {:ok, game} =
             Rules.new_game(
               shock_land_snapshot_bundle(),
               :commander,
               shock_land_seats(),
               "seed-shock-land-untapped"
             )

    game =
      game
      |> complete_setup()
      |> advance_to_precombat_main!()
      |> put_player_card_in_hand("p1", "hallowed-fountain")

    fountain_hand_id = hand_object_id(game, "p1", "hallowed-fountain")

    assert %Action{id: play_land_id, type: :play_land} =
             Enum.find(
               Rules.legal_actions(game, "p1", "p1"),
               &(&1.id == "play_land:#{fountain_hand_id}")
             )

    low_life_game =
      game
      |> put_in([Access.key!(:players), "p1", Access.key!(:life)], 1)
      |> refresh_state_hash()

    assert {:error, :insufficient_life} =
             Rules.apply_legal_action(
               low_life_game,
               "p1",
               "p1",
               play_land_id,
               low_life_game.state_hash,
               %{
                 pay_life: true
               }
             )

    losing_game =
      game
      |> put_in([Access.key!(:players), "p1", Access.key!(:life)], 2)
      |> refresh_state_hash()

    assert {:ok, losing_game} =
             Rules.apply_legal_action(
               losing_game,
               "p1",
               "p1",
               play_land_id,
               losing_game.state_hash,
               %{
                 pay_life: true
               }
             )

    assert losing_game.players["p1"].life == 0
    assert losing_game.players["p1"].lost?
    assert %{type: :player_lost, player_id: "p1"} in losing_game.state_based_actions

    assert {:ok, game} =
             Rules.apply_legal_action(game, "p1", "p1", play_land_id, game.state_hash, %{
               pay_life: true
             })

    assert game.players["p1"].life == 38

    assert %{id: fountain_id, tapped?: false} =
             Enum.find(game.players["p1"].zones.battlefield, &(&1.card_id == "hallowed-fountain"))

    assert Enum.any?(
             game.events,
             &(&1.type == :life_paid and &1.object_id == fountain_id and
                 &1.metadata == %{amount: 2, reason: :land_entry})
           )

    assert %Action{
             id: activate_id,
             type: :activate_mana_ability,
             input_keys: [:color],
             inputs: [
               %ActionInput{
                 key: :color,
                 kind: :mana_color,
                 options: [:white, :blue],
                 visibility: :controller
               }
             ]
           } =
             Enum.find(
               Rules.legal_actions(game, "p1", "p1"),
               &(&1.id == "activate_mana:#{fountain_id}:0")
             )

    assert {:ok, game} =
             Rules.apply_legal_action(game, "p1", "p1", activate_id, game.state_hash, %{
               color: "U"
             })

    assert game.mana_pools["p1"].blue == 1
  end

  test "ordinary land play rejects unexpected reveal args" do
    assert {:ok, game} =
             Rules.new_game(
               check_land_snapshot_bundle(),
               :commander,
               check_land_seats(),
               "seed-ordinary-land-reveal-arg"
             )

    game =
      game
      |> complete_setup()
      |> advance_to_precombat_main!()
      |> put_player_card_in_hand("p1", "glacial-fortress")

    land_id = hand_object_id(game, "p1", "glacial-fortress")

    assert {:error, :unexpected_action_args} =
             Rules.apply_action(game, %Action{
               id: "play_land:#{land_id}",
               player_id: "p1",
               type: :play_land,
               args: %{object_id: land_id, reveal_card_id: "p1:hand:999"}
             })
  end

  test "capability-derived Temple scry land enters tapped and keeps top card by default" do
    assert {:ok, game} =
             Rules.new_game(
               temple_scry_land_snapshot_bundle(),
               :commander,
               temple_scry_land_seats(),
               "seed-temple-scry-keep"
             )

    game =
      game
      |> complete_setup()
      |> advance_to_precombat_main!()
      |> put_player_card_in_hand("p1", "temple-of-enlightenment")
      |> put_test_library("p1", [
        %{card_id: "top-card", name: "Top Card", metadata: %{type_line: "Creature"}},
        %{card_id: "second-card", name: "Second Card", metadata: %{type_line: "Instant"}}
      ])

    temple_hand_id = hand_object_id(game, "p1", "temple-of-enlightenment")

    assert %Action{id: play_land_id, type: :play_land} =
             Enum.find(
               Rules.legal_actions(game, "p1", "p1"),
               &(&1.id == "play_land:#{temple_hand_id}")
             )

    assert {:ok, game} =
             Rules.apply_legal_action(game, "p1", "p1", play_land_id, game.state_hash)

    assert [%{card_id: "temple-of-enlightenment", id: temple_id, tapped?: true}] =
             game.players["p1"].zones.battlefield

    assert [
             %{
               type: :triggered_ability,
               controller_id: "p1",
               source_object_id: ^temple_id,
               payload: %{effects: [%{type: :scry, amount: 1}]}
             }
           ] = game.stack

    assert %Action{
             id: "pass_priority",
             input_keys: [:scry_bottom],
             inputs: [
               %ActionInput{
                 key: :scry_bottom,
                 kind: :boolean,
                 required?: false,
                 visibility: :controller,
                 options: [
                   %{value: false, card: %{card_id: "top-card"}},
                   %{value: true, card: %{card_id: "top-card"}}
                 ]
               }
             ]
           } = Enum.find(Rules.legal_actions(game, "p1", "p1"), &(&1.id == "pass_priority"))

    assert {:error, :invalid_scry_choice} =
             Rules.apply_legal_action(game, "p1", "p1", "pass_priority", game.state_hash, %{
               scry_bottom: "yes"
             })

    game = pass_priority_round_via_legal!(game)

    assert game.stack == []
    assert Enum.map(game.players["p1"].zones.library, & &1.card_id) == ["top-card", "second-card"]

    assert Enum.any?(
             game.events,
             &(&1.type == :capability_effect_applied and &1.metadata.effect == :scry and
                 &1.metadata.moved_to_bottom? == false and
                 &1.metadata.top_card_id == "p1:library:0")
           )
  end

  test "capability-derived Temple scry land can move top card to bottom" do
    assert {:ok, game} =
             Rules.new_game(
               temple_scry_land_snapshot_bundle(),
               :commander,
               temple_scry_land_seats(),
               "seed-temple-scry-bottom"
             )

    game =
      game
      |> complete_setup()
      |> advance_to_precombat_main!()
      |> put_player_card_in_hand("p1", "temple-of-triumph")
      |> put_test_library("p1", [
        %{card_id: "top-card", name: "Top Card"},
        %{card_id: "second-card", name: "Second Card"}
      ])

    temple_hand_id = hand_object_id(game, "p1", "temple-of-triumph")

    assert %Action{id: play_land_id, type: :play_land} =
             Enum.find(
               Rules.legal_actions(game, "p1", "p1"),
               &(&1.id == "play_land:#{temple_hand_id}")
             )

    assert {:ok, game} =
             Rules.apply_legal_action(game, "p1", "p1", play_land_id, game.state_hash)

    assert {:ok, game} =
             Rules.apply_legal_action(game, "p1", "p1", "pass_priority", game.state_hash, %{
               scry_bottom: true
             })

    game = pass_priority_for_players!(game, ["p2", "p3", "p4"])

    assert game.stack == []
    assert Enum.map(game.players["p1"].zones.library, & &1.card_id) == ["second-card", "top-card"]

    assert Enum.any?(
             game.events,
             &(&1.type == :capability_effect_applied and &1.metadata.effect == :scry and
                 &1.metadata.moved_to_bottom? == true)
           )
  end

  test "capability-derived Temple scry land has no scry input with empty library" do
    assert {:ok, game} =
             Rules.new_game(
               temple_scry_land_snapshot_bundle(),
               :commander,
               temple_scry_land_seats(),
               "seed-temple-scry-empty"
             )

    game =
      game
      |> complete_setup()
      |> advance_to_precombat_main!()
      |> put_player_card_in_hand("p1", "temple-of-mystery")
      |> put_test_library("p1", [])

    assert {:error, :unexpected_action_args} =
             Rules.apply_legal_action(game, "p1", "p1", "pass_priority", game.state_hash, %{
               scry_bottom: true
             })

    temple_hand_id = hand_object_id(game, "p1", "temple-of-mystery")

    assert %Action{id: play_land_id, type: :play_land} =
             Enum.find(
               Rules.legal_actions(game, "p1", "p1"),
               &(&1.id == "play_land:#{temple_hand_id}")
             )

    assert {:ok, game} =
             Rules.apply_legal_action(game, "p1", "p1", play_land_id, game.state_hash)

    assert %Action{input_keys: [], inputs: []} =
             Enum.find(Rules.legal_actions(game, "p1", "p1"), &(&1.id == "pass_priority"))

    game = pass_priority_round_via_legal!(game)

    assert game.stack == []
    assert game.players["p1"].zones.library == []

    assert Enum.any?(
             game.events,
             &(&1.type == :capability_effect_applied and &1.metadata.effect == :scry and
                 &1.metadata.moved_to_bottom? == false and is_nil(&1.metadata.top_card_id))
           )
  end

  test "capability-derived Campus land enters tapped and can activate paid scry" do
    assert {:ok, game} =
             Rules.new_game(
               campus_land_snapshot_bundle(),
               :commander,
               campus_land_seats(),
               "seed-campus-scry-paid"
             )

    game =
      game
      |> complete_setup()
      |> advance_to_precombat_main!()
      |> put_player_card_in_hand("p1", "quandrix-campus")
      |> put_test_library("p1", [
        %{card_id: "top-card", name: "Top Card"},
        %{card_id: "second-card", name: "Second Card"}
      ])

    campus_hand_id = hand_object_id(game, "p1", "quandrix-campus")

    assert %Action{id: play_land_id, type: :play_land} =
             Enum.find(
               Rules.legal_actions(game, "p1", "p1"),
               &(&1.id == "play_land:#{campus_hand_id}")
             )

    assert {:ok, game} =
             Rules.apply_legal_action(game, "p1", "p1", play_land_id, game.state_hash)

    assert [%{card_id: "quandrix-campus", id: campus_id, tapped?: true}] =
             game.players["p1"].zones.battlefield

    refute Enum.any?(Rules.legal_actions(game, "p1", "p1"), &(&1.type == :activate_ability))

    game =
      game
      |> put_in(
        [Access.key!(:players), "p1", Access.key!(:zones), Access.key!(:battlefield)],
        [%{hd(game.players["p1"].zones.battlefield) | tapped?: false}]
      )
      |> refresh_state_hash()

    assert %Action{
             id: mana_activate_id,
             type: :activate_mana_ability,
             input_keys: [:color],
             inputs: [
               %ActionInput{
                 key: :color,
                 kind: :mana_color,
                 options: [:green, :blue],
                 visibility: :controller
               }
             ]
           } =
             Enum.find(
               Rules.legal_actions(game, "p1", "p1"),
               &(&1.id == "activate_mana:#{campus_id}:0")
             )

    assert {:ok, game} =
             Rules.apply_legal_action(game, "p1", "p1", mana_activate_id, game.state_hash, %{
               color: "G"
             })

    assert game.mana_pools["p1"].green == 1

    assert [%{card_id: "quandrix-campus", id: ^campus_id, tapped?: true}] =
             game.players["p1"].zones.battlefield

    game =
      game
      |> put_in([Access.key!(:mana_pools), "p1"], %ManaPool{})
      |> put_in(
        [Access.key!(:players), "p1", Access.key!(:zones), Access.key!(:battlefield)],
        [%{hd(game.players["p1"].zones.battlefield) | tapped?: false}]
      )
      |> refresh_state_hash()

    refute Enum.any?(Rules.legal_actions(game, "p1", "p1"), &(&1.type == :activate_ability))

    assert {:error, :insufficient_mana} =
             Rules.apply_action(game, %Action{
               id: "activate:#{campus_id}:0",
               player_id: "p1",
               type: :activate_ability,
               args: %{object_id: campus_id, ability_index: 0}
             })

    game =
      game
      |> put_in([Access.key!(:mana_pools), "p1"], %ManaPool{colorless: 4})
      |> refresh_state_hash()

    assert %Action{
             id: activate_id,
             type: :activate_ability,
             costs: [
               %ActivationCostRequest{
                 mana: %Cost{generic: 4},
                 payment: :mana_pool,
                 tap?: true
               }
             ]
           } =
             Enum.find(
               Rules.legal_actions(game, "p1", "p1"),
               &(&1.id == "activate:#{campus_id}:0")
             )

    assert {:ok, game} =
             Rules.apply_legal_action(game, "p1", "p1", activate_id, game.state_hash)

    assert game.mana_pools["p1"] == %ManaPool{}

    assert [%{card_id: "quandrix-campus", id: ^campus_id, tapped?: true}] =
             game.players["p1"].zones.battlefield

    assert [
             %{
               type: :activated_ability,
               controller_id: "p1",
               source_object_id: ^campus_id,
               payload: %{effects: [%{type: :scry, amount: 1}]}
             }
           ] = game.stack

    assert %Action{input_keys: [:scry_bottom]} =
             Enum.find(Rules.legal_actions(game, "p1", "p1"), &(&1.id == "pass_priority"))

    assert {:ok, game} =
             Rules.apply_legal_action(game, "p1", "p1", "pass_priority", game.state_hash, %{
               scry_bottom: true
             })

    game = pass_priority_for_players!(game, ["p2", "p3", "p4"])

    assert game.stack == []
    assert Enum.map(game.players["p1"].zones.library, & &1.card_id) == ["second-card", "top-card"]
    refute Enum.any?(game.events, &(&1.type == :capability_effect_deferred))

    assert Enum.any?(
             game.events,
             &(&1.type == :capability_effect_applied and &1.metadata.effect == :scry and
                 &1.metadata.moved_to_bottom? == true)
           )
  end

  test "capability-derived Campus paid scry resolves without input for an empty library" do
    assert {:ok, game} =
             Rules.new_game(
               campus_land_snapshot_bundle(),
               :commander,
               campus_land_seats(),
               "seed-campus-scry-empty"
             )

    game =
      game
      |> complete_setup()
      |> advance_to_precombat_main!()
      |> put_player_card_in_hand("p1", "silverquill-campus")
      |> put_test_library("p1", [])

    campus_hand_id = hand_object_id(game, "p1", "silverquill-campus")

    assert %Action{id: play_land_id, type: :play_land} =
             Enum.find(
               Rules.legal_actions(game, "p1", "p1"),
               &(&1.id == "play_land:#{campus_hand_id}")
             )

    assert {:ok, game} =
             Rules.apply_legal_action(game, "p1", "p1", play_land_id, game.state_hash)

    [%{id: campus_id} = campus] = game.players["p1"].zones.battlefield

    game =
      game
      |> put_in([Access.key!(:mana_pools), "p1"], %ManaPool{colorless: 4})
      |> put_in(
        [Access.key!(:players), "p1", Access.key!(:zones), Access.key!(:battlefield)],
        [%{campus | tapped?: false}]
      )
      |> refresh_state_hash()

    assert %Action{id: activate_id} =
             Enum.find(
               Rules.legal_actions(game, "p1", "p1"),
               &(&1.id == "activate:#{campus_id}:0")
             )

    assert {:ok, game} =
             Rules.apply_legal_action(game, "p1", "p1", activate_id, game.state_hash)

    assert %Action{input_keys: [], inputs: []} =
             Enum.find(Rules.legal_actions(game, "p1", "p1"), &(&1.id == "pass_priority"))

    game = pass_priority_round_via_legal!(game)

    assert game.stack == []
    assert game.players["p1"].zones.library == []
    refute Enum.any?(game.events, &(&1.type == :capability_effect_deferred))
  end

  test "capability-derived Bojuka Bog enters tapped and exiles a target player's graveyard" do
    assert {:ok, game} =
             Rules.new_game(
               bojuka_bog_snapshot_bundle(),
               :commander,
               bojuka_bog_seats(),
               "seed-bojuka-bog-target"
             )

    game =
      game
      |> complete_setup()
      |> advance_to_precombat_main!()
      |> put_player_card_in_hand("p1", "bojuka-bog")
      |> put_test_graveyard("p2", [
        %{card_id: "p2-grave-card-a", name: "P2 Grave Card A"},
        %{card_id: "p2-grave-card-b", name: "P2 Grave Card B"}
      ])

    bojuka_hand_id = hand_object_id(game, "p1", "bojuka-bog")

    assert %Action{id: play_land_id, type: :play_land} =
             Enum.find(
               Rules.legal_actions(game, "p1", "p1"),
               &(&1.id == "play_land:#{bojuka_hand_id}")
             )

    assert {:ok, game} =
             Rules.apply_legal_action(game, "p1", "p1", play_land_id, game.state_hash)

    assert [%{card_id: "bojuka-bog", id: bojuka_id, tapped?: true}] =
             game.players["p1"].zones.battlefield

    assert [
             %{
               type: :triggered_ability,
               controller_id: "p1",
               source_object_id: ^bojuka_id,
               payload: %{effects: [%{type: :exile_graveyard, target: :player}]}
             }
           ] = game.stack

    assert %Action{
             id: "pass_priority",
             input_keys: [:target_player_id],
             inputs: [
               %ActionInput{
                 key: :target_player_id,
                 kind: :player,
                 required?: true,
                 visibility: :controller,
                 options: target_options
               }
             ]
           } = Enum.find(Rules.legal_actions(game, "p1", "p1"), &(&1.id == "pass_priority"))

    assert Enum.map(target_options, &{&1.id, &1.graveyard_count}) == [
             {"p1", 0},
             {"p2", 2},
             {"p3", 0},
             {"p4", 0}
           ]

    assert {:error, :target_player_required} =
             Rules.apply_legal_action(game, "p1", "p1", "pass_priority", game.state_hash)

    assert {:error, :invalid_target_player} =
             Rules.apply_legal_action(game, "p1", "p1", "pass_priority", game.state_hash, %{
               target_player_id: "p9"
             })

    assert {:error, :unexpected_action_args} =
             Rules.apply_legal_action(game, "p1", "p1", "pass_priority", game.state_hash, %{
               target_player_id: "p2",
               scry_bottom: true
             })

    assert {:ok, game} =
             Rules.apply_legal_action(game, "p1", "p1", "pass_priority", game.state_hash, %{
               target_player_id: "p2"
             })

    game = pass_priority_for_players!(game, ["p2", "p3", "p4"])

    assert game.stack == []
    assert game.players["p2"].zones.graveyard == []

    assert Enum.map(game.players["p2"].zones.exile, &{&1.card_id, &1.zone}) == [
             {"p2-grave-card-a", :exile},
             {"p2-grave-card-b", :exile}
           ]

    assert Enum.any?(
             game.events,
             &(&1.type == :capability_effect_applied and
                 &1.metadata.effect == :exile_graveyard and
                 &1.metadata.target_player_id == "p2" and
                 &1.metadata.exiled_count == 2 and
                 &1.metadata.exiled_card_ids == ["p2-grave-card-a", "p2-grave-card-b"])
           )
  end

  test "capability-derived Bojuka Bog can target an empty graveyard" do
    assert {:ok, game} =
             Rules.new_game(
               bojuka_bog_snapshot_bundle(),
               :commander,
               bojuka_bog_seats(),
               "seed-bojuka-bog-empty"
             )

    game =
      game
      |> complete_setup()
      |> advance_to_precombat_main!()
      |> put_player_card_in_hand("p1", "bojuka-bog")

    bojuka_hand_id = hand_object_id(game, "p1", "bojuka-bog")

    assert %Action{id: play_land_id, type: :play_land} =
             Enum.find(
               Rules.legal_actions(game, "p1", "p1"),
               &(&1.id == "play_land:#{bojuka_hand_id}")
             )

    assert {:ok, game} =
             Rules.apply_legal_action(game, "p1", "p1", play_land_id, game.state_hash)

    assert {:ok, game} =
             Rules.apply_legal_action(game, "p1", "p1", "pass_priority", game.state_hash, %{
               target_player_id: "p3"
             })

    game = pass_priority_for_players!(game, ["p2", "p3", "p4"])

    assert game.stack == []
    assert game.players["p3"].zones.graveyard == []
    assert game.players["p3"].zones.exile == []
    refute Enum.any?(game.events, &(&1.type == :capability_effect_deferred))
  end

  test "capability-derived cycling land can be cycled from hand and draw a card" do
    assert {:ok, game} =
             Rules.new_game(
               cycling_land_snapshot_bundle(),
               :commander,
               cycling_land_seats(),
               "seed-cycling-land-hand"
             )

    game =
      game
      |> complete_setup()
      |> advance_to_precombat_main!()
      |> put_player_card_in_hand("p1", "rain-slicked-copse")
      |> put_test_library("p1", [
        %{card_id: "drawn-card", name: "Drawn Card", metadata: %{type_line: "Artifact"}}
      ])
      |> put_in([Access.key!(:mana_pools), "p1"], %ManaPool{colorless: 2})
      |> refresh_state_hash()

    cycling_hand_id = hand_object_id(game, "p1", "rain-slicked-copse")

    assert %Action{
             id: activate_id,
             type: :activate_ability,
             args: %{object_id: ^cycling_hand_id, ability_index: 0, source_zone: :hand},
             costs: [
               %ActivationCostRequest{
                 mana: %Cost{generic: 2},
                 payment: :mana_pool,
                 tap?: false,
                 sacrifice_self?: false,
                 discard_self?: true
               }
             ]
           } =
             Enum.find(
               Rules.legal_actions(game, "p1", "p1"),
               &(&1.id == "activate:#{cycling_hand_id}:0")
             )

    assert {:ok, game} =
             Rules.apply_legal_action(game, "p1", "p1", activate_id, game.state_hash)

    assert game.mana_pools["p1"] == %ManaPool{}
    refute Enum.any?(game.players["p1"].zones.hand, &(&1.card_id == "rain-slicked-copse"))

    assert [%{card_id: "rain-slicked-copse", id: ^cycling_hand_id, zone: :graveyard}] =
             game.players["p1"].zones.graveyard

    assert [
             %{
               type: :activated_ability,
               controller_id: "p1",
               source_object_id: ^cycling_hand_id,
               payload: %{
                 source_zone: :hand,
                 effects: [%{type: :draw_cards, amount: 1, recipient: :controller}]
               }
             }
           ] = game.stack

    game = pass_priority_round_via_legal!(game)

    assert game.stack == []
    assert hd(game.players["p1"].zones.hand).card_id == "drawn-card"
    refute Enum.any?(game.players["p1"].zones.hand, &(&1.card_id == "rain-slicked-copse"))
    assert game.players["p1"].zones.library == []

    assert Enum.any?(
             game.events,
             &(&1.type == :capability_effect_applied and &1.metadata.effect == :draw_cards and
                 &1.metadata.amount == 1)
           )
  end

  test "capability-derived cycling land does not expose hand cycling from battlefield" do
    assert {:ok, game} =
             Rules.new_game(
               cycling_land_snapshot_bundle(),
               :commander,
               cycling_land_seats(),
               "seed-cycling-land-battlefield"
             )

    game =
      game
      |> complete_setup()
      |> advance_to_precombat_main!()
      |> put_player_card_in_hand("p1", "raugrin-triome")

    triome_hand_id = hand_object_id(game, "p1", "raugrin-triome")

    assert %Action{id: play_land_id} =
             Enum.find(
               Rules.legal_actions(game, "p1", "p1"),
               &(&1.id == "play_land:#{triome_hand_id}")
             )

    assert {:ok, game} =
             Rules.apply_legal_action(game, "p1", "p1", play_land_id, game.state_hash)

    assert [%{card_id: "raugrin-triome", id: triome_id}] =
             game.players["p1"].zones.battlefield

    refute Enum.any?(
             Rules.legal_actions(game, "p1", "p1"),
             &(&1.id == "activate:#{triome_id}:0")
           )

    assert {:error, :invalid_activated_source_zone} =
             Rules.apply_action(game, %Action{
               id: "activate:#{triome_id}:0",
               player_id: "p1",
               type: :activate_ability,
               args: %{object_id: triome_id, ability_index: 0}
             })
  end

  test "capability-derived cycling land resolves with an empty library without deferral" do
    assert {:ok, game} =
             Rules.new_game(
               cycling_land_snapshot_bundle(),
               :commander,
               cycling_land_seats(),
               "seed-cycling-land-empty-library"
             )

    game =
      game
      |> complete_setup()
      |> advance_to_precombat_main!()
      |> put_player_card_in_hand("p1", "rain-slicked-copse")
      |> put_test_library("p1", [])
      |> put_in([Access.key!(:mana_pools), "p1"], %ManaPool{colorless: 2})
      |> refresh_state_hash()

    cycling_hand_id = hand_object_id(game, "p1", "rain-slicked-copse")

    assert %Action{id: activate_id} =
             Enum.find(
               Rules.legal_actions(game, "p1", "p1"),
               &(&1.id == "activate:#{cycling_hand_id}:0")
             )

    assert {:ok, game} =
             Rules.apply_legal_action(game, "p1", "p1", activate_id, game.state_hash)

    game = pass_priority_round_via_legal!(game)

    assert game.stack == []
    assert game.players["p1"].zones.library == []
    refute Enum.any?(game.players["p1"].zones.hand, &(&1.card_id == "rain-slicked-copse"))

    assert [%{card_id: "rain-slicked-copse", id: ^cycling_hand_id, zone: :graveyard}] =
             game.players["p1"].zones.graveyard

    refute Enum.any?(game.events, &(&1.type == :capability_effect_deferred))

    assert Enum.any?(
             game.events,
             &(&1.type == :draw_effect_failed and &1.metadata.reason == :empty_library)
           )
  end

  test "capability-derived basic-count dual land enters tapped with fewer than two own basic lands" do
    assert {:ok, game} =
             Rules.new_game(
               basic_count_dual_land_snapshot_bundle(),
               :commander,
               basic_count_dual_land_seats(),
               "seed-basic-count-tapped"
             )

    game =
      game
      |> complete_setup()
      |> advance_to_precombat_main!()
      |> put_test_battlefield("p1", [
        basic_land_card("support-plains", "Plains", ["Plains"])
      ])
      |> put_player_card_in_hand("p1", "radiant-summit")

    radiant_hand_id = hand_object_id(game, "p1", "radiant-summit")

    assert %Action{id: play_land_id, type: :play_land} =
             Enum.find(
               Rules.legal_actions(game, "p1", "p1"),
               &(&1.id == "play_land:#{radiant_hand_id}")
             )

    assert {:ok, game} =
             Rules.apply_legal_action(game, "p1", "p1", play_land_id, game.state_hash)

    assert %{
             id: radiant_summit_id,
             tapped?: true,
             metadata: %{
               effects: [
                 %{
                   type: :enters_tapped_unless_controller_controls_basic_lands,
                   min_lands: 2
                 }
               ],
               land?: true
             }
           } =
             Enum.find(game.players["p1"].zones.battlefield, &(&1.card_id == "radiant-summit"))

    refute Enum.any?(game.events, &(&1.type == :capability_effect_deferred))

    refute Enum.any?(
             Rules.legal_actions(game, "p1", "p1"),
             &(&1.id == "activate_mana:#{radiant_summit_id}:0")
           )

    assert {:error, :object_tapped} =
             Rules.apply_action(game, %Action{
               id: "activate_mana:#{radiant_summit_id}:0",
               player_id: "p1",
               type: :activate_mana_ability,
               args: %{object_id: radiant_summit_id, ability_index: 0}
             })
  end

  test "capability-derived basic-count dual land enters untapped with two own basic lands" do
    assert {:ok, game} =
             Rules.new_game(
               basic_count_dual_land_snapshot_bundle(),
               :commander,
               basic_count_dual_land_seats(),
               "seed-basic-count-untapped"
             )

    game =
      game
      |> complete_setup()
      |> advance_to_precombat_main!()
      |> put_test_battlefield("p1", [
        basic_land_card("support-plains", "Plains", ["Plains"]),
        basic_land_card("support-mountain", "Mountain", ["Mountain"])
      ])
      |> put_player_card_in_hand("p1", "radiant-summit")

    radiant_hand_id = hand_object_id(game, "p1", "radiant-summit")

    assert %Action{id: play_land_id, type: :play_land} =
             Enum.find(
               Rules.legal_actions(game, "p1", "p1"),
               &(&1.id == "play_land:#{radiant_hand_id}")
             )

    assert {:ok, game} =
             Rules.apply_legal_action(game, "p1", "p1", play_land_id, game.state_hash)

    assert %{
             id: radiant_summit_id,
             tapped?: false
           } =
             Enum.find(game.players["p1"].zones.battlefield, &(&1.card_id == "radiant-summit"))

    assert %Action{
             id: activate_id,
             type: :activate_mana_ability,
             input_keys: [:color],
             inputs: [
               %ActionInput{
                 key: :color,
                 kind: :mana_color,
                 options: [:red, :white],
                 visibility: :controller
               }
             ]
           } =
             Enum.find(
               Rules.legal_actions(game, "p1", "p1"),
               &(&1.id == "activate_mana:#{radiant_summit_id}:0")
             )

    assert {:error, :mana_color_not_in_choices} =
             Rules.apply_legal_action(game, "p1", "p1", activate_id, game.state_hash, %{
               color: "U"
             })

    assert {:ok, game} =
             Rules.apply_legal_action(game, "p1", "p1", activate_id, game.state_hash, %{
               color: "R"
             })

    assert game.mana_pools["p1"].red == 1

    assert %{tapped?: true} =
             Enum.find(game.players["p1"].zones.battlefield, &(&1.id == radiant_summit_id))

    refute Enum.any?(game.events, &(&1.type == :capability_effect_deferred))
  end

  test "capability-derived basic-count dual land ignores opponent basic lands" do
    assert {:ok, game} =
             Rules.new_game(
               basic_count_dual_land_snapshot_bundle(),
               :commander,
               basic_count_dual_land_seats(),
               "seed-basic-count-opponent"
             )

    game =
      game
      |> complete_setup()
      |> advance_to_precombat_main!()
      |> put_test_battlefield("p2", [
        basic_land_card("opponent-plains", "Plains", ["Plains"]),
        basic_land_card("opponent-mountain", "Mountain", ["Mountain"])
      ])
      |> put_player_card_in_hand("p1", "radiant-summit")

    radiant_hand_id = hand_object_id(game, "p1", "radiant-summit")

    assert %Action{id: play_land_id, type: :play_land} =
             Enum.find(
               Rules.legal_actions(game, "p1", "p1"),
               &(&1.id == "play_land:#{radiant_hand_id}")
             )

    assert {:ok, game} =
             Rules.apply_legal_action(game, "p1", "p1", play_land_id, game.state_hash)

    assert %{tapped?: true} =
             Enum.find(game.players["p1"].zones.battlefield, &(&1.card_id == "radiant-summit"))
  end

  test "capability-derived basic-count dual land ignores own typed nonbasic lands" do
    assert {:ok, game} =
             Rules.new_game(
               basic_count_dual_land_snapshot_bundle(),
               :commander,
               basic_count_dual_land_seats(),
               "seed-basic-count-nonbasic"
             )

    game =
      game
      |> complete_setup()
      |> advance_to_precombat_main!()
      |> put_test_battlefield("p1", [
        subtype_land("hallowed-fountain", ["Plains", "Island"]),
        subtype_land("clifftop-retreat", ["Mountain", "Plains"])
      ])
      |> put_player_card_in_hand("p1", "radiant-summit")

    radiant_hand_id = hand_object_id(game, "p1", "radiant-summit")

    assert %Action{id: play_land_id, type: :play_land} =
             Enum.find(
               Rules.legal_actions(game, "p1", "p1"),
               &(&1.id == "play_land:#{radiant_hand_id}")
             )

    assert {:ok, game} =
             Rules.apply_legal_action(game, "p1", "p1", play_land_id, game.state_hash)

    assert %{tapped?: true} =
             Enum.find(game.players["p1"].zones.battlefield, &(&1.card_id == "radiant-summit"))
  end

  test "capability-derived Vernal Fen enters untapped with two own basic lands" do
    assert {:ok, game} =
             Rules.new_game(
               basic_count_dual_land_snapshot_bundle(),
               :commander,
               basic_count_dual_land_seats(),
               "seed-vernal-fen-untapped"
             )

    game =
      game
      |> complete_setup()
      |> advance_to_precombat_main!()
      |> put_test_battlefield("p1", [
        basic_land_card("support-swamp", "Swamp", ["Swamp"]),
        basic_land_card("support-forest", "Forest", ["Forest"])
      ])
      |> put_player_card_in_hand("p1", "vernal-fen")

    vernal_hand_id = hand_object_id(game, "p1", "vernal-fen")

    assert %Action{id: play_land_id, type: :play_land} =
             Enum.find(
               Rules.legal_actions(game, "p1", "p1"),
               &(&1.id == "play_land:#{vernal_hand_id}")
             )

    assert {:ok, game} =
             Rules.apply_legal_action(game, "p1", "p1", play_land_id, game.state_hash)

    assert %{
             id: vernal_fen_id,
             tapped?: false,
             metadata: %{
               effects: [
                 %{
                   type: :enters_tapped_unless_controller_controls_basic_lands,
                   min_lands: 2
                 }
               ]
             }
           } = Enum.find(game.players["p1"].zones.battlefield, &(&1.card_id == "vernal-fen"))

    assert %Action{
             id: activate_id,
             type: :activate_mana_ability,
             input_keys: [:color],
             inputs: [
               %ActionInput{
                 key: :color,
                 kind: :mana_color,
                 options: [:black, :green],
                 visibility: :controller
               }
             ]
           } =
             Enum.find(
               Rules.legal_actions(game, "p1", "p1"),
               &(&1.id == "activate_mana:#{vernal_fen_id}:0")
             )

    assert {:ok, game} =
             Rules.apply_legal_action(game, "p1", "p1", activate_id, game.state_hash, %{
               color: "B"
             })

    assert game.mana_pools["p1"].black == 1

    assert %{tapped?: true} =
             Enum.find(game.players["p1"].zones.battlefield, &(&1.id == vernal_fen_id))

    refute Enum.any?(game.events, &(&1.type == :capability_effect_deferred))
  end

  test "capability-derived slow land enters tapped with fewer than two other own lands" do
    assert {:ok, game} =
             Rules.new_game(
               slow_land_snapshot_bundle(),
               :commander,
               slow_land_seats(),
               "seed-slow-land-tapped"
             )

    game =
      game
      |> complete_setup()
      |> advance_to_precombat_main!()
      |> put_test_battlefield("p1", [subtype_land("support-land", [])])
      |> put_player_card_in_hand("p1", "stormcarved-coast")

    stormcarved_hand_id = hand_object_id(game, "p1", "stormcarved-coast")

    assert %Action{id: play_land_id, type: :play_land} =
             Enum.find(
               Rules.legal_actions(game, "p1", "p1"),
               &(&1.id == "play_land:#{stormcarved_hand_id}")
             )

    assert {:ok, game} =
             Rules.apply_legal_action(game, "p1", "p1", play_land_id, game.state_hash)

    assert %{
             id: stormcarved_coast_id,
             tapped?: true,
             metadata: %{
               effects: [
                 %{
                   type: :enters_tapped_unless_controller_controls_other_lands,
                   min_lands: 2
                 }
               ],
               land?: true
             }
           } =
             Enum.find(
               game.players["p1"].zones.battlefield,
               &(&1.card_id == "stormcarved-coast")
             )

    refute Enum.any?(game.events, &(&1.type == :capability_effect_deferred))

    refute Enum.any?(
             Rules.legal_actions(game, "p1", "p1"),
             &(&1.id == "activate_mana:#{stormcarved_coast_id}:0")
           )

    assert {:error, :object_tapped} =
             Rules.apply_action(game, %Action{
               id: "activate_mana:#{stormcarved_coast_id}:0",
               player_id: "p1",
               type: :activate_mana_ability,
               args: %{object_id: stormcarved_coast_id, ability_index: 0}
             })
  end

  test "capability-derived slow land enters untapped with two own other lands" do
    assert {:ok, game} =
             Rules.new_game(
               slow_land_snapshot_bundle(),
               :commander,
               slow_land_seats(),
               "seed-slow-land-untapped"
             )

    game =
      game
      |> complete_setup()
      |> advance_to_precombat_main!()
      |> put_test_battlefield("p1", [
        subtype_land("support-land-a", []),
        subtype_land("support-land-b", [])
      ])
      |> put_player_card_in_hand("p1", "stormcarved-coast")

    stormcarved_hand_id = hand_object_id(game, "p1", "stormcarved-coast")

    assert %Action{id: play_land_id, type: :play_land} =
             Enum.find(
               Rules.legal_actions(game, "p1", "p1"),
               &(&1.id == "play_land:#{stormcarved_hand_id}")
             )

    assert {:ok, game} =
             Rules.apply_legal_action(game, "p1", "p1", play_land_id, game.state_hash)

    assert %{
             id: stormcarved_coast_id,
             tapped?: false
           } =
             Enum.find(
               game.players["p1"].zones.battlefield,
               &(&1.card_id == "stormcarved-coast")
             )

    assert %Action{
             id: activate_id,
             type: :activate_mana_ability,
             input_keys: [:color],
             inputs: [
               %ActionInput{
                 key: :color,
                 kind: :mana_color,
                 options: [:blue, :red],
                 visibility: :controller
               }
             ]
           } =
             Enum.find(
               Rules.legal_actions(game, "p1", "p1"),
               &(&1.id == "activate_mana:#{stormcarved_coast_id}:0")
             )

    assert {:error, :mana_color_not_in_choices} =
             Rules.apply_legal_action(game, "p1", "p1", activate_id, game.state_hash, %{
               color: "W"
             })

    assert {:ok, game} =
             Rules.apply_legal_action(game, "p1", "p1", activate_id, game.state_hash, %{
               color: "U"
             })

    assert game.mana_pools["p1"].blue == 1

    assert %{tapped?: true} =
             Enum.find(game.players["p1"].zones.battlefield, &(&1.id == stormcarved_coast_id))

    refute Enum.any?(game.events, &(&1.type == :capability_effect_deferred))
  end

  test "capability-derived slow land ignores opponent lands" do
    assert {:ok, game} =
             Rules.new_game(
               slow_land_snapshot_bundle(),
               :commander,
               slow_land_seats(),
               "seed-slow-land-opponent"
             )

    game =
      game
      |> complete_setup()
      |> advance_to_precombat_main!()
      |> put_test_battlefield("p2", [
        subtype_land("opponent-land-a", []),
        subtype_land("opponent-land-b", [])
      ])
      |> put_player_card_in_hand("p1", "sundown-pass")

    sundown_hand_id = hand_object_id(game, "p1", "sundown-pass")

    assert %Action{id: play_land_id, type: :play_land} =
             Enum.find(
               Rules.legal_actions(game, "p1", "p1"),
               &(&1.id == "play_land:#{sundown_hand_id}")
             )

    assert {:ok, game} =
             Rules.apply_legal_action(game, "p1", "p1", play_land_id, game.state_hash)

    assert %{tapped?: true} =
             Enum.find(game.players["p1"].zones.battlefield, &(&1.card_id == "sundown-pass"))
  end

  test "capability-derived turbulent land enters tapped below eight opponent lands" do
    assert {:ok, game} =
             Rules.new_game(
               turbulent_land_snapshot_bundle(),
               :commander,
               turbulent_land_seats(),
               "seed-turbulent-land-tapped"
             )

    game =
      game
      |> complete_setup()
      |> advance_to_precombat_main!()
      |> put_test_battlefield("p2", support_lands(7))
      |> put_player_card_in_hand("p1", "turbulent-steppe")

    turbulent_steppe_hand_id = hand_object_id(game, "p1", "turbulent-steppe")

    assert %Action{id: play_land_id, type: :play_land} =
             Enum.find(
               Rules.legal_actions(game, "p1", "p1"),
               &(&1.id == "play_land:#{turbulent_steppe_hand_id}")
             )

    assert {:ok, game} =
             Rules.apply_legal_action(game, "p1", "p1", play_land_id, game.state_hash)

    assert %{
             id: turbulent_steppe_id,
             tapped?: true,
             metadata: %{
               effects: [
                 %{
                   type: :enters_tapped_unless_opponents_control_lands,
                   min_lands: 8
                 }
               ],
               land?: true
             }
           } =
             Enum.find(
               game.players["p1"].zones.battlefield,
               &(&1.card_id == "turbulent-steppe")
             )

    refute Enum.any?(game.events, &(&1.type == :capability_effect_deferred))

    refute Enum.any?(
             Rules.legal_actions(game, "p1", "p1"),
             &(&1.id == "activate_mana:#{turbulent_steppe_id}:0")
           )

    assert {:error, :object_tapped} =
             Rules.apply_action(game, %Action{
               id: "activate_mana:#{turbulent_steppe_id}:0",
               player_id: "p1",
               type: :activate_mana_ability,
               args: %{object_id: turbulent_steppe_id, ability_index: 0}
             })
  end

  test "capability-derived turbulent land enters untapped at eight opponent lands" do
    assert {:ok, game} =
             Rules.new_game(
               turbulent_land_snapshot_bundle(),
               :commander,
               turbulent_land_seats(),
               "seed-turbulent-land-untapped"
             )

    game =
      game
      |> complete_setup()
      |> advance_to_precombat_main!()
      |> put_test_battlefield("p2", support_lands(8))
      |> put_player_card_in_hand("p1", "turbulent-wilderness")

    turbulent_wilderness_hand_id = hand_object_id(game, "p1", "turbulent-wilderness")

    assert %Action{id: play_land_id, type: :play_land} =
             Enum.find(
               Rules.legal_actions(game, "p1", "p1"),
               &(&1.id == "play_land:#{turbulent_wilderness_hand_id}")
             )

    assert {:ok, game} =
             Rules.apply_legal_action(game, "p1", "p1", play_land_id, game.state_hash)

    assert %{
             id: turbulent_wilderness_id,
             tapped?: false
           } =
             Enum.find(
               game.players["p1"].zones.battlefield,
               &(&1.card_id == "turbulent-wilderness")
             )

    assert %Action{
             id: activate_id,
             type: :activate_mana_ability,
             input_keys: [:color],
             inputs: [
               %ActionInput{
                 key: :color,
                 kind: :mana_color,
                 options: [:green, :blue],
                 visibility: :controller
               }
             ]
           } =
             Enum.find(
               Rules.legal_actions(game, "p1", "p1"),
               &(&1.id == "activate_mana:#{turbulent_wilderness_id}:0")
             )

    assert {:error, :mana_color_not_in_choices} =
             Rules.apply_legal_action(game, "p1", "p1", activate_id, game.state_hash, %{
               color: "B"
             })

    assert {:ok, game} =
             Rules.apply_legal_action(game, "p1", "p1", activate_id, game.state_hash, %{
               color: "G"
             })

    assert game.mana_pools["p1"].green == 1

    assert %{tapped?: true} =
             Enum.find(game.players["p1"].zones.battlefield, &(&1.id == turbulent_wilderness_id))

    refute Enum.any?(game.events, &(&1.type == :capability_effect_deferred))
  end

  test "capability-derived turbulent land ignores controller lands" do
    assert {:ok, game} =
             Rules.new_game(
               turbulent_land_snapshot_bundle(),
               :commander,
               turbulent_land_seats(),
               "seed-turbulent-land-controller"
             )

    game =
      game
      |> complete_setup()
      |> advance_to_precombat_main!()
      |> put_test_battlefield("p1", support_lands(8))
      |> put_player_card_in_hand("p1", "turbulent-moor")

    turbulent_moor_hand_id = hand_object_id(game, "p1", "turbulent-moor")

    assert %Action{id: play_land_id, type: :play_land} =
             Enum.find(
               Rules.legal_actions(game, "p1", "p1"),
               &(&1.id == "play_land:#{turbulent_moor_hand_id}")
             )

    assert {:ok, game} =
             Rules.apply_legal_action(game, "p1", "p1", play_land_id, game.state_hash)

    assert %{tapped?: true} =
             Enum.find(game.players["p1"].zones.battlefield, &(&1.card_id == "turbulent-moor"))
  end

  test "capability-derived turbulent land counts opponent lands collectively" do
    assert {:ok, game} =
             Rules.new_game(
               turbulent_land_snapshot_bundle(),
               :commander,
               turbulent_land_seats(),
               "seed-turbulent-land-collective"
             )

    game =
      game
      |> complete_setup()
      |> advance_to_precombat_main!()
      |> put_test_battlefield("p2", support_lands(4))
      |> put_test_battlefield("p3", support_lands(4))
      |> put_player_card_in_hand("p1", "turbulent-fen")

    turbulent_fen_hand_id = hand_object_id(game, "p1", "turbulent-fen")

    assert %Action{id: play_land_id, type: :play_land} =
             Enum.find(
               Rules.legal_actions(game, "p1", "p1"),
               &(&1.id == "play_land:#{turbulent_fen_hand_id}")
             )

    assert {:ok, game} =
             Rules.apply_legal_action(game, "p1", "p1", play_land_id, game.state_hash)

    assert %{tapped?: false} =
             Enum.find(game.players["p1"].zones.battlefield, &(&1.card_id == "turbulent-fen"))
  end

  test "capability-derived artifact Bridge enters tapped, produces mana, and survives destroy" do
    assert {:ok, game} =
             Rules.new_game(
               artifact_bridge_land_snapshot_bundle(),
               :commander,
               artifact_bridge_land_seats(),
               "seed-artifact-bridge"
             )

    game =
      game
      |> complete_setup()
      |> advance_to_precombat_main!()
      |> put_player_card_in_hand("p1", "razortide-bridge")

    bridge_hand_id = hand_object_id(game, "p1", "razortide-bridge")

    assert %Action{id: play_land_id, type: :play_land} =
             Enum.find(
               Rules.legal_actions(game, "p1", "p1"),
               &(&1.id == "play_land:#{bridge_hand_id}")
             )

    assert {:ok, game} =
             Rules.apply_legal_action(game, "p1", "p1", play_land_id, game.state_hash)

    assert %{
             id: bridge_id,
             tapped?: true,
             metadata: %{
               card_types: ["Artifact", "Land"],
               effects: [%{type: :enters_tapped}, %{type: :indestructible}],
               indestructible?: true,
               land?: true
             }
           } =
             Enum.find(game.players["p1"].zones.battlefield, &(&1.card_id == "razortide-bridge"))

    game =
      game
      |> update_in(
        [Access.key!(:players), "p1", Access.key!(:zones), Access.key!(:battlefield)],
        fn battlefield ->
          Enum.map(battlefield, fn
            %Object{id: ^bridge_id} = object -> %{object | tapped?: false}
            object -> object
          end)
        end
      )
      |> refresh_state_hash()

    assert %Action{
             id: activate_id,
             type: :activate_mana_ability,
             input_keys: [:color],
             inputs: [
               %ActionInput{
                 key: :color,
                 kind: :mana_color,
                 options: [:white, :blue],
                 visibility: :controller
               }
             ]
           } =
             Enum.find(
               Rules.legal_actions(game, "p1", "p1"),
               &(&1.id == "activate_mana:#{bridge_id}:0")
             )

    assert {:ok, game} =
             Rules.apply_legal_action(game, "p1", "p1", activate_id, game.state_hash, %{
               color: "U"
             })

    assert game.mana_pools["p1"].blue == 1

    game =
      game
      |> put_player_card_in_hand("p1", "fracture")
      |> put_in([Access.key!(:mana_pools), "p1"], %ManaPool{white: 1, black: 1})
      |> refresh_state_hash()

    assert destroy_bridge_id =
             Rules.legal_actions(game, "p1", "p1")
             |> Enum.map(& &1.id)
             |> Enum.find(&String.ends_with?(&1, ":target:#{bridge_id}"))

    assert {:ok, game} =
             Rules.apply_legal_action(game, "p1", "p1", destroy_bridge_id, game.state_hash)

    game = pass_priority_round!(game)

    assert [%{card_id: "razortide-bridge", id: ^bridge_id}] =
             game.players["p1"].zones.battlefield

    assert Enum.map(game.players["p1"].zones.graveyard, & &1.card_id) == ["fracture"]

    assert Enum.any?(
             game.events,
             &(&1.type == :capability_effect_applied and &1.metadata.effect == :destroy and
                 &1.metadata.prevented_by == :indestructible and
                 &1.metadata.target_id == bridge_id)
           )

    refute Enum.any?(game.events, &(&1.type == :capability_effect_deferred))
  end

  test "capability-derived Terramorphic Expanse searches a basic land tapped" do
    assert {:ok, game} =
             Rules.new_game(
               fetch_land_snapshot_bundle(),
               :commander,
               fetch_land_seats(),
               "seed-fetch"
             )

    game =
      game
      |> complete_setup()
      |> advance_to_precombat_main!()
      |> put_player_card_in_hand("p1", "terramorphic-expanse")
      |> put_test_library("p1", [
        basic_land_card("basic-island", "Island", ["Island"]),
        basic_land_card("basic-plains", "Plains", ["Plains"]),
        nonland_card("nonland-artifact")
      ])

    assert %Action{id: play_land_id, type: :play_land} =
             Enum.find(Rules.legal_actions(game, "p1", "p1"), &(&1.type == :play_land))

    assert {:ok, game} =
             Rules.apply_legal_action(game, "p1", "p1", play_land_id, game.state_hash)

    assert %Object{id: terramorphic_id} =
             Enum.find(
               game.players["p1"].zones.battlefield,
               &(&1.card_id == "terramorphic-expanse")
             )

    assert %Action{
             id: activate_id,
             type: :activate_ability,
             input_keys: [:library_card_id],
             inputs: [
               %ActionInput{
                 key: :library_card_id,
                 kind: :library_card,
                 options: options,
                 visibility: :controller
               }
             ],
             costs: [
               %ActivationCostRequest{
                 tap?: true,
                 sacrifice_self?: true,
                 life: 0
               }
             ]
           } =
             Enum.find(
               Rules.legal_actions(game, "p1", "p1"),
               &(&1.id == "activate:#{terramorphic_id}:0")
             )

    option_ids = Enum.map(options, & &1.id)
    assert option_ids == ["p1:library:0", "p1:library:1"]

    assert {:error, :invalid_library_card_choice} =
             Rules.apply_legal_action(game, "p1", "p1", activate_id, game.state_hash, %{
               library_card_id: "p1:library:2"
             })

    assert {:ok, game} =
             Rules.apply_legal_action(game, "p1", "p1", activate_id, game.state_hash, %{
               "library_card_id" => "p1:library:0"
             })

    assert [%{id: ^terramorphic_id, zone: :graveyard}] = game.players["p1"].zones.graveyard
    assert [%{type: :activated_ability}] = game.stack

    expected_remaining_library_order =
      game.players["p1"].zones.library
      |> Enum.reject(&(&1.id == "p1:library:0"))
      |> deterministic_test_shuffle({game.seed, hd(game.stack).id, :library_search}, "p1")
      |> Enum.map(& &1.card_id)

    assert [%{id: public_stack_id, targets: []} = public_stack_item] =
             Rules.view(game, :public).stack

    refute Map.has_key?(public_stack_item, :payload)
    refute Map.has_key?(public_stack_item, :selected_library_card_id)
    assert public_stack_id == hd(game.stack).id

    game = pass_priority_round_via_legal!(game)

    assert %Object{card_id: "basic-island", zone: :battlefield, tapped?: true} =
             Enum.find(game.players["p1"].zones.battlefield, &(&1.card_id == "basic-island"))

    assert Enum.map(game.players["p1"].zones.library, & &1.card_id) ==
             expected_remaining_library_order

    refute Enum.any?(game.events, &(&1.type == :capability_effect_deferred))
  end

  test "capability-derived Sakura-Tribe Elder sacrifices to search a basic land tapped" do
    assert {:ok, game} =
             Rules.new_game(
               basic_land_searcher_snapshot_bundle(),
               :commander,
               basic_land_searcher_seats(),
               "seed-sakura-search"
             )

    game =
      game
      |> complete_setup()
      |> advance_to_precombat_main!()
      |> put_player_card_on_battlefield("p1", "sakura-tribe-elder")
      |> put_test_library("p1", [
        basic_land_card("basic-forest", "Forest", ["Forest"]),
        basic_land_card("basic-swamp", "Swamp", ["Swamp"]),
        nonland_card("nonland-artifact")
      ])

    assert %Object{id: sakura_id} = battlefield_object(game, "p1", "sakura-tribe-elder")

    assert %Action{
             id: activate_id,
             type: :activate_ability,
             input_keys: [:library_card_id],
             inputs: [
               %ActionInput{
                 key: :library_card_id,
                 kind: :library_card,
                 options: options,
                 visibility: :controller
               }
             ],
             costs: [
               %ActivationCostRequest{
                 tap?: false,
                 sacrifice_self?: true,
                 life: 0
               }
             ]
           } =
             Enum.find(
               Rules.legal_actions(game, "p1", "p1"),
               &(&1.id == "activate:#{sakura_id}:0")
             )

    assert Enum.map(options, & &1.id) == ["p1:library:0", "p1:library:1"]

    assert {:error, :library_card_choice_required} =
             Rules.apply_legal_action(game, "p1", "p1", activate_id, game.state_hash)

    assert {:error, :invalid_library_card_choice} =
             Rules.apply_legal_action(game, "p1", "p1", activate_id, game.state_hash, %{
               library_card_id: "p1:library:2"
             })

    assert {:ok, game} =
             Rules.apply_legal_action(game, "p1", "p1", activate_id, game.state_hash, %{
               "library_card_id" => "p1:library:0"
             })

    assert [%{card_id: "sakura-tribe-elder", id: ^sakura_id, zone: :graveyard}] =
             game.players["p1"].zones.graveyard

    assert [%{type: :activated_ability}] = game.stack

    expected_remaining_library_order =
      game.players["p1"].zones.library
      |> Enum.reject(&(&1.id == "p1:library:0"))
      |> deterministic_test_shuffle({game.seed, hd(game.stack).id, :library_search}, "p1")
      |> Enum.map(& &1.card_id)

    game = pass_priority_round_via_legal!(game)

    assert %Object{card_id: "basic-forest", zone: :battlefield, tapped?: true} =
             Enum.find(game.players["p1"].zones.battlefield, &(&1.card_id == "basic-forest"))

    refute Enum.any?(
             game.players["p1"].zones.battlefield,
             &(&1.card_id == "sakura-tribe-elder")
           )

    assert Enum.map(game.players["p1"].zones.library, & &1.card_id) ==
             expected_remaining_library_order

    refute Enum.any?(game.events, &(&1.type == :capability_effect_deferred))
  end

  test "capability-derived Nature's Lore casts with an explicit Forest choice" do
    assert {:ok, game} =
             Rules.new_game(
               forest_search_snapshot_bundle(),
               :commander,
               forest_search_seats(),
               "seed-forest-search"
             )

    game =
      game
      |> complete_setup()
      |> advance_to_precombat_main!()
      |> put_player_card_in_hand("p1", "natures-lore")
      |> put_test_library("p1", [
        subtype_land("stomping-ground", ["Mountain", "Forest"]),
        basic_land_card("basic-forest", "Forest", ["Forest"]),
        basic_land_card("basic-island", "Island", ["Island"])
      ])
      |> put_in([Access.key!(:mana_pools), "p1"], %ManaPool{green: 1, colorless: 1})
      |> refresh_state_hash()

    assert %Action{
             id: cast_id,
             type: :cast_spell,
             input_keys: [:library_card_id],
             inputs: [
               %ActionInput{
                 key: :library_card_id,
                 kind: :library_card,
                 options: options,
                 visibility: :controller
               }
             ]
           } =
             Enum.find(
               Rules.legal_actions(game, "p1", "p1"),
               &(&1.type == :cast_spell and
                   &1.args.object_id == hand_object_id(game, "p1", "natures-lore"))
             )

    assert Enum.map(options, & &1.id) == ["p1:library:0", "p1:library:1"]

    assert {:error, :library_card_choice_required} =
             Rules.apply_legal_action(game, "p1", "p1", cast_id, game.state_hash)

    assert {:error, :invalid_library_card_choice} =
             Rules.apply_legal_action(game, "p1", "p1", cast_id, game.state_hash, %{
               library_card_id: "p1:library:2"
             })

    assert {:ok, game} =
             Rules.apply_legal_action(game, "p1", "p1", cast_id, game.state_hash, %{
               "library_card_id" => "p1:library:0"
             })

    assert [%{type: :spell, object: %{card_id: "natures-lore"}}] = game.stack
    assert ManaPool.total(game.mana_pools["p1"]) == 0

    expected_remaining_library_order =
      game.players["p1"].zones.library
      |> Enum.reject(&(&1.id == "p1:library:0"))
      |> deterministic_test_shuffle({game.seed, hd(game.stack).id, :library_search}, "p1")
      |> Enum.map(& &1.card_id)

    assert [%{id: public_stack_id, targets: []} = public_stack_item] =
             Rules.view(game, :public).stack

    refute Map.has_key?(public_stack_item, :payload)
    refute Map.has_key?(public_stack_item, :selected_library_card_id)
    assert public_stack_id == hd(game.stack).id

    game = pass_priority_round_via_legal!(game)

    assert %Object{card_id: "stomping-ground", zone: :battlefield, tapped?: false} =
             Enum.find(game.players["p1"].zones.battlefield, &(&1.card_id == "stomping-ground"))

    assert Enum.map(game.players["p1"].zones.graveyard, & &1.card_id) == ["natures-lore"]

    assert Enum.map(game.players["p1"].zones.library, & &1.card_id) ==
             expected_remaining_library_order

    refute Enum.any?(game.events, &(&1.type == :capability_effect_deferred))
  end

  test "capability-derived Fabled Passage untaps the fetched land at four lands" do
    assert {:ok, game} =
             Rules.new_game(
               fetch_land_snapshot_bundle(),
               :commander,
               fetch_land_seats(),
               "seed-fabled"
             )

    game =
      game
      |> complete_setup()
      |> advance_to_precombat_main!()
      |> put_test_battlefield("p1", support_lands(3))
      |> put_player_card_in_hand("p1", "fabled-passage")
      |> put_test_library("p1", [basic_land_card("basic-island", "Island", ["Island"])])

    fabled_hand_id = hand_object_id(game, "p1", "fabled-passage")

    assert %Action{id: play_land_id, type: :play_land} =
             Enum.find(
               Rules.legal_actions(game, "p1", "p1"),
               &(&1.id == "play_land:#{fabled_hand_id}")
             )

    assert {:ok, game} =
             Rules.apply_legal_action(game, "p1", "p1", play_land_id, game.state_hash)

    assert %Object{id: fabled_id} =
             Enum.find(game.players["p1"].zones.battlefield, &(&1.card_id == "fabled-passage"))

    assert %Action{id: activate_id} =
             Enum.find(
               Rules.legal_actions(game, "p1", "p1"),
               &(&1.id == "activate:#{fabled_id}:0")
             )

    assert {:ok, game} =
             Rules.apply_legal_action(game, "p1", "p1", activate_id, game.state_hash, %{
               library_card_id: "p1:library:0"
             })

    game = pass_priority_round_via_legal!(game)

    assert %Object{card_id: "basic-island", tapped?: false} =
             Enum.find(game.players["p1"].zones.battlefield, &(&1.card_id == "basic-island"))

    assert controlled_land_count(game, "p1") == 4
  end

  test "capability-derived Fabled Passage leaves the fetched land tapped below four lands" do
    assert {:ok, game} =
             Rules.new_game(
               fetch_land_snapshot_bundle(),
               :commander,
               fetch_land_seats(),
               "seed-fabled-below-four"
             )

    game =
      game
      |> complete_setup()
      |> advance_to_precombat_main!()
      |> put_test_battlefield("p1", support_lands(2))
      |> put_player_card_in_hand("p1", "fabled-passage")
      |> put_test_library("p1", [basic_land_card("basic-island", "Island", ["Island"])])

    fabled_hand_id = hand_object_id(game, "p1", "fabled-passage")

    assert %Action{id: play_land_id, type: :play_land} =
             Enum.find(
               Rules.legal_actions(game, "p1", "p1"),
               &(&1.id == "play_land:#{fabled_hand_id}")
             )

    assert {:ok, game} =
             Rules.apply_legal_action(game, "p1", "p1", play_land_id, game.state_hash)

    assert %Object{id: fabled_id} =
             Enum.find(game.players["p1"].zones.battlefield, &(&1.card_id == "fabled-passage"))

    assert %Action{id: activate_id} =
             Enum.find(
               Rules.legal_actions(game, "p1", "p1"),
               &(&1.id == "activate:#{fabled_id}:0")
             )

    assert {:ok, game} =
             Rules.apply_legal_action(game, "p1", "p1", activate_id, game.state_hash, %{
               library_card_id: "p1:library:0"
             })

    game = pass_priority_round_via_legal!(game)

    assert %Object{card_id: "basic-island", tapped?: true} =
             Enum.find(game.players["p1"].zones.battlefield, &(&1.card_id == "basic-island"))

    assert controlled_land_count(game, "p1") == 3
  end

  test "capability-derived Flooded Strand pays life and searches Plains or Island lands" do
    assert {:ok, game} =
             Rules.new_game(
               fetch_land_snapshot_bundle(),
               :commander,
               fetch_land_seats(),
               "seed-flooded-strand"
             )

    game =
      game
      |> complete_setup()
      |> advance_to_precombat_main!()
      |> put_player_card_in_hand("p1", "flooded-strand")
      |> put_test_library("p1", [
        subtype_land("hallowed-fountain", ["Plains", "Island"]),
        basic_land_card("basic-swamp", "Swamp", ["Swamp"]),
        basic_land_card("basic-island", "Island", ["Island"])
      ])

    flooded_hand_id = hand_object_id(game, "p1", "flooded-strand")

    assert %Action{id: play_land_id, type: :play_land} =
             Enum.find(
               Rules.legal_actions(game, "p1", "p1"),
               &(&1.id == "play_land:#{flooded_hand_id}")
             )

    assert {:ok, game} =
             Rules.apply_legal_action(game, "p1", "p1", play_land_id, game.state_hash)

    assert %Object{id: flooded_id} =
             Enum.find(game.players["p1"].zones.battlefield, &(&1.card_id == "flooded-strand"))

    assert %Action{
             id: activate_id,
             inputs: [%ActionInput{options: options}],
             costs: [%ActivationCostRequest{life: 1, sacrifice_self?: true}]
           } =
             Enum.find(
               Rules.legal_actions(game, "p1", "p1"),
               &(&1.id == "activate:#{flooded_id}:0")
             )

    assert Enum.map(options, & &1.id) == ["p1:library:0", "p1:library:2"]

    assert {:ok, game} =
             Rules.apply_legal_action(game, "p1", "p1", activate_id, game.state_hash, %{
               library_card_id: "p1:library:0"
             })

    assert game.players["p1"].life == 39
    assert Enum.any?(game.events, &(&1.type == :life_paid and &1.metadata.amount == 1))
    assert [%{id: ^flooded_id, zone: :graveyard}] = game.players["p1"].zones.graveyard

    game = pass_priority_round_via_legal!(game)

    assert %Object{card_id: "hallowed-fountain", zone: :battlefield, tapped?: false} =
             Enum.find(game.players["p1"].zones.battlefield, &(&1.card_id == "hallowed-fountain"))

    refute Enum.any?(game.events, &(&1.type == :capability_effect_deferred))
  end

  test "capability-derived Temple of the False God cannot activate before five lands" do
    assert {:ok, game} =
             Rules.new_game(
               temple_of_the_false_god_snapshot_bundle(),
               :commander,
               temple_of_the_false_god_seats(),
               "seed-temple-blocked"
             )

    game =
      game
      |> complete_setup()
      |> advance_to_precombat_main!()
      |> put_test_battlefield("p1", support_lands(3))
      |> put_player_card_in_hand("p1", "temple-of-the-false-god")

    assert %Action{id: play_land_id, type: :play_land} =
             Enum.find(Rules.legal_actions(game, "p1", "p1"), &(&1.type == :play_land))

    assert {:ok, game} =
             Rules.apply_legal_action(game, "p1", "p1", play_land_id, game.state_hash)

    assert %Object{id: temple_id, tapped?: false} =
             Enum.find(
               game.players["p1"].zones.battlefield,
               &(&1.card_id == "temple-of-the-false-god")
             )

    assert 4 == controlled_land_count(game, "p1")

    refute Enum.any?(
             Rules.legal_actions(game, "p1", "p1"),
             &(&1.id == "activate_mana:#{temple_id}:0")
           )

    assert {:error, {:condition_not_met, :controller_controls_lands}} =
             Rules.apply_action(game, %Action{
               id: "activate_mana:#{temple_id}:0",
               player_id: "p1",
               type: :activate_mana_ability,
               args: %{object_id: temple_id, ability_index: 0}
             })

    assert %Object{tapped?: false} =
             Enum.find(game.players["p1"].zones.battlefield, &(&1.id == temple_id))

    assert ManaPool.total(game.mana_pools["p1"]) == 0
  end

  test "capability-derived Temple of the False God taps for two colorless at five lands" do
    assert {:ok, game} =
             Rules.new_game(
               temple_of_the_false_god_snapshot_bundle(),
               :commander,
               temple_of_the_false_god_seats(),
               "seed-temple-enabled"
             )

    game =
      game
      |> complete_setup()
      |> advance_to_precombat_main!()
      |> put_test_battlefield("p1", support_lands(4))
      |> put_player_card_in_hand("p1", "temple-of-the-false-god")

    assert %Action{id: play_land_id, type: :play_land} =
             Enum.find(Rules.legal_actions(game, "p1", "p1"), &(&1.type == :play_land))

    assert {:ok, game} =
             Rules.apply_legal_action(game, "p1", "p1", play_land_id, game.state_hash)

    assert %Object{id: temple_id, tapped?: false} =
             Enum.find(
               game.players["p1"].zones.battlefield,
               &(&1.card_id == "temple-of-the-false-god")
             )

    assert 5 == controlled_land_count(game, "p1")

    assert %Action{id: activate_id, type: :activate_mana_ability} =
             Enum.find(
               Rules.legal_actions(game, "p1", "p1"),
               &(&1.id == "activate_mana:#{temple_id}:0")
             )

    assert {:ok, game} =
             Rules.apply_legal_action(game, "p1", "p1", activate_id, game.state_hash)

    assert game.mana_pools["p1"].colorless == 2

    assert %Object{tapped?: true} =
             Enum.find(game.players["p1"].zones.battlefield, &(&1.id == temple_id))
  end

  test "capability-derived Chain Reaction counts creatures at resolution and sweeps them" do
    assert {:ok, game} =
             Rules.new_game(
               chain_reaction_snapshot_bundle(),
               :commander,
               chain_reaction_seats(),
               "seed-chain-reaction"
             )

    game =
      game
      |> complete_setup()
      |> advance_to_precombat_main!()
      |> put_test_battlefield("p1", [
        %{card_id: "small-creature", metadata: %{creature?: true, power: 2, toughness: 2}},
        %{card_id: "large-creature", metadata: %{creature?: true, power: 5, toughness: 5}},
        %{card_id: "noncreature-artifact", metadata: %{card_types: ["Artifact"]}}
      ])
      |> put_test_battlefield("p2", [
        %{card_id: "opposing-creature", metadata: %{creature?: true, power: 3, toughness: 3}}
      ])
      |> put_in([Access.key!(:mana_pools), "p1"], %ManaPool{red: 2, colorless: 2})
      |> refresh_state_hash()

    assert %Action{id: cast_id} =
             Enum.find(Rules.legal_actions(game, "p1", "p1"), &(&1.type == :cast_spell))

    refute String.contains?(cast_id, ":target:")

    assert {:ok, game} =
             Rules.apply_legal_action(game, "p1", "p1", cast_id, game.state_hash)

    game =
      put_test_battlefield(game, "p3", [
        %{card_id: "late-creature", metadata: %{creature?: true, power: 1, toughness: 1}}
      ])

    game = pass_priority_round!(game)

    assert [%{card_id: "large-creature", damage: 4}, %{card_id: "noncreature-artifact"}] =
             game.players["p1"].zones.battlefield

    assert Enum.map(game.players["p1"].zones.graveyard, & &1.card_id) |> Enum.sort() ==
             ["chain-reaction", "small-creature"]

    assert Enum.map(game.players["p2"].zones.graveyard, & &1.card_id) == ["opposing-creature"]
    assert Enum.map(game.players["p3"].zones.graveyard, & &1.card_id) == ["late-creature"]

    assert Enum.any?(
             game.events,
             &(&1.type == :capability_effect_applied and
                 &1.metadata.effect == :dynamic_damage and
                 &1.metadata.amount == 4 and
                 &1.metadata.target_count == 4)
           )

    refute Enum.any?(game.events, &(&1.type == :capability_effect_deferred))
  end

  test "capability-derived Fumigate destroys creatures and gains life per destroyed creature" do
    assert {:ok, game} =
             Rules.new_game(
               fumigate_snapshot_bundle(),
               :commander,
               fumigate_seats(),
               "seed-fumigate"
             )

    game =
      game
      |> complete_setup()
      |> advance_to_precombat_main!()
      |> put_test_battlefield("p1", [
        %{card_id: "friendly-creature", metadata: %{creature?: true, power: 2, toughness: 2}},
        %{card_id: "noncreature-artifact", metadata: %{card_types: ["Artifact"]}}
      ])
      |> put_test_battlefield("p2", [
        %{card_id: "opposing-creature", metadata: %{creature?: true, power: 3, toughness: 3}},
        %{
          card_id: "indestructible-creature",
          metadata: %{
            creature?: true,
            power: 3,
            toughness: 3,
            effects: [%{type: :indestructible}],
            indestructible?: true
          }
        }
      ])
      |> put_test_battlefield("p3", [
        %{
          card_id: "attached-aura",
          attached_to_id: "p3:battlefield:1",
          metadata: %{
            attachment?: true,
            attachment_cleanup: :graveyard,
            attachment_host: :creature,
            card_types: ["Enchantment"]
          }
        },
        %{card_id: "aura-host", metadata: %{creature?: true, power: 1, toughness: 1}}
      ])
      |> put_in([Access.key!(:mana_pools), "p1"], %ManaPool{white: 2, colorless: 3})
      |> refresh_state_hash()

    assert %Action{id: cast_id} =
             Enum.find(Rules.legal_actions(game, "p1", "p1"), &(&1.type == :cast_spell))

    refute String.contains?(cast_id, ":target:")

    assert {:ok, game} =
             Rules.apply_legal_action(game, "p1", "p1", cast_id, game.state_hash)

    game = pass_priority_round!(game)

    assert game.players["p1"].life == 43
    assert [%{card_id: "noncreature-artifact"}] = game.players["p1"].zones.battlefield

    assert Enum.map(game.players["p1"].zones.graveyard, & &1.card_id) |> Enum.sort() ==
             ["friendly-creature", "fumigate"]

    assert Enum.map(game.players["p2"].zones.graveyard, & &1.card_id) == [
             "opposing-creature"
           ]

    assert Enum.map(game.players["p2"].zones.battlefield, & &1.card_id) == [
             "indestructible-creature"
           ]

    assert Enum.map(game.players["p3"].zones.graveyard, & &1.card_id) |> Enum.sort() ==
             ["attached-aura", "aura-host"]

    assert Enum.any?(
             game.state_based_actions,
             &(&1.type == :attachment_put_into_graveyard and
                 &1.object_id == "p3:battlefield:0" and
                 &1.reason == :missing_attachment_host)
           )

    assert Enum.any?(
             game.events,
             &(&1.type == :capability_effect_applied and
                 &1.metadata.effect == :destroy_all_creatures and
                 &1.metadata.destroyed_count == 3 and
                 &1.metadata.life_gained == 3)
           )

    assert Enum.any?(game.events, &(&1.type == :life_gained and &1.metadata.amount == 3))
    refute Enum.any?(game.events, &(&1.type == :capability_effect_deferred))
  end

  test "capability-derived Fumigate defers instead of destroying a commander" do
    assert {:ok, game} =
             Rules.new_game(
               fumigate_snapshot_bundle(),
               :commander,
               fumigate_seats(),
               "seed-fumigate-commander"
             )

    game =
      game
      |> complete_setup()
      |> advance_to_precombat_main!()
      |> put_test_battlefield("p1", [
        %{card_id: "friendly-creature", metadata: %{creature?: true, power: 2, toughness: 2}}
      ])
      |> put_test_battlefield("p2", [
        %{
          card_id: "commander-creature",
          commander_designation_id: "p2:commander:0",
          metadata: %{creature?: true, power: 3, toughness: 3}
        }
      ])
      |> put_in([Access.key!(:mana_pools), "p1"], %ManaPool{white: 2, colorless: 3})
      |> refresh_state_hash()

    assert %Action{id: cast_id} =
             Enum.find(Rules.legal_actions(game, "p1", "p1"), &(&1.type == :cast_spell))

    assert {:ok, game} =
             Rules.apply_legal_action(game, "p1", "p1", cast_id, game.state_hash)

    game = pass_priority_round!(game)

    assert Enum.map(game.players["p1"].zones.battlefield, & &1.card_id) == [
             "friendly-creature"
           ]

    assert Enum.map(game.players["p2"].zones.battlefield, & &1.card_id) == [
             "commander-creature"
           ]

    assert game.players["p1"].life == 40

    assert Enum.any?(
             game.events,
             &(&1.type == :capability_effect_deferred and
                 &1.metadata.effect == :destroy_all_creatures and
                 &1.metadata.reason == {:commander_replacement_required, "p2:commander:0"})
           )

    refute Enum.any?(
             game.events,
             &(&1.type == :capability_effect_applied and
                 &1.metadata.effect == :destroy_all_creatures)
           )
  end

  test "capability-derived Winds of Rath destroys only unenchanted creatures" do
    assert {:ok, game} =
             Rules.new_game(
               winds_of_rath_snapshot_bundle(),
               :commander,
               winds_of_rath_seats(),
               "seed-winds-of-rath"
             )

    game =
      game
      |> complete_setup()
      |> advance_to_precombat_main!()
      |> put_test_battlefield("p1", [
        %{card_id: "friendly-creature", metadata: %{creature?: true, power: 2, toughness: 2}},
        %{card_id: "noncreature-artifact", metadata: %{card_types: ["Artifact"]}}
      ])
      |> put_test_battlefield("p2", [
        %{card_id: "opposing-creature", metadata: %{creature?: true, power: 3, toughness: 3}}
      ])
      |> put_test_battlefield("p3", [
        %{
          card_id: "attached-aura",
          attached_to_id: "p3:battlefield:1",
          metadata: %{
            attachment?: true,
            attachment_cleanup: :graveyard,
            attachment_host: :creature,
            card_types: ["Enchantment"],
            subtypes: ["Aura"]
          }
        },
        %{card_id: "aura-host", metadata: %{creature?: true, power: 1, toughness: 1}},
        %{
          card_id: "attached-equipment",
          attached_to_id: "p3:battlefield:3",
          metadata: %{
            attachment?: true,
            attachment_host: :creature,
            card_types: ["Artifact"],
            subtypes: ["Equipment"]
          }
        },
        %{card_id: "equipment-host", metadata: %{creature?: true, power: 1, toughness: 1}}
      ])
      |> put_in([Access.key!(:mana_pools), "p1"], %ManaPool{white: 2, colorless: 3})
      |> refresh_state_hash()

    assert %Action{id: cast_id} =
             Enum.find(Rules.legal_actions(game, "p1", "p1"), &(&1.type == :cast_spell))

    refute String.contains?(cast_id, ":target:")

    assert {:ok, game} =
             Rules.apply_legal_action(game, "p1", "p1", cast_id, game.state_hash)

    game = pass_priority_round!(game)

    assert game.players["p1"].life == 40
    assert [%{card_id: "noncreature-artifact"}] = game.players["p1"].zones.battlefield

    assert Enum.map(game.players["p1"].zones.graveyard, & &1.card_id) |> Enum.sort() ==
             ["friendly-creature", "winds-of-rath"]

    assert Enum.map(game.players["p2"].zones.graveyard, & &1.card_id) == [
             "opposing-creature"
           ]

    assert [
             %{card_id: "attached-aura", attached_to_id: "p3:battlefield:1"},
             %{card_id: "aura-host"},
             %{card_id: "attached-equipment", attached_to_id: nil}
           ] = game.players["p3"].zones.battlefield

    assert Enum.map(game.players["p3"].zones.graveyard, & &1.card_id) == [
             "equipment-host"
           ]

    assert Enum.any?(
             game.state_based_actions,
             &(&1.type == :attachment_detached and
                 &1.object_id == "p3:battlefield:2" and
                 &1.reason == :missing_attachment_host)
           )

    assert Enum.any?(
             game.events,
             &(&1.type == :capability_effect_applied and
                 &1.metadata.effect == :destroy_all_creatures and
                 &1.metadata.scope == :unenchanted_creatures and
                 &1.metadata.destroyed_count == 3 and
                 &1.metadata.life_gained == 0 and
                 &1.metadata.regeneration == :prevented)
           )

    refute Enum.any?(game.events, &(&1.type == :life_gained))
    refute Enum.any?(game.events, &(&1.type == :capability_effect_deferred))
  end

  test "capability-derived Winds of Rath defers only for affected commanders" do
    assert {:ok, game} =
             Rules.new_game(
               winds_of_rath_snapshot_bundle(),
               :commander,
               winds_of_rath_seats(),
               "seed-winds-of-rath-commander"
             )

    game =
      game
      |> complete_setup()
      |> advance_to_precombat_main!()
      |> put_test_battlefield("p1", [
        %{card_id: "friendly-creature", metadata: %{creature?: true, power: 2, toughness: 2}}
      ])
      |> put_test_battlefield("p2", [
        %{
          card_id: "unenchanted-commander",
          commander_designation_id: "p2:commander:0",
          metadata: %{creature?: true, power: 3, toughness: 3}
        }
      ])
      |> put_in([Access.key!(:mana_pools), "p1"], %ManaPool{white: 2, colorless: 3})
      |> refresh_state_hash()

    assert %Action{id: cast_id} =
             Enum.find(Rules.legal_actions(game, "p1", "p1"), &(&1.type == :cast_spell))

    assert {:ok, game} =
             Rules.apply_legal_action(game, "p1", "p1", cast_id, game.state_hash)

    game = pass_priority_round!(game)

    assert Enum.map(game.players["p1"].zones.battlefield, & &1.card_id) == [
             "friendly-creature"
           ]

    assert Enum.map(game.players["p2"].zones.battlefield, & &1.card_id) == [
             "unenchanted-commander"
           ]

    assert Enum.any?(
             game.events,
             &(&1.type == :capability_effect_deferred and
                 &1.metadata.effect == :destroy_all_creatures and
                 &1.metadata.reason == {:commander_replacement_required, "p2:commander:0"})
           )

    refute Enum.any?(
             game.events,
             &(&1.type == :capability_effect_applied and
                 &1.metadata.effect == :destroy_all_creatures)
           )

    assert {:ok, game} =
             Rules.new_game(
               winds_of_rath_snapshot_bundle(),
               :commander,
               winds_of_rath_seats(),
               "seed-winds-of-rath-enchanted-commander"
             )

    game =
      game
      |> complete_setup()
      |> advance_to_precombat_main!()
      |> put_test_battlefield("p1", [
        %{card_id: "friendly-creature", metadata: %{creature?: true, power: 2, toughness: 2}}
      ])
      |> put_test_battlefield("p2", [
        %{
          card_id: "commander-aura",
          attached_to_id: "p2:battlefield:1",
          metadata: %{
            attachment?: true,
            attachment_cleanup: :graveyard,
            attachment_host: :creature,
            card_types: ["Enchantment"],
            subtypes: ["Aura"]
          }
        },
        %{
          card_id: "enchanted-commander",
          commander_designation_id: "p2:commander:0",
          metadata: %{creature?: true, power: 3, toughness: 3}
        }
      ])
      |> put_in([Access.key!(:mana_pools), "p1"], %ManaPool{white: 2, colorless: 3})
      |> refresh_state_hash()

    assert %Action{id: cast_id} =
             Enum.find(Rules.legal_actions(game, "p1", "p1"), &(&1.type == :cast_spell))

    assert {:ok, game} =
             Rules.apply_legal_action(game, "p1", "p1", cast_id, game.state_hash)

    game = pass_priority_round!(game)

    assert Enum.map(game.players["p1"].zones.graveyard, & &1.card_id) |> Enum.sort() ==
             ["friendly-creature", "winds-of-rath"]

    assert [
             %{card_id: "commander-aura", attached_to_id: "p2:battlefield:1"},
             %{card_id: "enchanted-commander"}
           ] = game.players["p2"].zones.battlefield

    assert Enum.any?(
             game.events,
             &(&1.type == :capability_effect_applied and
                 &1.metadata.effect == :destroy_all_creatures and
                 &1.metadata.scope == :unenchanted_creatures and
                 &1.metadata.destroyed_count == 1)
           )

    refute Enum.any?(game.events, &(&1.type == :capability_effect_deferred))
  end

  test "capability-derived Fracture destroys only artifact enchantment or planeswalker targets" do
    assert {:ok, game} =
             Rules.new_game(
               fracture_snapshot_bundle(),
               :commander,
               fracture_seats(),
               "seed-fracture"
             )

    game =
      game
      |> complete_setup()
      |> advance_to_precombat_main!()
      |> put_test_battlefield("p2", [
        %{
          card_id: "creature-only",
          metadata: %{creature?: true, power: 2, toughness: 2, card_types: ["Creature"]}
        },
        %{card_id: "artifact", metadata: %{card_types: ["Artifact"]}},
        %{card_id: "enchantment", metadata: %{card_types: ["Enchantment"]}},
        %{card_id: "planeswalker", metadata: %{card_types: ["Planeswalker"], loyalty: 4}},
        %{card_id: "land", metadata: %{card_types: ["Land"], land?: true}}
      ])
      |> put_in([Access.key!(:mana_pools), "p1"], %ManaPool{white: 1, black: 1})
      |> refresh_state_hash()

    action_ids = Enum.map(Rules.legal_actions(game, "p1", "p1"), & &1.id)

    refute Enum.any?(action_ids, &String.ends_with?(&1, ":target:p2:battlefield:0"))

    assert artifact_cast_id =
             Enum.find(action_ids, &String.ends_with?(&1, ":target:p2:battlefield:1"))

    assert Enum.any?(action_ids, &String.ends_with?(&1, ":target:p2:battlefield:2"))
    assert Enum.any?(action_ids, &String.ends_with?(&1, ":target:p2:battlefield:3"))
    refute Enum.any?(action_ids, &String.ends_with?(&1, ":target:p2:battlefield:4"))

    assert {:ok, game} =
             Rules.apply_legal_action(
               game,
               "p1",
               "p1",
               artifact_cast_id,
               game.state_hash
             )

    game = pass_priority_round!(game)

    assert Enum.map(game.players["p2"].zones.battlefield, & &1.card_id) ==
             ["creature-only", "enchantment", "planeswalker", "land"]

    assert Enum.map(game.players["p2"].zones.graveyard, & &1.card_id) == ["artifact"]
    assert Enum.map(game.players["p1"].zones.graveyard, & &1.card_id) == ["fracture"]

    assert Enum.any?(
             game.events,
             &(&1.type == :capability_effect_applied and &1.metadata.effect == :destroy and
                 &1.metadata.target == :artifact_enchantment_or_planeswalker and
                 &1.metadata.target_id == "p2:battlefield:1")
           )

    refute Enum.any?(game.events, &(&1.type == :capability_effect_deferred))
  end

  test "capability-derived Fracture revalidates target kind at resolution" do
    assert {:ok, game} =
             Rules.new_game(
               fracture_snapshot_bundle(),
               :commander,
               fracture_seats(),
               "seed-fracture-invalid-target"
             )

    game =
      game
      |> complete_setup()
      |> advance_to_precombat_main!()
      |> put_test_battlefield("p2", [
        %{card_id: "formerly-artifact", metadata: %{card_types: ["Artifact"]}}
      ])
      |> put_in([Access.key!(:mana_pools), "p1"], %ManaPool{white: 1, black: 1})
      |> refresh_state_hash()

    assert artifact_cast_id =
             Rules.legal_actions(game, "p1", "p1")
             |> Enum.map(& &1.id)
             |> Enum.find(&String.ends_with?(&1, ":target:p2:battlefield:0"))

    assert {:ok, game} =
             Rules.apply_legal_action(
               game,
               "p1",
               "p1",
               artifact_cast_id,
               game.state_hash
             )

    game =
      game
      |> update_in(
        [Access.key!(:players), "p2", Access.key!(:zones), Access.key!(:battlefield)],
        fn battlefield ->
          Enum.map(battlefield, fn
            %Object{id: "p2:battlefield:0"} = object ->
              %{
                object
                | metadata: %{creature?: true, power: 2, toughness: 2, card_types: ["Creature"]}
              }

            object ->
              object
          end)
        end
      )
      |> refresh_state_hash()

    game = pass_priority_round!(game)

    assert Enum.map(game.players["p2"].zones.battlefield, & &1.card_id) == ["formerly-artifact"]
    assert game.players["p2"].zones.graveyard == []
    assert Enum.map(game.players["p1"].zones.graveyard, & &1.card_id) == ["fracture"]

    assert Enum.any?(
             game.events,
             &(&1.type == :capability_effect_deferred and &1.metadata.effect == :destroy and
                 &1.metadata.reason == :target_missing)
           )
  end

  test "capability-derived Infernal Grasp destroys a creature and loses life" do
    assert {:ok, game} =
             Rules.new_game(
               infernal_grasp_snapshot_bundle(),
               :commander,
               infernal_grasp_seats(),
               "seed-infernal-grasp"
             )

    game =
      game
      |> complete_setup()
      |> advance_to_precombat_main!()
      |> put_test_battlefield("p2", [
        %{card_id: "target-creature", metadata: %{creature?: true, power: 2, toughness: 2}},
        %{card_id: "artifact", metadata: %{card_types: ["Artifact"]}}
      ])
      |> put_in([Access.key!(:mana_pools), "p1"], %ManaPool{black: 1, colorless: 1})
      |> refresh_state_hash()

    action_ids = Enum.map(Rules.legal_actions(game, "p1", "p1"), & &1.id)

    assert cast_id = Enum.find(action_ids, &String.ends_with?(&1, ":target:p2:battlefield:0"))
    refute Enum.any?(action_ids, &String.ends_with?(&1, ":target:p2:battlefield:1"))

    assert {:ok, game} =
             Rules.apply_legal_action(
               game,
               "p1",
               "p1",
               cast_id,
               game.state_hash
             )

    game = pass_priority_round!(game)

    assert Enum.map(game.players["p2"].zones.battlefield, & &1.card_id) == ["artifact"]
    assert Enum.map(game.players["p2"].zones.graveyard, & &1.card_id) == ["target-creature"]
    assert Enum.map(game.players["p1"].zones.graveyard, & &1.card_id) == ["infernal-grasp"]
    assert game.players["p1"].life == 38

    assert Enum.any?(
             game.events,
             &(&1.type == :capability_effect_applied and &1.metadata.effect == :destroy and
                 &1.metadata.target == :creature and
                 &1.metadata.target_id == "p2:battlefield:0")
           )

    assert Enum.any?(
             game.events,
             &(&1.type == :life_lost and &1.player_id == "p1" and &1.metadata.amount == 2)
           )

    assert Enum.any?(
             game.events,
             &(&1.type == :capability_effect_applied and &1.metadata.effect == :lose_life and
                 &1.metadata.amount == 2)
           )

    refute Enum.any?(game.events, &(&1.type == :capability_effect_deferred))
  end

  test "capability-derived Infernal Grasp skips life loss when target becomes illegal" do
    assert {:ok, game} =
             Rules.new_game(
               infernal_grasp_snapshot_bundle(),
               :commander,
               infernal_grasp_seats(),
               "seed-infernal-grasp-invalid-target"
             )

    game =
      game
      |> complete_setup()
      |> advance_to_precombat_main!()
      |> put_test_battlefield("p2", [
        %{card_id: "formerly-creature", metadata: %{creature?: true, power: 2, toughness: 2}}
      ])
      |> put_in([Access.key!(:mana_pools), "p1"], %ManaPool{black: 1, colorless: 1})
      |> refresh_state_hash()

    assert cast_id =
             Rules.legal_actions(game, "p1", "p1")
             |> Enum.map(& &1.id)
             |> Enum.find(&String.ends_with?(&1, ":target:p2:battlefield:0"))

    assert {:ok, game} =
             Rules.apply_legal_action(
               game,
               "p1",
               "p1",
               cast_id,
               game.state_hash
             )

    game =
      game
      |> update_in(
        [Access.key!(:players), "p2", Access.key!(:zones), Access.key!(:battlefield)],
        fn battlefield ->
          Enum.map(battlefield, fn
            %Object{id: "p2:battlefield:0"} = object ->
              %{object | metadata: %{card_types: ["Artifact"]}}

            object ->
              object
          end)
        end
      )
      |> refresh_state_hash()

    game = pass_priority_round!(game)

    assert Enum.map(game.players["p2"].zones.battlefield, & &1.card_id) == ["formerly-creature"]
    assert game.players["p2"].zones.graveyard == []
    assert Enum.map(game.players["p1"].zones.graveyard, & &1.card_id) == ["infernal-grasp"]
    assert game.players["p1"].life == 40

    assert Enum.any?(
             game.events,
             &(&1.type == :capability_effect_deferred and &1.metadata.effect == :destroy and
                 &1.metadata.reason == :target_missing)
           )

    refute Enum.any?(game.events, &(&1.type == :life_lost))

    refute Enum.any?(
             game.events,
             &(&1.type == :capability_effect_applied and &1.metadata.effect == :lose_life)
           )
  end

  test "capability-derived Infernal Grasp defers instead of destroying a commander" do
    assert {:ok, game} =
             Rules.new_game(
               infernal_grasp_snapshot_bundle(),
               :commander,
               infernal_grasp_seats(),
               "seed-infernal-grasp-commander"
             )

    game =
      game
      |> complete_setup()
      |> advance_to_precombat_main!()
      |> put_test_battlefield("p2", [
        %{
          card_id: "commander-creature",
          commander_designation_id: "p2:commander:0",
          metadata: %{creature?: true, power: 3, toughness: 3, card_types: ["Creature"]}
        }
      ])
      |> put_in([Access.key!(:mana_pools), "p1"], %ManaPool{black: 1, colorless: 1})
      |> refresh_state_hash()

    assert cast_id =
             Rules.legal_actions(game, "p1", "p1")
             |> Enum.map(& &1.id)
             |> Enum.find(&String.ends_with?(&1, ":target:p2:battlefield:0"))

    assert {:ok, game} =
             Rules.apply_legal_action(game, "p1", "p1", cast_id, game.state_hash)

    game = pass_priority_round!(game)

    assert Enum.map(game.players["p2"].zones.battlefield, & &1.card_id) == [
             "commander-creature"
           ]

    assert game.players["p2"].zones.graveyard == []
    assert Enum.map(game.players["p1"].zones.graveyard, & &1.card_id) == ["infernal-grasp"]
    assert game.players["p1"].life == 40

    assert Enum.any?(
             game.events,
             &(&1.type == :capability_effect_deferred and &1.metadata.effect == :destroy and
                 &1.metadata.reason == {:commander_replacement_required, "p2:commander:0"})
           )

    refute Enum.any?(game.events, &(&1.type == :life_lost))
  end

  test "capability-derived Swords to Plowshares exiles a creature and gains target power life" do
    assert {:ok, game} =
             Rules.new_game(
               swords_to_plowshares_snapshot_bundle(),
               :commander,
               swords_to_plowshares_seats(),
               "seed-swords"
             )

    game =
      game
      |> complete_setup()
      |> advance_to_precombat_main!()
      |> put_test_battlefield("p2", [
        %{
          card_id: "target-creature",
          metadata: %{creature?: true, power: 5, toughness: 5, card_types: ["Creature"]}
        },
        %{card_id: "artifact", metadata: %{card_types: ["Artifact"]}}
      ])
      |> put_in([Access.key!(:mana_pools), "p1"], %ManaPool{white: 1})
      |> refresh_state_hash()

    action_ids = Enum.map(Rules.legal_actions(game, "p1", "p1"), & &1.id)

    assert cast_id = Enum.find(action_ids, &String.ends_with?(&1, ":target:p2:battlefield:0"))
    refute Enum.any?(action_ids, &String.ends_with?(&1, ":target:p2:battlefield:1"))

    assert {:ok, game} =
             Rules.apply_legal_action(
               game,
               "p1",
               "p1",
               cast_id,
               game.state_hash
             )

    game = pass_priority_round!(game)

    assert Enum.map(game.players["p2"].zones.battlefield, & &1.card_id) == ["artifact"]
    assert Enum.map(game.players["p2"].zones.exile, & &1.card_id) == ["target-creature"]
    assert Enum.map(game.players["p1"].zones.graveyard, & &1.card_id) == ["swords-to-plowshares"]
    assert game.players["p2"].life == 45

    assert Enum.any?(
             game.events,
             &(&1.type == :capability_effect_applied and &1.metadata.effect == :exile and
                 &1.metadata.target == :creature and
                 &1.metadata.target_id == "p2:battlefield:0" and
                 &1.metadata.life_gain_player_id == "p2" and
                 &1.metadata.life_gained == 5)
           )

    assert Enum.any?(
             game.events,
             &(&1.type == :life_gained and &1.player_id == "p2" and &1.metadata.amount == 5)
           )

    refute Enum.any?(game.events, &(&1.type == :capability_effect_deferred))
  end

  test "capability-derived Swords to Plowshares exiles indestructible creatures" do
    assert {:ok, game} =
             Rules.new_game(
               swords_to_plowshares_snapshot_bundle(),
               :commander,
               swords_to_plowshares_seats(),
               "seed-swords-indestructible"
             )

    game =
      game
      |> complete_setup()
      |> advance_to_precombat_main!()
      |> put_test_battlefield("p2", [
        %{
          card_id: "indestructible-creature",
          metadata: %{
            creature?: true,
            power: 4,
            toughness: 4,
            card_types: ["Creature"],
            effects: [%{type: :indestructible}],
            indestructible?: true
          }
        }
      ])
      |> put_in([Access.key!(:mana_pools), "p1"], %ManaPool{white: 1})
      |> refresh_state_hash()

    assert cast_id =
             Rules.legal_actions(game, "p1", "p1")
             |> Enum.map(& &1.id)
             |> Enum.find(&String.ends_with?(&1, ":target:p2:battlefield:0"))

    assert {:ok, game} =
             Rules.apply_legal_action(game, "p1", "p1", cast_id, game.state_hash)

    game = pass_priority_round!(game)

    assert game.players["p2"].zones.battlefield == []
    assert Enum.map(game.players["p2"].zones.exile, & &1.card_id) == ["indestructible-creature"]
    assert game.players["p2"].life == 44

    refute Enum.any?(
             game.events,
             &(&1.type == :creature_destroyed and
                 &1.metadata.prevented_by == :indestructible)
           )
  end

  test "capability-derived Swords to Plowshares applies Aura cleanup before priority resumes" do
    assert {:ok, game} =
             Rules.new_game(
               swords_to_plowshares_snapshot_bundle(),
               :commander,
               swords_to_plowshares_seats(),
               "seed-swords-aura-cleanup"
             )

    game =
      game
      |> complete_setup()
      |> advance_to_precombat_main!()
      |> put_test_battlefield("p2", [
        %{
          card_id: "test-aura",
          attached_to_id: "p2:battlefield:1",
          metadata: %{
            attachment?: true,
            attachment_host: :creature,
            attachment_cleanup: :graveyard,
            card_types: ["Enchantment"],
            subtypes: ["Aura"],
            effects: []
          }
        },
        %{
          card_id: "host-creature",
          metadata: %{creature?: true, power: 2, toughness: 2, card_types: ["Creature"]}
        }
      ])
      |> put_in([Access.key!(:mana_pools), "p1"], %ManaPool{white: 1})
      |> refresh_state_hash()

    assert cast_id =
             Rules.legal_actions(game, "p1", "p1")
             |> Enum.map(& &1.id)
             |> Enum.find(&String.ends_with?(&1, ":target:p2:battlefield:1"))

    assert {:ok, game} =
             Rules.apply_legal_action(game, "p1", "p1", cast_id, game.state_hash)

    game = pass_priority_round!(game)

    assert game.players["p2"].zones.battlefield == []
    assert Enum.map(game.players["p2"].zones.exile, & &1.card_id) == ["host-creature"]

    assert [%{card_id: "test-aura", zone: :graveyard, attached_to_id: nil}] =
             game.players["p2"].zones.graveyard

    assert Enum.any?(
             game.state_based_actions,
             &(&1.type == :attachment_put_into_graveyard and
                 &1.object_id == "p2:battlefield:0" and
                 &1.attached_to_id == "p2:battlefield:1" and
                 &1.reason == :missing_attachment_host)
           )
  end

  test "capability-derived Swords to Plowshares revalidates target kind at resolution" do
    assert {:ok, game} =
             Rules.new_game(
               swords_to_plowshares_snapshot_bundle(),
               :commander,
               swords_to_plowshares_seats(),
               "seed-swords-invalid-target"
             )

    game =
      game
      |> complete_setup()
      |> advance_to_precombat_main!()
      |> put_test_battlefield("p2", [
        %{card_id: "formerly-creature", metadata: %{creature?: true, power: 4, toughness: 4}}
      ])
      |> put_in([Access.key!(:mana_pools), "p1"], %ManaPool{white: 1})
      |> refresh_state_hash()

    assert cast_id =
             Rules.legal_actions(game, "p1", "p1")
             |> Enum.map(& &1.id)
             |> Enum.find(&String.ends_with?(&1, ":target:p2:battlefield:0"))

    assert {:ok, game} =
             Rules.apply_legal_action(
               game,
               "p1",
               "p1",
               cast_id,
               game.state_hash
             )

    game =
      game
      |> update_in(
        [Access.key!(:players), "p2", Access.key!(:zones), Access.key!(:battlefield)],
        fn battlefield ->
          Enum.map(battlefield, fn
            %Object{id: "p2:battlefield:0"} = object ->
              %{object | metadata: %{card_types: ["Artifact"]}}

            object ->
              object
          end)
        end
      )
      |> refresh_state_hash()

    game = pass_priority_round!(game)

    assert Enum.map(game.players["p2"].zones.battlefield, & &1.card_id) == [
             "formerly-creature"
           ]

    assert game.players["p2"].zones.exile == []
    assert Enum.map(game.players["p1"].zones.graveyard, & &1.card_id) == ["swords-to-plowshares"]
    assert game.players["p2"].life == 40

    assert Enum.any?(
             game.events,
             &(&1.type == :capability_effect_deferred and &1.metadata.effect == :exile and
                 &1.metadata.reason == :target_missing)
           )

    refute Enum.any?(game.events, &(&1.type == :life_gained))
  end

  test "capability-derived Swords to Plowshares defers instead of exiling a commander" do
    assert {:ok, game} =
             Rules.new_game(
               swords_to_plowshares_snapshot_bundle(),
               :commander,
               swords_to_plowshares_seats(),
               "seed-swords-commander"
             )

    game =
      game
      |> complete_setup()
      |> advance_to_precombat_main!()
      |> put_test_battlefield("p2", [
        %{
          card_id: "commander-creature",
          commander_designation_id: "p2:commander:0",
          metadata: %{creature?: true, power: 3, toughness: 3, card_types: ["Creature"]}
        }
      ])
      |> put_in([Access.key!(:mana_pools), "p1"], %ManaPool{white: 1})
      |> refresh_state_hash()

    assert cast_id =
             Rules.legal_actions(game, "p1", "p1")
             |> Enum.map(& &1.id)
             |> Enum.find(&String.ends_with?(&1, ":target:p2:battlefield:0"))

    assert {:ok, game} =
             Rules.apply_legal_action(game, "p1", "p1", cast_id, game.state_hash)

    game = pass_priority_round!(game)

    assert Enum.map(game.players["p2"].zones.battlefield, & &1.card_id) == [
             "commander-creature"
           ]

    assert game.players["p2"].zones.exile == []
    assert game.players["p2"].life == 40

    assert Enum.any?(
             game.events,
             &(&1.type == :capability_effect_deferred and &1.metadata.effect == :exile and
                 &1.metadata.reason == {:commander_replacement_required, "p2:commander:0"})
           )

    refute Enum.any?(game.events, &(&1.type == :life_gained))
  end

  test "capability-derived Anguished Unmaking exiles a nonland permanent and loses life" do
    assert {:ok, game} =
             Rules.new_game(
               anguished_unmaking_snapshot_bundle(),
               :commander,
               anguished_unmaking_seats(),
               "seed-anguished"
             )

    game =
      game
      |> complete_setup()
      |> advance_to_precombat_main!()
      |> put_test_battlefield("p2", [
        %{card_id: "target-artifact", metadata: %{card_types: ["Artifact"]}},
        %{card_id: "target-enchantment", metadata: %{card_types: ["Enchantment"]}},
        %{card_id: "target-planeswalker", metadata: %{card_types: ["Planeswalker"]}},
        %{card_id: "target-land", metadata: %{card_types: ["Land"], land?: true}},
        %{card_id: "target-land-flagged", metadata: %{card_types: ["Artifact"], land?: true}}
      ])
      |> put_in([Access.key!(:mana_pools), "p1"], %ManaPool{white: 1, black: 1, colorless: 1})
      |> refresh_state_hash()

    action_ids = Enum.map(Rules.legal_actions(game, "p1", "p1"), & &1.id)

    assert cast_id = Enum.find(action_ids, &String.ends_with?(&1, ":target:p2:battlefield:0"))
    assert Enum.any?(action_ids, &String.ends_with?(&1, ":target:p2:battlefield:1"))
    assert Enum.any?(action_ids, &String.ends_with?(&1, ":target:p2:battlefield:2"))
    refute Enum.any?(action_ids, &String.ends_with?(&1, ":target:p2:battlefield:3"))
    refute Enum.any?(action_ids, &String.ends_with?(&1, ":target:p2:battlefield:4"))

    assert {:ok, game} =
             Rules.apply_legal_action(game, "p1", "p1", cast_id, game.state_hash)

    game = pass_priority_round!(game)

    assert Enum.map(game.players["p2"].zones.battlefield, & &1.card_id) == [
             "target-enchantment",
             "target-planeswalker",
             "target-land",
             "target-land-flagged"
           ]

    assert Enum.map(game.players["p2"].zones.exile, & &1.card_id) == ["target-artifact"]
    assert Enum.map(game.players["p1"].zones.graveyard, & &1.card_id) == ["anguished-unmaking"]
    assert game.players["p1"].life == 37

    assert Enum.any?(
             game.events,
             &(&1.type == :capability_effect_applied and &1.metadata.effect == :exile and
                 &1.metadata.target == :nonland_permanent and
                 &1.metadata.target_id == "p2:battlefield:0")
           )

    assert Enum.any?(
             game.events,
             &(&1.type == :life_lost and &1.player_id == "p1" and &1.metadata.amount == 3)
           )

    assert Enum.any?(
             game.events,
             &(&1.type == :capability_effect_applied and &1.metadata.effect == :lose_life and
                 &1.metadata.amount == 3)
           )

    refute Enum.any?(game.events, &(&1.type == :capability_effect_deferred))
  end

  test "capability-derived Anguished Unmaking revalidates nonland target at resolution" do
    assert {:ok, game} =
             Rules.new_game(
               anguished_unmaking_snapshot_bundle(),
               :commander,
               anguished_unmaking_seats(),
               "seed-anguished-invalid-target"
             )

    game =
      game
      |> complete_setup()
      |> advance_to_precombat_main!()
      |> put_test_battlefield("p2", [
        %{card_id: "formerly-artifact", metadata: %{card_types: ["Artifact"]}}
      ])
      |> put_in([Access.key!(:mana_pools), "p1"], %ManaPool{white: 1, black: 1, colorless: 1})
      |> refresh_state_hash()

    assert cast_id =
             Rules.legal_actions(game, "p1", "p1")
             |> Enum.map(& &1.id)
             |> Enum.find(&String.ends_with?(&1, ":target:p2:battlefield:0"))

    assert {:ok, game} =
             Rules.apply_legal_action(game, "p1", "p1", cast_id, game.state_hash)

    game =
      game
      |> update_in(
        [Access.key!(:players), "p2", Access.key!(:zones), Access.key!(:battlefield)],
        fn battlefield ->
          Enum.map(battlefield, fn
            %Object{id: "p2:battlefield:0"} = object ->
              %{object | metadata: %{card_types: ["Artifact"], land?: true}}

            object ->
              object
          end)
        end
      )
      |> refresh_state_hash()

    game = pass_priority_round!(game)

    assert Enum.map(game.players["p2"].zones.battlefield, & &1.card_id) == [
             "formerly-artifact"
           ]

    assert game.players["p2"].zones.exile == []
    assert Enum.map(game.players["p1"].zones.graveyard, & &1.card_id) == ["anguished-unmaking"]
    assert game.players["p1"].life == 40

    assert Enum.any?(
             game.events,
             &(&1.type == :capability_effect_deferred and &1.metadata.effect == :exile and
                 &1.metadata.reason == :target_missing)
           )

    refute Enum.any?(game.events, &(&1.type == :life_lost))

    refute Enum.any?(
             game.events,
             &(&1.type == :capability_effect_applied and &1.metadata.effect == :lose_life)
           )
  end

  test "capability-derived Anguished Unmaking defers instead of exiling a commander" do
    assert {:ok, game} =
             Rules.new_game(
               anguished_unmaking_snapshot_bundle(),
               :commander,
               anguished_unmaking_seats(),
               "seed-anguished-commander"
             )

    game =
      game
      |> complete_setup()
      |> advance_to_precombat_main!()
      |> put_test_battlefield("p2", [
        %{
          card_id: "commander-artifact",
          commander_designation_id: "p2:commander:0",
          metadata: %{
            card_types: ["Artifact", "Creature"],
            creature?: true,
            power: 2,
            toughness: 2
          }
        }
      ])
      |> put_in([Access.key!(:mana_pools), "p1"], %ManaPool{white: 1, black: 1, colorless: 1})
      |> refresh_state_hash()

    assert cast_id =
             Rules.legal_actions(game, "p1", "p1")
             |> Enum.map(& &1.id)
             |> Enum.find(&String.ends_with?(&1, ":target:p2:battlefield:0"))

    assert {:ok, game} =
             Rules.apply_legal_action(game, "p1", "p1", cast_id, game.state_hash)

    game = pass_priority_round!(game)

    assert Enum.map(game.players["p2"].zones.battlefield, & &1.card_id) == [
             "commander-artifact"
           ]

    assert game.players["p2"].zones.exile == []
    assert game.players["p1"].life == 40

    assert Enum.any?(
             game.events,
             &(&1.type == :capability_effect_deferred and &1.metadata.effect == :exile and
                 &1.metadata.reason == {:commander_replacement_required, "p2:commander:0"})
           )

    refute Enum.any?(game.events, &(&1.type == :life_lost))
  end

  test "capability-derived Night's Whisper draws two cards and loses life" do
    assert {:ok, game} =
             Rules.new_game(
               night_whisper_snapshot_bundle(),
               :commander,
               night_whisper_seats(),
               "seed-night-whisper"
             )

    game =
      game
      |> complete_setup()
      |> advance_to_precombat_main!()
      |> put_in([Access.key!(:mana_pools), "p1"], %ManaPool{black: 1, colorless: 1})
      |> refresh_state_hash()

    assert cast_id =
             Rules.legal_actions(game, "p1", "p1")
             |> Enum.map(& &1.id)
             |> Enum.find(&String.starts_with?(&1, "cast:"))

    assert {:ok, game} =
             Rules.apply_legal_action(
               game,
               "p1",
               "p1",
               cast_id,
               game.state_hash
             )

    game = pass_priority_round!(game)

    assert length(game.players["p1"].zones.hand) == 9
    assert length(game.players["p1"].zones.library) == 2
    assert Enum.map(game.players["p1"].zones.graveyard, & &1.card_id) == ["nights-whisper"]
    assert game.players["p1"].life == 38

    assert Enum.any?(
             game.events,
             &(&1.type == :capability_effect_applied and &1.metadata.effect == :draw_cards and
                 &1.metadata.amount == 2)
           )

    assert Enum.any?(
             game.events,
             &(&1.type == :life_lost and &1.player_id == "p1" and &1.metadata.amount == 2)
           )

    assert Enum.any?(
             game.events,
             &(&1.type == :capability_effect_applied and &1.metadata.effect == :lose_life and
                 &1.metadata.amount == 2)
           )

    refute game.players["p1"].lost?
    refute Enum.any?(game.events, &(&1.type == :capability_effect_deferred))

    losing_game =
      game
      |> put_test_hand("p1", [
        %{
          card_id: "nights-whisper",
          metadata: %{
            castable?: true,
            card_types: ["Sorcery"],
            mana_cost: "{1}{B}",
            effects: [
              %{type: :draw_cards, amount: 2, recipient: :controller},
              %{type: :lose_life, amount: 2, recipient: :controller}
            ]
          }
        }
      ])
      |> put_in([Access.key!(:players), "p1", Access.key!(:life)], 2)
      |> put_in([Access.key!(:mana_pools), "p1"], %ManaPool{black: 1, colorless: 1})
      |> refresh_state_hash()

    assert {:ok, losing_game} =
             Rules.apply_legal_action(
               losing_game,
               "p1",
               "p1",
               "cast:p1:hand:0",
               losing_game.state_hash
             )

    losing_game = pass_priority_round!(losing_game)

    assert losing_game.players["p1"].life == 0
    assert losing_game.players["p1"].lost?
    assert %{type: :player_lost, player_id: "p1"} in losing_game.state_based_actions
  end

  test "capability-derived Secret Rendezvous targets an opponent and both players draw" do
    assert {:ok, game} =
             Rules.new_game(
               secret_rendezvous_snapshot_bundle(),
               :commander,
               secret_rendezvous_seats(),
               "seed-secret-rendezvous"
             )

    game =
      game
      |> complete_setup()
      |> advance_to_precombat_main!()
      |> put_in([Access.key!(:mana_pools), "p1"], %ManaPool{white: 2, colorless: 1})
      |> refresh_state_hash()

    [hand_object | _rest] = game.players["p1"].zones.hand

    target_options = Game.cast_target_options(game, "p1", hand_object)
    assert %Target{id: "p2", type: :player} in target_options
    assert %Target{id: "p3", type: :player} in target_options
    assert %Target{id: "p4", type: :player} in target_options
    refute %Target{id: "p1", type: :player} in target_options

    cast_ids =
      game
      |> Rules.legal_actions("p1", "p1")
      |> Enum.map(& &1.id)

    assert Enum.any?(cast_ids, &String.ends_with?(&1, ":target:p2"))
    refute Enum.any?(cast_ids, &String.ends_with?(&1, ":target:p1"))

    cast_id = Enum.find(cast_ids, &String.ends_with?(&1, ":target:p2"))

    assert {:ok, game} =
             Rules.apply_legal_action(game, "p1", "p1", cast_id, game.state_hash)

    game = pass_priority_round!(game)

    assert length(game.players["p1"].zones.hand) == 10
    assert length(game.players["p1"].zones.library) == 1
    assert length(game.players["p2"].zones.hand) == 10
    assert length(game.players["p2"].zones.library) == 2
    assert Enum.map(game.players["p1"].zones.graveyard, & &1.card_id) == ["secret-rendezvous"]

    assert Enum.count(
             game.events,
             &(&1.type == :card_drawn and &1.player_id == "p1" and
                 Map.get(&1.metadata, :source) == :effect)
           ) == 3

    assert Enum.count(
             game.events,
             &(&1.type == :card_drawn and &1.player_id == "p2" and
                 Map.get(&1.metadata, :source) == :effect)
           ) == 3

    assert Enum.any?(
             game.events,
             &(&1.type == :capability_effect_applied and &1.player_id == "p1" and
                 &1.metadata.effect == :draw_cards and &1.metadata.amount == 3)
           )

    assert Enum.any?(
             game.events,
             &(&1.type == :capability_effect_applied and &1.player_id == "p2" and
                 &1.metadata.effect == :draw_cards and &1.metadata.amount == 3)
           )

    refute Enum.any?(game.events, &(&1.type == :capability_effect_deferred))
  end

  test "capability-derived Secret Rendezvous defers all draws when target opponent is illegal" do
    assert {:ok, game} =
             Rules.new_game(
               secret_rendezvous_snapshot_bundle(),
               :commander,
               secret_rendezvous_seats(),
               "seed-secret-rendezvous-lost-target"
             )

    game =
      game
      |> complete_setup()
      |> advance_to_precombat_main!()
      |> put_in([Access.key!(:mana_pools), "p1"], %ManaPool{white: 2, colorless: 1})
      |> refresh_state_hash()

    assert cast_id =
             Rules.legal_actions(game, "p1", "p1")
             |> Enum.map(& &1.id)
             |> Enum.find(&String.ends_with?(&1, ":target:p2"))

    assert {:ok, game} =
             Rules.apply_legal_action(game, "p1", "p1", cast_id, game.state_hash)

    game =
      game
      |> put_in([Access.key!(:players), "p2", Access.key!(:lost?)], true)
      |> refresh_state_hash()

    game = pass_priority_round!(game)

    assert length(game.players["p1"].zones.hand) == 7
    assert length(game.players["p1"].zones.library) == 4
    assert length(game.players["p2"].zones.hand) == 7
    assert length(game.players["p2"].zones.library) == 5
    assert Enum.map(game.players["p1"].zones.graveyard, & &1.card_id) == ["secret-rendezvous"]

    assert Enum.any?(
             game.events,
             &(&1.type == :capability_effect_deferred and &1.metadata.effect == :draw_cards and
                 &1.metadata.reason == :target_missing)
           )

    refute Enum.any?(
             game.events,
             &(&1.type == :capability_effect_applied and &1.metadata.effect == :draw_cards)
           )
  end

  test "capability-derived Stroke of Genius chooses X and target player draw amount" do
    assert {:ok, game} =
             Rules.new_game(
               stroke_of_genius_snapshot_bundle(),
               :commander,
               stroke_of_genius_seats(),
               "seed-stroke-of-genius"
             )

    game =
      game
      |> complete_setup()
      |> advance_to_precombat_main!()
      |> put_in([Access.key!(:mana_pools), "p1"], %ManaPool{blue: 1, colorless: 5})
      |> refresh_state_hash()

    [hand_object | _rest] = game.players["p1"].zones.hand

    target_options = Game.cast_target_options(game, "p1", hand_object)
    assert %Target{id: "p1", type: :player} in target_options
    assert %Target{id: "p2", type: :player} in target_options
    assert %Target{id: "p3", type: :player} in target_options
    assert %Target{id: "p4", type: :player} in target_options

    assert %Action{input_keys: [:x_value], inputs: [x_input]} =
             cast_action =
             Rules.legal_actions(game, "p1", "p1")
             |> Enum.find(&String.ends_with?(&1.id, ":target:p1"))

    assert x_input.key == :x_value
    assert x_input.kind == :integer
    assert Enum.map(x_input.options, & &1.value) == [0, 1, 2, 3]

    assert {:ok, zero_game} =
             Rules.apply_legal_action(game, "p1", "p1", cast_action.id, game.state_hash, %{
               x_value: 0
             })

    assert [%{payload: %{x_value: 0, targets: [%{id: "p1", type: :player}]}}] =
             zero_game.stack

    assert zero_game.mana_pools["p1"] == %ManaPool{colorless: 3}

    zero_game = pass_priority_round!(zero_game)

    assert length(zero_game.players["p1"].zones.library) == 4
    assert Enum.map(zero_game.players["p1"].zones.graveyard, & &1.card_id) == ["stroke-of-genius"]

    refute Enum.any?(
             zero_game.events,
             &(&1.type == :card_drawn and &1.player_id == "p1" and
                 Map.get(&1.metadata, :source) == :effect)
           )

    assert Enum.any?(
             zero_game.events,
             &(&1.type == :capability_effect_applied and &1.player_id == "p1" and
                 &1.metadata.effect == :draw_cards and &1.metadata.amount == 0)
           )

    refute Enum.any?(zero_game.events, &(&1.type == :capability_effect_deferred))

    assert {:error, :x_value_required} =
             Rules.apply_legal_action(game, "p1", "p1", cast_action.id, game.state_hash)

    assert {:error, :invalid_x_value} =
             Rules.apply_legal_action(game, "p1", "p1", cast_action.id, game.state_hash, %{
               x_value: 4
             })

    assert {:ok, game} =
             Rules.apply_legal_action(game, "p1", "p1", cast_action.id, game.state_hash, %{
               "x_value" => "3"
             })

    assert [%{payload: %{x_value: 3, targets: [%{id: "p1", type: :player}]}}] = game.stack
    assert game.mana_pools["p1"] == %ManaPool{}

    game = pass_priority_round!(game)

    assert length(game.players["p1"].zones.hand) == 10
    assert length(game.players["p1"].zones.library) == 1
    assert length(game.players["p2"].zones.hand) == 7
    assert Enum.map(game.players["p1"].zones.graveyard, & &1.card_id) == ["stroke-of-genius"]

    assert Enum.count(
             game.events,
             &(&1.type == :card_drawn and &1.player_id == "p1" and
                 Map.get(&1.metadata, :source) == :effect)
           ) == 3

    assert Enum.any?(
             game.events,
             &(&1.type == :capability_effect_applied and &1.player_id == "p1" and
                 &1.metadata.effect == :draw_cards and &1.metadata.amount == 3)
           )

    refute Enum.any?(game.events, &(&1.type == :capability_effect_deferred))
  end

  test "capability-derived Stroke of Genius defers draw when target player is illegal" do
    assert {:ok, game} =
             Rules.new_game(
               stroke_of_genius_snapshot_bundle(),
               :commander,
               stroke_of_genius_seats(),
               "seed-stroke-lost-target"
             )

    game =
      game
      |> complete_setup()
      |> advance_to_precombat_main!()
      |> put_in([Access.key!(:mana_pools), "p1"], %ManaPool{blue: 1, colorless: 4})
      |> refresh_state_hash()

    assert %Action{} =
             cast_action =
             Rules.legal_actions(game, "p1", "p1")
             |> Enum.find(&String.ends_with?(&1.id, ":target:p2"))

    assert {:ok, game} =
             Rules.apply_legal_action(game, "p1", "p1", cast_action.id, game.state_hash, %{
               x_value: 2
             })

    game =
      game
      |> put_in([Access.key!(:players), "p2", Access.key!(:lost?)], true)
      |> refresh_state_hash()

    game = pass_priority_round!(game)

    assert length(game.players["p2"].zones.hand) == 7
    assert length(game.players["p2"].zones.library) == 5
    assert Enum.map(game.players["p1"].zones.graveyard, & &1.card_id) == ["stroke-of-genius"]

    assert Enum.any?(
             game.events,
             &(&1.type == :capability_effect_deferred and &1.metadata.effect == :draw_cards and
                 &1.metadata.reason == :target_missing)
           )

    refute Enum.any?(
             game.events,
             &(&1.type == :capability_effect_applied and &1.metadata.effect == :draw_cards)
           )
  end

  test "capability-derived War Room pays commander color identity life cost and draws" do
    assert {:ok, game} =
             Rules.new_game(
               war_room_snapshot_bundle(),
               :commander,
               war_room_seats(life: 5, commander_colors: ["W", "B"]),
               "seed-war-room"
             )

    game =
      game
      |> complete_setup()
      |> advance_to_precombat_main!()
      |> put_in([Access.key!(:mana_pools), "p1"], %ManaPool{colorless: 3})
      |> refresh_state_hash()

    %Object{id: war_room_id} = battlefield_object(game, "p1", "war-room")

    assert %Action{
             id: activate_id,
             costs: [
               %ActivationCostRequest{
                 object_id: ^war_room_id,
                 mana: %Cost{generic: 3},
                 life: 2,
                 tap?: true
               }
             ]
           } =
             Enum.find(
               Rules.legal_actions(game, "p1", "p1"),
               &(&1.id == "activate:#{war_room_id}:0")
             )

    assert {:ok, game} =
             Rules.apply_legal_action(game, "p1", "p1", activate_id, game.state_hash)

    assert game.players["p1"].life == 3
    assert game.mana_pools["p1"] == %ManaPool{}
    assert %Object{tapped?: true} = battlefield_object(game, "p1", "war-room")

    assert Enum.any?(
             game.events,
             &(&1.type == :life_paid and &1.player_id == "p1" and &1.metadata.amount == 2)
           )

    game = pass_priority_round!(game)

    assert length(game.players["p1"].zones.hand) == 8
    assert game.players["p1"].zones.library == []

    assert Enum.any?(
             game.events,
             &(&1.type == :capability_effect_applied and &1.player_id == "p1" and
                 &1.metadata.effect == :draw_cards and &1.metadata.amount == 1)
           )

    refute Enum.any?(game.events, &(&1.type == :capability_effect_deferred))
  end

  test "capability-derived War Room rejects dynamic life cost when life is insufficient" do
    assert {:ok, game} =
             Rules.new_game(
               war_room_snapshot_bundle(),
               :commander,
               war_room_seats(life: 1, commander_colors: ["W", "B"]),
               "seed-war-room-insufficient"
             )

    game =
      game
      |> complete_setup()
      |> advance_to_precombat_main!()
      |> put_in([Access.key!(:mana_pools), "p1"], %ManaPool{colorless: 3})
      |> refresh_state_hash()

    %Object{id: war_room_id} = battlefield_object(game, "p1", "war-room")

    refute Enum.any?(
             Rules.legal_actions(game, "p1", "p1"),
             &(&1.id == "activate:#{war_room_id}:0")
           )

    assert {:error, :insufficient_life} =
             Game.activate_ability(game, "p1", war_room_id, 0)
  end

  test "capability-derived War Room supports zero and exact lethal dynamic life costs" do
    assert {:ok, colorless_game} =
             Rules.new_game(
               war_room_snapshot_bundle(),
               :commander,
               war_room_seats(life: 5, commander_colors: []),
               "seed-war-room-colorless"
             )

    colorless_game =
      colorless_game
      |> complete_setup()
      |> advance_to_precombat_main!()
      |> put_in([Access.key!(:mana_pools), "p1"], %ManaPool{colorless: 3})
      |> refresh_state_hash()

    %Object{id: colorless_war_room_id} = battlefield_object(colorless_game, "p1", "war-room")

    assert %Action{costs: [%ActivationCostRequest{life: 0}]} =
             Enum.find(
               Rules.legal_actions(colorless_game, "p1", "p1"),
               &(&1.id == "activate:#{colorless_war_room_id}:0")
             )

    assert {:ok, colorless_game} =
             Rules.apply_legal_action(
               colorless_game,
               "p1",
               "p1",
               "activate:#{colorless_war_room_id}:0",
               colorless_game.state_hash
             )

    assert colorless_game.players["p1"].life == 5

    assert {:ok, lethal_game} =
             Rules.new_game(
               war_room_snapshot_bundle(),
               :commander,
               war_room_seats(life: 2, commander_colors: ["W", "B"]),
               "seed-war-room-lethal"
             )

    lethal_game =
      lethal_game
      |> complete_setup()
      |> advance_to_precombat_main!()
      |> put_in([Access.key!(:mana_pools), "p1"], %ManaPool{colorless: 3})
      |> refresh_state_hash()

    %Object{id: lethal_war_room_id} = battlefield_object(lethal_game, "p1", "war-room")

    assert {:ok, lethal_game} =
             Rules.apply_legal_action(
               lethal_game,
               "p1",
               "p1",
               "activate:#{lethal_war_room_id}:0",
               lethal_game.state_hash
             )

    assert lethal_game.players["p1"].life == 0
    assert lethal_game.players["p1"].lost?

    assert Enum.any?(
             lethal_game.events,
             &(&1.type == :state_based_action_applied and &1.player_id == "p1" and
                 &1.metadata.action == :player_lost)
           )
  end

  test "noncreature tap mana sources ignore summoning sickness metadata" do
    assert {:ok, game} =
             Rules.new_game(snapshot_bundle(), :commander, seats(), "seed-rock-not-sick")

    game =
      game
      |> complete_setup()
      |> advance_to_precombat_main!()
      |> put_test_battlefield("p1", [
        %{
          card_id: "test-rock",
          name: "Test Rock",
          metadata: %{
            abilities: [
              %{
                type: :mana_ability,
                timing: :mana,
                cost: %{tap: true},
                produces: [%{color: "C", amount: 1}]
              }
            ]
          }
        }
      ])
      |> update_in(
        [Access.key!(:players), "p1", Access.key!(:zones), Access.key!(:battlefield)],
        fn [object] -> [%{object | summoning_sick?: true}] end
      )
      |> refresh_state_hash()

    assert %Action{id: "activate_mana:p1:battlefield:0:0"} =
             Enum.find(
               Rules.legal_actions(game, "p1", "p1"),
               &(&1.type == :activate_mana_ability)
             )

    assert {:ok, game} =
             Rules.apply_legal_action(
               game,
               "p1",
               "p1",
               "activate_mana:p1:battlefield:0:0",
               game.state_hash
             )

    assert game.mana_pools["p1"].colorless == 1
  end

  test "commander casts from command zone use legal actions and increase tax" do
    assert {:ok, game} =
             Rules.new_game(
               snapshot_bundle(),
               :commander,
               commander_cast_seats(),
               "seed-cast-commander"
             )

    game =
      game
      |> complete_setup()
      |> advance_to_precombat_main!()
      |> put_test_battlefield("p1", [
        %{
          card_id: "test-rock",
          name: "Test Rock",
          metadata: %{
            abilities: [
              %{
                type: :mana_ability,
                timing: :mana,
                cost: %{tap: true},
                produces: [%{color: "C", amount: 2}]
              }
            ]
          }
        }
      ])

    assert Enum.map(Rules.legal_actions(game, "p1", "p1"), & &1.id) == [
             "activate_mana:p1:battlefield:0:0",
             "pass_priority"
           ]

    assert {:ok, game} =
             Rules.apply_legal_action(
               game,
               "p1",
               "p1",
               "activate_mana:p1:battlefield:0:0",
               game.state_hash
             )

    assert Enum.map(Rules.legal_actions(game, "p1", "p1"), & &1.id) == [
             "cast_commander:p1:command:0",
             "pass_priority"
           ]

    assert %Action{
             id: "cast_commander:p1:command:0",
             args: %{object_id: "p1:command:0", source_zone: :command},
             costs: [
               %CostRequest{
                 source_zone: :command,
                 base: %Cost{generic: 2},
                 additions: [],
                 reductions: [],
                 total: %Cost{generic: 2},
                 payment: :mana_pool,
                 payable?: true
               }
             ]
           } =
             Enum.find(
               Rules.legal_actions(game, "p1", "p1"),
               &(&1.id == "cast_commander:p1:command:0")
             )

    assert {:ok, game} =
             Rules.apply_legal_action(
               game,
               "p1",
               "p1",
               "cast_commander:p1:command:0",
               game.state_hash
             )

    assert game.players["p1"].zones.command == []
    assert game.commander_tax["p1:commander:0"] == 2
    assert game.commander_casts["p1:commander:0"] == 1
    assert ManaPool.total(game.mana_pools["p1"]) == 0
    assert [%{source_object_id: "p1:command:0", payload: %{source_zone: :command}}] = game.stack

    game = pass_priority_round!(game)

    assert game.stack == []

    assert [%{id: "p1:command:0", zone: :battlefield, commander_designation_id: "p1:commander:0"}] =
             game.players["p1"].zones.battlefield
             |> Enum.filter(&(&1.id == "p1:command:0"))
  end

  test "commander tax is payable on subsequent command-zone casts" do
    assert {:ok, game} =
             Rules.new_game(
               snapshot_bundle(),
               :commander,
               commander_cast_seats(),
               "seed-taxed-commander"
             )

    game =
      game
      |> complete_setup()
      |> advance_to_precombat_main!()
      |> put_in([Access.key!(:commander_tax), "p1:commander:0"], 2)
      |> put_in([Access.key!(:commander_casts), "p1:commander:0"], 1)
      |> put_in([Access.key!(:mana_pools), "p1"], %ManaPool{colorless: 2})
      |> refresh_state_hash()

    assert Enum.map(Rules.legal_actions(game, "p1", "p1"), & &1.id) == ["pass_priority"]

    [commander] = game.players["p1"].zones.command

    assert {:ok,
            %CostRequest{
              source_zone: :command,
              base: %Cost{generic: 2},
              additions: [%{type: :commander_tax, generic: 2}],
              total: %Cost{generic: 4},
              payable?: false
            }} = Game.casting_cost_request(game, "p1", commander, :command)

    game =
      game
      |> put_in([Access.key!(:mana_pools), "p1"], %ManaPool{colorless: 4})
      |> refresh_state_hash()

    assert Enum.map(Rules.legal_actions(game, "p1", "p1"), & &1.id) == [
             "cast_commander:p1:command:0",
             "pass_priority"
           ]

    assert %Action{
             id: "cast_commander:p1:command:0",
             args: %{object_id: "p1:command:0", source_zone: :command},
             costs: [
               %CostRequest{
                 source_zone: :command,
                 base: %Cost{generic: 2},
                 additions: [%{type: :commander_tax, generic: 2}],
                 reductions: [],
                 total: %Cost{generic: 4},
                 payment: :mana_pool,
                 payable?: true
               }
             ]
           } =
             Enum.find(
               Rules.legal_actions(game, "p1", "p1"),
               &(&1.id == "cast_commander:p1:command:0")
             )

    assert {:ok, game} =
             Rules.apply_legal_action(
               game,
               "p1",
               "p1",
               "cast_commander:p1:command:0",
               game.state_hash
             )

    assert game.commander_tax["p1:commander:0"] == 4
    assert game.commander_casts["p1:commander:0"] == 2
    assert ManaPool.total(game.mana_pools["p1"]) == 0
  end

  test "artifact commander casts apply commander tax before artifact cost reducers" do
    assert {:ok, game} =
             Rules.new_game(
               snapshot_bundle(),
               :commander,
               commander_cast_seats(),
               "seed-reduced-taxed-commander"
             )

    reducer_effect = %{
      type: :cost_reduction,
      scope: :controller_artifact_spells,
      amount: %{generic: 1}
    }

    game =
      game
      |> complete_setup()
      |> advance_to_precombat_main!()
      |> put_in([Access.key!(:commander_tax), "p1:commander:0"], 2)
      |> put_in([Access.key!(:commander_casts), "p1:commander:0"], 1)
      |> update_in(
        [Access.key!(:players), "p1", Access.key!(:zones), Access.key!(:command)],
        fn [commander] ->
          [
            %{
              commander
              | metadata: Map.put(commander.metadata, :card_types, ["Artifact", "Creature"])
            }
          ]
        end
      )
      |> put_test_battlefield("p1", [
        %{
          card_id: "etherium-sculptor",
          name: "Etherium Sculptor",
          metadata: %{effects: [reducer_effect]}
        }
      ])
      |> put_in([Access.key!(:mana_pools), "p1"], %ManaPool{colorless: 3})
      |> refresh_state_hash()

    [commander] = game.players["p1"].zones.command

    assert {:ok,
            %CostRequest{
              source_zone: :command,
              base: %Cost{generic: 2},
              additions: [%{type: :commander_tax, generic: 2}],
              reductions: [
                %{
                  type: :cost_reduction,
                  scope: :controller_artifact_spells,
                  source_object_id: "p1:battlefield:0",
                  source_card_id: "etherium-sculptor",
                  generic: 1
                }
              ],
              total: %Cost{generic: 3},
              payable?: true
            }} = Game.casting_cost_request(game, "p1", commander, :command)

    assert Enum.map(Rules.legal_actions(game, "p1", "p1"), & &1.id) == [
             "cast_commander:p1:command:0",
             "pass_priority"
           ]

    assert {:ok, game} =
             Rules.apply_legal_action(
               game,
               "p1",
               "p1",
               "cast_commander:p1:command:0",
               game.state_hash
             )

    assert game.commander_tax["p1:commander:0"] == 4
    assert game.commander_casts["p1:commander:0"] == 2
    assert ManaPool.total(game.mana_pools["p1"]) == 0
  end

  test "command-zone casts are limited to own supported commander permanents" do
    assert {:ok, game} =
             Rules.new_game(
               snapshot_bundle(),
               :commander,
               commander_cast_seats(),
               "seed-command-guards"
             )

    game =
      game
      |> complete_setup()
      |> advance_to_precombat_main!()
      |> put_in([Access.key!(:mana_pools), "p1"], %ManaPool{colorless: 2})
      |> refresh_state_hash()

    refute Enum.any?(
             Rules.legal_actions(game, "p1", "p1"),
             &(&1.id == "cast_commander:p2:command:0")
           )

    assert {:error, :object_not_in_hand} =
             Rules.apply_action(game, %Action{
               id: "cast_commander:p2:command:0",
               player_id: "p1",
               type: :cast_spell,
               args: %{source_zone: :command, object_id: "p2:command:0"}
             })

    unsupported_game =
      game
      |> put_test_command("p1", [
        %{
          card_id: "test-sorcery-commander",
          name: "Test Sorcery Commander",
          metadata: %{castable?: true, mana_cost: "{2}", card_types: ["Sorcery"]}
        }
      ])
      |> put_in(
        [
          Access.key!(:players),
          "p1",
          Access.key!(:zones),
          Access.key!(:command),
          Access.at(0),
          Access.key!(:commander_designation_id)
        ],
        "p1:commander:0"
      )
      |> refresh_state_hash()

    assert Enum.map(Rules.legal_actions(unsupported_game, "p1", "p1"), & &1.id) == [
             "pass_priority"
           ]

    assert {:error, :unsupported_commander_card_type} =
             Rules.apply_action(unsupported_game, %Action{
               id: "cast_commander:p1:command:0",
               player_id: "p1",
               type: :cast_spell,
               args: %{source_zone: :command, object_id: "p1:command:0"}
             })
  end

  test "targeted destroy and damage spells use legal target variants" do
    assert {:ok, game} =
             Rules.new_game(
               target_snapshot_bundle(),
               :commander,
               targeted_spell_seats(),
               "seed-targets"
             )

    game =
      game
      |> complete_setup()
      |> advance_to_precombat_main!()
      |> put_test_hand("p1", [
        %{card_id: "bolt", name: "Lightning Bolt", metadata: target_card_metadata(:bolt)},
        %{card_id: "murder", name: "Murder", metadata: target_card_metadata(:murder)}
      ])

    action_ids = Enum.map(Rules.legal_actions(game, "p1", "p1"), & &1.id)

    assert "cast:p1:hand:0:target:p2" in action_ids
    assert "cast:p1:hand:0:target:p2:battlefield:0" in action_ids
    assert "cast:p1:hand:1:target:p2:battlefield:0" in action_ids

    assert {:error, :illegal_action_id} =
             Rules.apply_legal_action(
               game,
               "p1",
               "p1",
               "cast:p1:hand:1:target:p3",
               game.state_hash
             )

    assert {:ok, game} =
             Rules.apply_legal_action(
               game,
               "p1",
               "p1",
               "cast:p1:hand:1:target:p2:battlefield:0",
               game.state_hash
             )

    game = pass_priority_round!(game)

    assert [] = Enum.filter(game.players["p2"].zones.battlefield, &(&1.id == "p2:battlefield:0"))
    assert [%{id: "p2:battlefield:0"}] = game.players["p2"].zones.graveyard
    assert [%{card_id: "murder"}] = game.players["p1"].zones.graveyard

    game =
      game
      |> put_test_hand("p1", [
        %{card_id: "bolt", name: "Lightning Bolt", metadata: target_card_metadata(:bolt)}
      ])

    assert {:ok, game} =
             Rules.apply_legal_action(
               game,
               "p1",
               "p1",
               "cast:p1:hand:0:target:p2",
               game.state_hash
             )

    game = pass_priority_round!(game)

    assert game.players["p2"].life == 37
  end

  test "target contracts preserve legal target identity and reject forged target types" do
    assert {:ok, game} =
             Rules.new_game(
               target_snapshot_bundle(),
               :commander,
               targeted_spell_seats(),
               "seed-typed-targets"
             )

    game =
      game
      |> complete_setup()
      |> advance_to_precombat_main!()
      |> put_test_hand("p1", [
        %{card_id: "bolt", name: "Lightning Bolt", metadata: target_card_metadata(:bolt)}
      ])

    cast_player =
      game
      |> Rules.legal_actions("p1", "p1")
      |> Enum.find(&(&1.id == "cast:p1:hand:0:target:p2"))

    [%{id: "p2", type: :player}] = cast_player.args.targets

    [hand_object] = game.players["p1"].zones.hand

    assert %Target{id: "p2", type: :player} in Game.cast_target_options(game, "p1", hand_object)

    assert {:error, :illegal_target} =
             Rules.apply_action(game, %Action{
               id: "cast-forged-target-type",
               player_id: "p1",
               type: :cast_spell,
               args: %{
                 object_id: "p1:hand:0",
                 targets: [%{id: "p2", type: :object}]
               }
             })

    assert {:ok, _game} =
             Rules.apply_action(game, %Action{
               id: "cast-string-target",
               player_id: "p1",
               type: :cast_spell,
               args: %{
                 object_id: "p1:hand:0",
                 targets: [%{"id" => "p2", "type" => "player"}]
               }
             })
  end

  test "counterspell targets a stack spell and moves it to graveyard" do
    assert {:ok, game} =
             Rules.new_game(
               target_snapshot_bundle(),
               :commander,
               counterspell_seats(),
               "seed-counterspell"
             )

    game =
      game
      |> complete_setup()
      |> advance_to_precombat_main!()
      |> put_test_hand("p1", [
        %{
          card_id: "counterspell",
          name: "Counterspell",
          metadata: target_card_metadata(:counterspell)
        },
        %{card_id: "divination", name: "Divination", metadata: target_card_metadata(:divination)}
      ])

    assert {:ok, game} =
             Rules.apply_legal_action(game, "p1", "p1", "cast:p1:hand:1", game.state_hash)

    [%{id: target_stack_item_id, source_object_id: "p1:hand:1"}] = game.stack

    assert Enum.map(Rules.legal_actions(game, "p1", "p1"), & &1.id) == [
             "cast:p1:hand:0:target:#{target_stack_item_id}",
             "pass_priority"
           ]

    assert {:ok, game} =
             Rules.apply_legal_action(
               game,
               "p1",
               "p1",
               "cast:p1:hand:0:target:#{target_stack_item_id}",
               game.state_hash
             )

    game = pass_priority_round!(game)

    assert game.stack == []

    assert Enum.map(game.players["p1"].zones.graveyard, & &1.card_id) == [
             "counterspell",
             "divination"
           ]
  end

  test "targeted effects recheck target legality at resolution" do
    assert {:ok, game} =
             Rules.new_game(
               target_snapshot_bundle(),
               :commander,
               targeted_spell_seats(),
               "seed-missing-target"
             )

    game =
      game
      |> complete_setup()
      |> advance_to_precombat_main!()
      |> put_test_hand("p1", [
        %{card_id: "murder", name: "Murder", metadata: target_card_metadata(:murder)}
      ])

    assert {:ok, game} =
             Rules.apply_legal_action(
               game,
               "p1",
               "p1",
               "cast:p1:hand:0:target:p2:battlefield:0",
               game.state_hash
             )

    game =
      game
      |> put_test_battlefield("p2", [])
      |> pass_priority_round!()

    assert Enum.any?(
             game.events,
             &(&1.type == :capability_effect_deferred and
                 &1.metadata.effect == :destroy and
                 &1.metadata.reason == :target_missing)
           )

    refute Enum.any?(
             game.events,
             &(&1.type == :capability_effect_applied and &1.metadata.effect == :destroy)
           )

    assert [%{card_id: "murder"}] = game.players["p1"].zones.graveyard
  end

  test "simple Aura spells target creatures and resolve attached with static modifiers" do
    assert {:ok, game} =
             Rules.new_game(
               target_snapshot_bundle(),
               :commander,
               targeted_spell_seats(),
               "seed-simple-aura"
             )

    game =
      game
      |> complete_setup()
      |> advance_to_precombat_main!()
      |> put_test_hand("p1", [
        %{
          card_id: "simple-aura",
          name: "Simple Aura",
          metadata: target_card_metadata(:simple_aura)
        }
      ])

    action_ids = Enum.map(Rules.legal_actions(game, "p1", "p1"), & &1.id)

    assert "cast:p1:hand:0:target:p2:battlefield:0" in action_ids
    refute "cast:p1:hand:0" in action_ids

    assert {:ok, game} =
             Rules.apply_legal_action(
               game,
               "p1",
               "p1",
               "cast:p1:hand:0:target:p2:battlefield:0",
               game.state_hash
             )

    game = pass_priority_round!(game)

    assert [
             %{
               card_id: "simple-aura",
               zone: :battlefield,
               attached_to_id: "p2:battlefield:0",
               metadata: %{attachment?: true, attachment_host: :creature}
             }
           ] = game.players["p1"].zones.battlefield

    [base_host] = game.players["p2"].zones.battlefield
    assert base_host.metadata.power == "2"
    assert base_host.metadata.toughness == "2"

    [public_host] = Rules.view(game, :public).players["p2"].zones.battlefield
    assert public_host.metadata.power == 3
    assert public_host.metadata.toughness == 3
    assert public_host.metadata.keywords == [:flying]

    refute Enum.any?(game.events, &(&1.type == :capability_effect_deferred))

    assert Enum.any?(
             game.events,
             &(&1.type == :capability_effect_applied and
                 &1.metadata.effect == :attachment and
                 &1.metadata.target_id == "p2:battlefield:0")
           )
  end

  test "simple Aura spells go to graveyard when the creature target is gone at resolution" do
    assert {:ok, game} =
             Rules.new_game(
               target_snapshot_bundle(),
               :commander,
               targeted_spell_seats(),
               "seed-simple-aura-target-gone"
             )

    game =
      game
      |> complete_setup()
      |> advance_to_precombat_main!()
      |> put_test_hand("p1", [
        %{
          card_id: "simple-aura",
          name: "Simple Aura",
          metadata: target_card_metadata(:simple_aura)
        }
      ])

    assert {:ok, game} =
             Rules.apply_legal_action(
               game,
               "p1",
               "p1",
               "cast:p1:hand:0:target:p2:battlefield:0",
               game.state_hash
             )

    game =
      game
      |> put_test_battlefield("p2", [])
      |> pass_priority_round!()

    assert game.players["p1"].zones.battlefield == []

    assert [%{card_id: "simple-aura", zone: :graveyard, attached_to_id: nil}] =
             game.players["p1"].zones.graveyard

    assert Enum.any?(
             game.events,
             &(&1.type == :capability_effect_deferred and
                 &1.metadata.effect == :attachment and
                 &1.metadata.reason == :target_missing)
           )

    refute Enum.any?(
             game.events,
             &(&1.type == :capability_effect_applied and &1.metadata.effect == :attachment)
           )
  end

  test "simple Aura resolution applies state-based actions before priority resumes" do
    assert {:ok, game} =
             Rules.new_game(
               target_snapshot_bundle(),
               :commander,
               targeted_spell_seats(),
               "seed-shrinking-aura-sba"
             )

    game =
      game
      |> complete_setup()
      |> advance_to_precombat_main!()
      |> put_test_hand("p1", [
        %{
          card_id: "shrinking-aura",
          name: "Shrinking Aura",
          metadata: target_card_metadata(:shrinking_aura)
        }
      ])

    assert {:ok, game} =
             Rules.apply_legal_action(
               game,
               "p1",
               "p1",
               "cast:p1:hand:0:target:p2:battlefield:0",
               game.state_hash
             )

    game = pass_priority_round!(game)

    assert game.players["p1"].zones.battlefield == []

    assert [%{card_id: "shrinking-aura", zone: :graveyard, attached_to_id: nil}] =
             game.players["p1"].zones.graveyard

    assert [%{card_id: "bears", zone: :graveyard}] = game.players["p2"].zones.graveyard
    assert game.players["p2"].zones.battlefield == []

    assert Enum.any?(
             game.state_based_actions,
             &(&1.type == :creature_zero_toughness and &1.object_id == "p2:battlefield:0")
           )

    assert Enum.any?(
             game.state_based_actions,
             &(&1.type == :attachment_put_into_graveyard and
                 &1.object_id == "p1:hand:0" and
                 &1.reason == :missing_attachment_host)
           )
  end

  test "counterspell rechecks stack targets at resolution" do
    assert {:ok, game} =
             Rules.new_game(
               target_snapshot_bundle(),
               :commander,
               counterspell_seats(),
               "seed-counterspell-missing-target"
             )

    game =
      game
      |> complete_setup()
      |> advance_to_precombat_main!()
      |> put_test_hand("p1", [
        %{
          card_id: "counterspell",
          name: "Counterspell",
          metadata: target_card_metadata(:counterspell)
        },
        %{card_id: "divination", name: "Divination", metadata: target_card_metadata(:divination)}
      ])

    assert {:ok, game} =
             Rules.apply_legal_action(game, "p1", "p1", "cast:p1:hand:1", game.state_hash)

    [%{id: target_stack_item_id}] = game.stack

    assert {:ok, game} =
             Rules.apply_legal_action(
               game,
               "p1",
               "p1",
               "cast:p1:hand:0:target:#{target_stack_item_id}",
               game.state_hash
             )

    game =
      game
      |> Map.update!(:stack, &Enum.reject(&1, fn item -> item.id == target_stack_item_id end))
      |> refresh_state_hash()
      |> pass_priority_round!()

    assert Enum.any?(
             game.events,
             &(&1.type == :capability_effect_deferred and
                 &1.metadata.effect == :counter_spell and
                 &1.metadata.reason == :target_missing)
           )

    refute Enum.any?(
             game.events,
             &(&1.type == :capability_effect_applied and &1.metadata.effect == :counter_spell)
           )

    assert [%{card_id: "counterspell"}] = game.players["p1"].zones.graveyard
  end

  test "counterspell cannot bypass commander replacement for a commander spell" do
    assert {:ok, game} =
             Rules.new_game(
               snapshot_bundle(),
               :commander,
               commander_cast_seats(),
               "seed-counter-commander"
             )

    game =
      game
      |> complete_setup()
      |> advance_to_precombat_main!()
      |> put_in([Access.key!(:mana_pools), "p1"], %ManaPool{colorless: 2})
      |> put_test_hand("p1", [
        %{
          card_id: "counterspell",
          name: "Counterspell",
          metadata: target_card_metadata(:counterspell)
        }
      ])

    assert {:ok, game} =
             Rules.apply_legal_action(
               game,
               "p1",
               "p1",
               "cast_commander:p1:command:0",
               game.state_hash
             )

    [%{id: commander_stack_item_id, source_object_id: "p1:command:0"}] = game.stack

    assert {:ok, game} =
             Rules.apply_legal_action(
               game,
               "p1",
               "p1",
               "cast:p1:hand:0:target:#{commander_stack_item_id}",
               game.state_hash
             )

    game = pass_priority_round!(game)

    assert [%{id: ^commander_stack_item_id, source_object_id: "p1:command:0"}] = game.stack
    assert Enum.map(game.players["p1"].zones.graveyard, & &1.card_id) == ["counterspell"]

    assert Enum.any?(
             game.events,
             &(&1.type == :capability_effect_deferred and
                 &1.metadata.effect == :counter_spell and
                 &1.metadata.reason == {:commander_replacement_required, "p1:commander:0"})
           )
  end

  test "damage effects apply state-based actions before priority resumes" do
    assert {:ok, game} =
             Rules.new_game(
               target_snapshot_bundle(),
               :commander,
               targeted_spell_seats(),
               "seed-damage-sba"
             )

    game =
      game
      |> complete_setup()
      |> advance_to_precombat_main!()
      |> put_in([Access.key!(:players), "p2", Access.key!(:life)], 3)
      |> put_test_hand("p1", [
        %{card_id: "bolt", name: "Lightning Bolt", metadata: target_card_metadata(:bolt)}
      ])

    assert {:ok, game} =
             Rules.apply_legal_action(
               game,
               "p1",
               "p1",
               "cast:p1:hand:0:target:p2",
               game.state_hash
             )

    game = pass_priority_round!(game)

    assert game.players["p2"].lost?
    assert game.priority_player_id == "p1"

    assert Enum.any?(
             game.events,
             &(&1.type == :state_based_action_applied and
                 &1.player_id == "p2" and
                 &1.metadata.action == :player_lost)
           )

    assert {:ok, game} =
             Rules.new_game(
               target_snapshot_bundle(),
               :commander,
               targeted_spell_seats(),
               "seed-self-damage-sba"
             )

    game =
      game
      |> complete_setup()
      |> advance_to_precombat_main!()
      |> put_in([Access.key!(:players), "p1", Access.key!(:life)], 3)
      |> put_test_hand("p1", [
        %{card_id: "bolt", name: "Lightning Bolt", metadata: target_card_metadata(:bolt)}
      ])

    assert {:ok, game} =
             Rules.apply_legal_action(
               game,
               "p1",
               "p1",
               "cast:p1:hand:0:target:p1",
               game.state_hash
             )

    game = pass_priority_round!(game)

    assert game.players["p1"].lost?
    assert game.players["p1"].zones.graveyard == []
    assert game.priority_player_id == "p2"

    assert {:ok, game} =
             Rules.new_game(
               target_snapshot_bundle(),
               :commander,
               targeted_spell_seats(),
               "seed-creature-damage-sba"
             )

    game =
      game
      |> complete_setup()
      |> advance_to_precombat_main!()
      |> put_test_hand("p1", [
        %{card_id: "bolt", name: "Lightning Bolt", metadata: target_card_metadata(:bolt)}
      ])

    assert {:ok, game} =
             Rules.apply_legal_action(
               game,
               "p1",
               "p1",
               "cast:p1:hand:0:target:p2:battlefield:0",
               game.state_hash
             )

    game = pass_priority_round!(game)

    assert [] = Enum.filter(game.players["p2"].zones.battlefield, &(&1.id == "p2:battlefield:0"))
    assert [%{id: "p2:battlefield:0"}] = game.players["p2"].zones.graveyard
  end

  test "indestructible creatures survive lethal damage but not zero toughness" do
    assert {:ok, game} =
             Rules.new_game(
               target_snapshot_bundle(),
               :commander,
               targeted_spell_seats(),
               "seed-indestructible-sba"
             )

    game =
      game
      |> complete_setup()
      |> advance_to_precombat_main!()
      |> put_test_battlefield("p2", [
        %{
          card_id: "indestructible-creature",
          metadata: %{
            creature?: true,
            power: 2,
            toughness: 2,
            effects: [%{type: :indestructible}]
          }
        }
      ])
      |> put_test_hand("p1", [
        %{card_id: "bolt", name: "Lightning Bolt", metadata: target_card_metadata(:bolt)}
      ])

    assert {:ok, game} =
             Rules.apply_legal_action(
               game,
               "p1",
               "p1",
               "cast:p1:hand:0:target:p2:battlefield:0",
               game.state_hash
             )

    game = pass_priority_round!(game)

    assert [%{card_id: "indestructible-creature", damage: 3}] =
             game.players["p2"].zones.battlefield

    assert game.players["p2"].zones.graveyard == []

    game =
      game
      |> update_in(
        [Access.key!(:players), "p2", Access.key!(:zones), Access.key!(:battlefield)],
        fn battlefield ->
          Enum.map(battlefield, fn
            %Object{id: "p2:battlefield:0"} = object ->
              put_in(object.metadata[:toughness], 0)

            object ->
              object
          end)
        end
      )
      |> refresh_state_hash()

    assert {:ok, game} = Rules.check_state_based_actions(game)

    assert game.players["p2"].zones.battlefield == []
    assert [%{card_id: "indestructible-creature"}] = game.players["p2"].zones.graveyard
  end

  test "lethal commander combat damage is explicitly blocked until replacement actions exist" do
    assert {:ok, game} =
             Rules.new_game(
               snapshot_bundle(),
               :commander,
               commander_replacement_blocked_seats(),
               "seed-commander-replacement"
             )

    game = complete_setup(game)

    assert {:ok, game} = Rules.begin_combat(game)

    assert {:ok, game} =
             Rules.declare_attackers(game, "p1", [
               %{attacker_id: "p1:battlefield:0", defending_player_id: "p2"}
             ])

    assert {:ok, game} =
             Rules.declare_blockers(game, "p2", [
               %{blocker_id: "p2:battlefield:0", attacker_id: "p1:battlefield:0"}
             ])

    assert {:error, {:commander_replacement_required, "p1:commander:0"}} =
             Rules.assign_combat_damage(game)
  end

  test "combat can be driven through legal actions for unblocked attackers" do
    assert {:ok, game} =
             Rules.new_game(snapshot_bundle(), :commander, combat_seats(), "seed-legal-combat")

    game =
      game
      |> complete_setup()
      |> advance_to_precombat_main!()
      |> pass_priority_round!()

    assert game.turn == %{number: 1, phase: :combat, step: :beginning_of_combat}

    assert Enum.map(Rules.legal_actions(game, "p1", "p1"), & &1.id) == [
             "pass_priority"
           ]

    game = pass_priority_round_via_legal!(game)

    assert game.combat.phase == :declare_attackers

    assert [
             %Action{
               id: "declare_attackers",
               input_keys: [:attackers],
               inputs: [
                 %ActionInput{
                   key: :attackers,
                   kind: :attackers,
                   required?: false,
                   visibility: :public
                 }
               ]
             }
           ] = Rules.legal_actions(game, "p1", "p1")

    assert {:ok, game} =
             Rules.apply_legal_action(game, "p1", "p1", "declare_attackers", game.state_hash, %{
               attackers: [
                 %{attacker_id: "p1:battlefield:0", defending_player_id: "p2"},
                 %{attacker_id: "p1:battlefield:1", defending_player_id: "p2"}
               ]
             })

    assert Rules.legal_actions(game, "p1", "p1") == []

    assert [
             %Action{
               id: "declare_blockers",
               input_keys: [:blockers],
               inputs: [
                 %ActionInput{
                   key: :blockers,
                   kind: :blockers,
                   required?: false,
                   visibility: :public
                 }
               ]
             }
           ] = Rules.legal_actions(game, "p2", "p2")

    assert {:ok, game} =
             Rules.apply_legal_action(game, "p2", "p2", "declare_blockers", game.state_hash)

    assert Enum.map(Rules.legal_actions(game, "p1", "p1"), & &1.id) == [
             "assign_combat_damage"
           ]

    assert {:ok, game} =
             Rules.apply_legal_action(
               game,
               "p1",
               "p1",
               "assign_combat_damage",
               game.state_hash
             )

    assert game.players["p2"].life == 17
    assert game.players["p2"].lost?
    assert get_in(game.commander_damage, ["p2", "p1:commander:0"]) == 21
  end

  test "combat legal actions support batch blocker assignments" do
    assert {:ok, game} =
             Rules.new_game(
               snapshot_bundle(),
               :commander,
               paired_block_combat_seats(),
               "seed-legal-block"
             )

    game =
      game
      |> complete_setup()
      |> advance_to_precombat_main!()
      |> pass_priority_round!()

    game = pass_priority_round_via_legal!(game)

    assert {:ok, game} =
             Rules.apply_legal_action(game, "p1", "p1", "declare_attackers", game.state_hash, %{
               attackers: [
                 %{attacker_id: "p1:battlefield:0", defending_player_id: "p2"},
                 %{attacker_id: "p1:battlefield:1", defending_player_id: "p2"}
               ]
             })

    assert {:ok, game} =
             Rules.apply_legal_action(game, "p2", "p2", "declare_blockers", game.state_hash, %{
               blockers: [
                 %{blocker_id: "p2:battlefield:0", attacker_id: "p1:battlefield:0"},
                 %{blocker_id: "p2:battlefield:1", attacker_id: "p1:battlefield:1"}
               ]
             })

    assert {:ok, game} =
             Rules.apply_legal_action(
               game,
               "p1",
               "p1",
               "assign_combat_damage",
               game.state_hash
             )

    assert [] = Enum.filter(game.players["p1"].zones.battlefield, &(&1.id == "p1:battlefield:0"))
    assert [] = Enum.filter(game.players["p1"].zones.battlefield, &(&1.id == "p1:battlefield:1"))
    assert [] = Enum.filter(game.players["p2"].zones.battlefield, &(&1.id == "p2:battlefield:0"))
    assert [] = Enum.filter(game.players["p2"].zones.battlefield, &(&1.id == "p2:battlefield:1"))

    assert [%{id: "p1:battlefield:0"}] =
             Enum.filter(game.players["p1"].zones.graveyard, &(&1.id == "p1:battlefield:0"))

    assert [%{id: "p1:battlefield:1"}] =
             Enum.filter(game.players["p1"].zones.graveyard, &(&1.id == "p1:battlefield:1"))

    assert [%{id: "p2:battlefield:0"}] =
             Enum.filter(game.players["p2"].zones.graveyard, &(&1.id == "p2:battlefield:0"))

    assert [%{id: "p2:battlefield:1"}] =
             Enum.filter(game.players["p2"].zones.graveyard, &(&1.id == "p2:battlefield:1"))
  end

  test "combat flying attackers require flying or reach blockers" do
    assert {:ok, game} =
             Rules.new_game(snapshot_bundle(), :commander, combat_seats(), "seed-flying")

    game =
      game
      |> complete_setup()
      |> put_test_battlefield("p1", [
        %{
          card_id: "flying-attacker",
          metadata: %{creature?: true, power: 2, toughness: 2, keywords: [:flying]}
        }
      ])
      |> put_test_battlefield("p2", [
        %{card_id: "ground-blocker", metadata: %{creature?: true, power: 2, toughness: 2}},
        %{
          card_id: "reach-blocker",
          metadata: %{creature?: true, power: 2, toughness: 2, keywords: [:reach]}
        }
      ])

    assert {:ok, game} = Rules.begin_combat(game)

    assert {:ok, game} =
             Rules.declare_attackers(game, "p1", [
               %{attacker_id: "p1:battlefield:0", defending_player_id: "p2"}
             ])

    assert {:error, :blocker_lacks_flying_or_reach} =
             Rules.declare_blockers(game, "p2", [
               %{blocker_id: "p2:battlefield:0", attacker_id: "p1:battlefield:0"}
             ])

    assert {:ok, _game} =
             Rules.declare_blockers(game, "p2", [
               %{blocker_id: "p2:battlefield:1", attacker_id: "p1:battlefield:0"}
             ])
  end

  test "combat applies defender and vigilance keyword rules" do
    assert {:ok, game} =
             Rules.new_game(snapshot_bundle(), :commander, combat_seats(), "seed-vigilance")

    game =
      game
      |> complete_setup()
      |> put_test_battlefield("p1", [
        %{
          card_id: "defender",
          metadata: %{creature?: true, power: 0, toughness: 4, keywords: [:defender]}
        },
        %{
          card_id: "vigilant-attacker",
          metadata: %{creature?: true, power: 2, toughness: 2, keywords: [:vigilance]}
        },
        %{card_id: "ordinary-attacker", metadata: %{creature?: true, power: 2, toughness: 2}}
      ])

    assert {:ok, game} = Rules.begin_combat(game)

    assert {:error, :defender_cannot_attack} =
             Rules.declare_attackers(game, "p1", [
               %{attacker_id: "p1:battlefield:0", defending_player_id: "p2"}
             ])

    assert {:ok, game} =
             Rules.declare_attackers(game, "p1", [
               %{attacker_id: "p1:battlefield:1", defending_player_id: "p2"},
               %{attacker_id: "p1:battlefield:2", defending_player_id: "p2"}
             ])

    battlefield = game.players["p1"].zones.battlefield
    assert Enum.find(battlefield, &(&1.id == "p1:battlefield:1")).tapped? == false
    assert Enum.find(battlefield, &(&1.id == "p1:battlefield:2")).tapped? == true
  end

  test "combat applies unblocked commander damage and 21-damage loss" do
    assert {:ok, game} =
             Rules.new_game(snapshot_bundle(), :commander, combat_seats(), "seed-combat")

    game = complete_setup(game)

    assert {:ok, game} = Rules.begin_combat(game)

    attacker_id = "p1:battlefield:0"

    assert {:ok, game} =
             Rules.declare_attackers(game, "p1", [
               %{attacker_id: attacker_id, defending_player_id: "p2"}
             ])

    assert game.players["p1"].zones.battlefield |> hd() |> Map.fetch!(:tapped?)

    assert {:error, :blockers_not_declared} = Rules.assign_combat_damage(game)

    assert {:ok, game} = Rules.declare_blockers(game, "p2", [])

    assert {:ok, game} = Rules.assign_combat_damage(game)

    assert game.players["p2"].life == 19
    assert get_in(game.commander_damage, ["p2", "p1:commander:0"]) == 21
    assert game.players["p2"].lost?
    assert game.players["p2"].zones.battlefield == []
    assert game.players["p2"].zones.command == []

    assert Enum.any?(
             game.state_based_actions,
             &(&1.type == :commander_damage_loss and &1.player_id == "p2")
           )

    assert game.state_hash == Game.state_hash(game)
  end

  test "combat blockers exchange damage and lethal creatures go to graveyards" do
    assert {:ok, game} =
             Rules.new_game(snapshot_bundle(), :commander, combat_seats(), "seed-blocked")

    game = complete_setup(game)

    assert {:ok, game} = Rules.begin_combat(game)

    assert {:ok, game} =
             Rules.declare_attackers(game, "p1", [
               %{attacker_id: "p1:battlefield:1", defending_player_id: "p2"}
             ])

    assert {:ok, game} =
             Rules.declare_blockers(game, "p2", [
               %{blocker_id: "p2:battlefield:0", attacker_id: "p1:battlefield:1"}
             ])

    assert {:ok, game} = Rules.assign_combat_damage(game)

    assert [] = Enum.filter(game.players["p1"].zones.battlefield, &(&1.id == "p1:battlefield:1"))
    assert [] = Enum.filter(game.players["p2"].zones.battlefield, &(&1.id == "p2:battlefield:0"))

    assert [%{id: "p1:battlefield:1"}] =
             Enum.filter(game.players["p1"].zones.graveyard, &(&1.id == "p1:battlefield:1"))

    assert [%{id: "p2:battlefield:0"}] =
             Enum.filter(game.players["p2"].zones.graveyard, &(&1.id == "p2:battlefield:0"))

    assert game.players["p2"].life == 40
  end

  test "combat damage remains simultaneous when commander damage causes loss" do
    assert {:ok, game} =
             Rules.new_game(
               snapshot_bundle(),
               :commander,
               simultaneous_damage_seats(),
               "seed-simultaneous"
             )

    game = complete_setup(game)

    assert {:ok, game} = Rules.begin_combat(game)

    assert {:ok, game} =
             Rules.declare_attackers(game, "p1", [
               %{attacker_id: "p1:battlefield:0", defending_player_id: "p2"},
               %{attacker_id: "p1:battlefield:1", defending_player_id: "p2"}
             ])

    assert {:ok, game} = Rules.declare_blockers(game, "p2", [])
    assert {:ok, game} = Rules.assign_combat_damage(game)

    assert game.players["p2"].life == 17
    assert game.players["p2"].lost?
    assert get_in(game.commander_damage, ["p2", "p1:commander:0"]) == 21
  end

  test "combat rejects self attacks and unsupported multiple blockers" do
    assert {:ok, game} =
             Rules.new_game(
               snapshot_bundle(),
               :commander,
               multi_block_combat_seats(),
               "seed-combat-guards"
             )

    game = complete_setup(game)

    assert {:ok, game} = Rules.begin_combat(game)

    assert {:error, :self_attack} =
             Rules.declare_attackers(game, "p1", [
               %{attacker_id: "p1:battlefield:0", defending_player_id: "p1"}
             ])

    assert {:ok, game} =
             Rules.declare_attackers(game, "p1", [
               %{attacker_id: "p1:battlefield:0", defending_player_id: "p2"}
             ])

    assert {:error, :multiple_blockers_unsupported} =
             Rules.declare_blockers(game, "p2", [
               %{blocker_id: "p2:battlefield:0", attacker_id: "p1:battlefield:0"},
               %{blocker_id: "p2:battlefield:1", attacker_id: "p1:battlefield:0"}
             ])
  end

  test "Commander mulligans, bottoming, and tax bookkeeping are deterministic" do
    assert {:ok, game} = Rules.new_game(snapshot_bundle(), :commander, seats(), "seed-mulligan")
    original_hand_ids = Enum.map(game.players["p1"].zones.hand, & &1.id)

    assert {:error, :setup_phase_open} =
             Rules.apply_action(game, %Action{
               id: "pass_priority",
               player_id: "p1",
               type: :pass_priority
             })

    assert {:ok, game} =
             Rules.apply_action(game, %Action{id: "mulligan", player_id: "p1", type: :mulligan})

    assert get_in(game.setup, [:mulligan_declarations, "p1"]) == :mulligan
    assert get_in(game.setup, [:mulligans_taken, "p1"]) == 0
    assert Enum.map(game.players["p1"].zones.hand, & &1.id) == original_hand_ids
    assert Rules.legal_actions(game, "p1", "p1") == []
    assert Enum.map(Rules.legal_actions(game, "p2", "p2"), & &1.id) == ["keep_hand", "mulligan"]

    game = keep_hands!(game, ["p2", "p3", "p4"])

    assert get_in(game.setup, [:mulligans_taken, "p1"]) == 1
    assert get_in(game.setup, [:bottom_counts, "p1"]) == 0
    assert length(game.players["p1"].zones.hand) == 7
    refute Enum.map(game.players["p1"].zones.hand, & &1.id) == original_hand_ids
    assert Enum.map(Rules.legal_actions(game, "p1", "p1"), & &1.id) == ["keep_hand", "mulligan"]

    assert {:ok, game} =
             Rules.apply_action(game, %Action{id: "mulligan", player_id: "p1", type: :mulligan})

    assert get_in(game.setup, [:mulligans_taken, "p1"]) == 2
    assert get_in(game.setup, [:bottom_counts, "p1"]) == 1

    assert [
             %Action{
               id: "bottom_hand",
               input_keys: [:object_ids],
               inputs: [
                 %ActionInput{
                   key: :object_ids,
                   kind: :object_ids,
                   min: 1,
                   max: 1,
                   visibility: :controller
                 }
               ]
             }
           ] = Rules.legal_actions(game, "p1", "p1")

    [bottom_object | _rest] = game.players["p1"].zones.hand

    assert {:error, :duplicate_bottom_cards} =
             Rules.apply_legal_action(game, "p1", "p1", "bottom_hand", game.state_hash, %{
               object_ids: [bottom_object.id, bottom_object.id]
             })

    assert {:error, :object_not_in_hand} =
             Rules.apply_legal_action(game, "p1", "p1", "bottom_hand", game.state_hash, %{
               object_ids: ["missing-object"]
             })

    assert {:error, :duplicate_bottom_cards} =
             Rules.apply_action(game, %Action{
               id: "bottom_hand",
               player_id: "p1",
               type: :bottom_hand,
               args: %{object_ids: [bottom_object.id, bottom_object.id]}
             })

    assert {:ok, game} =
             Rules.apply_legal_action(game, "p1", "p1", "bottom_hand", game.state_hash, %{
               object_ids: [bottom_object.id]
             })

    assert length(game.players["p1"].zones.hand) == 6
    assert List.last(game.players["p1"].zones.library).id == bottom_object.id

    assert {:error, :opening_hand_bottoming_not_pending} =
             Rules.apply_action(game, %Action{
               id: "bottom_hand",
               player_id: "p1",
               type: :bottom_hand,
               args: %{object_ids: [game.players["p1"].zones.hand |> hd() |> Map.fetch!(:id)]}
             })

    assert {:ok, game} =
             Rules.apply_action(game, %Action{id: "keep_hand", player_id: "p1", type: :keep_hand})

    assert game.setup.phase == :complete

    commander_designation_id =
      game.players["p1"].zones.command |> hd() |> Map.fetch!(:commander_designation_id)

    assert {:ok, game} = Rules.increment_commander_tax(game, commander_designation_id)
    assert game.commander_tax[commander_designation_id] == 2
  end

  test "Commander setup closes after every player keeps and bottoms required cards" do
    assert {:ok, game} =
             Rules.new_game(snapshot_bundle(), :commander, seats(), "seed-setup-complete")

    game = keep_hands!(game, ["p1", "p2", "p3", "p4"])

    assert game.setup.phase == :complete
    assert game.state_hash == Game.state_hash(game)
  end

  test "Commander setup rejects duplicate players and lost-player keep actions" do
    duplicate_seats = [
      %{player_id: "p1", library: [], commanders: []},
      %{player_id: "p1", library: [], commanders: []},
      %{player_id: "p3", library: [], commanders: []},
      %{player_id: "p4", library: [], commanders: []}
    ]

    assert {:error, :duplicate_player_id} =
             Rules.new_game(snapshot_bundle(), :commander, duplicate_seats, "seed-duplicate")

    duplicate_designation_seats = [
      %{
        player_id: "p1",
        library: [],
        commanders: [%{card_id: "niv", commander_designation_id: "same"}]
      },
      %{
        player_id: "p2",
        library: [],
        commanders: [%{card_id: "tymna", commander_designation_id: "same"}]
      },
      %{player_id: "p3", library: [], commanders: []},
      %{player_id: "p4", library: [], commanders: []}
    ]

    assert {:error, :duplicate_commander_designation_id} =
             Rules.new_game(
               snapshot_bundle(),
               :commander,
               duplicate_designation_seats,
               "seed-duplicate-commanders"
             )

    implicit_seats = [
      %{library: [], commanders: []},
      %{library: [], commanders: []},
      %{library: [], commanders: []},
      %{library: [], commanders: []}
    ]

    assert {:ok, implicit_game} =
             Rules.new_game(snapshot_bundle(), :commander, implicit_seats, "seed-implicit")

    assert Map.keys(implicit_game.setup.mulligans_taken) == ["p1", "p2", "p3", "p4"]

    game = put_in(implicit_game.players["p1"].lost?, true)

    assert {:error, :player_lost} =
             Rules.apply_action(game, %Action{id: "keep_hand", player_id: "p1", type: :keep_hand})
  end

  test "Commander setup stops mulligans before a zero-card opening hand" do
    assert {:ok, game} =
             Rules.new_game(snapshot_bundle(), :commander, seats(), "seed-mulligan-floor")

    game = put_in(game.setup.mulligans_taken["p1"], 7)

    assert Enum.map(Rules.legal_actions(game, "p1", "p1"), & &1.id) == ["keep_hand"]

    assert {:error, :mulligan_limit_reached} =
             Rules.apply_action(game, %Action{id: "mulligan", player_id: "p1", type: :mulligan})
  end

  defp snapshot_bundle do
    %SnapshotBundle{
      ruleset: %Snapshot{version: "rules-v1"},
      banlist: %Snapshot{version: "banlist-v1"},
      catalog: %Snapshot{version: "catalog-v1"},
      capabilities: %Snapshot{version: "capabilities-v1"}
    }
  end

  defp capability_snapshot_bundle do
    divination = %CatalogCardSnapshot{
      oracle_card_id: "divination",
      name: "Divination",
      support_status: :unsupported,
      unsupported_reasons: [:capability_not_authored]
    }

    %SnapshotBundle{
      ruleset: %Snapshot{version: "rules-v1"},
      banlist: %Snapshot{version: "banlist-v1"},
      catalog: %Snapshot{version: "catalog-v1"},
      capabilities:
        CapabilityBundle.build([divination],
          version: "capabilities-v1",
          initial_capabilities?: true
        )
    }
  end

  defp etb_draw_snapshot_bundle do
    enter_draw_artifact = %CatalogCardSnapshot{
      oracle_card_id: "enter-draw-artifact",
      name: "Enter Draw Artifact",
      layout: "normal",
      type_line: "Artifact",
      card_types: ["Artifact"],
      mana_costs: ["{0}"],
      oracle_text: "When this artifact enters, draw a card.",
      support_status: :unsupported,
      unsupported_reasons: [:capability_not_authored]
    }

    %SnapshotBundle{
      ruleset: %Snapshot{version: "rules-v1"},
      banlist: %Snapshot{version: "banlist-v1"},
      catalog: %Snapshot{version: "catalog-v1"},
      capabilities:
        CapabilityBundle.build([enter_draw_artifact],
          version: "capabilities-v1",
          initial_capabilities?: true
        )
    }
  end

  defp basic_land_snapshot_bundle do
    island = %CatalogCardSnapshot{
      oracle_card_id: "basic-island",
      name: "Island",
      type_line: "Basic Land - Island",
      supertypes: ["Basic"],
      card_types: ["Land"],
      subtypes: ["Island"],
      color_identity: [],
      produced_mana_colors: ["U"],
      basic_land?: true,
      land?: true,
      support_status: :supported,
      unsupported_reasons: []
    }

    %SnapshotBundle{
      ruleset: %Snapshot{version: "rules-v1"},
      banlist: %Snapshot{version: "banlist-v1"},
      catalog: %Snapshot{version: "catalog-v1"},
      capabilities: CapabilityBundle.build([island], version: "capabilities-v1")
    }
  end

  defp haunted_mire_snapshot_bundle do
    typed_tapped_duals = [
      typed_tapped_dual_snapshot(
        "haunted-mire",
        "Haunted Mire",
        "Land — Swamp Forest",
        ["Swamp", "Forest"],
        "({T}: Add {B} or {G}.)\nThis land enters tapped."
      ),
      typed_tapped_dual_snapshot(
        "sunlit-marsh",
        "Sunlit Marsh",
        "Land — Plains Swamp",
        ["Plains", "Swamp"],
        "({T}: Add {W} or {B}.)\nThis land enters tapped."
      ),
      typed_tapped_dual_snapshot(
        "tangled-islet",
        "Tangled Islet",
        "Land — Forest Island",
        ["Forest", "Island"],
        "({T}: Add {G} or {U}.)\nThis land enters tapped."
      )
    ]

    %SnapshotBundle{
      ruleset: %Snapshot{version: "rules-v1"},
      banlist: %Snapshot{version: "banlist-v1"},
      catalog: %Snapshot{version: "catalog-v1"},
      capabilities:
        CapabilityBundle.build(typed_tapped_duals,
          version: "capabilities-v1",
          initial_capabilities?: true
        )
    }
  end

  defp typed_tapped_dual_snapshot(oracle_card_id, name, type_line, subtypes, oracle_text) do
    %CatalogCardSnapshot{
      oracle_card_id: oracle_card_id,
      name: name,
      layout: "normal",
      type_line: type_line,
      card_types: ["Land"],
      subtypes: subtypes,
      oracle_text: oracle_text,
      face_names: [name],
      face_oracle_texts: [
        %{
          index: 0,
          name: name,
          oracle_text: oracle_text
        }
      ],
      support_status: :unsupported,
      unsupported_reasons: [:capability_not_authored]
    }
  end

  defp llanowar_wastes_snapshot_bundle do
    llanowar_wastes = %CatalogCardSnapshot{
      oracle_card_id: "llanowar-wastes",
      name: "Llanowar Wastes",
      layout: "normal",
      type_line: "Land",
      card_types: ["Land"],
      oracle_text: "{T}: Add {C}.\n{T}: Add {B} or {G}. This land deals 1 damage to you.",
      face_names: ["Llanowar Wastes"],
      face_oracle_texts: [
        %{
          index: 0,
          name: "Llanowar Wastes",
          oracle_text: "{T}: Add {C}.\n{T}: Add {B} or {G}. This land deals 1 damage to you."
        }
      ],
      support_status: :unsupported,
      unsupported_reasons: [:capability_not_authored]
    }

    %SnapshotBundle{
      ruleset: %Snapshot{version: "rules-v1"},
      banlist: %Snapshot{version: "banlist-v1"},
      catalog: %Snapshot{version: "catalog-v1"},
      capabilities:
        CapabilityBundle.build([llanowar_wastes],
          version: "capabilities-v1",
          initial_capabilities?: true
        )
    }
  end

  defp adarkar_wastes_snapshot_bundle do
    adarkar_wastes = %CatalogCardSnapshot{
      oracle_card_id: "adarkar-wastes",
      name: "Adarkar Wastes",
      layout: "normal",
      type_line: "Land",
      card_types: ["Land"],
      oracle_text: "{T}: Add {C}.\n{T}: Add {W} or {U}. This land deals 1 damage to you.",
      face_names: ["Adarkar Wastes"],
      face_oracle_texts: [
        %{
          index: 0,
          name: "Adarkar Wastes",
          oracle_text: "{T}: Add {C}.\n{T}: Add {W} or {U}. This land deals 1 damage to you."
        }
      ],
      support_status: :unsupported,
      unsupported_reasons: [:capability_not_authored]
    }

    %SnapshotBundle{
      ruleset: %Snapshot{version: "rules-v1"},
      banlist: %Snapshot{version: "banlist-v1"},
      catalog: %Snapshot{version: "catalog-v1"},
      capabilities:
        CapabilityBundle.build([adarkar_wastes],
          version: "capabilities-v1",
          initial_capabilities?: true
        )
    }
  end

  defp filter_land_snapshot_bundle do
    cascade_bluffs = %CatalogCardSnapshot{
      oracle_card_id: "cascade-bluffs",
      name: "Cascade Bluffs",
      layout: "normal",
      type_line: "Land",
      card_types: ["Land"],
      oracle_text: "{T}: Add {C}.\n{U/R}, {T}: Add {U}{U}, {U}{R}, or {R}{R}.",
      face_names: ["Cascade Bluffs"],
      face_oracle_texts: [
        %{
          index: 0,
          name: "Cascade Bluffs",
          oracle_text: "{T}: Add {C}.\n{U/R}, {T}: Add {U}{U}, {U}{R}, or {R}{R}."
        }
      ],
      support_status: :unsupported,
      unsupported_reasons: [:capability_not_authored]
    }

    %SnapshotBundle{
      ruleset: %Snapshot{version: "rules-v1"},
      banlist: %Snapshot{version: "banlist-v1"},
      catalog: %Snapshot{version: "catalog-v1"},
      capabilities:
        CapabilityBundle.build([cascade_bluffs],
          version: "capabilities-v1",
          initial_capabilities?: true
        )
    }
  end

  defp check_land_snapshot_bundle do
    glacial_fortress = %CatalogCardSnapshot{
      oracle_card_id: "glacial-fortress",
      name: "Glacial Fortress",
      layout: "normal",
      type_line: "Land",
      card_types: ["Land"],
      oracle_text:
        "This land enters tapped unless you control a Plains or an Island.\n{T}: Add {W} or {U}.",
      face_names: ["Glacial Fortress"],
      face_oracle_texts: [
        %{
          index: 0,
          name: "Glacial Fortress",
          oracle_text:
            "This land enters tapped unless you control a Plains or an Island.\n{T}: Add {W} or {U}."
        }
      ],
      support_status: :unsupported,
      unsupported_reasons: [:capability_not_authored]
    }

    %SnapshotBundle{
      ruleset: %Snapshot{version: "rules-v1"},
      banlist: %Snapshot{version: "banlist-v1"},
      catalog: %Snapshot{version: "catalog-v1"},
      capabilities:
        CapabilityBundle.build([glacial_fortress],
          version: "capabilities-v1",
          initial_capabilities?: true
        )
    }
  end

  defp basic_count_dual_land_snapshot_bundle do
    lands = [
      basic_count_dual_land_snapshot(
        "eclipsed-steppe",
        "Eclipsed Steppe",
        "Land — Plains Swamp",
        ["Plains", "Swamp"],
        "({T}: Add {W} or {B}.)\nThis land enters tapped unless you control two or more basic lands."
      ),
      basic_count_dual_land_snapshot(
        "radiant-summit",
        "Radiant Summit",
        "Land — Mountain Plains",
        ["Mountain", "Plains"],
        "({T}: Add {R} or {W}.)\nThis land enters tapped unless you control two or more basic lands."
      ),
      basic_count_dual_land_snapshot(
        "sodden-verdure",
        "Sodden Verdure",
        "Land — Forest Island",
        ["Forest", "Island"],
        "({T}: Add {G} or {U}.)\nThis land enters tapped unless you control two or more basic lands."
      ),
      basic_count_dual_land_snapshot(
        "vernal-fen",
        "Vernal Fen",
        "Land — Swamp Forest",
        ["Swamp", "Forest"],
        "({T}: Add {B} or {G}.)\nThis land enters tapped unless you control two or more basic lands."
      )
    ]

    %SnapshotBundle{
      ruleset: %Snapshot{version: "rules-v1"},
      banlist: %Snapshot{version: "banlist-v1"},
      catalog: %Snapshot{version: "catalog-v1"},
      capabilities:
        CapabilityBundle.build(lands,
          version: "capabilities-v1",
          initial_capabilities?: true
        )
    }
  end

  defp reveal_land_snapshot_bundle do
    vineglimmer_snarl = %CatalogCardSnapshot{
      oracle_card_id: "vineglimmer-snarl",
      name: "Vineglimmer Snarl",
      layout: "normal",
      type_line: "Land",
      card_types: ["Land"],
      oracle_text:
        "As this land enters, you may reveal a Forest or Island card from your hand. If you don't, this land enters tapped.\n{T}: Add {G} or {U}.",
      face_names: ["Vineglimmer Snarl"],
      face_oracle_texts: [
        %{
          index: 0,
          name: "Vineglimmer Snarl",
          oracle_text:
            "As this land enters, you may reveal a Forest or Island card from your hand. If you don't, this land enters tapped.\n{T}: Add {G} or {U}."
        }
      ],
      support_status: :unsupported,
      unsupported_reasons: [:capability_not_authored]
    }

    %SnapshotBundle{
      ruleset: %Snapshot{version: "rules-v1"},
      banlist: %Snapshot{version: "banlist-v1"},
      catalog: %Snapshot{version: "catalog-v1"},
      capabilities:
        CapabilityBundle.build(
          [
            vineglimmer_snarl,
            basic_land_snapshot("basic-forest", "Forest", "G"),
            basic_land_snapshot("basic-island", "Island", "U"),
            basic_land_snapshot("basic-plains", "Plains", "W")
          ],
          version: "capabilities-v1",
          initial_capabilities?: true
        )
    }
  end

  defp temple_scry_land_snapshot_bundle do
    temples = [
      temple_scry_land_snapshot(
        "temple-of-enlightenment",
        "Temple of Enlightenment",
        "This land enters tapped.\nWhen this land enters, scry 1. (Look at the top card of your library. You may put that card on the bottom.)\n{T}: Add {W} or {U}."
      ),
      temple_scry_land_snapshot(
        "temple-of-epiphany",
        "Temple of Epiphany",
        "This land enters tapped.\nWhen this land enters, scry 1. (Look at the top card of your library. You may put that card on the bottom.)\n{T}: Add {U} or {R}."
      ),
      temple_scry_land_snapshot(
        "temple-of-malady",
        "Temple of Malady",
        "This land enters tapped.\nWhen this land enters, scry 1. (Look at the top card of your library. You may put that card on the bottom.)\n{T}: Add {B} or {G}."
      ),
      temple_scry_land_snapshot(
        "temple-of-mystery",
        "Temple of Mystery",
        "This land enters tapped.\nWhen this land enters, scry 1. (Look at the top card of your library. You may put that card on the bottom.)\n{T}: Add {G} or {U}."
      ),
      temple_scry_land_snapshot(
        "temple-of-silence",
        "Temple of Silence",
        "This land enters tapped.\nWhen this land enters, scry 1. (Look at the top card of your library. You may put that card on the bottom.)\n{T}: Add {W} or {B}."
      ),
      temple_scry_land_snapshot(
        "temple-of-triumph",
        "Temple of Triumph",
        "This land enters tapped.\nWhen this land enters, scry 1. (Look at the top card of your library. You may put that card on the bottom.)\n{T}: Add {R} or {W}."
      )
    ]

    %SnapshotBundle{
      ruleset: %Snapshot{version: "rules-v1"},
      banlist: %Snapshot{version: "banlist-v1"},
      catalog: %Snapshot{version: "catalog-v1"},
      capabilities:
        CapabilityBundle.build(temples,
          version: "capabilities-v1",
          initial_capabilities?: true
        )
    }
  end

  defp temple_scry_land_snapshot(oracle_card_id, name, oracle_text) do
    %CatalogCardSnapshot{
      oracle_card_id: oracle_card_id,
      name: name,
      layout: "normal",
      type_line: "Land",
      card_types: ["Land"],
      keywords: ["Scry"],
      oracle_text: oracle_text,
      face_names: [name],
      face_oracle_texts: [
        %{
          index: 0,
          name: name,
          oracle_text: oracle_text
        }
      ],
      support_status: :unsupported,
      unsupported_reasons: [:capability_not_authored]
    }
  end

  defp campus_land_snapshot_bundle do
    campuses = [
      campus_land_snapshot(
        "quandrix-campus",
        "Quandrix Campus",
        "This land enters tapped.\n{T}: Add {G} or {U}.\n{4}, {T}: Scry 1. (Look at the top card of your library. You may put that card on the bottom.)"
      ),
      campus_land_snapshot(
        "silverquill-campus",
        "Silverquill Campus",
        "This land enters tapped.\n{T}: Add {W} or {B}.\n{4}, {T}: Scry 1. (Look at the top card of your library. You may put that card on the bottom.)"
      ),
      campus_land_snapshot(
        "witherbloom-campus",
        "Witherbloom Campus",
        "This land enters tapped.\n{T}: Add {B} or {G}.\n{4}, {T}: Scry 1. (Look at the top card of your library. You may put that card on the bottom.)"
      )
    ]

    %SnapshotBundle{
      ruleset: %Snapshot{version: "rules-v1"},
      banlist: %Snapshot{version: "banlist-v1"},
      catalog: %Snapshot{version: "catalog-v1"},
      capabilities:
        CapabilityBundle.build(campuses,
          version: "capabilities-v1",
          initial_capabilities?: true
        )
    }
  end

  defp campus_land_snapshot(oracle_card_id, name, oracle_text) do
    %CatalogCardSnapshot{
      oracle_card_id: oracle_card_id,
      name: name,
      layout: "normal",
      type_line: "Land",
      card_types: ["Land"],
      keywords: ["Scry"],
      oracle_text: oracle_text,
      face_names: [name],
      face_oracle_texts: [
        %{
          index: 0,
          name: name,
          oracle_text: oracle_text
        }
      ],
      support_status: :unsupported,
      unsupported_reasons: [:capability_not_authored]
    }
  end

  defp bojuka_bog_snapshot_bundle do
    oracle_text =
      "This land enters tapped.\nWhen this land enters, exile target player's graveyard.\n{T}: Add {B}."

    %SnapshotBundle{
      ruleset: %Snapshot{version: "rules-v1"},
      banlist: %Snapshot{version: "banlist-v1"},
      catalog: %Snapshot{version: "catalog-v1"},
      capabilities:
        CapabilityBundle.build(
          [
            %CatalogCardSnapshot{
              oracle_card_id: "bojuka-bog",
              name: "Bojuka Bog",
              layout: "normal",
              type_line: "Land",
              card_types: ["Land"],
              oracle_text: oracle_text,
              face_names: ["Bojuka Bog"],
              face_oracle_texts: [
                %{index: 0, name: "Bojuka Bog", oracle_text: oracle_text}
              ],
              support_status: :unsupported,
              unsupported_reasons: [:capability_not_authored]
            }
          ],
          version: "capabilities-v1",
          initial_capabilities?: true
        )
    }
  end

  defp cycling_land_snapshot_bundle do
    cycling_lands = [
      cycling_land_snapshot(
        "rain-slicked-copse",
        "Rain-Slicked Copse",
        "Land — Forest Island",
        ["Forest", "Island"],
        ["G", "U"],
        2
      ),
      cycling_land_snapshot(
        "raugrin-triome",
        "Raugrin Triome",
        "Land — Island Mountain Plains",
        ["Island", "Mountain", "Plains"],
        ["U", "R", "W"],
        3
      )
    ]

    %SnapshotBundle{
      ruleset: %Snapshot{version: "rules-v1"},
      banlist: %Snapshot{version: "banlist-v1"},
      catalog: %Snapshot{version: "catalog-v1"},
      capabilities:
        CapabilityBundle.build(cycling_lands,
          version: "capabilities-v1",
          initial_capabilities?: true
        )
    }
  end

  defp cycling_land_snapshot(oracle_card_id, name, type_line, subtypes, choices, cycling_cost) do
    oracle_text =
      "({T}: Add #{cycling_mana_text(choices)}.)\nThis land enters tapped.\nCycling {#{cycling_cost}} ({#{cycling_cost}}, Discard this card: Draw a card.)"

    %CatalogCardSnapshot{
      oracle_card_id: oracle_card_id,
      name: name,
      layout: "normal",
      type_line: type_line,
      card_types: ["Land"],
      subtypes: subtypes,
      keywords: ["Cycling"],
      mana_costs: [],
      oracle_text: oracle_text,
      face_names: [name],
      face_oracle_texts: [
        %{
          index: 0,
          name: name,
          oracle_text: oracle_text
        }
      ],
      support_status: :unsupported,
      unsupported_reasons: [:capability_not_authored]
    }
  end

  defp cycling_mana_text([left, right]), do: "{#{left}} or {#{right}}"

  defp cycling_mana_text([first, second, third]),
    do: "{#{first}}, {#{second}}, or {#{third}}"

  defp shock_land_snapshot_bundle do
    hallowed_fountain =
      shock_land_snapshot(
        "hallowed-fountain",
        "Hallowed Fountain",
        "Land — Plains Island",
        ["Plains", "Island"],
        ["W", "U"]
      )

    %SnapshotBundle{
      ruleset: %Snapshot{version: "rules-v1"},
      banlist: %Snapshot{version: "banlist-v1"},
      catalog: %Snapshot{version: "catalog-v1"},
      capabilities:
        CapabilityBundle.build(
          [
            hallowed_fountain,
            basic_land_snapshot("basic-island", "Island", "U")
          ],
          version: "capabilities-v1",
          initial_capabilities?: true
        )
    }
  end

  defp shock_land_snapshot(oracle_card_id, name, type_line, subtypes, choices) do
    oracle_text = shock_land_oracle_text(choices)

    %CatalogCardSnapshot{
      oracle_card_id: oracle_card_id,
      name: name,
      layout: "normal",
      type_line: type_line,
      card_types: ["Land"],
      subtypes: subtypes,
      keywords: [],
      mana_costs: [],
      oracle_text: oracle_text,
      face_names: [name],
      face_oracle_texts: [
        %{
          index: 0,
          name: name,
          oracle_text: oracle_text
        }
      ],
      support_status: :unsupported,
      unsupported_reasons: [:capability_not_authored]
    }
  end

  defp shock_land_oracle_text([left, right]) do
    "({T}: Add {#{left}} or {#{right}}.)\nAs this land enters, you may pay 2 life. If you don't, it enters tapped."
  end

  defp basic_land_snapshot(oracle_card_id, name, produced_color) do
    %CatalogCardSnapshot{
      oracle_card_id: oracle_card_id,
      name: name,
      type_line: "Basic Land - #{name}",
      supertypes: ["Basic"],
      card_types: ["Land"],
      subtypes: [name],
      color_identity: [],
      produced_mana_colors: [produced_color],
      basic_land?: true,
      land?: true,
      support_status: :supported,
      unsupported_reasons: []
    }
  end

  defp basic_count_dual_land_snapshot(oracle_card_id, name, type_line, subtypes, oracle_text) do
    %CatalogCardSnapshot{
      oracle_card_id: oracle_card_id,
      name: name,
      layout: "normal",
      type_line: type_line,
      card_types: ["Land"],
      subtypes: subtypes,
      oracle_text: oracle_text,
      face_names: [name],
      face_oracle_texts: [
        %{
          index: 0,
          name: name,
          oracle_text: oracle_text
        }
      ],
      support_status: :unsupported,
      unsupported_reasons: [:capability_not_authored]
    }
  end

  defp slow_land_snapshot_bundle do
    lands = [
      slow_land_snapshot(
        "stormcarved-coast",
        "Stormcarved Coast",
        "This land enters tapped unless you control two or more other lands.\n{T}: Add {U} or {R}."
      ),
      slow_land_snapshot(
        "sundown-pass",
        "Sundown Pass",
        "This land enters tapped unless you control two or more other lands.\n{T}: Add {R} or {W}."
      )
    ]

    %SnapshotBundle{
      ruleset: %Snapshot{version: "rules-v1"},
      banlist: %Snapshot{version: "banlist-v1"},
      catalog: %Snapshot{version: "catalog-v1"},
      capabilities:
        CapabilityBundle.build(lands,
          version: "capabilities-v1",
          initial_capabilities?: true
        )
    }
  end

  defp slow_land_snapshot(oracle_card_id, name, oracle_text) do
    %CatalogCardSnapshot{
      oracle_card_id: oracle_card_id,
      name: name,
      layout: "normal",
      type_line: "Land",
      card_types: ["Land"],
      oracle_text: oracle_text,
      face_names: [name],
      face_oracle_texts: [
        %{
          index: 0,
          name: name,
          oracle_text: oracle_text
        }
      ],
      support_status: :unsupported,
      unsupported_reasons: [:capability_not_authored]
    }
  end

  defp turbulent_land_snapshot_bundle do
    lands = [
      turbulent_land_snapshot(
        "turbulent-fen",
        "Turbulent Fen",
        "Land — Swamp Forest",
        ["Swamp", "Forest"],
        "({T}: Add {B} or {G}.)\nThis land enters tapped unless your opponents control eight or more lands."
      ),
      turbulent_land_snapshot(
        "turbulent-moor",
        "Turbulent Moor",
        "Land — Plains Swamp",
        ["Plains", "Swamp"],
        "({T}: Add {W} or {B}.)\nThis land enters tapped unless your opponents control eight or more lands."
      ),
      turbulent_land_snapshot(
        "turbulent-steppe",
        "Turbulent Steppe",
        "Land — Mountain Plains",
        ["Mountain", "Plains"],
        "({T}: Add {R} or {W}.)\nThis land enters tapped unless your opponents control eight or more lands."
      ),
      turbulent_land_snapshot(
        "turbulent-wilderness",
        "Turbulent Wilderness",
        "Land — Forest Island",
        ["Forest", "Island"],
        "({T}: Add {G} or {U}.)\nThis land enters tapped unless your opponents control eight or more lands."
      )
    ]

    %SnapshotBundle{
      ruleset: %Snapshot{version: "rules-v1"},
      banlist: %Snapshot{version: "banlist-v1"},
      catalog: %Snapshot{version: "catalog-v1"},
      capabilities:
        CapabilityBundle.build(lands,
          version: "capabilities-v1",
          initial_capabilities?: true
        )
    }
  end

  defp turbulent_land_snapshot(oracle_card_id, name, type_line, subtypes, oracle_text) do
    %CatalogCardSnapshot{
      oracle_card_id: oracle_card_id,
      name: name,
      layout: "normal",
      type_line: type_line,
      card_types: ["Land"],
      subtypes: subtypes,
      oracle_text: oracle_text,
      face_names: [name],
      face_oracle_texts: [
        %{
          index: 0,
          name: name,
          oracle_text: oracle_text
        }
      ],
      support_status: :unsupported,
      unsupported_reasons: [:capability_not_authored]
    }
  end

  defp artifact_bridge_land_snapshot_bundle do
    bridge_lands = [
      artifact_bridge_land_snapshot(
        "razortide-bridge",
        "Razortide Bridge",
        "This land enters tapped.\nIndestructible\n{T}: Add {W} or {U}."
      ),
      artifact_bridge_land_snapshot(
        "rustvale-bridge",
        "Rustvale Bridge",
        "This land enters tapped.\nIndestructible\n{T}: Add {R} or {W}."
      ),
      artifact_bridge_land_snapshot(
        "silverbluff-bridge",
        "Silverbluff Bridge",
        "This land enters tapped.\nIndestructible\n{T}: Add {U} or {R}."
      )
    ]

    fracture = %CatalogCardSnapshot{
      oracle_card_id: "fracture",
      name: "Fracture",
      layout: "normal",
      type_line: "Instant",
      card_types: ["Instant"],
      mana_costs: ["{W}{B}"],
      oracle_text: "Destroy target artifact, enchantment, or planeswalker.",
      face_oracle_texts: [
        %{
          index: 0,
          name: "Fracture",
          oracle_text: "Destroy target artifact, enchantment, or planeswalker."
        }
      ],
      support_status: :unsupported,
      unsupported_reasons: [:capability_not_authored]
    }

    %SnapshotBundle{
      ruleset: %Snapshot{version: "rules-v1"},
      banlist: %Snapshot{version: "banlist-v1"},
      catalog: %Snapshot{version: "catalog-v1"},
      capabilities:
        CapabilityBundle.build([fracture | bridge_lands],
          version: "capabilities-v1",
          initial_capabilities?: true
        )
    }
  end

  defp artifact_bridge_land_snapshot(oracle_card_id, name, oracle_text) do
    %CatalogCardSnapshot{
      oracle_card_id: oracle_card_id,
      name: name,
      layout: "normal",
      type_line: "Artifact Land",
      card_types: ["Artifact", "Land"],
      keywords: ["Indestructible"],
      oracle_text: oracle_text,
      face_names: [name],
      face_oracle_texts: [
        %{
          index: 0,
          name: name,
          oracle_text: oracle_text
        }
      ],
      support_status: :unsupported,
      unsupported_reasons: [:capability_not_authored]
    }
  end

  defp fetch_land_snapshot_bundle do
    fetch_lands = [
      %CatalogCardSnapshot{
        oracle_card_id: "terramorphic-expanse",
        name: "Terramorphic Expanse",
        layout: "normal",
        type_line: "Land",
        card_types: ["Land"],
        oracle_text:
          "{T}, Sacrifice this land: Search your library for a basic land card, put it onto the battlefield tapped, then shuffle.",
        face_names: ["Terramorphic Expanse"],
        face_oracle_texts: [
          %{
            index: 0,
            name: "Terramorphic Expanse",
            oracle_text:
              "{T}, Sacrifice this land: Search your library for a basic land card, put it onto the battlefield tapped, then shuffle."
          }
        ],
        support_status: :unsupported,
        unsupported_reasons: [:capability_not_authored]
      },
      %CatalogCardSnapshot{
        oracle_card_id: "fabled-passage",
        name: "Fabled Passage",
        layout: "normal",
        type_line: "Land",
        card_types: ["Land"],
        oracle_text:
          "{T}, Sacrifice this land: Search your library for a basic land card, put it onto the battlefield tapped, then shuffle. Then if you control four or more lands, untap that land.",
        face_names: ["Fabled Passage"],
        face_oracle_texts: [
          %{
            index: 0,
            name: "Fabled Passage",
            oracle_text:
              "{T}, Sacrifice this land: Search your library for a basic land card, put it onto the battlefield tapped, then shuffle. Then if you control four or more lands, untap that land."
          }
        ],
        support_status: :unsupported,
        unsupported_reasons: [:capability_not_authored]
      },
      %CatalogCardSnapshot{
        oracle_card_id: "flooded-strand",
        name: "Flooded Strand",
        layout: "normal",
        type_line: "Land",
        card_types: ["Land"],
        oracle_text:
          "{T}, Pay 1 life, Sacrifice this land: Search your library for a Plains or Island card, put it onto the battlefield, then shuffle.",
        face_names: ["Flooded Strand"],
        face_oracle_texts: [
          %{
            index: 0,
            name: "Flooded Strand",
            oracle_text:
              "{T}, Pay 1 life, Sacrifice this land: Search your library for a Plains or Island card, put it onto the battlefield, then shuffle."
          }
        ],
        support_status: :unsupported,
        unsupported_reasons: [:capability_not_authored]
      }
    ]

    %SnapshotBundle{
      ruleset: %Snapshot{version: "rules-v1"},
      banlist: %Snapshot{version: "banlist-v1"},
      catalog: %Snapshot{version: "catalog-v1"},
      capabilities:
        CapabilityBundle.build(fetch_lands,
          version: "capabilities-v1",
          initial_capabilities?: true
        )
    }
  end

  defp forest_search_snapshot_bundle do
    forest_search_spells =
      [
        {"natures-lore", "Nature's Lore",
         "Search your library for a Forest card, put that card onto the battlefield, then shuffle."},
        {"three-visits", "Three Visits",
         "Search your library for a Forest card, put it onto the battlefield, then shuffle."}
      ]
      |> Enum.map(fn {card_id, name, oracle_text} ->
        %CatalogCardSnapshot{
          oracle_card_id: card_id,
          name: name,
          layout: "normal",
          type_line: "Sorcery",
          card_types: ["Sorcery"],
          mana_costs: ["{1}{G}"],
          oracle_text: oracle_text,
          face_names: [name],
          face_oracle_texts: [%{index: 0, name: name, oracle_text: oracle_text}],
          support_status: :unsupported,
          unsupported_reasons: [:capability_not_authored]
        }
      end)

    %SnapshotBundle{
      ruleset: %Snapshot{version: "rules-v1"},
      banlist: %Snapshot{version: "banlist-v1"},
      catalog: %Snapshot{version: "catalog-v1"},
      capabilities:
        CapabilityBundle.build(forest_search_spells,
          version: "capabilities-v1",
          initial_capabilities?: true
        )
    }
  end

  defp basic_land_searcher_snapshot_bundle do
    oracle_text =
      "Sacrifice this creature: Search your library for a basic land card, put that card onto the battlefield tapped, then shuffle."

    sakura_tribe_elder = %CatalogCardSnapshot{
      oracle_card_id: "sakura-tribe-elder",
      name: "Sakura-Tribe Elder",
      layout: "normal",
      type_line: "Creature — Snake Shaman",
      card_types: ["Creature"],
      subtypes: ["Snake", "Shaman"],
      mana_costs: ["{1}{G}"],
      oracle_text: oracle_text,
      face_names: ["Sakura-Tribe Elder"],
      face_oracle_texts: [
        %{index: 0, name: "Sakura-Tribe Elder", oracle_text: oracle_text}
      ],
      power: "1",
      toughness: "1",
      support_status: :unsupported,
      unsupported_reasons: [:capability_not_authored]
    }

    %SnapshotBundle{
      ruleset: %Snapshot{version: "rules-v1"},
      banlist: %Snapshot{version: "banlist-v1"},
      catalog: %Snapshot{version: "catalog-v1"},
      capabilities:
        CapabilityBundle.build([sakura_tribe_elder],
          version: "capabilities-v1",
          initial_capabilities?: true
        )
    }
  end

  defp elvish_mystic_snapshot_bundle do
    elvish_mystic = %CatalogCardSnapshot{
      oracle_card_id: "elvish-mystic",
      name: "Elvish Mystic",
      layout: "normal",
      type_line: "Creature - Elf Druid",
      card_types: ["Creature"],
      subtypes: ["Elf", "Druid"],
      mana_costs: ["{G}"],
      oracle_text: "{T}: Add {G}.",
      face_names: ["Elvish Mystic"],
      face_oracle_texts: [
        %{index: 0, name: "Elvish Mystic", oracle_text: "{T}: Add {G}."}
      ],
      power: "1",
      toughness: "1",
      support_status: :unsupported,
      unsupported_reasons: [:capability_not_authored]
    }

    %SnapshotBundle{
      ruleset: %Snapshot{version: "rules-v1"},
      banlist: %Snapshot{version: "banlist-v1"},
      catalog: %Snapshot{version: "catalog-v1"},
      capabilities:
        CapabilityBundle.build([elvish_mystic],
          version: "capabilities-v1",
          initial_capabilities?: true
        )
    }
  end

  defp thought_vessel_snapshot_bundle do
    thought_vessel = %CatalogCardSnapshot{
      oracle_card_id: "thought-vessel",
      name: "Thought Vessel",
      layout: "normal",
      type_line: "Artifact",
      card_types: ["Artifact"],
      mana_costs: ["{2}"],
      oracle_text: "You have no maximum hand size.\n{T}: Add {C}.",
      face_names: ["Thought Vessel"],
      face_oracle_texts: [
        %{
          index: 0,
          name: "Thought Vessel",
          oracle_text: "You have no maximum hand size.\n{T}: Add {C}."
        }
      ],
      support_status: :unsupported,
      unsupported_reasons: [:capability_not_authored]
    }

    %SnapshotBundle{
      ruleset: %Snapshot{version: "rules-v1"},
      banlist: %Snapshot{version: "banlist-v1"},
      catalog: %Snapshot{version: "catalog-v1"},
      capabilities:
        CapabilityBundle.build([thought_vessel],
          version: "capabilities-v1",
          initial_capabilities?: true
        )
    }
  end

  defp talisman_of_hierarchy_snapshot_bundle do
    talisman_of_hierarchy = %CatalogCardSnapshot{
      oracle_card_id: "talisman-of-hierarchy",
      name: "Talisman of Hierarchy",
      layout: "normal",
      type_line: "Artifact",
      card_types: ["Artifact"],
      mana_costs: ["{2}"],
      oracle_text: "{T}: Add {C}.\n{T}: Add {W} or {B}. This artifact deals 1 damage to you.",
      face_names: [],
      face_oracle_texts: [
        %{
          index: 0,
          name: "Talisman of Hierarchy",
          oracle_text: "{T}: Add {C}.\n{T}: Add {W} or {B}. This artifact deals 1 damage to you."
        }
      ],
      support_status: :unsupported,
      unsupported_reasons: [:capability_not_authored]
    }

    %SnapshotBundle{
      ruleset: %Snapshot{version: "rules-v1"},
      banlist: %Snapshot{version: "banlist-v1"},
      catalog: %Snapshot{version: "catalog-v1"},
      capabilities:
        CapabilityBundle.build([talisman_of_hierarchy],
          version: "capabilities-v1",
          initial_capabilities?: true
        )
    }
  end

  defp opponent_land_mana_source_snapshot_bundle do
    oracle_text =
      "{T}: Add one mana of any color that a land an opponent controls could produce."

    exotic_orchard = %CatalogCardSnapshot{
      oracle_card_id: "exotic-orchard",
      name: "Exotic Orchard",
      layout: "normal",
      type_line: "Land",
      card_types: ["Land"],
      oracle_text: oracle_text,
      face_names: ["Exotic Orchard"],
      face_oracle_texts: [
        %{
          index: 0,
          name: "Exotic Orchard",
          oracle_text: oracle_text
        }
      ],
      support_status: :unsupported,
      unsupported_reasons: [:capability_not_authored]
    }

    fellwar_stone = %CatalogCardSnapshot{
      oracle_card_id: "fellwar-stone",
      name: "Fellwar Stone",
      layout: "normal",
      type_line: "Artifact",
      card_types: ["Artifact"],
      mana_costs: ["{2}"],
      oracle_text: oracle_text,
      face_names: ["Fellwar Stone"],
      face_oracle_texts: [
        %{
          index: 0,
          name: "Fellwar Stone",
          oracle_text: oracle_text
        }
      ],
      support_status: :unsupported,
      unsupported_reasons: [:capability_not_authored]
    }

    %SnapshotBundle{
      ruleset: %Snapshot{version: "rules-v1"},
      banlist: %Snapshot{version: "banlist-v1"},
      catalog: %Snapshot{version: "catalog-v1"},
      capabilities:
        CapabilityBundle.build([exotic_orchard, fellwar_stone],
          version: "capabilities-v1",
          initial_capabilities?: true
        )
    }
  end

  defp reliquary_tower_snapshot_bundle do
    reliquary_tower = %CatalogCardSnapshot{
      oracle_card_id: "reliquary-tower",
      name: "Reliquary Tower",
      layout: "normal",
      type_line: "Land",
      card_types: ["Land"],
      oracle_text: "You have no maximum hand size.\n{T}: Add {C}.",
      face_names: ["Reliquary Tower"],
      face_oracle_texts: [
        %{
          index: 0,
          name: "Reliquary Tower",
          oracle_text: "You have no maximum hand size.\n{T}: Add {C}."
        }
      ],
      support_status: :unsupported,
      unsupported_reasons: [:capability_not_authored]
    }

    %SnapshotBundle{
      ruleset: %Snapshot{version: "rules-v1"},
      banlist: %Snapshot{version: "banlist-v1"},
      catalog: %Snapshot{version: "catalog-v1"},
      capabilities:
        CapabilityBundle.build([reliquary_tower],
          version: "capabilities-v1",
          initial_capabilities?: true
        )
    }
  end

  defp temple_of_the_false_god_snapshot_bundle do
    temple_of_the_false_god = %CatalogCardSnapshot{
      oracle_card_id: "temple-of-the-false-god",
      name: "Temple of the False God",
      layout: "normal",
      type_line: "Land",
      card_types: ["Land"],
      oracle_text: "{T}: Add {C}{C}. Activate only if you control five or more lands.",
      face_names: ["Temple of the False God"],
      face_oracle_texts: [
        %{
          index: 0,
          name: "Temple of the False God",
          oracle_text: "{T}: Add {C}{C}. Activate only if you control five or more lands."
        }
      ],
      support_status: :unsupported,
      unsupported_reasons: [:capability_not_authored]
    }

    %SnapshotBundle{
      ruleset: %Snapshot{version: "rules-v1"},
      banlist: %Snapshot{version: "banlist-v1"},
      catalog: %Snapshot{version: "catalog-v1"},
      capabilities:
        CapabilityBundle.build([temple_of_the_false_god],
          version: "capabilities-v1",
          initial_capabilities?: true
        )
    }
  end

  defp enthusiastic_mechanaut_snapshot_bundle do
    enthusiastic_mechanaut = %CatalogCardSnapshot{
      oracle_card_id: "enthusiastic-mechanaut",
      name: "Enthusiastic Mechanaut",
      layout: "normal",
      type_line: "Artifact Creature — Goblin Artificer",
      card_types: ["Artifact", "Creature"],
      subtypes: ["Goblin", "Artificer"],
      keywords: ["Flying"],
      mana_costs: ["{U}{R}"],
      oracle_text: "Flying\nArtifact spells you cast cost {1} less to cast.",
      face_names: ["Enthusiastic Mechanaut"],
      face_oracle_texts: [
        %{
          index: 0,
          name: "Enthusiastic Mechanaut",
          oracle_text: "Flying\nArtifact spells you cast cost {1} less to cast."
        }
      ],
      power: "2",
      toughness: "2",
      support_status: :unsupported,
      unsupported_reasons: [:capability_not_authored]
    }

    %SnapshotBundle{
      ruleset: %Snapshot{version: "rules-v1"},
      banlist: %Snapshot{version: "banlist-v1"},
      catalog: %Snapshot{version: "catalog-v1"},
      capabilities:
        CapabilityBundle.build([enthusiastic_mechanaut],
          version: "capabilities-v1",
          initial_capabilities?: true
        )
    }
  end

  defp transcendent_envoy_snapshot_bundle do
    transcendent_envoy = %CatalogCardSnapshot{
      oracle_card_id: "transcendent-envoy",
      name: "Transcendent Envoy",
      layout: "normal",
      type_line: "Enchantment Creature — Griffin",
      card_types: ["Enchantment", "Creature"],
      subtypes: ["Griffin"],
      keywords: ["Flying"],
      mana_costs: ["{1}{W}"],
      oracle_text: "Flying\nAura spells you cast cost {1} less to cast.",
      face_names: ["Transcendent Envoy"],
      face_oracle_texts: [
        %{
          index: 0,
          name: "Transcendent Envoy",
          oracle_text: "Flying\nAura spells you cast cost {1} less to cast."
        }
      ],
      power: "1",
      toughness: "2",
      support_status: :unsupported,
      unsupported_reasons: [:capability_not_authored]
    }

    simple_aura = %CatalogCardSnapshot{
      oracle_card_id: "simple-aura",
      name: "Simple Aura",
      layout: "normal",
      type_line: "Enchantment — Aura",
      card_types: ["Enchantment"],
      subtypes: ["Aura"],
      keywords: ["Enchant"],
      mana_costs: ["{2}"],
      oracle_text: "Enchant creature\nEnchanted creature gets +1/+1 and has flying.",
      face_names: ["Simple Aura"],
      face_oracle_texts: [
        %{
          index: 0,
          name: "Simple Aura",
          oracle_text: "Enchant creature\nEnchanted creature gets +1/+1 and has flying."
        }
      ],
      support_status: :unsupported,
      unsupported_reasons: [:capability_not_authored]
    }

    %SnapshotBundle{
      ruleset: %Snapshot{version: "rules-v1"},
      banlist: %Snapshot{version: "banlist-v1"},
      catalog: %Snapshot{version: "catalog-v1"},
      capabilities:
        CapabilityBundle.build([transcendent_envoy, simple_aura],
          version: "capabilities-v1",
          initial_capabilities?: true
        )
    }
  end

  defp unwinding_clock_snapshot_bundle do
    unwinding_clock = %CatalogCardSnapshot{
      oracle_card_id: "unwinding-clock",
      name: "Unwinding Clock",
      layout: "normal",
      type_line: "Artifact",
      card_types: ["Artifact"],
      mana_costs: ["{4}"],
      oracle_text: "Untap all artifacts you control during each other player's untap step.",
      face_names: ["Unwinding Clock"],
      face_oracle_texts: [
        %{
          index: 0,
          name: "Unwinding Clock",
          oracle_text: "Untap all artifacts you control during each other player's untap step."
        }
      ],
      support_status: :unsupported,
      unsupported_reasons: [:capability_not_authored]
    }

    %SnapshotBundle{
      ruleset: %Snapshot{version: "rules-v1"},
      banlist: %Snapshot{version: "banlist-v1"},
      catalog: %Snapshot{version: "catalog-v1"},
      capabilities:
        CapabilityBundle.build([unwinding_clock],
          version: "capabilities-v1",
          initial_capabilities?: true
        )
    }
  end

  defp voltaic_key_snapshot_bundle do
    voltaic_key = %CatalogCardSnapshot{
      oracle_card_id: "voltaic-key",
      name: "Voltaic Key",
      layout: "normal",
      type_line: "Artifact",
      card_types: ["Artifact"],
      mana_costs: ["{1}"],
      oracle_text: "{1}, {T}: Untap target artifact.",
      face_names: ["Voltaic Key"],
      face_oracle_texts: [
        %{
          index: 0,
          name: "Voltaic Key",
          oracle_text: "{1}, {T}: Untap target artifact."
        }
      ],
      support_status: :unsupported,
      unsupported_reasons: [:capability_not_authored]
    }

    target_artifact = %CatalogCardSnapshot{
      oracle_card_id: "target-artifact",
      name: "Target Artifact",
      layout: "normal",
      type_line: "Artifact",
      card_types: ["Artifact"],
      mana_costs: ["{0}"],
      support_status: :unsupported,
      unsupported_reasons: [:capability_not_authored]
    }

    target_creature = %CatalogCardSnapshot{
      oracle_card_id: "target-creature",
      name: "Target Creature",
      layout: "normal",
      type_line: "Creature - Citizen",
      card_types: ["Creature"],
      subtypes: ["Citizen"],
      mana_costs: ["{0}"],
      power: "1",
      toughness: "1",
      support_status: :unsupported,
      unsupported_reasons: [:capability_not_authored]
    }

    %SnapshotBundle{
      ruleset: %Snapshot{version: "rules-v1"},
      banlist: %Snapshot{version: "banlist-v1"},
      catalog: %Snapshot{version: "catalog-v1"},
      capabilities:
        CapabilityBundle.build([voltaic_key, target_artifact, target_creature],
          version: "capabilities-v1",
          initial_capabilities?: true
        )
    }
  end

  defp chain_reaction_snapshot_bundle do
    chain_reaction = %CatalogCardSnapshot{
      oracle_card_id: "chain-reaction",
      name: "Chain Reaction",
      layout: "normal",
      type_line: "Sorcery",
      card_types: ["Sorcery"],
      mana_costs: ["{2}{R}{R}"],
      oracle_text:
        "Chain Reaction deals X damage to each creature, where X is the number of creatures on the battlefield.",
      face_oracle_texts: [
        %{
          index: 0,
          name: "Chain Reaction",
          oracle_text:
            "Chain Reaction deals X damage to each creature, where X is the number of creatures on the battlefield."
        }
      ],
      support_status: :unsupported,
      unsupported_reasons: [:capability_not_authored]
    }

    %SnapshotBundle{
      ruleset: %Snapshot{version: "rules-v1"},
      banlist: %Snapshot{version: "banlist-v1"},
      catalog: %Snapshot{version: "catalog-v1"},
      capabilities:
        CapabilityBundle.build([chain_reaction],
          version: "capabilities-v1",
          initial_capabilities?: true
        )
    }
  end

  defp fumigate_snapshot_bundle do
    fumigate = %CatalogCardSnapshot{
      oracle_card_id: "fumigate",
      name: "Fumigate",
      layout: "normal",
      type_line: "Sorcery",
      card_types: ["Sorcery"],
      mana_costs: ["{3}{W}{W}"],
      oracle_text: "Destroy all creatures. You gain 1 life for each creature destroyed this way.",
      face_oracle_texts: [
        %{
          index: 0,
          name: "Fumigate",
          oracle_text:
            "Destroy all creatures. You gain 1 life for each creature destroyed this way."
        }
      ],
      support_status: :unsupported,
      unsupported_reasons: [:capability_not_authored]
    }

    %SnapshotBundle{
      ruleset: %Snapshot{version: "rules-v1"},
      banlist: %Snapshot{version: "banlist-v1"},
      catalog: %Snapshot{version: "catalog-v1"},
      capabilities:
        CapabilityBundle.build([fumigate],
          version: "capabilities-v1",
          initial_capabilities?: true
        )
    }
  end

  defp winds_of_rath_snapshot_bundle do
    winds_of_rath = %CatalogCardSnapshot{
      oracle_card_id: "winds-of-rath",
      name: "Winds of Rath",
      layout: "normal",
      type_line: "Sorcery",
      card_types: ["Sorcery"],
      mana_costs: ["{3}{W}{W}"],
      oracle_text: "Destroy all creatures that aren't enchanted. They can't be regenerated.",
      face_oracle_texts: [
        %{
          index: 0,
          name: "Winds of Rath",
          oracle_text: "Destroy all creatures that aren't enchanted. They can't be regenerated."
        }
      ],
      support_status: :unsupported,
      unsupported_reasons: [:capability_not_authored]
    }

    %SnapshotBundle{
      ruleset: %Snapshot{version: "rules-v1"},
      banlist: %Snapshot{version: "banlist-v1"},
      catalog: %Snapshot{version: "catalog-v1"},
      capabilities:
        CapabilityBundle.build([winds_of_rath],
          version: "capabilities-v1",
          initial_capabilities?: true
        )
    }
  end

  defp fracture_snapshot_bundle do
    fracture = %CatalogCardSnapshot{
      oracle_card_id: "fracture",
      name: "Fracture",
      layout: "normal",
      type_line: "Instant",
      card_types: ["Instant"],
      mana_costs: ["{W}{B}"],
      oracle_text: "Destroy target artifact, enchantment, or planeswalker.",
      face_oracle_texts: [
        %{
          index: 0,
          name: "Fracture",
          oracle_text: "Destroy target artifact, enchantment, or planeswalker."
        }
      ],
      support_status: :unsupported,
      unsupported_reasons: [:capability_not_authored]
    }

    %SnapshotBundle{
      ruleset: %Snapshot{version: "rules-v1"},
      banlist: %Snapshot{version: "banlist-v1"},
      catalog: %Snapshot{version: "catalog-v1"},
      capabilities:
        CapabilityBundle.build([fracture],
          version: "capabilities-v1",
          initial_capabilities?: true
        )
    }
  end

  defp infernal_grasp_snapshot_bundle do
    infernal_grasp = %CatalogCardSnapshot{
      oracle_card_id: "infernal-grasp",
      name: "Infernal Grasp",
      layout: "normal",
      type_line: "Instant",
      card_types: ["Instant"],
      mana_costs: ["{1}{B}"],
      oracle_text: "Destroy target creature. You lose 2 life.",
      face_oracle_texts: [
        %{
          index: 0,
          name: "Infernal Grasp",
          oracle_text: "Destroy target creature. You lose 2 life."
        }
      ],
      support_status: :unsupported,
      unsupported_reasons: [:capability_not_authored]
    }

    %SnapshotBundle{
      ruleset: %Snapshot{version: "rules-v1"},
      banlist: %Snapshot{version: "banlist-v1"},
      catalog: %Snapshot{version: "catalog-v1"},
      capabilities:
        CapabilityBundle.build([infernal_grasp],
          version: "capabilities-v1",
          initial_capabilities?: true
        )
    }
  end

  defp swords_to_plowshares_snapshot_bundle do
    swords_to_plowshares = %CatalogCardSnapshot{
      oracle_card_id: "swords-to-plowshares",
      name: "Swords to Plowshares",
      layout: "normal",
      type_line: "Instant",
      card_types: ["Instant"],
      mana_costs: ["{W}"],
      oracle_text: "Exile target creature. Its controller gains life equal to its power.",
      face_oracle_texts: [
        %{
          index: 0,
          name: "Swords to Plowshares",
          oracle_text: "Exile target creature. Its controller gains life equal to its power."
        }
      ],
      support_status: :unsupported,
      unsupported_reasons: [:capability_not_authored]
    }

    %SnapshotBundle{
      ruleset: %Snapshot{version: "rules-v1"},
      banlist: %Snapshot{version: "banlist-v1"},
      catalog: %Snapshot{version: "catalog-v1"},
      capabilities:
        CapabilityBundle.build([swords_to_plowshares],
          version: "capabilities-v1",
          initial_capabilities?: true
        )
    }
  end

  defp anguished_unmaking_snapshot_bundle do
    anguished_unmaking = %CatalogCardSnapshot{
      oracle_card_id: "anguished-unmaking",
      name: "Anguished Unmaking",
      layout: "normal",
      type_line: "Instant",
      card_types: ["Instant"],
      mana_costs: ["{1}{W}{B}"],
      oracle_text: "Exile target nonland permanent. You lose 3 life.",
      face_oracle_texts: [
        %{
          index: 0,
          name: "Anguished Unmaking",
          oracle_text: "Exile target nonland permanent. You lose 3 life."
        }
      ],
      support_status: :unsupported,
      unsupported_reasons: [:capability_not_authored]
    }

    %SnapshotBundle{
      ruleset: %Snapshot{version: "rules-v1"},
      banlist: %Snapshot{version: "banlist-v1"},
      catalog: %Snapshot{version: "catalog-v1"},
      capabilities:
        CapabilityBundle.build([anguished_unmaking],
          version: "capabilities-v1",
          initial_capabilities?: true
        )
    }
  end

  defp night_whisper_snapshot_bundle do
    night_whisper = %CatalogCardSnapshot{
      oracle_card_id: "nights-whisper",
      name: "Night's Whisper",
      layout: "normal",
      type_line: "Sorcery",
      card_types: ["Sorcery"],
      mana_costs: ["{1}{B}"],
      oracle_text: "You draw two cards and lose 2 life.",
      face_oracle_texts: [
        %{
          index: 0,
          name: "Night's Whisper",
          oracle_text: "You draw two cards and lose 2 life."
        }
      ],
      support_status: :unsupported,
      unsupported_reasons: [:capability_not_authored]
    }

    %SnapshotBundle{
      ruleset: %Snapshot{version: "rules-v1"},
      banlist: %Snapshot{version: "banlist-v1"},
      catalog: %Snapshot{version: "catalog-v1"},
      capabilities:
        CapabilityBundle.build([night_whisper],
          version: "capabilities-v1",
          initial_capabilities?: true
        )
    }
  end

  defp secret_rendezvous_snapshot_bundle do
    secret_rendezvous = %CatalogCardSnapshot{
      oracle_card_id: "secret-rendezvous",
      name: "Secret Rendezvous",
      layout: "normal",
      type_line: "Sorcery",
      card_types: ["Sorcery"],
      mana_costs: ["{1}{W}{W}"],
      oracle_text: "You and target opponent each draw three cards.",
      face_oracle_texts: [
        %{
          index: 0,
          name: "Secret Rendezvous",
          oracle_text: "You and target opponent each draw three cards."
        }
      ],
      support_status: :unsupported,
      unsupported_reasons: [:capability_not_authored]
    }

    %SnapshotBundle{
      ruleset: %Snapshot{version: "rules-v1"},
      banlist: %Snapshot{version: "banlist-v1"},
      catalog: %Snapshot{version: "catalog-v1"},
      capabilities:
        CapabilityBundle.build([secret_rendezvous],
          version: "capabilities-v1",
          initial_capabilities?: true
        )
    }
  end

  defp stroke_of_genius_snapshot_bundle do
    stroke_of_genius = %CatalogCardSnapshot{
      oracle_card_id: "stroke-of-genius",
      name: "Stroke of Genius",
      layout: "normal",
      type_line: "Instant",
      card_types: ["Instant"],
      mana_costs: ["{X}{2}{U}"],
      oracle_text: "Target player draws X cards.",
      face_oracle_texts: [
        %{
          index: 0,
          name: "Stroke of Genius",
          oracle_text: "Target player draws X cards."
        }
      ],
      support_status: :unsupported,
      unsupported_reasons: [:capability_not_authored]
    }

    %SnapshotBundle{
      ruleset: %Snapshot{version: "rules-v1"},
      banlist: %Snapshot{version: "banlist-v1"},
      catalog: %Snapshot{version: "catalog-v1"},
      capabilities:
        CapabilityBundle.build([stroke_of_genius],
          version: "capabilities-v1",
          initial_capabilities?: true
        )
    }
  end

  defp war_room_snapshot_bundle do
    oracle_text =
      "{T}: Add {C}.\n{3}, {T}, Pay life equal to the number of colors in your commanders' color identity: Draw a card."

    war_room = %CatalogCardSnapshot{
      oracle_card_id: "war-room",
      name: "War Room",
      layout: "normal",
      type_line: "Land",
      card_types: ["Land"],
      mana_costs: [],
      oracle_text: oracle_text,
      face_names: ["War Room"],
      face_oracle_texts: [
        %{
          index: 0,
          name: "War Room",
          oracle_text: oracle_text
        }
      ],
      support_status: :unsupported,
      unsupported_reasons: [:capability_not_authored]
    }

    %SnapshotBundle{
      ruleset: %Snapshot{version: "rules-v1"},
      banlist: %Snapshot{version: "banlist-v1"},
      catalog: %Snapshot{version: "catalog-v1"},
      capabilities:
        CapabilityBundle.build([war_room],
          version: "capabilities-v1",
          initial_capabilities?: true
        )
    }
  end

  defp target_snapshot_bundle do
    snapshots = [
      target_snapshot("bolt", "Lightning Bolt", ["Instant"]),
      target_snapshot("murder", "Murder", ["Sorcery"]),
      target_snapshot("counterspell", "Counterspell", ["Instant"]),
      target_snapshot("divination", "Divination", ["Sorcery"]),
      target_snapshot("bears", "Grizzly Bears", ["Creature"], power: "2", toughness: "2")
    ]

    %SnapshotBundle{
      ruleset: %Snapshot{version: "rules-v1"},
      banlist: %Snapshot{version: "banlist-v1"},
      catalog: %Snapshot{version: "catalog-v1"},
      capabilities:
        CapabilityBundle.build(snapshots,
          version: "capabilities-v1",
          initial_capabilities?: true
        )
    }
  end

  defp target_snapshot(id, name, card_types, attrs \\ []) do
    struct!(
      CatalogCardSnapshot,
      Keyword.merge(
        [
          oracle_card_id: id,
          name: name,
          card_types: card_types,
          support_status: :unsupported,
          unsupported_reasons: [:capability_not_authored]
        ],
        attrs
      )
    )
  end

  defp target_card_metadata(:bolt) do
    %{
      castable?: true,
      card_types: ["Instant"],
      effects: [%{type: :damage, amount: 3, target: :any_target}]
    }
  end

  defp target_card_metadata(:murder) do
    %{
      castable?: true,
      card_types: ["Sorcery"],
      effects: [%{type: :destroy, target: :creature}]
    }
  end

  defp target_card_metadata(:counterspell) do
    %{
      castable?: true,
      card_types: ["Instant"],
      effects: [%{type: :counter_spell, target: :spell}]
    }
  end

  defp target_card_metadata(:divination) do
    %{
      castable?: true,
      card_types: ["Sorcery"],
      effects: [%{type: :draw_cards, amount: 2, recipient: :controller}]
    }
  end

  defp target_card_metadata(:simple_aura) do
    %{
      castable?: true,
      attachment?: true,
      attachment_host: :creature,
      attachment_cleanup: :graveyard,
      card_types: ["Enchantment"],
      effects: [
        %{type: :attachment, target: :creature},
        attached_host_pt_modifier(1, 1),
        attached_host_keyword_modifier([:flying])
      ]
    }
  end

  defp target_card_metadata(:shrinking_aura) do
    %{
      castable?: true,
      attachment?: true,
      attachment_host: :creature,
      attachment_cleanup: :graveyard,
      card_types: ["Enchantment"],
      effects: [
        %{type: :attachment, target: :creature},
        attached_host_pt_modifier(-2, -2)
      ]
    }
  end

  defp seats do
    [
      %{
        player_id: "p1",
        life: 40,
        library: [
          "island",
          "mountain",
          "sol-ring",
          "arcane-denial",
          "command-tower",
          "izzet-signet",
          "counterspell",
          "brainstorm",
          "opt",
          "ponder"
        ],
        commanders: [%{card_id: "niv", name: "Niv-Mizzet, Parun"}]
      },
      %{
        player_id: "p2",
        life: 40,
        library: [
          "forest",
          "plains",
          "arcane-signet",
          "swamp",
          "cultivate",
          "sol-ring-2",
          "fellwar-stone"
        ],
        commanders: ["tymna"]
      },
      %{
        player_id: "p3",
        life: 40,
        library: [
          "swamp",
          "island-2",
          "dimir-signet",
          "preordain",
          "doom-blade",
          "island-3",
          "swamp-2"
        ],
        commanders: ["kraum"]
      },
      %{
        player_id: "p4",
        life: 40,
        library: [
          "forest-2",
          "mountain-2",
          "gruul-signet",
          "bolt",
          "birds",
          "forest-3",
          "mountain-3"
        ],
        commanders: ["kodama"]
      }
    ]
  end

  defp divination_seats do
    [
      %{
        player_id: "p1",
        library: List.duplicate("divination", 10),
        commanders: ["niv"]
      },
      %{player_id: "p2", library: [], commanders: ["tymna"]},
      %{player_id: "p3", library: [], commanders: []},
      %{player_id: "p4", library: [], commanders: []}
    ]
  end

  defp etb_draw_seats do
    [
      %{
        player_id: "p1",
        library: ["enter-draw-artifact"] ++ List.duplicate("blank", 8),
        commanders: ["niv"]
      },
      %{player_id: "p2", library: [], commanders: ["tymna"]},
      %{player_id: "p3", library: [], commanders: []},
      %{player_id: "p4", library: [], commanders: []}
    ]
  end

  defp basic_land_seats do
    [
      %{player_id: "p1", library: [], battlefield: ["basic-island"], commanders: []},
      %{player_id: "p2", library: [], commanders: []},
      %{player_id: "p3", library: [], commanders: []},
      %{player_id: "p4", library: [], commanders: []}
    ]
  end

  defp haunted_mire_seats do
    [
      %{
        player_id: "p1",
        library: ["haunted-mire", "sunlit-marsh", "tangled-islet"] ++ List.duplicate("blank", 8),
        commanders: []
      },
      %{player_id: "p2", library: [], commanders: []},
      %{player_id: "p3", library: [], commanders: []},
      %{player_id: "p4", library: [], commanders: []}
    ]
  end

  defp reveal_land_seats do
    [
      %{
        player_id: "p1",
        library:
          ["vineglimmer-snarl", "basic-island", "basic-forest", "basic-plains"] ++
            List.duplicate("blank", 8),
        commanders: []
      },
      %{player_id: "p2", library: [], commanders: []},
      %{player_id: "p3", library: [], commanders: []},
      %{player_id: "p4", library: [], commanders: []}
    ]
  end

  defp temple_scry_land_seats do
    [
      %{
        player_id: "p1",
        library:
          [
            "temple-of-enlightenment",
            "temple-of-epiphany",
            "temple-of-malady",
            "temple-of-mystery",
            "temple-of-silence",
            "temple-of-triumph"
          ] ++ List.duplicate("blank", 8),
        commanders: []
      },
      %{player_id: "p2", library: [], commanders: []},
      %{player_id: "p3", library: [], commanders: []},
      %{player_id: "p4", library: [], commanders: []}
    ]
  end

  defp campus_land_seats do
    [
      %{
        player_id: "p1",
        library:
          [
            "quandrix-campus",
            "silverquill-campus",
            "witherbloom-campus"
          ] ++ List.duplicate("blank", 8),
        commanders: []
      },
      %{player_id: "p2", library: [], commanders: []},
      %{player_id: "p3", library: [], commanders: []},
      %{player_id: "p4", library: [], commanders: []}
    ]
  end

  defp bojuka_bog_seats do
    [
      %{
        player_id: "p1",
        library: ["bojuka-bog"] ++ List.duplicate("blank", 8),
        commanders: []
      },
      %{player_id: "p2", library: [], commanders: []},
      %{player_id: "p3", library: [], commanders: []},
      %{player_id: "p4", library: [], commanders: []}
    ]
  end

  defp cycling_land_seats do
    [
      %{
        player_id: "p1",
        library: ["rain-slicked-copse", "raugrin-triome"] ++ List.duplicate("blank", 8),
        commanders: []
      },
      %{player_id: "p2", library: [], commanders: []},
      %{player_id: "p3", library: [], commanders: []},
      %{player_id: "p4", library: [], commanders: []}
    ]
  end

  defp shock_land_seats do
    [
      %{
        player_id: "p1",
        library: ["hallowed-fountain", "basic-island"] ++ List.duplicate("blank", 8),
        commanders: []
      },
      %{player_id: "p2", library: [], commanders: []},
      %{player_id: "p3", library: [], commanders: []},
      %{player_id: "p4", library: [], commanders: []}
    ]
  end

  defp llanowar_wastes_seats do
    [
      %{
        player_id: "p1",
        library: List.duplicate("llanowar-wastes", 8),
        commanders: []
      },
      %{player_id: "p2", library: [], commanders: []},
      %{player_id: "p3", library: [], commanders: []},
      %{player_id: "p4", library: [], commanders: []}
    ]
  end

  defp adarkar_wastes_seats do
    [
      %{
        player_id: "p1",
        library: List.duplicate("adarkar-wastes", 8),
        commanders: []
      },
      %{player_id: "p2", library: [], commanders: []},
      %{player_id: "p3", library: [], commanders: []},
      %{player_id: "p4", library: [], commanders: []}
    ]
  end

  defp filter_land_seats do
    [
      %{
        player_id: "p1",
        library: List.duplicate("cascade-bluffs", 8),
        commanders: []
      },
      %{player_id: "p2", library: [], commanders: []},
      %{player_id: "p3", library: [], commanders: []},
      %{player_id: "p4", library: [], commanders: []}
    ]
  end

  defp check_land_seats do
    [
      %{
        player_id: "p1",
        library: List.duplicate("glacial-fortress", 8),
        commanders: []
      },
      %{player_id: "p2", library: [], commanders: []},
      %{player_id: "p3", library: [], commanders: []},
      %{player_id: "p4", library: [], commanders: []}
    ]
  end

  defp basic_count_dual_land_seats do
    [
      %{
        player_id: "p1",
        library:
          ["eclipsed-steppe", "radiant-summit", "sodden-verdure", "vernal-fen"] ++
            List.duplicate("blank", 8),
        commanders: []
      },
      %{player_id: "p2", library: [], commanders: []},
      %{player_id: "p3", library: [], commanders: []},
      %{player_id: "p4", library: [], commanders: []}
    ]
  end

  defp slow_land_seats do
    [
      %{
        player_id: "p1",
        library: ["stormcarved-coast", "sundown-pass"] ++ List.duplicate("blank", 8),
        commanders: []
      },
      %{player_id: "p2", library: [], commanders: []},
      %{player_id: "p3", library: [], commanders: []},
      %{player_id: "p4", library: [], commanders: []}
    ]
  end

  defp turbulent_land_seats do
    [
      %{
        player_id: "p1",
        library:
          [
            "turbulent-fen",
            "turbulent-moor",
            "turbulent-steppe",
            "turbulent-wilderness"
          ] ++ List.duplicate("blank", 8),
        commanders: []
      },
      %{player_id: "p2", library: [], commanders: []},
      %{player_id: "p3", library: [], commanders: []},
      %{player_id: "p4", library: [], commanders: []}
    ]
  end

  defp artifact_bridge_land_seats do
    [
      %{
        player_id: "p1",
        library:
          ["razortide-bridge", "rustvale-bridge", "silverbluff-bridge", "fracture"] ++
            List.duplicate("blank", 8),
        commanders: []
      },
      %{player_id: "p2", library: [], commanders: []},
      %{player_id: "p3", library: [], commanders: []},
      %{player_id: "p4", library: [], commanders: []}
    ]
  end

  defp fetch_land_seats do
    [
      %{
        player_id: "p1",
        library:
          ["terramorphic-expanse", "fabled-passage", "flooded-strand"] ++
            List.duplicate("blank", 8),
        commanders: []
      },
      %{player_id: "p2", library: [], commanders: []},
      %{player_id: "p3", library: [], commanders: []},
      %{player_id: "p4", library: [], commanders: []}
    ]
  end

  defp forest_search_seats do
    [
      %{
        player_id: "p1",
        library: ["natures-lore", "three-visits"] ++ List.duplicate("blank", 8),
        commanders: []
      },
      %{player_id: "p2", library: [], commanders: []},
      %{player_id: "p3", library: [], commanders: []},
      %{player_id: "p4", library: [], commanders: []}
    ]
  end

  defp basic_land_searcher_seats do
    [
      %{
        player_id: "p1",
        library: ["sakura-tribe-elder"] ++ List.duplicate("blank", 8),
        commanders: []
      },
      %{player_id: "p2", library: [], commanders: []},
      %{player_id: "p3", library: [], commanders: []},
      %{player_id: "p4", library: [], commanders: []}
    ]
  end

  defp elvish_mystic_seats do
    [
      %{
        player_id: "p1",
        library: ["elvish-mystic"] ++ List.duplicate("blank", 8),
        commanders: []
      },
      %{player_id: "p2", library: [], commanders: []},
      %{player_id: "p3", library: [], commanders: []},
      %{player_id: "p4", library: [], commanders: []}
    ]
  end

  defp thought_vessel_seats do
    [
      %{
        player_id: "p1",
        library: ["thought-vessel"] ++ List.duplicate("blank", 8),
        commanders: []
      },
      %{player_id: "p2", library: [], commanders: []},
      %{player_id: "p3", library: [], commanders: []},
      %{player_id: "p4", library: [], commanders: []}
    ]
  end

  defp talisman_of_hierarchy_seats do
    [
      %{
        player_id: "p1",
        library: ["talisman-of-hierarchy"] ++ List.duplicate("blank", 8),
        commanders: []
      },
      %{player_id: "p2", library: [], commanders: []},
      %{player_id: "p3", library: [], commanders: []},
      %{player_id: "p4", library: [], commanders: []}
    ]
  end

  defp opponent_land_mana_source_seats do
    [
      %{
        player_id: "p1",
        library: ["exotic-orchard", "fellwar-stone"] ++ List.duplicate("blank", 8),
        commanders: []
      },
      %{player_id: "p2", library: [], commanders: []},
      %{player_id: "p3", library: [], commanders: []},
      %{player_id: "p4", library: [], commanders: []}
    ]
  end

  defp reliquary_tower_seats do
    [
      %{
        player_id: "p1",
        library: List.duplicate("reliquary-tower", 8),
        commanders: []
      },
      %{player_id: "p2", library: [], commanders: []},
      %{player_id: "p3", library: [], commanders: []},
      %{player_id: "p4", library: [], commanders: []}
    ]
  end

  defp temple_of_the_false_god_seats do
    [
      %{
        player_id: "p1",
        library: List.duplicate("temple-of-the-false-god", 8),
        commanders: []
      },
      %{player_id: "p2", library: [], commanders: []},
      %{player_id: "p3", library: [], commanders: []},
      %{player_id: "p4", library: [], commanders: []}
    ]
  end

  defp enthusiastic_mechanaut_seats do
    [
      %{
        player_id: "p1",
        library: ["enthusiastic-mechanaut"] ++ List.duplicate("blank", 8),
        commanders: []
      },
      %{player_id: "p2", library: [], commanders: []},
      %{player_id: "p3", library: [], commanders: []},
      %{player_id: "p4", library: [], commanders: []}
    ]
  end

  defp transcendent_envoy_seats do
    [
      %{
        player_id: "p1",
        library: List.duplicate("transcendent-envoy", 8) ++ ["simple-aura"],
        commanders: []
      },
      %{player_id: "p2", library: [], commanders: []},
      %{player_id: "p3", library: [], commanders: []},
      %{player_id: "p4", library: [], commanders: []}
    ]
  end

  defp unwinding_clock_seats do
    [
      %{
        player_id: "p1",
        library: ["unwinding-clock"] ++ List.duplicate("blank", 8),
        commanders: []
      },
      %{player_id: "p2", library: [], commanders: []},
      %{player_id: "p3", library: [], commanders: []},
      %{player_id: "p4", library: [], commanders: []}
    ]
  end

  defp voltaic_key_seats do
    [
      %{
        player_id: "p1",
        library:
          ["voltaic-key", "target-artifact", "target-creature"] ++ List.duplicate("blank", 8),
        commanders: []
      },
      %{player_id: "p2", library: [], commanders: []},
      %{player_id: "p3", library: [], commanders: []},
      %{player_id: "p4", library: [], commanders: []}
    ]
  end

  defp chain_reaction_seats do
    [
      %{
        player_id: "p1",
        library: List.duplicate("chain-reaction", 8),
        commanders: []
      },
      %{player_id: "p2", library: [], commanders: []},
      %{player_id: "p3", library: [], commanders: []},
      %{player_id: "p4", library: [], commanders: []}
    ]
  end

  defp fumigate_seats do
    [
      %{
        player_id: "p1",
        library: List.duplicate("fumigate", 8),
        commanders: []
      },
      %{player_id: "p2", library: [], commanders: []},
      %{player_id: "p3", library: [], commanders: []},
      %{player_id: "p4", library: [], commanders: []}
    ]
  end

  defp winds_of_rath_seats do
    [
      %{
        player_id: "p1",
        library: List.duplicate("winds-of-rath", 8),
        commanders: []
      },
      %{player_id: "p2", library: [], commanders: []},
      %{player_id: "p3", library: [], commanders: []},
      %{player_id: "p4", library: [], commanders: []}
    ]
  end

  defp fracture_seats do
    [
      %{
        player_id: "p1",
        library: List.duplicate("fracture", 8),
        commanders: []
      },
      %{player_id: "p2", library: [], commanders: []},
      %{player_id: "p3", library: [], commanders: []},
      %{player_id: "p4", library: [], commanders: []}
    ]
  end

  defp infernal_grasp_seats do
    [
      %{
        player_id: "p1",
        library: List.duplicate("infernal-grasp", 8),
        commanders: []
      },
      %{player_id: "p2", library: [], commanders: []},
      %{player_id: "p3", library: [], commanders: []},
      %{player_id: "p4", library: [], commanders: []}
    ]
  end

  defp swords_to_plowshares_seats do
    [
      %{
        player_id: "p1",
        library: List.duplicate("swords-to-plowshares", 8),
        commanders: []
      },
      %{player_id: "p2", library: [], commanders: []},
      %{player_id: "p3", library: [], commanders: []},
      %{player_id: "p4", library: [], commanders: []}
    ]
  end

  defp anguished_unmaking_seats do
    [
      %{
        player_id: "p1",
        library: List.duplicate("anguished-unmaking", 8),
        commanders: []
      },
      %{player_id: "p2", library: [], commanders: []},
      %{player_id: "p3", library: [], commanders: []},
      %{player_id: "p4", library: [], commanders: []}
    ]
  end

  defp night_whisper_seats do
    [
      %{
        player_id: "p1",
        library: List.duplicate("nights-whisper", 12),
        commanders: []
      },
      %{player_id: "p2", library: [], commanders: []},
      %{player_id: "p3", library: [], commanders: []},
      %{player_id: "p4", library: [], commanders: []}
    ]
  end

  defp secret_rendezvous_seats do
    [
      %{
        player_id: "p1",
        library: List.duplicate("secret-rendezvous", 12),
        commanders: []
      },
      %{player_id: "p2", library: List.duplicate("secret-rendezvous", 12), commanders: []},
      %{player_id: "p3", library: [], commanders: []},
      %{player_id: "p4", library: [], commanders: []}
    ]
  end

  defp stroke_of_genius_seats do
    [
      %{
        player_id: "p1",
        library: List.duplicate("stroke-of-genius", 12),
        commanders: []
      },
      %{player_id: "p2", library: List.duplicate("stroke-of-genius", 12), commanders: []},
      %{player_id: "p3", library: [], commanders: []},
      %{player_id: "p4", library: [], commanders: []}
    ]
  end

  defp war_room_seats(opts) do
    commander_colors = Keyword.fetch!(opts, :commander_colors)
    life = Keyword.fetch!(opts, :life)

    [
      %{
        player_id: "p1",
        life: life,
        library: List.duplicate("blank", 8),
        battlefield: ["war-room"],
        commanders: [
          %{
            card_id: "test-commander",
            name: "Test Commander",
            metadata: %{color_identity: commander_colors}
          }
        ]
      },
      %{player_id: "p2", library: [], commanders: []},
      %{player_id: "p3", library: [], commanders: []},
      %{player_id: "p4", library: [], commanders: []}
    ]
  end

  defp commander_cast_seats do
    [
      %{
        player_id: "p1",
        library: List.duplicate("blank", 8),
        commanders: [
          %{
            card_id: "test-commander",
            name: "Test Commander",
            commander_designation_id: "p1:commander:0",
            metadata: %{castable?: true, mana_cost: "{2}", card_types: ["Creature"]}
          }
        ]
      },
      %{
        player_id: "p2",
        library: [],
        commanders: [
          %{
            card_id: "other-commander",
            name: "Other Commander",
            commander_designation_id: "p2:commander:0",
            metadata: %{castable?: true, mana_cost: "{2}", card_types: ["Creature"]}
          }
        ]
      },
      %{player_id: "p3", library: [], commanders: []},
      %{player_id: "p4", library: [], commanders: []}
    ]
  end

  defp targeted_spell_seats do
    [
      %{player_id: "p1", library: List.duplicate("blank", 8), commanders: []},
      %{player_id: "p2", library: [], battlefield: ["bears"], commanders: []},
      %{player_id: "p3", library: [], commanders: []},
      %{player_id: "p4", library: [], commanders: []}
    ]
  end

  defp counterspell_seats do
    [
      %{player_id: "p1", library: List.duplicate("blank", 8), commanders: []},
      %{player_id: "p2", library: [], commanders: []},
      %{player_id: "p3", library: [], commanders: []},
      %{player_id: "p4", library: [], commanders: []}
    ]
  end

  defp commander_replacement_blocked_seats do
    [
      %{
        player_id: "p1",
        library: [],
        commanders: [%{card_id: "test-commander", commander_designation_id: "p1:commander:0"}],
        battlefield: [
          %{
            card_id: "test-commander",
            name: "Test Commander",
            commander_designation_id: "p1:commander:0",
            metadata: %{creature?: true, power: 2, toughness: 2, card_types: ["Creature"]}
          }
        ]
      },
      %{
        player_id: "p2",
        library: [],
        commanders: [],
        battlefield: [
          %{
            card_id: "test-bear",
            name: "Test Bear",
            metadata: %{creature?: true, power: 2, toughness: 2, card_types: ["Creature"]}
          }
        ]
      },
      %{player_id: "p3", library: [], commanders: []},
      %{player_id: "p4", library: [], commanders: []}
    ]
  end

  defp combat_seats do
    [
      %{
        player_id: "p1",
        library: List.duplicate("blank", 8),
        commanders: [%{card_id: "commander", commander_designation_id: "p1:commander:0"}],
        battlefield: [
          %{
            card_id: "commander",
            name: "Huge Commander",
            commander_designation_id: "p1:commander:0",
            metadata: %{creature?: true, power: 21, toughness: 21}
          },
          %{
            card_id: "hill-giant",
            name: "Trading Bear",
            metadata: %{creature?: true, power: 2, toughness: 2}
          }
        ]
      },
      %{
        player_id: "p2",
        library: [],
        commanders: ["tymna"],
        battlefield: [
          %{
            card_id: "bear",
            name: "Grizzly Bears",
            metadata: %{creature?: true, power: 2, toughness: 2}
          }
        ]
      },
      %{player_id: "p3", library: [], commanders: []},
      %{player_id: "p4", library: [], commanders: []}
    ]
  end

  defp multi_block_combat_seats do
    [
      %{
        player_id: "p1",
        library: [],
        commanders: ["niv"],
        battlefield: [
          %{card_id: "attacker", metadata: %{creature?: true, power: 4, toughness: 4}}
        ]
      },
      %{
        player_id: "p2",
        library: [],
        commanders: ["tymna"],
        battlefield: [
          %{card_id: "blocker-a", metadata: %{creature?: true, power: 1, toughness: 1}},
          %{card_id: "blocker-b", metadata: %{creature?: true, power: 1, toughness: 1}}
        ]
      },
      %{player_id: "p3", library: [], commanders: []},
      %{player_id: "p4", library: [], commanders: []}
    ]
  end

  defp paired_block_combat_seats do
    [
      %{
        player_id: "p1",
        library: List.duplicate("blank", 8),
        commanders: [],
        battlefield: [
          %{card_id: "attacker-a", metadata: %{creature?: true, power: 2, toughness: 2}},
          %{card_id: "attacker-b", metadata: %{creature?: true, power: 2, toughness: 2}}
        ]
      },
      %{
        player_id: "p2",
        library: [],
        commanders: [],
        battlefield: [
          %{card_id: "blocker-a", metadata: %{creature?: true, power: 2, toughness: 2}},
          %{card_id: "blocker-b", metadata: %{creature?: true, power: 2, toughness: 2}}
        ]
      },
      %{player_id: "p3", library: [], commanders: []},
      %{player_id: "p4", library: [], commanders: []}
    ]
  end

  defp simultaneous_damage_seats do
    [
      %{
        player_id: "p1",
        library: [],
        commanders: [%{card_id: "commander", commander_designation_id: "p1:commander:0"}],
        battlefield: [
          %{
            card_id: "commander",
            commander_designation_id: "p1:commander:0",
            metadata: %{creature?: true, power: 21, toughness: 21}
          },
          %{card_id: "extra-attacker", metadata: %{creature?: true, power: 2, toughness: 2}}
        ]
      },
      %{player_id: "p2", library: [], commanders: ["tymna"]},
      %{player_id: "p3", library: [], commanders: []},
      %{player_id: "p4", library: [], commanders: []}
    ]
  end

  defp four_player_seats_with_libraries(libraries) do
    1..4
    |> Enum.map(fn index ->
      library = Enum.at(libraries, index - 1, [])
      commanders = if index <= 2, do: [Enum.at(["niv", "tymna"], index - 1)], else: []
      %{player_id: "p#{index}", library: library, commanders: commanders}
    end)
  end

  defp complete_setup(game), do: %{game | setup: %{game.setup | phase: :complete}}

  defp advance_upkeep_to_draw!(game), do: pass_priority_round!(game)

  defp advance_to_precombat_main!(game) do
    assert {:ok, game} =
             game
             |> advance_upkeep_to_draw!()
             |> Rules.apply_action(%Action{id: "draw", player_id: "p1", type: :draw})

    pass_priority_round!(game)
  end

  defp pass_priority_round!(game) do
    game
    |> pass_priority_actions()
    |> then(&apply_actions!(game, &1))
  end

  defp pass_priority_round_via_legal!(game) do
    Enum.reduce(Game.apnap_order(game), game, fn player_id, game ->
      assert {:ok, game} =
               Rules.apply_legal_action(
                 game,
                 player_id,
                 player_id,
                 "pass_priority",
                 game.state_hash
               )

      game
    end)
  end

  defp pass_priority_for_players!(game, player_ids) do
    Enum.reduce(player_ids, game, fn player_id, game ->
      assert {:ok, game} =
               Rules.apply_legal_action(
                 game,
                 player_id,
                 player_id,
                 "pass_priority",
                 game.state_hash
               )

      game
    end)
  end

  defp pass_priority_actions(game) do
    game
    |> Game.apnap_order()
    |> Enum.map(&%Action{id: "pass_priority", player_id: &1, type: :pass_priority})
  end

  defp cast_action(%Object{} = object) do
    %Action{
      id: "cast:#{object.id}",
      player_id: object.controller_id,
      type: :cast_spell,
      args: %{object_id: object.id, source_zone: :hand}
    }
  end

  defp put_player_card_in_hand(game, player_id, card_id) do
    player = Map.fetch!(game.players, player_id)

    case Enum.find(player.zones.hand, &(&1.card_id == card_id)) do
      %Object{} ->
        game

      nil ->
        {matching, library} = Enum.split_with(player.zones.library, &(&1.card_id == card_id))
        [object | rest] = matching
        object = %{object | zone: :hand, attached_to_id: nil}

        player =
          put_in(player.zones, %{
            player.zones
            | hand: [object | player.zones.hand],
              library: rest ++ library
          })

        game
        |> put_in([Access.key!(:players), player_id], player)
        |> refresh_state_hash()
    end
  end

  defp put_player_card_on_battlefield(game, player_id, card_id, opts \\ []) do
    player = Map.fetch!(game.players, player_id)

    case Enum.find(player.zones.battlefield, &(&1.card_id == card_id)) do
      %Object{} ->
        game

      nil ->
        {object, hand, library} = take_card_from_hand_or_library!(player, card_id)

        object =
          %{
            object
            | zone: :battlefield,
              attached_to_id: nil,
              tapped?: Keyword.get(opts, :tapped?, false)
          }

        player =
          put_in(player.zones, %{
            player.zones
            | hand: hand,
              library: library,
              battlefield: [object | player.zones.battlefield]
          })

        game
        |> put_in([Access.key!(:players), player_id], player)
        |> refresh_state_hash()
    end
  end

  defp take_card_from_hand_or_library!(player, card_id) do
    case take_card_from_zone(player.zones.hand, card_id) do
      {:ok, object, hand} ->
        {object, hand, player.zones.library}

      :error ->
        {:ok, object, library} = take_card_from_zone(player.zones.library, card_id)
        {object, player.zones.hand, library}
    end
  end

  defp take_card_from_zone(objects, card_id) do
    case Enum.split_with(objects, &(&1.card_id == card_id)) do
      {[object | rest], other_objects} -> {:ok, object, rest ++ other_objects}
      {[], _objects} -> :error
    end
  end

  defp hand_object_id(game, player_id, card_id) do
    game.players
    |> Map.fetch!(player_id)
    |> then(&Enum.find(&1.zones.hand, fn object -> object.card_id == card_id end))
    |> Map.fetch!(:id)
  end

  defp battlefield_object(game, player_id, card_id) do
    game.players
    |> Map.fetch!(player_id)
    |> then(&Enum.find(&1.zones.battlefield, fn object -> object.card_id == card_id end))
  end

  defp put_test_hand(game, player_id, cards) do
    game
    |> put_in(
      [Access.key!(:players), player_id, Access.key!(:zones), Access.key!(:hand)],
      test_objects(player_id, :hand, cards)
    )
    |> refresh_state_hash()
  end

  defp put_test_library(game, player_id, cards) do
    game
    |> put_in(
      [Access.key!(:players), player_id, Access.key!(:zones), Access.key!(:library)],
      test_objects(player_id, :library, cards)
    )
    |> refresh_state_hash()
  end

  defp put_test_graveyard(game, player_id, cards) do
    game
    |> put_in(
      [Access.key!(:players), player_id, Access.key!(:zones), Access.key!(:graveyard)],
      test_objects(player_id, :graveyard, cards)
    )
    |> refresh_state_hash()
  end

  defp put_test_battlefield(game, player_id, cards) do
    game
    |> put_in(
      [Access.key!(:players), player_id, Access.key!(:zones), Access.key!(:battlefield)],
      test_objects(player_id, :battlefield, cards)
    )
    |> refresh_state_hash()
  end

  defp put_test_command(game, player_id, cards) do
    game
    |> put_in(
      [Access.key!(:players), player_id, Access.key!(:zones), Access.key!(:command)],
      test_objects(player_id, :command, cards)
    )
    |> refresh_state_hash()
  end

  defp test_objects(player_id, zone, cards) do
    cards
    |> Enum.with_index()
    |> Enum.map(fn {card, index} ->
      %Object{
        id: "#{player_id}:#{zone}:#{index}",
        card_id: Map.fetch!(card, :card_id),
        owner_id: player_id,
        controller_id: player_id,
        name: Map.get(card, :name),
        zone: zone,
        commander_designation_id: Map.get(card, :commander_designation_id),
        attached_to_id: Map.get(card, :attached_to_id),
        tapped?: Map.get(card, :tapped?, false),
        summoning_sick?: Map.get(card, :summoning_sick?, false),
        metadata: Map.get(card, :metadata, %{})
      }
    end)
  end

  defp support_lands(count) do
    for index <- 1..count, count > 0 do
      %{
        card_id: "support-land-#{index}",
        name: "Support Land #{index}",
        metadata: %{card_types: ["Land"], land?: true}
      }
    end
  end

  defp basic_land_card(card_id, name, subtypes) do
    %{
      card_id: card_id,
      name: name,
      metadata: %{
        basic_land?: true,
        card_types: ["Land"],
        land?: true,
        subtypes: subtypes,
        supertypes: ["Basic"],
        type_line: "Basic Land - #{name}"
      }
    }
  end

  defp nonland_card(card_id) do
    %{
      card_id: card_id,
      name: String.replace(card_id, "-", " "),
      metadata: %{card_types: ["Artifact"], type_line: "Artifact"}
    }
  end

  defp subtype_land(card_id, subtypes) do
    %{
      card_id: card_id,
      name: String.replace(card_id, "-", " "),
      metadata: %{card_types: ["Land"], land?: true, subtypes: subtypes}
    }
  end

  defp deterministic_test_shuffle(objects, seed, player_id) do
    Enum.sort_by(objects, fn object ->
      :crypto.hash(:sha256, :erlang.term_to_binary({seed, player_id, object.id}))
    end)
  end

  defp controlled_land_count(%Game{} = game, player_id) do
    game.players
    |> Map.fetch!(player_id)
    |> then(& &1.zones.battlefield)
    |> Enum.count(&("Land" in Map.get(&1.metadata, :card_types, [])))
  end

  defp modifier_attachment_metadata(effects) do
    %{attachment?: true, attachment_host: :creature, effects: effects}
  end

  defp attached_host_pt_modifier(power_delta, toughness_delta) do
    %{
      type: :continuous_modifier,
      layer: :power_toughness,
      duration: :static,
      applies_to: :attached_host,
      power_delta: power_delta,
      toughness_delta: toughness_delta
    }
  end

  defp attached_host_keyword_modifier(keywords) do
    %{
      type: :continuous_modifier,
      layer: :keyword,
      duration: :static,
      applies_to: :attached_host,
      add_keywords: keywords
    }
  end

  defp apply_actions!(game, actions) do
    Enum.reduce(actions, game, fn action, game ->
      assert {:ok, game} = Rules.apply_action(game, action)
      game
    end)
  end

  defp refresh_state_hash(game), do: %{game | state_hash: Game.state_hash(game)}

  defp keep_hands!(game, player_ids) do
    player_ids
    |> Enum.map(&%Action{id: "keep_hand", player_id: &1, type: :keep_hand})
    |> then(&apply_actions!(game, &1))
  end
end
