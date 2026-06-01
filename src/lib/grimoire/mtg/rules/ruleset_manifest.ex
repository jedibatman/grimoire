defmodule Grimoire.Mtg.Rules.RulesetManifest do
  @moduledoc """
  Immutable ruleset provenance consumed by simulation snapshots.

  The manifest intentionally stores version and structural provenance only. It
  does not carry or redistribute comprehensive rules text.
  """

  @enforce_keys [:rules_version, :source_sha256, :parser_version]
  defstruct [
    :rules_version,
    :effective_date,
    :source_kind,
    :source_uri,
    :source_sha256,
    :parser_version,
    status: "completed",
    rule_count: 0,
    heading_count: 0
  ]

  @doc """
  Builds a manifest from a persisted ruleset-like map.
  """
  def from_ruleset(ruleset) when is_map(ruleset) do
    %__MODULE__{
      rules_version: Map.fetch!(ruleset, :rules_version),
      effective_date: Map.get(ruleset, :effective_date),
      source_kind: Map.get(ruleset, :source_kind),
      source_uri: Map.get(ruleset, :source_uri),
      source_sha256: Map.fetch!(ruleset, :source_sha256),
      parser_version: Map.fetch!(ruleset, :parser_version),
      status: Map.get(ruleset, :status, "completed"),
      rule_count: Map.get(ruleset, :rule_count, 0),
      heading_count: Map.get(ruleset, :heading_count, 0)
    }
  end
end
