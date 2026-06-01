defmodule Grimoire.Mtg.RulesTest do
  use ExUnit.Case, async: true

  alias Grimoire.Mtg.Rules

  alias Grimoire.Mtg.Rules.{
    Action,
    CapabilityBundle,
    CatalogCardSnapshot,
    Cost,
    Format,
    Game,
    ManaPool,
    SnapshotBundle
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

    game = complete_setup(game)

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
    assert length(game.players["p1"].zones.hand) == 8
    assert [%{card_id: "divination"}] = game.players["p1"].zones.graveyard
    assert Enum.any?(game.events, &(&1.type == :capability_effect_applied))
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

    assert {:ok, drawn_game} = Rules.apply_action(game, draw)
    assert length(drawn_game.players["p1"].zones.hand) == 8
    assert length(drawn_game.players["p1"].zones.library) == 2
    assert length(Rules.view(drawn_game, "p1").players["p1"].zones.hand) == 8
    refute Map.has_key?(Rules.view(drawn_game, "p1").players["p1"].zones, :library)
    refute drawn_game.state_hash == game.state_hash
    assert List.last(drawn_game.events).type == :card_drawn
    assert is_binary(Rules.event_hash(List.last(drawn_game.events)))

    replay = Rules.replay_from_game(game, setup_actions ++ [draw])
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
    game = complete_setup(game)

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
    assert Enum.map(Rules.legal_actions(game, "p1", "p1"), & &1.id) == ["draw", "pass_priority"]

    assert {:ok, drawn_game} =
             Rules.apply_action(game, %Action{id: "draw", player_id: "p1", type: :draw})

    assert Enum.map(Rules.legal_actions(drawn_game, "p1", "p1"), & &1.id) == ["pass_priority"]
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
        library: [%{card_id: "opt", name: "Opt", metadata: %{castable?: true}}],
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

    assert {:ok, game} =
             Rules.apply_action(game, %Action{id: "draw", player_id: "p2", type: :draw})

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

  test "mana cost payment spends colored and generic mana deterministically" do
    pool = ManaPool.add(%ManaPool{}, %{white: 1, colorless: 2})
    cost = %Cost{white: 1, generic: 2}

    assert {:ok, paid_pool} = Cost.pay(cost, pool)
    assert ManaPool.total(paid_pool) == 0

    assert {:error, {:insufficient_mana, :blue}} =
             Cost.pay(%Cost{blue: 1}, %ManaPool{white: 1})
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
    assert Enum.map(Rules.legal_actions(game, "p1", "p1"), & &1.id) == ["bottom_hand"]

    [bottom_object | _rest] = game.players["p1"].zones.hand

    assert {:error, :duplicate_bottom_cards} =
             Rules.apply_action(game, %Action{
               id: "bottom_hand",
               player_id: "p1",
               type: :bottom_hand,
               args: %{object_ids: [bottom_object.id, bottom_object.id]}
             })

    assert {:ok, game} =
             Rules.apply_action(game, %Action{
               id: "bottom_hand",
               player_id: "p1",
               type: :bottom_hand,
               args: %{object_ids: [bottom_object.id]}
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

  defp combat_seats do
    [
      %{
        player_id: "p1",
        library: [],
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

  defp apply_actions!(game, actions) do
    Enum.reduce(actions, game, fn action, game ->
      assert {:ok, game} = Rules.apply_action(game, action)
      game
    end)
  end

  defp keep_hands!(game, player_ids) do
    player_ids
    |> Enum.map(&%Action{id: "keep_hand", player_id: &1, type: :keep_hand})
    |> then(&apply_actions!(game, &1))
  end
end
