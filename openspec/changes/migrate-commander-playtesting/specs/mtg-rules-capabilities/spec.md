## ADDED Requirements

### Requirement: Ruleset Persistence And Rules Ingest Command
The `Playtesting` feature SHALL own the `mtg_rulesets` and `mtg_rule_entries` tables and a `rules-ingest` runtime mode that runs as a one-shot writer. The command MUST accept either `--file <name>`, confined to the server-local import directory by the catalog import path rules, or `--url <https-url>`, fetched over HTTPS only with a 30-second timeout and a 10 MiB response limit, plus optional `--rules-version` and `--effective-date`; an absent rules version MUST fall back to the source SHA-256. It MUST parse the source with the rules library's pure ruleset structure parser and store, in one transaction, the provenance (source kind, source URI, the SHA-256 of the received body, parser version, status, counts, and a bounded error summary) and the structural entries only. It MUST NOT store rule body text. A source with no structural entry MUST store failed provenance. A source whose SHA-256 and parser version already exist MUST be refused. The command MUST exit `0` when the ruleset is completed, `1` when failed provenance is stored, `2` on an input, validation, or duplicate error, and `3` when the feature is unavailable, and MUST NOT log the body or a URL query. Readiness MUST use only the latest completed ruleset.

#### Scenario: Ingest a rules file
- **WHEN** the operator runs `rules-ingest --file` on a valid comprehensive rules text in the import directory
- **THEN** one completed ruleset with its structural entries and source digest is stored, no rule body is stored, and the command exits `0`

#### Scenario: Ingest an unparseable source
- **WHEN** the source has no structural rule entry
- **THEN** failed provenance with a bounded error summary is stored, readiness still reports the latest completed ruleset or its absence, and the command exits `1`

#### Scenario: Name a file outside the import directory
- **WHEN** `--file` names a path that escapes the import directory
- **THEN** the command exits `2` and writes nothing

#### Scenario: Fetch rules over plain HTTP or past the size limit
- **WHEN** `--url` names an `http` URL, or an HTTPS response exceeds 10 MiB or 30 seconds
- **THEN** the command exits `2` and writes nothing

#### Scenario: Ingest the same rules source twice
- **WHEN** the operator ingests a source whose SHA-256 and parser version match a stored ruleset
- **THEN** the command exits `2` and no row is added

### Requirement: Banlist Ingestion Command
The `Playtesting` feature SHALL provide a `banlist-ingest` runtime mode that runs as a one-shot writer over a JSON file in the `banlist-snapshot-v1` format, read from the server-local import directory: `format`, optional `sourceKind` and `sourceUri` (each defaulting to `manual`), optional `sourceVersion`, `effectiveDate`, and `sourceBody`, and `entries` of `sourceName` and optional `restrictionKind` (defaulting to `banned`), `conditionText`, and `category`. A stored snapshot without a source version MUST store its fingerprint as the version, and `sourceBody` MUST NOT be stored. It MUST normalize each name by trimming, case-folding, and collapsing Unicode whitespace, and resolve it against Magic Scryfall Oracle card names through a published Catalog lookup: one match is `resolved`, none is `unresolved`, several are `ambiguous`, and a category entry is never resolved. It MUST compute the snapshot counts first and insert the snapshot and its entries once, in one transaction. Its source fingerprint MUST be an opaque SHA-256 over key-sorted canonical UTF-8 JSON of exactly these inputs: the source version (the empty string when absent), the effective date as an ISO 8601 date or null, the source body or null, and the entries as supplied, in file order. The format, source kind, and source URI MUST NOT be inputs. A source whose format and fingerprint already exist MUST be refused. Writes MUST require the deck and catalog shapes as well as the rules shape. The command MUST exit `0` when stored, `2` on invalid input or a duplicate, and `3` when the feature is unavailable.

#### Scenario: Ingest a banlist
- **WHEN** the operator runs `banlist-ingest` on a valid file with resolvable, unknown, ambiguous, and category entries
- **THEN** one snapshot with correct counts is stored, each entry has its resolution status, and the command exits `0`

#### Scenario: Ingest the same source twice
- **WHEN** the operator ingests a file whose format and fingerprint match a stored snapshot
- **THEN** the command exits `2` and no row is added

#### Scenario: Change only the source URI
- **WHEN** the operator ingests a file whose format, source version, effective date, source body, and entries match a stored snapshot but whose source URI differs
- **THEN** the fingerprint is the same, the command exits `2`, and no row is added

#### Scenario: Show unresolved entries in readiness
- **WHEN** the latest completed Commander snapshot has an unresolved or ambiguous entry
- **THEN** playtest readiness reports the banlist table blocker that "Four-Seat Same-Rules Readiness-Gated Table" requires

### Requirement: Capability Coverage Commands
A read-only `playtest-coverage` runtime mode SHALL produce both coverage reports of "Regeneratable Deterministic Capability Coverage Inventory". Selected-table mode MUST take `--user-email`, `--human-deck-id`, and exactly three `--opponent-deck-id`, derive its seed from those identifiers with the rules library's domain-tagged canonical hash, and run the same readiness and coverage assembly as a start. Catalog mode MUST take `--commander-catalog` and read every Oracle card whose stored Commander legality is legal through a published Catalog contract, in one consistent snapshot, ordered by case-folded name and then identifier, with the facts as stored. Grouping, ordering, and counts MUST come from the rules library. Without `--json` the command MUST print a compact summary; with `--json` the container MUST print the report JSON to standard output and the operator wrapper MUST write it to the named host path. The command MUST NOT write any database row or container file.

#### Scenario: Report a selected table
- **WHEN** the operator runs selected-table mode twice for the same four owned Commander decks
- **THEN** both reports carry the same counts, groups, fingerprints, and versions, they match the readiness report a start would build for that table, and no table's row count changes

#### Scenario: Report the Commander catalog
- **WHEN** the operator runs catalog mode with `--json`
- **THEN** the wrapper writes a report whose groups and counts equal the rules library's grouping of the fixture catalog's Commander-legal cards, and the container writes no file
