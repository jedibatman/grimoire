# 0006. Local Rule Text In The App

- Status: Accepted
- Current state: Current
- Date: 2026-12-01
- Current since: 2026-12-03
- Reassessed: 2026-12-04, before the repository is made public; the owner reaffirmed the decision.
- Related: [Versioned Rules And Banlist Provenance Without Verbatim Redistribution](../../openspec/specs/mtg-rules-capabilities/spec.md#requirement-versioned-rules-and-banlist-provenance-without-verbatim-redistribution), [Ruleset Persistence And Rules Ingest Command](../../openspec/specs/mtg-rules-capabilities/spec.md#requirement-ruleset-persistence-and-rules-ingest-command), [Rule-Indexed Behavior Tests And Local Rules Anchor Check](../../openspec/specs/mtg-rules-capabilities/spec.md#requirement-rule-indexed-behavior-tests-and-local-rules-anchor-check), [decision record 0002](0002-rules-provenance-without-verbatim-text.md), [add-mechanic-glossary archive](../../openspec/changes/archive/2026-12-03-add-mechanic-glossary/design.md), [decision record 0005](0005-rules-engine-architecture-direction.md), [analyze-rules-engine-architecture area 13](../../openspec/changes/archive/2026-11-27-analyze-rules-engine-architecture/analysis/target-architecture.md#13-testing-at-scale-and-a-local-rules-reference)

## Context

Decision record 0002 keeps the structure of the Magic: The Gathering Comprehensive Rules (rule numbers, hierarchy, top-level headings, and digests) and never the rule text. It sends storing or showing full rule text to a separate review first.

The owner wants to study the game's mechanics inside Grimoire: each keyword ability and keyword action with its rule numbers, the official rule text, what the rules engine supports, and example cards from the catalog. Rule numbers alone do not serve that, and switching to another site for every rule breaks the flow.

Grimoire is a personal app. It is not sold, has no advertising, and charges nobody. The owner is making its Git repository public, and the repository holds no rule text. The owner downloads the rules text by hand in a browser and keeps it in the Git-ignored import directory, as area 13 of the archived rules-engine analysis already describes for the local anchor check. Wizards of the Coast's General Terms bar agents and scripts from reading its sites, so that download stays a manual step.

## Decision

Grimoire may store the Comprehensive Rules text in its own database and show it to the app's signed-in users. The owner accepts this for a personal app that is not monetized, which is the owner's stated reason: "we should be safe so long as we aren't trying to monetize that information."

- **Where the text comes from.** Only `rules-ingest --file`, which reads the owner's local rules file from the Git-ignored import directory, stores rule text, with the ruleset it belongs to. A `--url` ingest stores structure and provenance only. No agent, script, or CI job fetches the rules from Wizards' sites. The owner downloads them by hand.
- **Where rule bodies and examples may live.** In the app's database and in the owner's local, Git-ignored files. Never in the Git repository, test fixtures, logs, command or test output, or documentation examples. A rule body is the text of a numbered rule other than a section or top-level heading and other than a keyword rule's name.
- **Who sees it.** Signed-in users of the app, in the browser only. The versioned bearer API does not serve it, and nothing publishes it outside the app.
- **Tests.** Tests use synthetic rules text only. The explicit local checks may read the owner's local file, and they print rule numbers, counts, digests, and identifiers, never rule text.
- **What carries over from 0002.** Versioned provenance for rules and banlist sources: source kind and location, the SHA-256 of the received source, the parser version, completion state, counts, the numbered hierarchy, and per-entry digests. Banlist provenance is unchanged.
- **What may be committed.** Rule numbers, as the capability taxonomy already holds; section and top-level rule headings, which the stored ruleset structure already holds; and keyword-rule names, which are the mechanic names and mostly already appear in the catalog's keyword data. That includes a table mapping catalog keyword forms (such as one landwalk form) to the mechanic name they belong to.

**Alternatives considered.**
- *Keep 0002 and show rule numbers only.* The glossary would then point elsewhere for every rule, which is the problem the owner wants solved.
- *Link to an external rules website per rule.* It depends on a third party's page structure and still sends the reader away.
- *Commit the rules text so CI can test against it.* It would put the text in the repository, which this record still rules out.

## Consequences

- The main-spec requirement "Versioned Rules And Banlist Provenance Without Verbatim Redistribution" keeps its name and is rewritten to allow rule text stored from a local file and to say what may be committed, and "Ruleset Persistence And Rules Ingest Command" stores that text. The name still fits: the text is stored locally and never redistributed. The `add-mechanic-glossary` change carries both edits and the glossary that uses the text.
- Stored rule text sits in a new table beside the existing ruleset tables, so `migrate` creates it without altering any existing table.
- Rulesets ingested before the change, and rulesets fetched by URL, hold no text. The owner ingests the local file to fill it in.
- Decision record 0005 says any local rules reference holds numbers, structure, and digests under 0002, and that rule text needs a new decision. This record is that decision. Whether the card rules overlay shows rule text is that overlay change's own choice.
- This record supersedes 0002.
- Reassessed 2026-12-04, before the repository is made public. The owner reaffirmed the decision: rule text lives only in the app's database and the owner's Git-ignored files, so publishing the repository publishes none of it, and the app's audience and terms do not change.

## Reassessment Trigger

Revisit this decision before either of these happens: the app is opened to the public, or the app is monetized in any way.
