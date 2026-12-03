## MODIFIED Requirements

### Requirement: Versioned Rules And Banlist Provenance Without Verbatim Redistribution
The system SHALL retain versioned provenance for ingested rules and format-banlist sources. Rules provenance SHALL include the declared rules version and effective date when supplied, source kind and location, a SHA-256 digest computed from the received source rather than trusted caller input, parser version, completion state, structural counts, and ordered numbered hierarchy with per-entry digests. Persisted rule entries SHALL contain structural numbering, parentage, depth, order, and top-level headings. Rule text SHALL be stored only in the application's database, as the "Ruleset Persistence And Rules Ingest Command" requirement defines, and only from a local file that `rules-ingest --file` read; a source fetched with `--url` SHALL store no rule text. Rule bodies and examples MUST NOT be committed to the repository, placed in a test fixture, or written to a log, command output, or diagnostic event, and tests SHALL use synthetic rule bodies and examples. A rule body is the stored text of any numbered rule other than a section or top-level rule heading and other than a keyword rule's name, together with its continuation lines. Rule numbers, section and top-level rule headings, and keyword-rule names (the text of rules `701.N` and `702.N` with `N` of 2 or more, which are the mechanic names) MAY be committed, logged, and printed. The application SHALL serve stored rule text only to signed-in users on browser-session routes and MUST NOT serve it through the versioned bearer API. The repository's scripts, tests, and CI jobs MUST NOT fetch a rules source from a remote host; tests of `--url` use a local stub. A source that contains no structural rule entries SHALL retain failed provenance, SHALL store no rule text, and SHALL NOT become the latest completed ruleset.

Banlist provenance SHALL include format, source kind and location, source version, effective date when supplied, an opaque current-ingestion fingerprint computed from the implementation's versioned source inputs, completion state, entry counts, and unresolved counts. This baseline SHALL NOT treat that fingerprint as a portable semantic digest or define cross-language canonical bytes for it. Each entry SHALL separately retain its restriction and conditional context while distinguishing the resolution outcomes for resolved card concepts, unresolved names, ambiguous local matches, and category restrictions. Selection of the latest completed format snapshot SHALL prefer the latest effective dated snapshot over an undated snapshot. Completed undated snapshots SHALL currently be ordered by second-truncated ingestion time; the current contract has no deterministic final tie-breaker for snapshots ingested within the same second.

#### Scenario: A rules source is ingested successfully
- **WHEN** a local-file rules source contains numbered structural entries
- **THEN** the system records computed source and entry digests, parser/version provenance, ordered hierarchy and headings, and each stored entry's rule text in the application's database, and writes no rule body or example to any log or command output

#### Scenario: A rules source is fetched by URL
- **WHEN** a successful HTTP rules source contains numbered structural entries
- **THEN** the system records provenance, hierarchy, headings, and digests as for a local file, and stores no rule text

#### Scenario: A source has no structural rules
- **WHEN** a readable rules source contains no numbered rule entries
- **THEN** the system records failed provenance with zero structural counts, stores no rule text, and excludes that record from latest-completed selection

#### Scenario: Banlist names have different resolution outcomes
- **WHEN** a versioned format snapshot contains a unique local card name, a missing name, a duplicate local name, a category restriction, or a conditional restriction
- **THEN** each entry records its resolved, unresolved, ambiguous, or category outcome without guessing a card identity and separately preserves any conditional restriction context

#### Scenario: Banlist source provenance changes while entries remain the same
- **WHEN** otherwise identical entries are ingested with a different source version or effective date
- **THEN** the system records a distinct opaque ingestion fingerprint and selects the later effective-dated completed snapshot when the dates differ

#### Scenario: Completed undated banlists have different ingestion seconds
- **WHEN** two completed undated snapshots for the same format have distinct second-truncated ingestion times
- **THEN** latest selection prefers the snapshot with the later ingestion time

#### Scenario: Completed undated banlists share an ingestion second
- **WHEN** multiple completed undated snapshots for the same format have the same second-truncated ingestion time
- **THEN** the current latest-snapshot contract does not guarantee which tied record is selected

