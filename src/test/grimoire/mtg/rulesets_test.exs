defmodule Grimoire.Mtg.RulesetsTest do
  use Grimoire.DataCase

  alias Grimoire.Mtg
  alias Grimoire.Mtg.Ruleset
  alias Grimoire.Repo

  @rules_fixture """
  100. General
  100.1. These synthetic rules exist only for tests.
  100.1a A synthetic subrule keeps hierarchy parseable.
  903. Commander
  903.1. A synthetic Commander rule keeps format coverage traceable.
  """

  test "ingest_ruleset_from_file/2 stores provenance and structural entries without rule bodies" do
    path = temp_rules_file!(@rules_fixture)

    assert {:ok, ruleset} =
             Mtg.ingest_ruleset_from_file(path,
               rules_version: "synthetic-2026-04-17",
               effective_date: ~D[2026-04-17]
             )

    assert ruleset.status == "completed"
    assert ruleset.source_kind == "file"
    assert ruleset.source_uri == path
    assert ruleset.rules_version == "synthetic-2026-04-17"
    assert ruleset.rule_count == 5
    assert ruleset.heading_count == 2
    assert is_binary(ruleset.source_sha256)
    assert is_binary(ruleset.parser_version)

    entries = Mtg.list_rule_entries(ruleset)

    assert Enum.map(entries, & &1.number) == ["100", "100.1", "100.1a", "903", "903.1"]
    assert Enum.map(entries, & &1.parent_number) == [nil, "100", "100.1", nil, "903"]
    assert Enum.map(entries, & &1.title) == ["General", nil, nil, "Commander", nil]
    assert Enum.all?(entries, &is_binary(&1.entry_digest))
  end

  test "ingest_ruleset_from_file/2 computes source digest instead of trusting caller input" do
    path = temp_rules_file!(@rules_fixture)

    assert {:ok, ruleset} =
             Mtg.ingest_ruleset_from_file(path,
               rules_version: "synthetic-digest",
               source_sha256: String.duplicate("0", 64)
             )

    refute ruleset.source_sha256 == String.duplicate("0", 64)
    assert ruleset.source_sha256 == sha256(@rules_fixture)
  end

  test "ingest_ruleset_from_url/2 stores URL provenance through an offline Bypass source" do
    bypass = Bypass.open()

    Bypass.expect_once(bypass, "GET", "/MagicCompRules.txt", fn conn ->
      conn
      |> Plug.Conn.put_resp_content_type("text/plain")
      |> Plug.Conn.resp(200, @rules_fixture)
    end)

    url = "http://127.0.0.1:#{bypass.port}/MagicCompRules.txt"

    assert {:ok, ruleset} =
             Mtg.ingest_ruleset_from_url(url,
               rules_version: "synthetic-url",
               effective_date: ~D[2026-04-17]
             )

    assert ruleset.source_kind == "url"
    assert ruleset.source_uri == url
    assert ruleset.rule_count == 5
  end

  test "ingest_ruleset_from_file/2 records failed provenance for non-rules input" do
    path = temp_rules_file!("not a rules document")

    assert {:error, :no_rule_entries} =
             Mtg.ingest_ruleset_from_file(path, rules_version: "invalid-rules")

    failed_ruleset = Repo.get_by!(Ruleset, rules_version: "invalid-rules")
    assert failed_ruleset.status == "failed"
    assert failed_ruleset.rule_count == 0
    assert failed_ruleset.error_summary == "no_rule_entries"
    refute Mtg.latest_ruleset()
  end

  defp temp_rules_file!(body) do
    path = Path.join(System.tmp_dir!(), "grimoire-ruleset-#{System.unique_integer()}.txt")
    File.write!(path, body)
    path
  end

  defp sha256(value) do
    :crypto.hash(:sha256, value)
    |> Base.encode16(case: :lower)
  end
end
