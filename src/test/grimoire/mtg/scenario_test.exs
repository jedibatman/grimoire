defmodule Grimoire.Mtg.ScenarioTest do
  use ExUnit.Case, async: true

  alias Grimoire.Mtg.Rules.{
    Action,
    CapabilityBundle,
    CatalogCardSnapshot,
    Scenario,
    SnapshotBundle
  }

  defmodule Snapshot do
    defstruct [:version]
  end

  test "run/1 returns deterministic replay-verified summaries" do
    scenario = %Scenario{
      snapshot_bundle: snapshot_bundle(),
      format: :commander,
      seats: seats(),
      seed: "scenario-seed",
      actions: keep_actions(),
      policy: :scripted,
      metadata: %{name: "opening keep", unsupported_rules: [:combat_shortcuts_not_modeled]}
    }

    assert {:ok, summary} = Scenario.run(scenario)

    assert summary.status == :waiting
    assert summary.action_count == 4
    assert summary.replay_verified?
    assert summary.state_hash == summary.replay_state_hash
    assert summary.versions.engine == "m4-foundation-v1"
    assert summary.versions.capabilities == "scenario-capabilities-v1"
    assert summary.unsupported.card_ids == ["missing-card", "unknown"]
    assert summary.unsupported.missing_card_ids == ["missing-card"]
    assert summary.unsupported.rules == [:combat_shortcuts_not_modeled]
    assert summary.unsupported.catalog_insufficient? == true
    assert summary.players["p1"].hand_count == 7
    assert summary.metadata.name == "opening keep"
  end

  test "run/1 reports failing scripted actions with action identity" do
    scenario = %Scenario{
      snapshot_bundle: snapshot_bundle(),
      format: :commander,
      seats: seats(),
      seed: "scenario-fail",
      actions: [%Action{id: "illegal-draw", player_id: "p1", type: :draw}]
    }

    assert {:error, {:action_failed, "illegal-draw", :setup_phase_open}} = Scenario.run(scenario)
  end

  test "new/1 builds a scenario from attrs" do
    scenario =
      Scenario.new(%{
        snapshot_bundle: snapshot_bundle(),
        format: :commander,
        seats: seats(),
        seed: "builder-seed",
        actions: keep_actions()
      })

    assert scenario.seed == "builder-seed"
    assert {:ok, summary} = Scenario.run(scenario)
    assert summary.replay_verified?
  end

  defp snapshot_bundle do
    supported =
      %CatalogCardSnapshot{
        oracle_card_id: "sol-ring",
        name: "Sol Ring",
        support_status: :unsupported,
        unsupported_reasons: [:capability_not_authored]
      }

    unsupported =
      %CatalogCardSnapshot{
        oracle_card_id: "unknown",
        name: "Unknown Card",
        support_status: :unsupported,
        unsupported_reasons: [:capability_not_authored]
      }

    supported_seat_cards =
      seats()
      |> Enum.flat_map(fn seat ->
        Map.get(seat, :library, []) ++ Map.get(seat, :commanders, [])
      end)
      |> Enum.reject(&(&1 in ["missing-card", "unknown"]))

    %SnapshotBundle{
      ruleset: %Snapshot{version: "rules-v1"},
      banlist: %Snapshot{version: "banlist-v1"},
      catalog: %Snapshot{version: "catalog-v1"},
      capabilities:
        CapabilityBundle.build([supported, unsupported],
          version: "scenario-capabilities-v1",
          initial_capabilities?: true
        )
        |> put_supported_fixture_capabilities(supported_seat_cards)
    }
  end

  defp put_supported_fixture_capabilities(%CapabilityBundle{} = bundle, card_ids) do
    cards_by_oracle_id =
      Enum.reduce(card_ids, bundle.cards_by_oracle_id, fn card_id, cards_by_oracle_id ->
        Map.put(cards_by_oracle_id, card_id, %Grimoire.Mtg.Rules.CardCapability{
          oracle_card_id: card_id,
          name: card_id,
          support_status: :supported
        })
      end)

    %{bundle | cards_by_oracle_id: cards_by_oracle_id}
  end

  defp keep_actions do
    Enum.map(1..4, fn index ->
      %Action{id: "keep-p#{index}", player_id: "p#{index}", type: :keep_hand}
    end)
  end

  defp seats do
    Enum.map(1..4, fn index ->
      %{
        player_id: "p#{index}",
        library: library_for_index(index),
        commanders: ["commander-#{index}"]
      }
    end)
  end

  defp library_for_index(1) do
    ["unknown", "missing-card" | Enum.map(3..8, &"card-1-#{&1}")]
  end

  defp library_for_index(index), do: Enum.map(1..8, &"card-#{index}-#{&1}")
end