### Requirement: Ruleset Persistence And Rules Ingest Command
The `Playtesting` feature SHALL own the `mtg_rulesets`, `mtg_rule_entries`, and `mtg_rule_texts` tables and a `rules-ingest` runtime mode that runs as a one-shot writer. The command MUST accept either `--file <name>`, confined to the server-local import directory by the catalog import path rules, or `--url <https-url>`, fetched over HTTPS only with a 30-second timeout and a 10 MiB response limit, plus optional `--rules-version` and `--effective-date`; an absent rules version MUST fall back to the source SHA-256. It MUST parse the source with the rules library's pure ruleset structure parser, version `structural-v2`, and store, in one transaction, the provenance (source kind, source URI, the SHA-256 of the received body, parser version, status, counts, and a bounded error summary), the structural entries, and, for a `--file` source only, one rule text row per stored entry. A `--url` source MUST store no rule text row.

An entry's text MUST be the trimmed remainder of its numbered line after the rule number and an optional period, followed, each after one line feed, by its continuation lines: the trimmed, non-blank unnumbered lines that follow that numbered line up to the next numbered line and do not begin with `Example:`. Its examples MUST be the trimmed unnumbered lines in the same span that begin with `Example:`, in source order. Unnumbered lines before the first stored numbered line are not part of any rule and MUST NOT be stored. When the source has a numbered line whose number contains a period, every line after the last such line is not part of any rule and MUST NOT be stored, so that last subrule carries no continuation line or example; when it has none, no line is cut. When the source has a numbered line whose number contains a period and the number of its first numbered line occurs again before the first such line, every line before that second occurrence is a table of contents and MUST be skipped; otherwise no line is skipped. After that, when a rule number occurs more than once, only its first remaining occurrence, with that occurrence's examples, MUST be stored, so the rule body wins over a table of contents and over later numbered lines such as the senses of an end-of-file glossary. A text or example that PostgreSQL cannot store MUST make the source fail as an unstorable entry does.

A source with no structural entry MUST store failed provenance and no text. A source whose SHA-256 and parser version already exist MUST be refused, with one exception: a `--file` source whose SHA-256 and parser version match a completed ruleset that has no rule text row MUST add that ruleset's text rows, one per stored entry, in one transaction, change no other row, and exit `0`; when a concurrent ingest has already added them, the unique violation on `(ruleset_id, number)` MUST end the command as a duplicate, exit `2`, with no row added. A source stored under an earlier parser version MAY be ingested again and becomes a new ruleset. The command MUST exit `0` when the ruleset is completed, `1` when failed provenance is stored, `2` on an input, validation, or duplicate error, and `3` when the database guard refuses the database or the `rules` or `rules_text` shape is unavailable, and MUST NOT log the body, any rule text, or a URL query. Readiness MUST use only the latest completed ruleset and MUST NOT depend on whether it has stored text.

#### Scenario: Ingest a rules file
- **WHEN** the operator runs `rules-ingest --file` on a valid comprehensive rules text in the import directory
- **THEN** one completed ruleset with its structural entries, source digest, and one text row per entry is stored, nothing the command prints contains rule text, and the command exits `0`

#### Scenario: Attach examples to their rule
- **WHEN** a synthetic source has a numbered line followed by a blank line and two lines that begin with `Example:` before the next numbered line
- **THEN** that entry's text row holds the numbered line's text and the two examples in order, and the blank line is stored nowhere

#### Scenario: Keep a continuation line with its rule
- **WHEN** a synthetic source has a numbered subrule followed by an unnumbered line that does not begin with `Example:`, then an example, before the next numbered line
- **THEN** that entry's text is the numbered line's text, a line feed, and the unnumbered line, and its examples hold only the example

#### Scenario: Drop lines after the last subrule
- **WHEN** a synthetic source has unnumbered lines after its last numbered subrule
- **THEN** none of them is stored as text, continuation, or example of any rule

#### Scenario: Skip a table of contents
- **WHEN** a synthetic source opens with a table of contents that lists section and top-level rule numbers before the rules repeat them with their subrules
- **THEN** exactly one entry and one text row are stored for each repeated number, both from the rules body, with the body line's order position, and no table of contents line is stored

#### Scenario: Ignore numbered senses after the rules
- **WHEN** a synthetic source ends with a glossary whose definitions are numbered `1.` and `2.`
- **THEN** the entries and text rows for 1 and 2 come from the rules body, and the glossary lines are stored nowhere

