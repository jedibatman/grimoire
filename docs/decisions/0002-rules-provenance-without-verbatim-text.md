# 0002. Rules Provenance Without Verbatim Text

- Status: Accepted
- Current state: Current
- Date: 2026-06-01
- Current since: 2026-11-25
- Related: [Versioned Rules And Banlist Provenance Without Verbatim Redistribution](../../openspec/specs/mtg-rules-capabilities/spec.md#requirement-versioned-rules-and-banlist-provenance-without-verbatim-redistribution), [migrate-commander-playtesting archive](../../openspec/changes/archive/2026-11-25-migrate-commander-playtesting/design.md)

## Context

Grimoire's rules engine and Commander playtester need the structure of the Magic: The Gathering Comprehensive Rules and the format banlists: rule numbering, hierarchy, headings, and which cards a format restricts. Wizards of the Coast publishes those sources, along with a [Fan Content Policy](https://company.wizards.com/en/legal/fancontentpolicy). Storing or redistributing the full rules text would raise legal and commercial questions that a hobby project has no reason to take on.

## Decision

Grimoire keeps provenance and structure, never the rules text itself:

- Ingestion may read an official source URL or a local file that Git ignores.
- Grimoire persists provenance, digests, structural rule numbers and headings, and parser status, and may persist conformance coverage. It does not store or redistribute comprehensive rule bodies.
- Full official rules text is never committed to the repository or displayed publicly.
- Tests use synthetic fixtures, unless a test deliberately exercises a local ignored input file or a stubbed HTTP response.
- Storing or exposing full verbatim rules text in a durable shared environment requires legal and commercial review first.

## Consequences

- Rules provenance records the declared version and effective date when supplied, the source kind and location, a SHA-256 digest computed from the received source, the parser version, completion state, structural counts, and the ordered numbered hierarchy with per-entry digests. Rule entries keep numbering, parentage, depth, order, and top-level headings, but no rule bodies.
- Banlist provenance records the format, source, version, effective date when supplied, an opaque ingestion fingerprint, completion state, and entry and unresolved counts, and keeps each entry's resolution outcome separate.
- The [versioned provenance requirement](../../openspec/specs/mtg-rules-capabilities/spec.md#requirement-versioned-rules-and-banlist-provenance-without-verbatim-redistribution) defines this behavior. Any rules implementation is bound by the same requirement.
- The rules library parses ruleset structure (`src/backend/Grimoire.GameRules/Provenance`). The `rules-ingest` and `banlist-ingest` commands persist rules and banlist provenance as the linked requirement defines.
- [Decision record 0006](0006-local-rule-text-in-the-app.md), accepted on 2026-12-01, will supersede this record when the `add-mechanic-glossary` change lands. Until then this record describes what the application does.
