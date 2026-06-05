defmodule Grimoire.DecksPlaytestTest do
  use Grimoire.DataCase

  import Grimoire.AccountsFixtures, only: [user_scope_fixture: 0]
  import Grimoire.CatalogFixtures
  import Grimoire.DeckFixtures

  alias Grimoire.Decks
  alias Grimoire.Decks.Playtest.OpponentPolicy
  alias Grimoire.Decks.Playtest.SessionState
  alias Grimoire.Decks.PlaytestAdapter
  alias Grimoire.Decks.PlaytestCoverage
  alias Grimoire.Decks.PlaytestReadiness
  alias Grimoire.Decks.PlaytestSession
  alias Grimoire.Mtg.Rules

  alias Grimoire.Mtg.Rules.{
    CapabilityBundle,
    Game,
    ManaPool,
    Object,
    RulesetManifest,
    SnapshotBundle,
    StackItem
  }

  alias Mix.Tasks.Grimoire.Playtest.Coverage, as: PlaytestCoverageTask

  describe "build_playtest_session/3" do
    test "builds pure deterministic inputs for all four selected seats" do
      %{scope: scope, request: request, human_deck: human_deck, prints: prints} =
        playtest_table_fixture()

      assert {:ok, %PlaytestSession{} = session} =
               Decks.build_playtest_session(scope, request,
                 ruleset: ruleset_fixture(),
                 banlist_snapshot: banlist_snapshot_fixture(),
                 banlist_entries: banlist_entries_fixture()
               )

      assert Enum.map(session.seats, & &1.player_id) == ["p1", "p2", "p3", "p4"]
      assert Enum.map(session.seats, & &1.controller) == [:human, :ai, :ai, :ai]
      assert Enum.map(session.seats, & &1.life) == [40, 40, 40, 40]
      assert hd(session.seats).deck_id == human_deck.id

      assert %SnapshotBundle{} = session.snapshot_bundle

      assert %RulesetManifest{rules_version: "synthetic-rules-v1"} =
               session.snapshot_bundle.ruleset

      assert session.snapshot_bundle.banlist.version == "commander-banlist-v1"
      assert [%{source_name: "Test Ban"}] = session.snapshot_bundle.banlist.entries
      assert %CapabilityBundle{} = session.snapshot_bundle.capabilities
      assert session.snapshot_bundle.capabilities.version == "initial-capabilities-v1"
      assert session.snapshot_bundle.capabilities.built_at == ~U[1970-01-01 00:00:00Z]

      [human_seat | opponent_seats] = session.seats
      assert [%{name: "Test Commander", metadata: commander_metadata}] = human_seat.commanders
      assert commander_metadata.catalog_print_id == prints.commander_print.id
      assert Enum.all?(opponent_seats, &(&1.ai_policy_version == session.ai_policy_version))

      library_names = Enum.map(human_seat.library, & &1.name)
      assert Enum.count(library_names, &(&1 == "Island")) == 2
      refute "Sideboard Only" in library_names
      refute "Maybe Only" in library_names

      island_copies = Enum.filter(human_seat.library, &(&1.name == "Island"))
      assert Enum.map(island_copies, & &1.metadata.copy_index) == [0, 1]
      assert Enum.all?(island_copies, &(&1.metadata.catalog_print_id == prints.island_print.id))

      assert session.deck_fingerprints |> Map.keys() |> Enum.sort() ==
               [human_deck.id | request.opponent_deck_ids] |> Enum.sort()

      assert is_binary(session.fingerprint)
      assert String.length(session.fingerprint) == 64
      refute_ecto_schema(session)

      assert {:ok, game} =
               Rules.new_game(
                 session.snapshot_bundle,
                 :commander,
                 session.seats,
                 request.seed
               )

      assert game.turn_order == ["p1", "p2", "p3", "p4"]
      assert game.snapshot_digest == SnapshotBundle.digest(session.snapshot_bundle)
      assert [%{name: "Test Commander"}] = game.players["p1"].zones.command
    end

    test "canonical deck expansion is independent of preload order" do
      %{request: request, loaded_decks_by_id: loaded_decks_by_id} = playtest_table_fixture()

      opts = [
        ruleset: ruleset_fixture(),
        banlist_snapshot: nil,
        banlist_entries: [],
        ai_policy_version: "ai-policy-test-v1"
      ]

      session = PlaytestAdapter.build(request, loaded_decks_by_id, opts)

      shuffled_decks_by_id =
        Map.new(loaded_decks_by_id, fn {deck_id, deck} ->
          {deck_id,
           %{
             deck
             | entries: Enum.reverse(deck.entries),
               commanders: Enum.reverse(deck.commanders)
           }}
        end)

      shuffled_session = PlaytestAdapter.build(request, shuffled_decks_by_id, opts)

      assert session.seats == shuffled_session.seats
      assert session.deck_fingerprints == shuffled_session.deck_fingerprints
      assert session.fingerprint == shuffled_session.fingerprint

      assert SnapshotBundle.digest(session.snapshot_bundle) ==
               SnapshotBundle.digest(shuffled_session.snapshot_bundle)
    end

    test "session fingerprint binds seed, AI policy, snapshots, and deck contents" do
      %{scope: scope, request: request, human_deck: human_deck, loaded_decks_by_id: decks_by_id} =
        playtest_table_fixture()

      opts = [ruleset: ruleset_fixture(), banlist_snapshot: nil, banlist_entries: []]
      session = PlaytestAdapter.build(request, decks_by_id, opts)

      assert PlaytestAdapter.build(%{request | seed: "other-seed"}, decks_by_id, opts).fingerprint !=
               session.fingerprint

      assert PlaytestAdapter.build(
               request,
               decks_by_id,
               Keyword.put(opts, :ai_policy_version, "v2")
             ).fingerprint !=
               session.fingerprint

      extra_card = oracle_card_fixture("Voltaic Key", "Artifact", mana_cost: "{1}", cmc: 1)
      deck_entry_fixture(scope, deck: human_deck, oracle_card: extra_card, quantity: 1)

      assert {:ok, mutated_session} = Decks.build_playtest_session(scope, request, opts)

      assert mutated_session.deck_fingerprints[human_deck.id] !=
               session.deck_fingerprints[human_deck.id]

      assert mutated_session.fingerprint != session.fingerprint
    end

    test "stale requests report the missing selected deck id" do
      scope = user_scope_fixture()
      human_deck = deck_fixture(scope, name: "Human", format: "commander")
      opponent_a = deck_fixture(scope, name: "Opponent A", format: "commander")
      opponent_b = deck_fixture(scope, name: "Opponent B", format: "commander")
      opponent_c = deck_fixture(scope, name: "Opponent C", format: "commander")

      assert {:ok, request} =
               Decks.build_playtest_request(scope, human_deck.id, [
                 opponent_a.id,
                 opponent_b.id,
                 opponent_c.id
               ])

      assert {:ok, _deleted} = Decks.delete_deck(scope, opponent_b)

      assert {:error, {:deck_not_found, missing_id}} =
               Decks.build_playtest_session(scope, request)

      assert missing_id == opponent_b.id
    end
  end

  describe "validate_playtest_readiness/3" do
    test "returns ready when all four Commander decks and table inputs are supported" do
      %{scope: scope, request: request} = ready_playtest_table_fixture()

      assert {:ok, %PlaytestReadiness{} = readiness} =
               Decks.validate_playtest_readiness(scope, request, ready_inputs())

      assert readiness.ready?
      assert readiness.status == :ready
      assert readiness.blockers == []
      assert Enum.map(readiness.deck_results, & &1.status) == [:ready, :ready, :ready, :ready]
      assert readiness.facts.catalog_ready?
      assert readiness.facts.ruleset_status == "completed"
      assert readiness.facts.banlist_status == "completed"
      assert readiness.facts.unsupported_card_count == 0
      assert is_binary(readiness.facts.session_fingerprint)
      assert is_binary(readiness.facts.snapshot_digest)
    end

    test "collapses table-level missing input blockers" do
      %{scope: scope, request: request} = ready_playtest_table_fixture()

      assert {:ok, readiness} =
               Decks.validate_playtest_readiness(scope, request,
                 ruleset: nil,
                 banlist_snapshot: nil,
                 banlist_entries: [
                   %{
                     source_name: "Unknown Ban",
                     normalized_name: "unknown ban",
                     restriction_kind: "banned",
                     resolution_status: "unresolved"
                   }
                 ],
                 catalog_ready?: false
               )

      assert readiness.status == :blocked

      assert table_blocker_codes(readiness) == [
               :ruleset_missing,
               :banlist_snapshot_missing,
               :banlist_unresolved_entries,
               :catalog_insufficient
             ]

      assert Enum.find(readiness.blockers, &(&1.code == :banlist_unresolved_entries)).count == 1
    end

    test "groups unsupported capabilities by selected deck" do
      %{scope: scope, request: request} = unsupported_playtest_table_fixture()

      assert {:ok, readiness} =
               Decks.validate_playtest_readiness(scope, request, ready_inputs())

      unsupported_blockers =
        Enum.filter(readiness.blockers, &(&1.code == :unsupported_card_capabilities))

      assert length(unsupported_blockers) == 4
      assert Enum.all?(unsupported_blockers, &(&1.scope == :deck))
      assert Enum.all?(unsupported_blockers, &(&1.count == 1))

      assert Enum.all?(unsupported_blockers, fn blocker ->
               [%{name: "Unsupported Commander", reasons: reasons}] = blocker.details.cards
               :capability_not_authored in reasons
             end)
    end

    test "coverage report groups unsupported cards by mechanic requirements" do
      %{scope: scope, request: request, human_deck: human_deck} =
        coverage_playtest_table_fixture()

      assert {:ok, session} = Decks.build_playtest_session(scope, request, ready_inputs())
      assert {:ok, readiness} = Decks.validate_playtest_readiness(scope, request, ready_inputs())

      report = PlaytestCoverage.build(readiness, session)

      refute report.ready?
      assert report.status == :blocked
      assert report.request.human_deck_id == human_deck.id
      assert report.request.opponent_deck_ids == request.opponent_deck_ids
      refute Map.has_key?(report.request, :seed)
      assert report.fingerprints.session == session.fingerprint
      assert report.fingerprints.snapshot == SnapshotBundle.digest(session.snapshot_bundle)
      assert report.fingerprints.decks[human_deck.id] == session.deck_fingerprints[human_deck.id]
      assert report.versions.capabilities == "initial-capabilities-v1"
      assert report.summary.unsupported_card_count == 4

      human_report = Enum.find(report.deck_reports, &(&1.deck_id == human_deck.id))
      assert human_report.unsupported_count == 1

      [card] = human_report.unsupported_cards
      assert card.name == "Political Commander"
      assert card.support_status == :unsupported
      assert card.card_types == ["Creature"]
      assert :capability_not_authored in card.reasons

      card_codes = Enum.map(card.requirements, & &1.code)

      for code <- [
            :capability_not_authored,
            :goad,
            :political_choice,
            :static_modifier,
            :activated_ability,
            :sacrifice,
            :card_draw
          ] do
        assert code in card_codes
      end

      group_codes = Enum.map(human_report.requirement_groups, & &1.code)
      assert :static_modifier in group_codes

      static_group = Enum.find(human_report.requirement_groups, &(&1.code == :static_modifier))
      assert static_group.count == 1
      assert static_group.card_type_counts == [%{card_type: "Creature", count: 1}]
      assert static_group.support_status_counts == [%{support_status: :unsupported, count: 1}]

      assert [
               %{
                 name: "Political Commander",
                 card_types: ["Creature"],
                 support_status: :unsupported
               }
             ] = static_group.cards
    end

    test "groups Commander construction errors by selected deck" do
      scope = user_scope_fixture()
      invalid_deck = deck_fixture(scope, name: "Invalid Commander", format: "commander")
      %{request: ready_request} = ready_playtest_table_fixture_for_scope(scope)

      assert {:ok, request} =
               Decks.build_playtest_request(
                 scope,
                 invalid_deck.id,
                 ready_request.opponent_deck_ids,
                 seed: "invalid-ready-seed"
               )

      assert {:ok, readiness} = Decks.validate_playtest_readiness(scope, request, ready_inputs())

      invalid_blockers =
        Enum.filter(readiness.blockers, &(&1.deck_id == invalid_deck.id))

      assert Enum.map(invalid_blockers, & &1.code) == [
               :commander_missing,
               :invalid_deck_size
             ]

      assert Enum.all?(invalid_blockers, fn blocker ->
               blocker.scope == :deck and blocker.count == 1 and
                 match?([_issue], blocker.details.issues)
             end)
    end

    test "groups banlist violations by selected deck without treating unresolved entries as card bans" do
      %{scope: scope, request: request, island: island} = ready_playtest_table_fixture()

      inputs =
        Keyword.merge(ready_inputs(),
          banlist_entries: [
            %{
              oracle_card_id: island.id,
              source_name: "Island",
              normalized_name: "island",
              restriction_kind: "banned",
              resolution_status: "resolved"
            },
            %{
              source_name: "Mystery Card",
              normalized_name: "mystery card",
              restriction_kind: "banned",
              resolution_status: "unresolved"
            }
          ]
        )

      assert {:ok, readiness} = Decks.validate_playtest_readiness(scope, request, inputs)

      assert Enum.any?(readiness.blockers, &(&1.code == :banlist_unresolved_entries))

      banlist_blockers = Enum.filter(readiness.blockers, &(&1.code == :banlist_violation))
      assert length(banlist_blockers) == 4
      assert Enum.all?(banlist_blockers, &(&1.count == 1))

      assert Enum.all?(banlist_blockers, fn blocker ->
               [%{name: "Island"}] = blocker.details.cards
               true
             end)
    end
  end

  describe "Mix.Tasks.Grimoire.Playtest.Coverage" do
    setup do
      shell = Mix.shell()
      Mix.shell(Mix.Shell.Process)
      on_exit(fn -> Mix.shell(shell) end)
      :ok
    end

    test "prints compact grouped coverage and writes detailed JSON" do
      %{scope: scope, request: request} = coverage_playtest_table_fixture()
      json_path = Path.join(System.tmp_dir!(), "grimoire-coverage-#{Ecto.UUID.generate()}.json")
      on_exit(fn -> File.rm(json_path) end)

      report_args = [
        "--user-email",
        scope.user.email,
        "--human-deck-id",
        request.human_deck_id,
        "--opponent-deck-id",
        Enum.at(request.opponent_deck_ids, 0),
        "--opponent-deck-id",
        Enum.at(request.opponent_deck_ids, 1),
        "--opponent-deck-id",
        Enum.at(request.opponent_deck_ids, 2)
      ]

      report = PlaytestCoverageTask.run(report_args ++ ["--json", json_path])
      repeat_report = PlaytestCoverageTask.run(report_args)

      assert %PlaytestCoverage{} = report
      assert report.summary.unsupported_card_count == 4
      assert repeat_report.fingerprints.session == report.fingerprints.session

      shell_messages = collect_mix_shell_info()
      headline = Enum.find(shell_messages, &String.starts_with?(&1, "Playtest coverage:"))
      assert headline =~ "Playtest coverage: blocked"
      assert headline =~ "unsupported cards: 4"

      deck_line = Enum.find(shell_messages, &String.contains?(&1, "Political Human"))
      assert deck_line =~ "Political Human"
      assert deck_line =~ "1 unsupported cards"

      assert Enum.any?(shell_messages, &String.contains?(&1, "activated_ability"))

      assert "Detailed coverage report written to #{json_path}" in shell_messages

      decoded = json_path |> File.read!() |> Jason.decode!()
      assert decoded["summary"]["unsupported_card_count"] == 4
      refute Map.has_key?(decoded["request"], "seed")
    end

    test "prints taxonomy-only Commander catalog coverage" do
      _fixture = coverage_playtest_table_fixture()

      report = PlaytestCoverageTask.run(["--commander-catalog"])

      assert report.report_type == :commander_catalog_coverage
      assert report.summary.commander_legal_card_count == 2
      assert report.summary.supported_card_count == 1
      assert report.summary.unsupported_card_count == 1

      shell_messages = collect_mix_shell_info()

      headline =
        Enum.find(shell_messages, &String.starts_with?(&1, "Commander catalog coverage:"))

      assert headline =~ "Commander catalog coverage: incomplete"
      assert headline =~ "cards: 2"
      assert headline =~ "unsupported: 1"

      assert Enum.any?(shell_messages, &String.contains?(&1, "political_choice"))
    end
  end

  describe "playtest session state" do
    test "start_playtest_session/3 gates startup on readiness" do
      %{scope: scope, request: request} = ready_playtest_table_fixture()

      assert {:ok, %SessionState{} = state} =
               Decks.start_playtest_session(scope, request, ready_inputs())

      assert state.status == :waiting
      assert %Game{} = state.game

      %{scope: blocked_scope, request: blocked_request} = unsupported_playtest_table_fixture()

      assert {:error, {:playtest_not_ready, %PlaytestReadiness{} = readiness}} =
               Decks.start_playtest_session(blocked_scope, blocked_request, ready_inputs())

      refute readiness.ready?
    end

    test "player and AI read models redact other seats' hidden zones" do
      %{scope: scope, request: request} = ready_playtest_table_fixture()
      assert {:ok, state} = Decks.start_playtest_session(scope, request, ready_inputs())

      human_view = SessionState.player_view(state, "p1")
      assert is_list(human_view.table.players["p1"].zones.hand)
      assert is_integer(human_view.table.players["p2"].zones.hand_count)
      refute Map.has_key?(human_view.table.players["p2"].zones, :hand)
      refute match?(%Game{}, human_view.table)

      assert {:error, :not_ai_seat} = SessionState.ai_decision_context(state, "p1")
      assert {:error, :unknown_ai_seat} = SessionState.ai_decision_context(state, "missing")

      assert {:ok, ai_context} = SessionState.ai_decision_context(state, "p2")
      assert ai_context.player_id == "p2"
      assert is_list(ai_context.table.players["p2"].zones.hand)
      assert is_integer(ai_context.table.players["p1"].zones.hand_count)
      refute Map.has_key?(ai_context.table.players["p1"].zones, :hand)
      refute match?(%Game{}, ai_context.table)
      assert is_list(ai_context.legal_actions)
    end

    test "action logs expose only viewer-owned private metadata" do
      %{scope: scope, request: request} = ready_playtest_table_fixture()
      assert {:ok, state} = Decks.start_playtest_session(scope, request, ready_inputs())

      state =
        SessionState.append_action_log(state, %{
          player_id: "p2",
          action_id: "keep_hand",
          action_type: :keep_hand,
          state_hash_before: state.game.state_hash,
          state_hash_after: state.game.state_hash,
          public: %{choice: :keep},
          private_by_player_id: %{
            nil => %{should_not_leak: true},
            "p2" => %{kept_hand_card_names: ["Island", "Grizzly Bears"]}
          }
        })

      [human_log] = SessionState.player_view(state, "p1").action_log
      assert human_log.public == %{choice: :keep}
      assert human_log.private == %{}

      assert {:ok, ai_context} = SessionState.ai_decision_context(state, "p2")
      [ai_log] = ai_context.action_log
      assert ai_log.private == %{kept_hand_card_names: ["Island", "Grizzly Bears"]}

      [public_log] = SessionState.public_view(state).action_log
      assert public_log.private == %{}
    end

    test "apply_human_action/6 applies only current human legal action IDs and logs replay input" do
      %{scope: scope, request: request} = ready_playtest_table_fixture()
      assert {:ok, state} = Decks.start_playtest_session(scope, request, ready_inputs())

      assert {:ok, state} =
               SessionState.apply_human_action(
                 state,
                 "p1",
                 "keep_hand",
                 state.game.state_hash
               )

      assert length(state.action_log) == 1
      [entry] = state.action_log
      assert entry.player_id == "p1"
      assert entry.action_id == "keep_hand"
      assert entry.action_type == :keep_hand
      assert entry.engine_input == %{}
      assert entry.state_hash_before != entry.state_hash_after

      [log_view] = SessionState.player_view(state, "p1").action_log
      refute Map.has_key?(log_view, :engine_input)
      assert log_view.public == %{result: :applied}
    end

    test "player read model serializes legal action input metadata" do
      %{scope: scope, request: request} = ready_playtest_table_fixture()
      assert {:ok, state} = Decks.start_playtest_session(scope, request, ready_inputs())

      assert {:ok, state} =
               SessionState.apply_human_action(
                 state,
                 "p1",
                 "mulligan",
                 state.game.state_hash
               )

      assert {:ok, state, %{stop_reason: :human_choice, steps: 3}} =
               SessionState.advance_ai_until_human_choice(state)

      assert {:ok, state} =
               SessionState.apply_human_action(
                 state,
                 "p1",
                 "mulligan",
                 state.game.state_hash
               )

      assert [
               %{
                 id: "bottom_hand",
                 input_keys: [:object_ids],
                 inputs: [
                   %{
                     key: :object_ids,
                     kind: :object_ids,
                     required?: true,
                     min: 1,
                     max: 1,
                     options: [],
                     visibility: :controller
                   }
                 ]
               }
             ] = SessionState.player_view(state, "p1").legal_actions
    end

    test "player read model serializes legal action cost metadata" do
      %{scope: scope, request: request} = ready_playtest_table_fixture()
      assert {:ok, state} = Decks.start_playtest_session(scope, request, ready_inputs())

      spell = %Object{
        id: "p1:hand:0",
        card_id: "test-spell",
        owner_id: "p1",
        controller_id: "p1",
        name: "Test Spell",
        zone: :hand,
        metadata: %{castable?: true, mana_cost: "{U}"}
      }

      mana_source = %Object{
        id: "p1:battlefield:0",
        card_id: "test-filter-rock",
        owner_id: "p1",
        controller_id: "p1",
        name: "Test Filter Rock",
        zone: :battlefield,
        metadata: %{
          abilities: [
            %{
              type: :mana_ability,
              timing: :mana,
              cost: %{tap: true, mana: %{generic: 1}, life: 1},
              produces: [%{color: "U", amount: 1}]
            }
          ]
        }
      }

      game =
        state.game
        |> put_in([Access.key!(:setup), :phase], :complete)
        |> put_in([Access.key!(:players), "p1", Access.key!(:zones), Access.key!(:hand)], [
          spell
        ])
        |> put_in(
          [Access.key!(:players), "p1", Access.key!(:zones), Access.key!(:battlefield)],
          [mana_source]
        )
        |> put_in([Access.key!(:mana_pools), "p1"], %ManaPool{blue: 1, colorless: 1})
        |> Map.merge(%{
          active_player_id: "p1",
          priority_player_id: "p1",
          priority_passes: [],
          status: :waiting,
          turn: %{number: 1, phase: :main, step: :precombat_main}
        })
        |> refresh_game_state_hash()

      state = %{state | game: game, status: :waiting}
      legal_actions = SessionState.player_view(state, "p1").legal_actions

      assert %{
               id: "cast:p1:hand:0",
               costs: [
                 %{
                   type: :casting_cost,
                   source_zone: :hand,
                   base: %{blue: 1, generic: 0},
                   additions: [],
                   reductions: [],
                   total: %{blue: 1, generic: 0},
                   payment: :mana_pool,
                   payable?: true
                 }
               ]
             } = Enum.find(legal_actions, &(&1.id == "cast:p1:hand:0"))

      assert %{
               id: "activate_mana:p1:battlefield:0:0",
               costs: [
                 %{
                   type: :activation_cost,
                   object_id: "p1:battlefield:0",
                   ability_index: 0,
                   tap?: true,
                   mana: %{generic: 1, colorless: 0},
                   life: 1,
                   payment: :mana_pool,
                   payable?: true
                 }
               ]
             } = Enum.find(legal_actions, &(&1.id == "activate_mana:p1:battlefield:0:0"))
    end

    test "apply_human_action/6 rejects non-human seats and forged or stale action input" do
      %{scope: scope, request: request} = ready_playtest_table_fixture()
      assert {:ok, state} = Decks.start_playtest_session(scope, request, ready_inputs())

      assert {:error, :not_human_seat} =
               SessionState.apply_human_action(state, "p2", "keep_hand", state.game.state_hash)

      assert {:error, :unknown_human_seat} =
               SessionState.apply_human_action(
                 state,
                 "missing",
                 "keep_hand",
                 state.game.state_hash
               )

      assert {:error, :illegal_action_id} =
               SessionState.apply_human_action(
                 state,
                 "p1",
                 "forged_action",
                 state.game.state_hash
               )

      assert {:error, :stale_game_state} =
               SessionState.apply_human_action(state, "p1", "keep_hand", "stale-state")

      assert {:error, :unexpected_action_args} =
               SessionState.apply_human_action(state, "p1", "keep_hand", state.game.state_hash, %{
                 object_ids: []
               })
    end

    test "apply_human_action/6 stale-marks sessions when selected deck fingerprints change" do
      %{scope: scope, request: request} = ready_playtest_table_fixture()
      assert {:ok, state} = Decks.start_playtest_session(scope, request, ready_inputs())
      stale_deck_id = request.human_deck_id

      stale_fingerprints =
        Map.put(state.session.deck_fingerprints, stale_deck_id, "changed")

      assert {:error, {:stale_selected_decks, [^stale_deck_id]}, stale_state} =
               SessionState.apply_human_action(
                 state,
                 "p1",
                 "keep_hand",
                 state.game.state_hash,
                 %{},
                 deck_fingerprints: stale_fingerprints
               )

      assert stale_state.status == :stale
      assert stale_state.game == state.game
      assert stale_state.action_log == []

      assert {:error, :stale_playtest_session} =
               SessionState.apply_human_action(
                 stale_state,
                 "p1",
                 "keep_hand",
                 stale_state.game.state_hash
               )
    end
  end

  describe "opponent policy" do
    test "chooses only a current legal AI action from the redacted decision context" do
      %{scope: scope, request: request} = ready_playtest_table_fixture()
      assert {:ok, state} = Decks.start_playtest_session(scope, request, ready_inputs())

      assert {:ok, state} =
               SessionState.apply_human_action(state, "p1", "keep_hand", state.game.state_hash)

      assert {:ok, decision} = SessionState.ai_decision(state, "p2")
      assert %OpponentPolicy.Decision{} = decision
      assert {:ok, ai_context} = SessionState.ai_decision_context(state, "p2")

      assert decision.action_id in Enum.map(ai_context.legal_actions, & &1.id)

      assert decision.reason == :keep_opening_hand
      assert decision.input_args == %{}
    end

    test "uses deterministic tie-breaking from seed, seat, and action id" do
      context = %{
        player_id: "p2",
        seed: "policy-seed",
        table: %{players: %{"p2" => %{zones: %{hand: []}}}},
        legal_actions: [
          %{id: "cast:p2:hand:2", player_id: "p2", type: :cast_spell, args: %{}},
          %{id: "cast:p2:hand:1", player_id: "p2", type: :cast_spell, args: %{}}
        ],
        action_log: []
      }

      assert {:ok, first_decision} = OpponentPolicy.choose_action(context)
      assert {:ok, second_decision} = OpponentPolicy.choose_action(context)
      assert first_decision == second_decision
      assert first_decision.action_id in ["cast:p2:hand:1", "cast:p2:hand:2"]
      assert first_decision.reason == :cast_supported_spell
    end

    test "generates legal bottom-hand input from the AI seat's own hand" do
      context = %{
        player_id: "p2",
        seed: "bottom-seed",
        table: %{
          players: %{
            "p1" => %{zones: %{hand_count: 7}},
            "p2" => %{
              zones: %{
                hand: [
                  %{id: "p2:hand:0", name: "Island"},
                  %{"id" => "p2:hand:1", "name" => "Sol Ring"},
                  %{id: "p2:hand:2", name: "Grizzly Bears"}
                ]
              }
            }
          }
        },
        legal_actions: [
          %{
            id: "bottom_hand",
            player_id: "p2",
            type: :bottom_hand,
            args: %{"required_count" => 2}
          },
          %{id: "pass_priority", player_id: "p2", type: :pass_priority, args: %{}}
        ],
        action_log: []
      }

      assert {:ok, decision} = OpponentPolicy.choose_action(context)
      assert decision.action_id == "bottom_hand"
      assert decision.reason == :bottom_opening_hand
      assert length(decision.input_args.object_ids) == 2
      assert Enum.all?(decision.input_args.object_ids, &String.starts_with?(&1, "p2:hand:"))
    end

    test "generates legal reveal-land input from published action options" do
      context = %{
        player_id: "p2",
        seed: "reveal-land-seed",
        table: %{players: %{"p2" => %{zones: %{hand: []}}}},
        legal_actions: [
          %{
            id: "play_land:p2:hand:0",
            player_id: "p2",
            type: :play_land,
            args: %{object_id: "p2:hand:0"},
            inputs: [
              %{
                key: :reveal_card_id,
                kind: :object_id,
                options: [
                  %{id: "p2:hand:3", card_id: "basic-forest"},
                  %{"id" => "p2:hand:1", "card_id" => "basic-island"}
                ]
              }
            ]
          },
          %{id: "pass_priority", player_id: "p2", type: :pass_priority, args: %{}}
        ],
        action_log: []
      }

      assert {:ok, decision} = OpponentPolicy.choose_action(context)
      assert decision.action_id == "play_land:p2:hand:0"
      assert decision.reason == :play_available_land
      assert decision.input_args == %{reveal_card_id: "p2:hand:1"}
    end

    test "defaults optional scry input to keeping the top card" do
      context = %{
        player_id: "p2",
        seed: "scry-seed",
        table: %{players: %{"p2" => %{zones: %{hand: []}}}},
        legal_actions: [
          %{
            id: "pass_priority",
            player_id: "p2",
            type: :pass_priority,
            args: %{},
            input_keys: [:scry_bottom],
            inputs: [
              %{
                key: :scry_bottom,
                kind: :boolean,
                required?: false,
                options: [%{value: false}, %{value: true}]
              }
            ]
          }
        ],
        action_log: []
      }

      assert {:ok, decision} = OpponentPolicy.choose_action(context)
      assert decision.action_id == "pass_priority"
      assert decision.reason == :pass_no_useful_action
      assert decision.input_args == %{}
    end

    test "omits optional shock-land life payment by default" do
      context = %{
        player_id: "p2",
        seed: "shock-land-seed",
        table: %{players: %{"p2" => %{zones: %{hand: []}}}},
        legal_actions: [
          %{
            id: "play_land:p2:hand:0",
            player_id: "p2",
            type: :play_land,
            args: %{object_id: "p2:hand:0"},
            input_keys: [:pay_life],
            inputs: [
              %{
                key: :pay_life,
                kind: :boolean,
                required?: false,
                options: [false, true]
              }
            ]
          },
          %{id: "pass_priority", player_id: "p2", type: :pass_priority, args: %{}}
        ],
        action_log: []
      }

      assert {:ok, decision} = OpponentPolicy.choose_action(context)
      assert decision.action_id == "play_land:p2:hand:0"
      assert decision.reason == :play_available_land
      assert decision.input_args == %{}
    end

    test "chooses a target player from published pass-priority options" do
      context = %{
        player_id: "p2",
        seed: "target-player-seed",
        table: %{players: %{"p2" => %{zones: %{hand: []}}}},
        legal_actions: [
          %{
            id: "pass_priority",
            player_id: "p2",
            type: :pass_priority,
            args: %{},
            input_keys: [:target_player_id],
            inputs: [
              %{
                key: :target_player_id,
                kind: :player,
                required?: true,
                options: [
                  %{id: "p1", label: "p1", graveyard_count: 0},
                  %{id: "p2", label: "p2", graveyard_count: 4},
                  %{id: "p3", label: "p3", graveyard_count: 2},
                  %{id: "p4", label: "p4", graveyard_count: 1}
                ]
              }
            ]
          }
        ],
        action_log: []
      }

      assert {:ok, decision} = OpponentPolicy.choose_action(context)
      assert decision.action_id == "pass_priority"
      assert decision.reason == :pass_with_target_player
      assert decision.input_args == %{target_player_id: "p3"}
    end

    test "falls back to the first legal opponent target when opponent graveyards are empty" do
      context = %{
        player_id: "p2",
        seed: "target-player-empty-graveyards",
        table: %{players: %{"p2" => %{zones: %{hand: []}}}},
        legal_actions: [
          %{
            id: "pass_priority",
            player_id: "p2",
            type: :pass_priority,
            args: %{},
            input_keys: [:target_player_id],
            inputs: [
              %{
                key: :target_player_id,
                kind: :player,
                required?: true,
                options: [
                  %{id: "p1", label: "p1", graveyard_count: 0},
                  %{id: "p2", label: "p2", graveyard_count: 3},
                  %{id: "p3", label: "p3", graveyard_count: 0},
                  %{id: "p4", label: "p4", graveyard_count: 0}
                ]
              }
            ]
          }
        ],
        action_log: []
      }

      assert {:ok, decision} = OpponentPolicy.choose_action(context)
      assert decision.action_id == "pass_priority"
      assert decision.reason == :pass_with_target_player
      assert decision.input_args == %{target_player_id: "p1"}
    end

    test "chooses a target artifact from published activated ability options" do
      context = %{
        player_id: "p2",
        seed: "target-object-seed",
        table: %{players: %{"p2" => %{zones: %{hand: []}}}},
        legal_actions: [
          %{
            id: "activate:p2:battlefield:0:0",
            player_id: "p2",
            type: :activate_ability,
            args: %{object_id: "p2:battlefield:0", ability_index: 0},
            input_keys: [:target_object_id],
            inputs: [
              %{
                key: :target_object_id,
                kind: :object_id,
                required?: true,
                options: [
                  %{id: "p2:battlefield:0", name: "Voltaic Key", tapped?: false},
                  %{id: "p2:battlefield:1", name: "Sol Ring", tapped?: true}
                ]
              }
            ]
          }
        ],
        action_log: []
      }

      assert {:ok, decision} = OpponentPolicy.choose_action(context)
      assert decision.action_id == "activate:p2:battlefield:0:0"
      assert decision.reason == :activate_targeted_ability
      assert decision.input_args == %{target_object_id: "p2:battlefield:1"}
    end

    test "does not choose activated abilities with unsupported required inputs" do
      context = %{
        player_id: "p2",
        seed: "unsupported-activated-input-seed",
        table: %{players: %{"p2" => %{zones: %{hand: []}}}},
        legal_actions: [
          %{
            id: "activate:p2:battlefield:0:0",
            player_id: "p2",
            type: :activate_ability,
            args: %{object_id: "p2:battlefield:0", ability_index: 0},
            input_keys: [:library_card_id],
            inputs: [
              %{
                key: :library_card_id,
                kind: :object_id,
                required?: true,
                options: [
                  %{id: "p2:library:10", name: "Island"},
                  %{id: "p2:library:11", name: "Mountain"}
                ]
              }
            ]
          },
          %{id: "pass_priority", player_id: "p2", type: :pass_priority, args: %{}}
        ],
        action_log: []
      }

      assert {:ok, decision} = OpponentPolicy.choose_action(context)
      assert decision.action_id == "pass_priority"
      assert decision.reason == :pass_no_useful_action
      assert decision.input_args == %{}
    end

    test "chooses the largest published X value for X spell cast inputs" do
      context = %{
        player_id: "p2",
        seed: "x-spell-input-seed",
        table: %{players: %{"p2" => %{zones: %{hand: []}}}},
        legal_actions: [
          %{
            id: "cast:p2:hand:0:target:p2",
            player_id: "p2",
            type: :cast_spell,
            args: %{
              object_id: "p2:hand:0",
              source_zone: :hand,
              targets: [%{id: "p2", type: "player"}]
            },
            input_keys: [:x_value],
            inputs: [
              %{
                key: :x_value,
                kind: :integer,
                required?: true,
                options: [
                  %{value: 0, label: "X = 0"},
                  %{value: 1, label: "X = 1"},
                  %{value: 3, label: "X = 3"}
                ]
              }
            ]
          },
          %{id: "pass_priority", player_id: "p2", type: :pass_priority, args: %{}}
        ],
        action_log: []
      }

      assert {:ok, decision} = OpponentPolicy.choose_action(context)
      assert decision.action_id == "cast:p2:hand:0:target:p2"
      assert decision.reason == :cast_supported_spell
      assert decision.input_args == %{x_value: 3}
    end

    test "rejects raw omniscient game state as policy input" do
      %{scope: scope, request: request} = ready_playtest_table_fixture()
      assert {:ok, state} = Decks.start_playtest_session(scope, request, ready_inputs())

      assert {:error, :raw_game_state_not_allowed} =
               OpponentPolicy.choose_action(%{
                 player_id: "p2",
                 seed: "raw-game",
                 table: state.game,
                 legal_actions: []
               })
    end
  end

  describe "AI advancement loop" do
    test "stops immediately when the next choice belongs to the human seat" do
      %{scope: scope, request: request} = ready_playtest_table_fixture()
      assert {:ok, state} = Decks.start_playtest_session(scope, request, ready_inputs())

      assert {:ok, stopped_state, %{stop_reason: :human_choice, steps: 0}} =
               SessionState.advance_ai_until_human_choice(state)

      assert stopped_state == state
    end

    test "advances AI setup choices until the next human choice and replays to the same hash" do
      %{scope: scope, request: request} = ready_playtest_table_fixture()
      assert {:ok, state} = Decks.start_playtest_session(scope, request, ready_inputs())

      assert {:ok, state} =
               SessionState.apply_human_action(
                 state,
                 "p1",
                 "keep_hand",
                 state.game.state_hash
               )

      assert {:ok, advanced_state, %{stop_reason: :human_choice, steps: 3}} =
               SessionState.advance_ai_until_human_choice(state)

      ai_logs = Enum.filter(advanced_state.action_log, &(&1.public[:actor] == :ai))
      assert Enum.map(ai_logs, & &1.player_id) == ["p2", "p3", "p4"]
      assert Enum.all?(ai_logs, &(&1.public.reason == :keep_opening_hand))

      assert {:ok, replayed_state} =
               SessionState.replay_action_log(advanced_state.session, advanced_state.action_log)

      assert replayed_state.game.state_hash == advanced_state.game.state_hash

      [first_log | rest_logs] = advanced_state.action_log
      tampered_log = %{first_log | state_hash_after: "tampered"}

      assert {:error, {:replay_state_hash_mismatch, 0}} =
               SessionState.replay_action_log(advanced_state.session, [tampered_log | rest_logs])
    end

    test "AI can decline optional reveal-land input and play the land tapped" do
      %{scope: scope, request: request} = ready_playtest_table_fixture()
      assert {:ok, state} = Decks.start_playtest_session(scope, request, ready_inputs())

      snarl = %Object{
        id: "p2:hand:0",
        card_id: "vineglimmer-snarl",
        owner_id: "p2",
        controller_id: "p2",
        name: "Vineglimmer Snarl",
        zone: :hand,
        metadata: %{
          land?: true,
          card_types: ["Land"],
          type_line: "Land",
          effects: [
            %{
              type: :enters_tapped_unless_reveals_land_subtype,
              land_subtypes: ["Forest", "Island"]
            }
          ],
          enters_tapped_unless_reveals_land_subtype: ["Forest", "Island"],
          abilities: [
            %{
              type: :mana_ability,
              timing: :mana,
              cost: %{tap: true},
              produces: [%{color: :choice, choices: ["G", "U"], amount: 1}]
            }
          ]
        }
      }

      game =
        state.game
        |> put_in([Access.key!(:setup), :phase], :complete)
        |> put_in([Access.key!(:players), "p2", Access.key!(:zones), Access.key!(:hand)], [
          snarl
        ])
        |> Map.merge(%{
          active_player_id: "p2",
          priority_player_id: "p2",
          priority_passes: [],
          status: :waiting,
          turn: %{number: 1, phase: :main, step: :precombat_main}
        })
        |> refresh_game_state_hash()

      state = %{state | game: game, status: :waiting}

      assert {:ok, advanced_state, %{stop_reason: :budget_exhausted, steps: 1}} =
               SessionState.advance_ai_until_human_choice(state, max_steps: 1)

      assert [
               %{
                 player_id: "p2",
                 action_id: "play_land:p2:hand:0",
                 action_type: :play_land,
                 engine_input: %{},
                 public: %{actor: :ai, reason: :play_available_land, result: :applied}
               }
             ] = advanced_state.action_log

      assert [%{card_id: "vineglimmer-snarl", tapped?: true}] =
               advanced_state.game.players["p2"].zones.battlefield
    end

    test "AI can pass through an optional scry trigger with the keep-top default" do
      %{scope: scope, request: request} = ready_playtest_table_fixture()
      assert {:ok, state} = Decks.start_playtest_session(scope, request, ready_inputs())

      top_card = %Object{
        id: "p2:library:0",
        card_id: "top-card",
        owner_id: "p2",
        controller_id: "p2",
        name: "Top Card",
        zone: :library,
        metadata: %{card_types: ["Artifact"], type_line: "Artifact"}
      }

      second_card = %Object{
        id: "p2:library:1",
        card_id: "second-card",
        owner_id: "p2",
        controller_id: "p2",
        name: "Second Card",
        zone: :library,
        metadata: %{card_types: ["Artifact"], type_line: "Artifact"}
      }

      stack_item = %StackItem{
        id: "stack:scry",
        type: :triggered_ability,
        controller_id: "p2",
        owner_id: "p2",
        source_object_id: "p2:battlefield:0",
        payload: %{
          card_id: "temple-of-mystery",
          effects: [%{type: :scry, amount: 1}]
        }
      }

      game =
        state.game
        |> put_in([Access.key!(:setup), :phase], :complete)
        |> put_in(
          [Access.key!(:players), "p2", Access.key!(:zones), Access.key!(:library)],
          [top_card, second_card]
        )
        |> Map.merge(%{
          active_player_id: "p1",
          priority_player_id: "p2",
          priority_passes: ["p3", "p4", "p1"],
          stack: [stack_item],
          status: :waiting,
          turn: %{number: 1, phase: :main, step: :precombat_main}
        })
        |> refresh_game_state_hash()

      state = %{state | game: game, status: :waiting}

      assert {:ok, advanced_state, %{stop_reason: :human_choice, steps: 1}} =
               SessionState.advance_ai_until_human_choice(state, max_steps: 3)

      assert [
               %{
                 player_id: "p2",
                 action_id: "pass_priority",
                 action_type: :pass_priority,
                 engine_input: %{},
                 public: %{actor: :ai, reason: :pass_no_useful_action, result: :applied}
               }
             ] = advanced_state.action_log

      assert Enum.map(advanced_state.game.players["p2"].zones.library, & &1.id) == [
               "p2:library:0",
               "p2:library:1"
             ]

      assert advanced_state.game.stack == []

      assert Enum.any?(advanced_state.game.events, fn event ->
               event.type == :capability_effect_applied and
                 event.metadata.effect == :scry and
                 event.metadata.moved_to_bottom? == false and
                 event.metadata.top_card_id == "p2:library:0"
             end)
    end

    test "AI can pass through an optional activated scry ability with the keep-top default" do
      %{scope: scope, request: request} = ready_playtest_table_fixture()
      assert {:ok, state} = Decks.start_playtest_session(scope, request, ready_inputs())

      top_card = %Object{
        id: "p2:library:0",
        card_id: "top-card",
        owner_id: "p2",
        controller_id: "p2",
        name: "Top Card",
        zone: :library,
        metadata: %{card_types: ["Artifact"], type_line: "Artifact"}
      }

      second_card = %Object{
        id: "p2:library:1",
        card_id: "second-card",
        owner_id: "p2",
        controller_id: "p2",
        name: "Second Card",
        zone: :library,
        metadata: %{card_types: ["Artifact"], type_line: "Artifact"}
      }

      stack_item = %StackItem{
        id: "stack:activated-scry",
        type: :activated_ability,
        controller_id: "p2",
        owner_id: "p2",
        source_object_id: "p2:battlefield:0",
        payload: %{
          card_id: "quandrix-campus",
          effects: [%{type: :scry, amount: 1}]
        }
      }

      game =
        state.game
        |> put_in([Access.key!(:setup), :phase], :complete)
        |> put_in(
          [Access.key!(:players), "p2", Access.key!(:zones), Access.key!(:library)],
          [top_card, second_card]
        )
        |> Map.merge(%{
          active_player_id: "p1",
          priority_player_id: "p2",
          priority_passes: ["p3", "p4", "p1"],
          stack: [stack_item],
          status: :waiting,
          turn: %{number: 1, phase: :main, step: :precombat_main}
        })
        |> refresh_game_state_hash()

      state = %{state | game: game, status: :waiting}

      assert {:ok, advanced_state, %{stop_reason: :human_choice, steps: 1}} =
               SessionState.advance_ai_until_human_choice(state, max_steps: 3)

      assert [
               %{
                 player_id: "p2",
                 action_id: "pass_priority",
                 action_type: :pass_priority,
                 engine_input: %{},
                 public: %{actor: :ai, reason: :pass_no_useful_action, result: :applied}
               }
             ] = advanced_state.action_log

      assert Enum.map(advanced_state.game.players["p2"].zones.library, & &1.id) == [
               "p2:library:0",
               "p2:library:1"
             ]

      assert advanced_state.game.stack == []

      assert Enum.any?(advanced_state.game.events, fn event ->
               event.type == :capability_effect_applied and
                 event.metadata.effect == :scry and
                 event.metadata.moved_to_bottom? == false and
                 event.metadata.top_card_id == "p2:library:0"
             end)
    end

    test "AI can pass through a cycling draw ability from hand-zone activation" do
      %{scope: scope, request: request} = ready_playtest_table_fixture()
      assert {:ok, state} = Decks.start_playtest_session(scope, request, ready_inputs())

      drawn_card = %Object{
        id: "p2:library:0",
        card_id: "drawn-card",
        owner_id: "p2",
        controller_id: "p2",
        name: "Drawn Card",
        zone: :library,
        metadata: %{card_types: ["Artifact"], type_line: "Artifact"}
      }

      stack_item = %StackItem{
        id: "stack:cycling-draw",
        type: :activated_ability,
        controller_id: "p2",
        owner_id: "p2",
        source_object_id: "p2:graveyard:0",
        payload: %{
          card_id: "rain-slicked-copse",
          source_zone: :hand,
          effects: [%{type: :draw_cards, amount: 1, recipient: :controller}]
        }
      }

      game =
        state.game
        |> put_in([Access.key!(:setup), :phase], :complete)
        |> put_in([Access.key!(:players), "p2", Access.key!(:zones), Access.key!(:library)], [
          drawn_card
        ])
        |> Map.merge(%{
          active_player_id: "p1",
          priority_player_id: "p2",
          priority_passes: ["p3", "p4", "p1"],
          stack: [stack_item],
          status: :waiting,
          turn: %{number: 1, phase: :main, step: :precombat_main}
        })
        |> refresh_game_state_hash()

      state = %{state | game: game, status: :waiting}

      assert {:ok, advanced_state, %{stop_reason: :human_choice, steps: 1}} =
               SessionState.advance_ai_until_human_choice(state, max_steps: 3)

      assert [
               %{
                 player_id: "p2",
                 action_id: "pass_priority",
                 action_type: :pass_priority,
                 engine_input: %{},
                 public: %{actor: :ai, reason: :pass_no_useful_action, result: :applied}
               }
             ] = advanced_state.action_log

      assert advanced_state.game.stack == []
      assert advanced_state.game.players["p2"].zones.library == []

      assert Enum.any?(
               advanced_state.game.players["p2"].zones.hand,
               &(&1.card_id == "drawn-card")
             )

      assert Enum.any?(advanced_state.game.events, fn event ->
               event.type == :capability_effect_applied and
                 event.metadata.effect == :draw_cards and
                 event.metadata.amount == 1
             end)
    end

    test "AI can choose a target player for a graveyard-exile trigger" do
      %{scope: scope, request: request} = ready_playtest_table_fixture()
      assert {:ok, state} = Decks.start_playtest_session(scope, request, ready_inputs())

      graveyard_card = %Object{
        id: "p3:graveyard:0",
        card_id: "target-graveyard-card",
        owner_id: "p3",
        controller_id: "p3",
        name: "Target Graveyard Card",
        zone: :graveyard,
        metadata: %{card_types: ["Instant"], type_line: "Instant"}
      }

      stack_item = %StackItem{
        id: "stack:bojuka",
        type: :triggered_ability,
        controller_id: "p2",
        owner_id: "p2",
        source_object_id: "p2:battlefield:0",
        payload: %{
          card_id: "bojuka-bog",
          effects: [%{type: :exile_graveyard, target: :player}]
        }
      }

      game =
        state.game
        |> put_in([Access.key!(:setup), :phase], :complete)
        |> put_in(
          [Access.key!(:players), "p3", Access.key!(:zones), Access.key!(:graveyard)],
          [graveyard_card]
        )
        |> Map.merge(%{
          active_player_id: "p1",
          priority_player_id: "p2",
          priority_passes: ["p3", "p4", "p1"],
          stack: [stack_item],
          status: :waiting,
          turn: %{number: 1, phase: :main, step: :precombat_main}
        })
        |> refresh_game_state_hash()

      state = %{state | game: game, status: :waiting}

      assert {:ok, advanced_state, advance_result} =
               SessionState.advance_ai_until_human_choice(state, max_steps: 3)

      assert advance_result.steps >= 1

      assert Enum.any?(advanced_state.action_log, fn log ->
               log.player_id == "p2" and
                 log.action_id == "pass_priority" and
                 log.action_type == :pass_priority and
                 log.engine_input == %{target_player_id: "p3"} and
                 log.public == %{actor: :ai, reason: :pass_with_target_player, result: :applied}
             end)

      assert advanced_state.game.stack == []
      assert advanced_state.game.players["p3"].zones.graveyard == []

      assert [%{card_id: "target-graveyard-card", zone: :exile}] =
               advanced_state.game.players["p3"].zones.exile

      assert Enum.any?(advanced_state.game.events, fn event ->
               event.type == :capability_effect_applied and
                 event.metadata.effect == :exile_graveyard and
                 event.metadata.target_player_id == "p3" and
                 event.metadata.exiled_count == 1
             end)
    end

    test "stops at the explicit AI step budget" do
      %{scope: scope, request: request} = ready_playtest_table_fixture()
      assert {:ok, state} = Decks.start_playtest_session(scope, request, ready_inputs())

      assert {:ok, state} =
               SessionState.apply_human_action(state, "p1", "keep_hand", state.game.state_hash)

      assert {:ok, budget_state, %{stop_reason: :budget_exhausted, steps: 2}} =
               SessionState.advance_ai_until_human_choice(state, max_steps: 2)

      ai_logs = Enum.filter(budget_state.action_log, &(&1.public[:actor] == :ai))
      assert Enum.map(ai_logs, & &1.player_id) == ["p2", "p3"]
    end
  end

  defp playtest_table_fixture do
    scope = user_scope_fixture()

    commander =
      oracle_card_fixture("Test Commander", "Legendary Creature - Human Wizard",
        mana_cost: "{1}{U}",
        cmc: 2,
        color_identity: ["U"]
      )

    catalog_set =
      catalog_set_fixture(%{
        code: "T#{System.unique_integer([:positive])}",
        name: "Playtest Fixture"
      })

    commander_print =
      catalog_print_fixture(%{
        oracle_card: commander,
        catalog_set: catalog_set,
        set_code: catalog_set.code,
        collector_number: "1",
        update_oracle: false
      })

    island = oracle_card_fixture("Island", "Basic Land - Island", cmc: 0)

    island_print =
      catalog_print_fixture(%{
        oracle_card: island,
        catalog_set: catalog_set,
        set_code: catalog_set.code,
        collector_number: "2",
        update_oracle: false
      })

    sol_ring = oracle_card_fixture("Sol Ring", "Artifact", mana_cost: "{1}", cmc: 1)
    sideboard_only = oracle_card_fixture("Sideboard Only", "Artifact", mana_cost: "{2}", cmc: 2)
    maybe_only = oracle_card_fixture("Maybe Only", "Artifact", mana_cost: "{3}", cmc: 3)

    human_deck =
      deck_with_cards(scope, "Human Deck", commander,
        commander_print: commander_print,
        entries: [
          {island, 2, island_print},
          {sol_ring, 1, nil}
        ],
        sideboard: [{sideboard_only, 1, nil}],
        maybeboard: [{maybe_only, 1, nil}]
      )

    opponent_a = deck_with_cards(scope, "Opponent A", commander, entries: [{island, 3, nil}])
    opponent_b = deck_with_cards(scope, "Opponent B", commander, entries: [{sol_ring, 1, nil}])
    opponent_c = deck_with_cards(scope, "Opponent C", commander, entries: [{island, 1, nil}])

    assert {:ok, request} =
             Decks.build_playtest_request(
               scope,
               human_deck.id,
               [opponent_a.id, opponent_b.id, opponent_c.id],
               seed: "playtest-seed",
               policy_settings: %{pace: :normal}
             )

    %{
      scope: scope,
      request: request,
      human_deck: human_deck,
      loaded_decks_by_id: loaded_decks_by_id(scope, request),
      prints: %{commander_print: commander_print, island_print: island_print}
    }
  end

  defp ready_playtest_table_fixture do
    scope = user_scope_fixture()
    ready_playtest_table_fixture_for_scope(scope)
  end

  defp unsupported_playtest_table_fixture do
    scope = user_scope_fixture()

    supported_playtest_table_fixture(scope, "Unsupported Commander",
      oracle_text: "Whenever Unsupported Commander attacks, draw a card."
    )
  end

  defp coverage_playtest_table_fixture do
    scope = user_scope_fixture()

    commander =
      oracle_card_fixture("Political Commander", "Legendary Creature - Human Advisor",
        mana_cost: "{1}{U}",
        cmc: 2,
        oracle_text:
          "Each opponent votes for order or chaos. Goad each creature that attacks you.\nCreatures you control get +1/+1 and have flying.\n{2}, Sacrifice this artifact: Draw a card.",
        color_identity: ["U"],
        power: "2",
        toughness: "2"
      )

    island = oracle_card_fixture("Island", "Basic Land - Island", cmc: 0)

    human_deck =
      deck_with_cards(scope, "Political Human", commander, entries: [{island, 99, nil}])

    opponent_a =
      deck_with_cards(scope, "Political Opponent A", commander, entries: [{island, 99, nil}])

    opponent_b =
      deck_with_cards(scope, "Political Opponent B", commander, entries: [{island, 99, nil}])

    opponent_c =
      deck_with_cards(scope, "Political Opponent C", commander, entries: [{island, 99, nil}])

    assert {:ok, request} =
             Decks.build_playtest_request(
               scope,
               human_deck.id,
               [opponent_a.id, opponent_b.id, opponent_c.id],
               seed: "coverage-seed"
             )

    %{scope: scope, request: request, human_deck: human_deck}
  end

  defp ready_playtest_table_fixture_for_scope(scope) do
    supported_playtest_table_fixture(scope, "Grizzly Bears")
  end

  defp supported_playtest_table_fixture(scope, commander_name, attrs \\ []) do
    commander =
      oracle_card_fixture(
        commander_name,
        "Legendary Creature - Bear",
        Keyword.merge(
          [
            mana_cost: "{1}{U}",
            cmc: 2,
            color_identity: ["U"],
            power: "2",
            toughness: "2"
          ],
          attrs
        )
      )

    island = oracle_card_fixture("Island", "Basic Land - Island", cmc: 0)

    human_deck = deck_with_cards(scope, "Human Ready", commander, entries: [{island, 99, nil}])

    opponent_a =
      deck_with_cards(scope, "Opponent Ready A", commander, entries: [{island, 99, nil}])

    opponent_b =
      deck_with_cards(scope, "Opponent Ready B", commander, entries: [{island, 99, nil}])

    opponent_c =
      deck_with_cards(scope, "Opponent Ready C", commander, entries: [{island, 99, nil}])

    assert {:ok, request} =
             Decks.build_playtest_request(
               scope,
               human_deck.id,
               [opponent_a.id, opponent_b.id, opponent_c.id],
               seed: "ready-seed"
             )

    %{scope: scope, request: request, island: island}
  end

  defp deck_with_cards(scope, name, commander, opts) do
    deck = deck_fixture(scope, name: name, format: "commander")
    commander_print = Keyword.get(opts, :commander_print)

    commander_attrs =
      %{
        oracle_card_id: commander.id,
        role: "commander"
      }
      |> maybe_put_catalog_print_id(commander_print)

    assert {:ok, _commander} = Decks.add_commander(scope, deck, commander_attrs)

    opts
    |> Keyword.get(:entries, [])
    |> Enum.each(&insert_entry(scope, deck, &1, "mainboard"))

    opts
    |> Keyword.get(:sideboard, [])
    |> Enum.each(&insert_entry(scope, deck, &1, "sideboard"))

    opts
    |> Keyword.get(:maybeboard, [])
    |> Enum.each(&insert_entry(scope, deck, &1, "maybeboard"))

    deck
  end

  defp insert_entry(scope, deck, {oracle_card, quantity, catalog_print}, section) do
    attrs =
      %{
        oracle_card_id: oracle_card.id,
        section: section,
        quantity: quantity
      }
      |> maybe_put_catalog_print_id(catalog_print)

    assert {:ok, _entry} = Decks.add_or_update_entry(scope, deck, attrs)
  end

  defp maybe_put_catalog_print_id(attrs, nil), do: attrs

  defp maybe_put_catalog_print_id(attrs, catalog_print) do
    Map.put(attrs, :catalog_print_id, catalog_print.id)
  end

  defp loaded_decks_by_id(scope, request) do
    [request.human_deck_id | request.opponent_deck_ids]
    |> Enum.map(fn deck_id ->
      assert {:ok, deck} = Decks.fetch_deck_with_entries(scope, deck_id)
      {deck.id, deck}
    end)
    |> Map.new()
  end

  defp oracle_card_fixture(name, type_line, opts) do
    payload = %{
      "name" => name,
      "type_line" => type_line,
      "mana_cost" => Keyword.get(opts, :mana_cost),
      "cmc" => Keyword.get(opts, :cmc, 0),
      "oracle_text" => Keyword.get(opts, :oracle_text, ""),
      "color_identity" => Keyword.get(opts, :color_identity, []),
      "power" => Keyword.get(opts, :power),
      "toughness" => Keyword.get(opts, :toughness),
      "legalities" => %{"commander" => "legal"}
    }

    catalog_oracle_card_fixture(%{name: name, payload: payload})
  end

  defp ruleset_fixture do
    %{
      rules_version: "synthetic-rules-v1",
      effective_date: ~D[2026-04-17],
      source_kind: "manual",
      source_uri: "manual",
      source_sha256: String.duplicate("a", 64),
      parser_version: "structural-v1",
      status: "completed",
      rule_count: 1,
      heading_count: 1
    }
  end

  defp banlist_snapshot_fixture do
    %{
      id: Ecto.UUID.generate(),
      format: "commander",
      source_kind: "manual",
      source_uri: "manual",
      source_version: "commander-banlist-v1",
      source_sha256: String.duplicate("b", 64),
      effective_date: ~D[2026-06-02],
      status: "completed",
      entry_count: 1,
      unresolved_entry_count: 0
    }
  end

  defp banlist_entries_fixture do
    [
      %{
        oracle_card_id: Ecto.UUID.generate(),
        source_name: "Test Ban",
        normalized_name: "test ban",
        restriction_kind: "banned",
        condition_text: nil,
        category: nil,
        resolution_status: "resolved",
        resolution_notes: nil
      }
    ]
  end

  defp ready_inputs do
    [
      ruleset: ruleset_fixture(),
      banlist_snapshot: banlist_snapshot_fixture(),
      banlist_entries: [],
      catalog_ready?: true
    ]
  end

  defp table_blocker_codes(%PlaytestReadiness{} = readiness) do
    readiness.blockers
    |> Enum.filter(&(&1.scope == :table))
    |> Enum.map(& &1.code)
  end

  defp collect_mix_shell_info(messages \\ []) do
    receive do
      {:mix_shell, :info, [message]} -> collect_mix_shell_info([message | messages])
      _message -> collect_mix_shell_info(messages)
    after
      0 -> Enum.reverse(messages)
    end
  end

  defp refresh_game_state_hash(%Game{} = game), do: %{game | state_hash: Game.state_hash(game)}

  defp refute_ecto_schema(%{__meta__: %Ecto.Schema.Metadata{}} = schema) do
    flunk("expected no Ecto schemas in playtest session, found #{inspect(schema.__struct__)}")
  end

  defp refute_ecto_schema(%_struct{} = value) do
    value
    |> Map.from_struct()
    |> refute_ecto_schema()
  end

  defp refute_ecto_schema(value) when is_map(value) do
    Enum.each(value, fn {key, child} ->
      refute_ecto_schema(key)
      refute_ecto_schema(child)
    end)
  end

  defp refute_ecto_schema(value) when is_list(value), do: Enum.each(value, &refute_ecto_schema/1)

  defp refute_ecto_schema(value) when is_tuple(value) do
    value
    |> Tuple.to_list()
    |> refute_ecto_schema()
  end

  defp refute_ecto_schema(_value), do: :ok
end