#### Scenario: Read a source without a table of contents
- **WHEN** a synthetic source starts directly with its first rule and later has a numbered glossary sense that repeats that rule's number
- **THEN** no line before the first rule is skipped, and the rule's entry comes from its first occurrence

#### Scenario: Fetch rules by URL
- **WHEN** the operator runs `rules-ingest --url` against a local stub that serves a valid synthetic rules text
- **THEN** one completed ruleset with its structural entries and no text row is stored, and the command exits `0`

#### Scenario: Add text to a ruleset fetched by URL
- **WHEN** the operator runs `rules-ingest --file` on a file whose bytes equal those of a completed ruleset fetched by URL under the same parser version
- **THEN** that ruleset gains one text row per entry, no new ruleset is stored, no other row changes, and the command exits `0`

#### Scenario: Read a source with no subrule
- **WHEN** a synthetic source holds only top-level numbered lines, none of whose numbers contains a period
- **THEN** no line is skipped as a table of contents or cut after a last subrule, and each numbered line is stored from its first occurrence

#### Scenario: Two ingests fill in the same text
- **WHEN** two `rules-ingest --file` runs of the same bytes try to add text to the same text-less ruleset at once
- **THEN** one adds the text rows and exits `0`, and the other exits `2` as a duplicate and adds no row

#### Scenario: Re-ingest a source stored by the previous parser
- **WHEN** the operator ingests a file whose SHA-256 matches a ruleset stored under `structural-v1`
- **THEN** a new completed ruleset under `structural-v2` with text rows is stored, the earlier ruleset is kept unchanged, and the command exits `0`

#### Scenario: Ingest an unparseable source
- **WHEN** the source has no structural rule entry
- **THEN** failed provenance with a bounded error summary and no text row is stored, readiness still reports the latest completed ruleset or its absence, and the command exits `1`

#### Scenario: Ingest without the rules text shape
- **WHEN** `rules-ingest` runs while the `rules_text` shape row is missing or names another version
- **THEN** the command exits `3` and writes nothing

#### Scenario: Name a file outside the import directory
- **WHEN** `--file` names a path that escapes the import directory
- **THEN** the command exits `2` and writes nothing

#### Scenario: Fetch rules over plain HTTP or past the size limit
- **WHEN** `--url` names an `http` URL, or an HTTPS response exceeds 10 MiB or 30 seconds
- **THEN** the command exits `2` and writes nothing

#### Scenario: Ingest the same rules source twice
- **WHEN** the operator ingests a source whose SHA-256 and parser version match a stored ruleset that is failed or already has text rows, or ingests it by URL
- **THEN** the command exits `2` and no row is added

## ADDED Requirements

### Requirement: Keyword Alias Table And Local Glossary Drift Check
The glossary's mechanics SHALL be derived from the loaded rules edition, as "Mechanic Glossary Read Model" defines, and not from a committed list of mechanics. The rules library SHALL publish one committed keyword alias table that maps a catalog keyword name to the name of the keyword rule it is a form of, for the catalog keywords that are forms of a mechanic rather than its name, such as one landwalk or typecycling form. The table SHALL hold no rule number and no rule text. Its keys MUST be unique, a key MUST NOT equal its own target, and a target MUST NOT also be a key, each under keyword equality. Two keyword names are equal under keyword equality when, after both are lowercased with .NET's `ToLowerInvariant`, they are ordinally equal. This is the lowering the Oracle compiler already applies to catalog keywords. Every comparison of catalog keywords, alias keys and targets, keyword-table entries, and mechanic names in this requirement and in "Mechanic Glossary Read Model" MUST use keyword equality, never an exact-case comparison. Ability words SHALL NOT be alias keys or targets.

A default-run test SHALL fail, naming the key, when the alias table breaks those rules or names a key that equals no keyword any card of the committed catalog seed lists.

