defmodule Grimoire.Mtg.ContractsTest do
  use ExUnit.Case, async: true

  alias Grimoire.Mtg.Rules.{DeckCommander, Format, RulesetManifest}

  test "Format.commander/0 normalizes to the Commander runtime key" do
    format = Format.commander()

    assert format.player_count == 4
    assert format.starting_life == 40
    assert format.deck_size == 100
    assert Format.normalize!(format) == :commander
    assert Format.normalize!("commander") == :commander
  end

  test "RulesetManifest.from_ruleset/1 carries provenance without rules text" do
    manifest =
      RulesetManifest.from_ruleset(%{
        rules_version: "synthetic-rules",
        effective_date: ~D[2026-04-17],
        source_kind: "url",
        source_uri: "https://example.invalid/rules.txt",
        source_sha256: String.duplicate("a", 64),
        parser_version: "ruleset-parser-v1",
        status: "completed",
        rule_count: 903,
        heading_count: 12
      })

    assert manifest.rules_version == "synthetic-rules"
    assert manifest.rule_count == 903
    refute Map.has_key?(Map.from_struct(manifest), :body)
  end

  test "DeckCommander.new/1 normalizes commander designation input" do
    commander =
      DeckCommander.new(%{
        "oracle_card_id" => "niv",
        "commander_designation_id" => "p1:commander:0",
        "name" => "Niv-Mizzet, Parun",
        "role" => "commander",
        "position" => 0
      })

    assert commander.card_id == "niv"
    assert commander.commander_designation_id == "p1:commander:0"
    assert commander.name == "Niv-Mizzet, Parun"
  end
end
