defmodule Grimoire.Mtg.BanlistsTest do
  use Grimoire.DataCase

  import Grimoire.CatalogFixtures

  alias Grimoire.Mtg

  test "ingest_banlist_snapshot/2 stores resolved, unresolved, category, and conditional entries" do
    flash = catalog_oracle_card_fixture(%{name: "Flash"})

    lutri =
      catalog_oracle_card_fixture(%{
        name: "Lutri, the Spellchaser",
        payload: %{
          "name" => "Lutri, the Spellchaser",
          "type_line" => "Legendary Creature — Elemental Otter",
          "oracle_text" => "Companion",
          "color_identity" => ["U", "R"]
        }
      })

    assert {:ok, snapshot} =
             Mtg.ingest_banlist_snapshot(
               [
                 format: "commander",
                 source_kind: "manual",
                 source_uri: "fixture://commander-banlist",
                 source_version: "synthetic-2026-04-17",
                 effective_date: ~D[2026-04-17]
               ],
               [
                 %{source_name: "Flash", restriction_kind: "banned"},
                 %{source_name: "Missing Relic", restriction_kind: "banned"},
                 %{
                   source_name: "Lutri, the Spellchaser",
                   restriction_kind: "companion_only",
                   condition_text: "Banned as companion."
                 },
                 %{
                   source_name: "Conspiracy cards",
                   restriction_kind: "category",
                   category: "conspiracy"
                 }
               ]
             )

    assert snapshot.status == "completed"
    assert snapshot.format == "commander"
    assert snapshot.entry_count == 4
    assert snapshot.unresolved_entry_count == 1
    assert is_binary(snapshot.source_sha256)

    entries = Mtg.list_banlist_entries(snapshot)
    flash_entry = Enum.find(entries, &(&1.source_name == "Flash"))
    missing_entry = Enum.find(entries, &(&1.source_name == "Missing Relic"))
    lutri_entry = Enum.find(entries, &(&1.source_name == "Lutri, the Spellchaser"))
    category_entry = Enum.find(entries, &(&1.source_name == "Conspiracy cards"))

    assert flash_entry.resolution_status == "resolved"
    assert flash_entry.oracle_card_id == flash.id

    assert missing_entry.resolution_status == "unresolved"
    assert is_nil(missing_entry.oracle_card_id)

    assert lutri_entry.resolution_status == "resolved"
    assert lutri_entry.restriction_kind == "companion_only"
    assert lutri_entry.condition_text == "Banned as companion."
    assert lutri_entry.oracle_card_id == lutri.id

    assert category_entry.resolution_status == "category"
    assert category_entry.category == "conspiracy"
    assert is_nil(category_entry.oracle_card_id)
  end

  test "ingest_banlist_snapshot/2 marks duplicate local names as ambiguous" do
    catalog_oracle_card_fixture(%{name: "Echoing Test"})
    catalog_oracle_card_fixture(%{name: "Echoing Test"})

    assert {:ok, snapshot} =
             Mtg.ingest_banlist_snapshot(
               [
                 format: "commander",
                 source_kind: "manual",
                 source_uri: "fixture://ambiguous",
                 source_version: "synthetic-ambiguous"
               ],
               [%{source_name: "Echoing Test", restriction_kind: "banned"}]
             )

    [entry] = Mtg.list_banlist_entries(snapshot)
    assert entry.resolution_status == "ambiguous"
    assert is_nil(entry.oracle_card_id)
    assert snapshot.unresolved_entry_count == 1
  end

  test "ingest_banlist_snapshot/2 versions identical entries by source version and date" do
    entries = [%{source_name: "Missing Relic", restriction_kind: "banned"}]

    assert {:ok, older_snapshot} =
             Mtg.ingest_banlist_snapshot(
               [
                 format: "commander",
                 source_kind: "manual",
                 source_uri: "fixture://same-entries",
                 source_version: "2026-04-17",
                 effective_date: ~D[2026-04-17],
                 source_body: "same source"
               ],
               entries
             )

    assert {:ok, newer_snapshot} =
             Mtg.ingest_banlist_snapshot(
               [
                 format: "commander",
                 source_kind: "manual",
                 source_uri: "fixture://same-entries",
                 source_version: "2026-05-01",
                 effective_date: ~D[2026-05-01],
                 source_body: "same source"
               ],
               entries
             )

    assert older_snapshot.source_sha256 != newer_snapshot.source_sha256
    assert Mtg.latest_banlist_snapshot("commander").id == newer_snapshot.id
  end

  test "ingest_banlist_snapshot/2 ignores caller digests that would collapse versions" do
    entries = [%{source_name: "Missing Relic", restriction_kind: "banned"}]

    assert {:ok, first_snapshot} =
             Mtg.ingest_banlist_snapshot(
               [
                 format: "commander",
                 source_kind: "manual",
                 source_uri: "fixture://caller-digest",
                 source_version: "2026-04-17",
                 effective_date: ~D[2026-04-17],
                 source_sha256: "caller-supplied-same-digest"
               ],
               entries
             )

    assert {:ok, second_snapshot} =
             Mtg.ingest_banlist_snapshot(
               [
                 format: "commander",
                 source_kind: "manual",
                 source_uri: "fixture://caller-digest",
                 source_version: "2026-05-01",
                 effective_date: ~D[2026-05-01],
                 source_sha256: "caller-supplied-same-digest"
               ],
               entries
             )

    assert first_snapshot.source_sha256 != "caller-supplied-same-digest"
    assert first_snapshot.source_sha256 != second_snapshot.source_sha256
  end

  test "latest_banlist_snapshot/1 prefers dated snapshots over undated snapshots" do
    entries = [%{source_name: "Missing Relic", restriction_kind: "banned"}]

    assert {:ok, _undated_snapshot} =
             Mtg.ingest_banlist_snapshot(
               [
                 format: "commander",
                 source_kind: "manual",
                 source_uri: "fixture://undated",
                 source_version: "undated"
               ],
               entries
             )

    assert {:ok, dated_snapshot} =
             Mtg.ingest_banlist_snapshot(
               [
                 format: "commander",
                 source_kind: "manual",
                 source_uri: "fixture://dated",
                 source_version: "dated",
                 effective_date: ~D[2026-04-17]
               ],
               entries
             )

    assert Mtg.latest_banlist_snapshot("commander").id == dated_snapshot.id
  end
end