An explicit local drift check, which the default test run and the repository validation run skip, SHALL read a local Comprehensive Rules text file under the same file rules as the local rules anchor check and apply the glossary's derivation to it. It SHALL fail when an alias target names no keyword rule of that edition, when a keyword-table entry of the Oracle compiler resolves to no mechanic of that edition directly or through the alias table, or when two keyword rules share a normalized name. It SHALL report, without failing, each keyword of the committed catalog seed that resolves to no mechanic as a candidate alias of a mechanic when, after the same lowercasing, the keyword contains the mechanic's name, or the keyword and the name end with the same run of at least four characters that is shorter than the name. It SHALL report the two kinds of candidate in separate groups, and candidates never fail the check. Its output is limited to rule numbers, mechanic identifiers, capability identifiers, catalog keyword names from the committed seed, counts, digests, the edition date the owner gives, and fixed status messages. With no file it SHALL report itself skipped and never passed. It MUST NOT fetch any source.

#### Scenario: An alias points at another alias
- **WHEN** the alias table maps one catalog keyword to a name that is itself an alias key
- **THEN** the default-run alias test fails and names both keys

#### Scenario: An alias key is not a catalog keyword
- **WHEN** the alias table holds a key that no card of the committed seed lists as a keyword
- **THEN** the default-run alias test fails and names the key

#### Scenario: The compiler recognizes a keyword the edition lacks
- **WHEN** the explicit drift check reads a local edition in which a keyword-table entry resolves to no mechanic
- **THEN** it fails, names the keyword, and prints no rule text

#### Scenario: A seed keyword looks like a missing alias
- **WHEN** one committed seed keyword resolves to no mechanic but contains a synthetic mechanic's name inside a longer word, and another shares only the last four letters of a second mechanic's name
- **THEN** the drift check reports the first in the containment group and the second in the shared-ending group, without failing

#### Scenario: No local edition is supplied
- **WHEN** the explicit drift check runs without a local rules file
- **THEN** it reports itself skipped, not passed

### Requirement: Mechanic Glossary Read Model
The rules library SHALL compute the glossary as pure, deterministic functions of the stored entries and text of the latest completed ruleset, the keyword alias table, the Oracle compiler's keyword table, and the capability presence and capability rule anchors it is given. The application SHALL attach the keyword coverage counts, which it reads through the catalog's mechanic support contract, to the computed model; the library does not count cards. The application SHALL serve that model to signed-in users on browser-session routes only, and SHALL read the latest completed ruleset with the same selection that readiness uses.

- **Rules state.** `available` when the latest completed ruleset has stored text; `no_text` when it has none, as for a ruleset stored before text was stored; `no_ruleset` when there is no completed ruleset; and `unavailable` when the `rules` or `rules_text` shape is not available. Only `available` yields mechanics; every other state yields an empty glossary that names the state.
- **Mechanics.** The keyword rules of an edition are its rules numbered `701.N` or `702.N` with `N` of 2 or more. Each keyword rule is one mechanic: kind `keyword_action` under 701 and `keyword_ability` under 702; name the first line of the rule's text, trimmed, with one trailing period removed; and normalized name that name lowercased with `ToLowerInvariant`. Ability words are not mechanics. When two keyword rules share a normalized name, only the first in source order is a mechanic.
- **Identifier.** The normalized name with every run of characters other than ASCII letters and digits replaced by one hyphen and leading and trailing hyphens removed. When two mechanics would share an identifier, the later in source order gets its rule number appended with its periods replaced by hyphens. Identifiers are stable across editions while a mechanic's name is.
- **Catalog keywords.** The mechanic's name, plus every alias key whose target equals its name under keyword equality.
- **Rule text.** A mechanic's rules SHALL be its keyword rule and every stored rule beneath it, in source order, each with its number, depth relative to the keyword rule, text including continuation lines, and examples.
- **Capabilities.** The union, in taxonomy order, of the capabilities that the compiler's keyword table lists for an entry equal to any of the mechanic's catalog keywords under keyword equality, the capabilities of every production that declares one of those keywords, and the taxonomy capabilities with a rule anchor equal to a number among the mechanic's rules.
- **Parser recognition.** From the Oracle compiler's grammar, under keyword equality with the mechanic's catalog keywords: `lowerable` when a lowerable keyword-table entry names one of them or a production declares one of them among the catalog keywords its wording accounts for; `recognized` when a keyword-table entry names one of them and neither of those holds; and `catalog_only` otherwise, when only the grammar's generic keyword node, which carries no capability, would read it.
- **Engine status.** From the capability presence the catalog's mechanic support contract publishes: `implemented` when the mechanic has at least one capability and every one is present; `partial` when some are present; `no_capability_needed` when it has no capability and its parser recognition is `lowerable`, because the compiler reads it without any engine capability; and `not_implemented` otherwise. Engine status describes the mechanic, never grants any card support, and MUST NOT change a card's support tier, a capability bundle, readiness, or any game.
- **Coverage.** From the same contract's keyword coverage: the number of distinct Oracle cards legal or restricted in Commander whose keyword list holds a keyword equal to any of the mechanic's catalog keywords under keyword equality, and how many of them count as covered, or none while that data is unavailable.
- **Search.** A query, trimmed, of at most 100 Unicode code points, matches a mechanic by its name or a catalog keyword, as a substring after both are lowercased with `ToLowerInvariant`; by rule number, when the query has the form of a rule number and equals the mechanic's keyword rule number, an ancestor of it, or a number among its rules; or by rule text, as a substring, after the same lowercasing, of a text or example among its rules. Each match SHALL name the first of `name`, `keyword`, `rule_number`, and `rule_text` that applies. Matches SHALL be ordered by that kind in the same order, then exact name before name prefix before other name matches, then by name lowercased with `ToLowerInvariant` and compared ordinally. Without a query, mechanics SHALL be ordered by name the same way.

#### Scenario: No rules edition has been ingested
- **WHEN** the glossary is read while no completed ruleset exists
- **THEN** it holds no mechanics and its rules state is `no_ruleset`

#### Scenario: The latest edition was stored without text
- **WHEN** the latest completed ruleset was stored under `structural-v1`
- **THEN** the rules state is `no_text` and the glossary holds no mechanics

#### Scenario: Mechanics come from a synthetic edition
- **WHEN** a synthetic edition has keyword rules under 701 and 702, one with two subrules and an example beneath it, and general rules 701.1 and 702.1
- **THEN** each keyword rule is one mechanic of the matching kind, the general rules are not mechanics, and the mechanic with subrules lists its keyword rule and both subrules in source order with the example attached

#### Scenario: A form of a mechanic is an alias
- **WHEN** the alias table maps two landwalk forms to a synthetic edition's landwalk rule name
- **THEN** that mechanic's catalog keywords are its name and both forms, and its coverage counts a card that holds both forms once

#### Scenario: Capabilities come from the keyword table and the taxonomy
- **WHEN** the keyword table lists two capabilities for a mechanic's keyword, and a third taxonomy capability has an anchor on one of its subrules
- **THEN** the mechanic lists all three, and its engine status is `partial` when exactly one of them is present

#### Scenario: Recognition comes from the grammar
- **WHEN** one synthetic mechanic's keyword is declared only by a production, a second's is a keyword-table entry that is not lowerable, a third's is a lowerable keyword-table entry with no capability, and a fourth's appears only in a card's catalog keyword list
- **THEN** their parser recognition is `lowerable`, `recognized`, `lowerable`, and `catalog_only`, the first lists the production's capabilities, and the third's engine status is `no_capability_needed`

#### Scenario: Keyword casing differs between sources
- **WHEN** a synthetic edition names a mechanic with capitalized words, the keyword table holds the same name in lowercase, and a Commander-legal card lists it with only its first letter capitalized
- **THEN** the mechanic gets the keyword table's capabilities and parser recognition, and its coverage counts that card

#### Scenario: A mechanic is renumbered between editions
- **WHEN** two synthetic editions give a mechanic the same name under different rule numbers
- **THEN** its identifier is the same in both

#### Scenario: Coverage data is unavailable
- **WHEN** the card rules support data is unavailable
- **THEN** every mechanic's coverage is absent, its engine status still comes from capability presence, and the rest of the glossary is served

#### Scenario: Search by rule number
- **WHEN** a user searches for a subrule number of a mechanic
- **THEN** that mechanic matches with the match kind `rule_number`

#### Scenario: Search by rule text
- **WHEN** a user searches for a word that appears only in one mechanic's synthetic rule text
- **THEN** that mechanic matches with the match kind `rule_text`, after every name and keyword match
