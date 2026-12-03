# mtg-rules-capabilities Specification

## Purpose
TBD - created by archiving change baseline-grimoire-current-capabilities. Update Purpose after archive.
## Requirements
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

### Requirement: Pure Snapshot-Bound Deterministic Kernel Contracts
Rules execution SHALL consume an immutable bundle of ruleset, banlist, normalized catalog, and executable-capability snapshots and SHALL not depend on a mutable repository, application configuration, clock, or external service while a game is running. Application-built playtest bundles SHALL carry the engine, randomization, and component versions supplied by the adapter, and every bundle SHALL produce a deterministic opaque digest for its exact values under the recorded engine contract. Given the same bundle, normalized format, seats, seed, and action trace, the kernel SHALL produce the same initial zones, stable legal-action order, events, event hashes, full-state concurrency/replay hash, and resulting game state. These hashes are opaque engine-contract identifiers; this baseline does not define a cross-language wire serialization for them.

Viewer projections SHALL preserve hidden information boundaries: a player MAY see that player's hand but not library contents, opponents and public viewers SHALL receive hand and library counts rather than their contents, and public zones SHALL remain visible. An omniscient projection MAY expose all zones only as a trusted diagnostic view. Public and player projections MAY carry the opaque full-state and event hashes but SHALL NOT disclose hidden zone contents through those projections. The rules kernel SHALL own the projection and redaction semantics of its viewer selectors, treat viewer selection as a trusted redaction input, and SHALL NOT treat the selector itself as authentication proof. Mapping an authenticated application identity to a player seat SHALL remain the responsibility of the playtest/session boundary before it invokes the kernel.

#### Scenario: The same immutable inputs are executed twice
- **WHEN** two games use the same snapshot bundle, format, seats, seed, and ordered actions
- **THEN** their deterministic zones, legal-action ordering, events, event hashes, state hash, and final state are equivalent

#### Scenario: The kernel receives a game-projection selector
- **WHEN** the trusted selector identifies a public viewer, a participating player, or an opponent
- **THEN** the kernel applies that selector's redaction semantics while retaining public state, counts, and deterministic trace identifiers without authenticating or assigning the viewer to a seat

#### Scenario: A replay uses different snapshot inputs
- **WHEN** a replay's recorded snapshot digest does not match the supplied immutable bundle
- **THEN** replay stops with an explicit snapshot-mismatch outcome before applying the trace

### Requirement: Safe Current-Legal-Action Application And Deterministic Gameplay Foundation
The kernel SHALL publish stable current legal-action identifiers together with declared caller-input keys and typed input metadata describing the intended values for each action. The application boundary SHALL map an authenticated identity to a seat before invocation. An untrusted request presented to the kernel MUST identify the acting player, use a matching player viewer selector, carry the current opaque full-state concurrency hash published with the projection, select an identifier from the player's current legal-action set, and supply only declared caller-input keys. The kernel SHALL reject actor/viewer mismatches, stale state hashes, forged or no-longer-legal action identifiers, duplicate or unexpected keys, and attempts to override engine-bound action identity or arguments. Typed input metadata describes intended values; the enforced untrusted boundary in this requirement is limited to actor/viewer alignment, state hash, current action identity, declared keys, and engine-bound arguments.

The current Commander foundation SHALL require exactly four distinct seats and SHALL deterministically model only its implemented setup and action foundation: opening hands and mulligans, turn and APNAP priority, the stack, land and mana use, casting and commander tax, schema-validated abilities/effects and targets, attachments and derived modifiers, selected state-based actions, and the implemented combat transitions. Untrusted and session-facing mutation SHALL operate only through published current legal actions and validated capability shapes. Trusted kernel and replay contracts MAY apply preconstructed actions or invoke direct transition functions without treating those calls as authorization boundaries. None of these contracts SHALL imply comprehensive Magic rules or card coverage.

#### Scenario: An authorized player applies a current legal action
- **WHEN** the mapped player submits a published legal-action identifier, the matching viewer selector and current state hash, and declared inputs whose values follow the published metadata
- **THEN** the kernel applies that action and returns the next immutable state with updated deterministic state and event hashes

#### Scenario: A caller submits stale or forged action data
- **WHEN** the actor and player selector do not match, the state hash is stale, the action identifier is not currently legal, or caller input overrides engine-bound arguments or supplies duplicate or undeclared keys
- **THEN** the kernel rejects the request with the corresponding actor, stale-state, illegal-action, or unexpected-input outcome and does not apply it

#### Scenario: A trusted action trace is replayed
- **WHEN** a complete trace from game creation was produced for the same format, seats, seed, and snapshot digest
- **THEN** replay applies the ordered actions and reaches the same state hash and event-hash sequence or stops at the first explicit action failure

#### Scenario: Trusted engine code invokes a direct transition
- **WHEN** trusted kernel or replay code supplies a preconstructed action or calls an implemented transition outside the session-facing legal-action boundary
- **THEN** the kernel applies its direct contract without treating that call as caller authorization or proof that the transition was in a published legal-action set

### Requirement: Explicit Partial Conformance And Unsupported Behavior
The system SHALL NOT infer executable support from Oracle text classification, a parse alone, a production or family label, successful replay of unrelated actions, historical coverage status, or the presence of a card in a selected deck. A card SHALL be marked supported only when its normalized facts compile to a current executable capability whose published ability/effect shape validates and the support manifest grants it under "Validated Compiled Capability Grants". No capability SHALL be authored for a card by its name. Missing catalog facts, cards the manifest does not list, lists for other facts, or lists below `covered`, an unavailable manifest, and invalid or partial capability shapes SHALL remain explicitly unsupported with machine-readable reasons. A `supported` capability SHALL mean only that the card's compiled shape passed the current executable gate and its tier evidence; it SHALL NOT claim complete Oracle-text or comprehensive Magic conformance.

Coverage classification SHALL remain non-executable diagnostic data: detecting a mechanic requirement MUST NOT change card support. Deterministic scenario summaries SHALL identify unsupported and missing card IDs, caller-declared unsupported rules, snapshot/component versions, and catalog insufficiency. Published runtime blockers SHALL produce explicit error, deferred, or unsupported outcomes instead of silently approximating unimplemented behavior. Current explicit boundaries include the Commander zone-replacement choice for a destroy, sweep, exile, or counter effect, more than one blocker assigned to an attacker, single-target-only target requirements, and mana costs with hybrid, Phyrexian, or snow symbols; schema-recognized no-maximum-hand-size metadata is retained but does not currently enforce a hand-size rule.

#### Scenario: Classification detects mechanics in unsupported card text
- **WHEN** normalized card facts match one or more capability-requirement classifiers
- **THEN** the system reports deterministic requirement codes, categories, confidence, and source evidence while leaving the card unsupported

#### Scenario: A scenario includes missing or unsupported capability data
- **WHEN** a seat references a card absent from the capability bundle or marked unsupported, or the scenario declares an unsupported rule
- **THEN** the deterministic summary lists the missing and unsupported identifiers and rules and marks catalog insufficiency when applicable without claiming full conformance

#### Scenario: A supported effect requires a Commander zone-replacement choice
- **WHEN** a current destroy, exile, counter, or sweep transition would move a commander and the replacement choice is not modeled
- **THEN** the system returns or records the explicit commander-replacement blocker instead of choosing a destination or applying an approximation

#### Scenario: Combat assigns multiple blockers to one attacker
- **WHEN** a declaration assigns more than one blocker to the same attacker
- **THEN** the current kernel rejects the declaration as explicitly unsupported

#### Scenario: A card parses completely but lacks coverage
- **WHEN** a card's compilation is Complete but its manifest row records `not_supported`, for example because its cost holds a hybrid symbol the engine cannot pay
- **THEN** the bundle marks it unsupported with the not-covered reason and grants no capability

### Requirement: Regeneratable Deterministic Capability Coverage Inventory
The system SHALL regenerate coverage from current normalized inputs for either a selected four-deck Commander table or the current Commander-legal catalog. Catalog coverage SHALL report supported and unsupported counts. Selected-table coverage SHALL report its unsupported-card count. Both modes SHALL report unsupported card identities and deterministic mechanic-requirement groups containing code, category, confidence, card-type counts, support-status counts, and stably ordered card summaries; evidence sources SHALL remain attached to the individual classified requirements from which those groups are derived. Selected-table coverage SHALL also record its deck, session, and snapshot fingerprints, component versions, and AI-policy version. Catalog coverage SHALL record one capability version computed over the grants of every card it covered. The current command derives coverage counts/readiness and fingerprint/version fields from sequential independent loads without equality revalidation, so those fields are diagnostic provenance rather than an atomic binding during concurrent source mutation.

Coverage output SHALL be diagnostic only: generating or serializing it MUST NOT mutate card support, readiness, decks, catalog data, or rules state. Every report MUST derive its current counts and identifiers from normalized inputs rather than substituting fixed totals or local identifiers; for unchanged selected-table inputs, the recorded results and fingerprints MUST remain coherent. A catalog-mode `complete` result SHALL mean only that the currently queried Commander-legal rows have no unsupported capability records; it SHALL NOT prove catalog readiness, a complete Commander card universe, or comprehensive rules conformance.

The repository SHALL also keep committed compilation inventories: the support manifest of "Card Support Tiers From Parser And Engine Coverage" for the committed catalog seed, a second one for the playtest walk fixture cards, and a third for the browser playtest fixture cards, all regenerated from committed files without a running stack. Their regeneration SHALL report the counts by outcome and tier; the reason codes, productions, and capabilities that block the most cards; and the rows changed against the committed manifest. Regenerating them is diagnostic in the same way: the regeneration itself MUST NOT change any card's support, which changes only when a committed manifest changes.

#### Scenario: Selected-table coverage is regenerated from unchanged inputs
- **WHEN** the same normalized selected table, support manifest, and deterministic build inputs are used
- **THEN** the semantic counts, ordering, groups, unsupported identities, component versions, and selected-table fingerprints are equivalent

#### Scenario: Catalog coverage is regenerated from unchanged inputs
- **WHEN** the same currently queried Commander-legal rows, support manifest, and deterministic build inputs are used
- **THEN** the semantic counts, ordering, groups, unsupported identities, and capability version are equivalent without requiring a catalog-data fingerprint

#### Scenario: Selected decks change
- **WHEN** selected-table coverage is regenerated against a different normalized selected deck set
- **THEN** the report reflects the new counts and selected-table fingerprints without treating historical counts as support requirements or changing any support decision

#### Scenario: Queried catalog rows change
- **WHEN** catalog coverage is regenerated against a different set of currently queried Commander-legal rows
- **THEN** the report reflects the new counts, ordering, groups, and unsupported identities without claiming a catalog-data fingerprint or changing any support decision

#### Scenario: The queried catalog rows are all supported
- **WHEN** catalog-mode coverage finds no unsupported capability among the Commander-legal rows currently present
- **THEN** it may label that row set complete while remaining diagnostic and making no claim that the catalog or Commander rules universe is complete

#### Scenario: The compilation inventory is regenerated from unchanged files
- **WHEN** a support manifest is regenerated twice from the same committed source cards, grammar, and evidence
- **THEN** both runs write byte-identical manifests and report the same counts and blockers

### Requirement: Canonical State Hash And Seeded Shuffle
The target rules library SHALL compute every hash under the hash format `canonical-json-sha256-v1`: lowercase hexadecimal SHA-256 of the canonical UTF-8 JSON encoding of an array whose first element is a domain tag and whose remaining elements are the hashed values. The canonical encoding SHALL contain no insignificant whitespace. It SHALL write a record's fields in that record's fixed declared order, and the entries of a keyed collection or a caller-supplied map in ordinal order of their string keys; a map with a duplicate key, at any depth, SHALL be refused when it is built. It SHALL write integers as signed 64-bit decimal text without leading zeros or an exponent, and SHALL have no floating-point form. It SHALL escape only the quotation mark, the reverse solidus, and the characters U+0000 to U+001F, and write every other character as UTF-8. It SHALL write an instant as UTC text in the form `yyyy-MM-ddTHH:mm:ss.fffffffZ` and a date as `yyyy-MM-dd`. A string that is not valid UTF-16 SHALL be refused rather than replaced. The library's own domain tags SHALL be `state`, `event`, `bundle`, `shuffle`, and `rank`, and a caller-supplied domain tag SHALL NOT reuse them.

The state hash SHALL be a pure function of the current game state, excluding its snapshot bundle and seats. Every transition that changes the state SHALL therefore change the hash, and two states with equal canonical encodings SHALL have equal hashes. The event history SHALL enter the state hash as its event count and a running chain: the chain starts as 32 zero bytes, and each new value is the SHA-256 of the previous chain value's raw 32 bytes followed by the new event hash's raw 32 bytes, not their hexadecimal text. The library MAY memoize a state's hash on its immutable value, and a memoized hash SHALL equal a fresh computation.

The library's shuffle, `sha256-rank-v1`, SHALL order a library's objects by ascending rank, breaking a tie by ordinal object identifier. An object's rank is the SHA-256 of the canonical `shuffle` array of the game seed, the shuffle scope, the player identifier, and the object identifier. The scope SHALL be `setup` at game creation, `mulligan:<n>` for a player's nth mulligan, and `search:<stack item identifier>` for a library search. A seed SHALL be any non-empty string. The library SHALL publish, for callers, a hash function that takes a caller domain tag and values that may be text, integers, booleans, null, lists, or string-keyed maps nested to any depth, and a seeded rank function under the `rank` domain over the same values. Callers SHALL treat every hash as an opaque identifier.

#### Scenario: Encode the pinned sample values
- **WHEN** the library encodes the pinned sample values: strings that need escaping, non-ASCII text, negative and boundary integers, null, nested lists, a keyed collection whose keys sort differently by ordinal and by culture, a map of lists of maps, an instant with a non-UTC offset, and a date
- **THEN** its canonical bytes and hashes equal the pinned vectors

#### Scenario: A state-based loss finishes the game
- **WHEN** a state-based check makes the last opponent lose, and finishing the game changes only its status
- **THEN** the state hash changes at that step, and an untrusted request that carries the earlier hash is rejected as stale

#### Scenario: A caller builds a map with a duplicate nested key
- **WHEN** a caller builds a value whose map, at any depth, has two entries with the same key
- **THEN** the library refuses the value and no hash is produced from it

#### Scenario: A memoized hash is compared with a fresh one
- **WHEN** a state's hash has been memoized and the same state is copied and hashed again
- **THEN** both hashes are equal

#### Scenario: Two instants name the same moment with different offsets
- **WHEN** two otherwise equal values hold instants for the same moment with different UTC offsets
- **THEN** their canonical bytes and hashes are equal

#### Scenario: A library is shuffled
- **WHEN** a game is created, a player takes a mulligan, or a search shuffles a library, with a given seed
- **THEN** the library's order is ascending rank for that site's scope, player, and objects, and the pinned shuffle vector reproduces its recorded order

#### Scenario: A caller hashes under a reserved domain tag
- **WHEN** a caller asks the library to hash a value under `state`, `event`, `bundle`, `shuffle`, or `rank`
- **THEN** the library refuses and produces no hash

### Requirement: Behavioral Test Specification
The target rules library's behavior SHALL be specified by its own tests, not by recorded outputs of another implementation. Tests SHALL be named after the behavior they check and SHALL build game states through the library's typed state model. Together they SHALL cover setup and mulligans, turns and priority, the stack, mana and costs, lands, casting and commander tax, activation, resolution and targets, attachments and modifiers, triggers, state-based actions, combat, the untrusted boundary, viewer projections, replay, scenarios, the capability layer, Oracle-text compilation, and the ruleset structure parser.

Determinism SHALL be proven as properties over at least 32 seeds, each driving a seeded walker that chooses legal actions and their inputs by seeded rank:

- the same seed and actions produce equal canonical state, events, and hashes;
- replaying a walk's log of action identifiers, caller arguments, and expected state hashes through the untrusted path reproduces every logged hash and the live game's event hashes;
- a memoized state hash equals a fresh computation;
- every listed legal action, with inputs chosen from its published options, applies without an error, apart from reviewed exceptions recorded in the test;
- forged action identifiers, stale state hashes, and mismatched viewers are rejected.

A small set of pinned format vectors SHALL fix the canonical bytes and hashes of sample values, one shuffle order, one seeded rank, and one event chain. No pinned value SHALL depend on rules behavior.

Every grammar production and characteristic rule SHALL name one or more capabilities from the committed taxonomy whose behavior it lowers to, and SHALL have two kinds of support evidence. Its goldens are committed cases, each mapping a text, or for a characteristic rule a set of card facts, to its expected tree or records, with at least one near miss that it must not accept. Its engine template cases play its lowered records in the engine and declare the rule numbers of the rule anchors of each of those capabilities through the rule attribute of "Rule-Indexed Behavior Tests And Local Rules Anchor Check". The one exemption is a production that lowers only to records on the closed metadata-only list of "Oracle Text Compilation To Closed Capabilities": its case SHALL declare each record's own rule instead of the anchors of the capability it waits for, and SHALL show the record is retained without changing any legal action, or any event other than `game_started`'s snapshot digest. The anchor check SHALL apply the exemption to no other production. The same case code SHALL run as tests and in the support-manifest regeneration, so the manifest's tiers come from the cases the tests run. Each Complete card's generated smoke scenario SHALL be derived from its lowered records by a fixed probe for each record kind, never written by hand. A change that adds a production or characteristic rule SHALL record, in its evidence, an independent review of a sample of the Commander-legal cards that use it, with each sampled card's tree and round trip and a verdict. The sample is every such card when there are at most 25. Otherwise it is up to 25 Complete cards and up to 10 other cards, each chosen by seeded rank over Oracle IDs with the production identifier as the seed, plus every matched staple and milestone-deck card. A misread found in the sample SHALL be fixed, and the sample redrawn, before the change archives.

Each card at tier `verified` SHALL have a hand-written Verified case that asserts its behavior from its own expectations, never from its tree, and pins each face's text digest and tree digest and the card's records digest of "Card Support Tiers From Parser And Engine Coverage". The same case code SHALL run as tests and in the support-manifest regeneration. A change that alters a pinned value SHALL fail that card's case until the case and its pins are updated in the same change. Every card of the playtest walk fixture SHALL be `verified`.

#### Scenario: The same seed and actions run twice
- **WHEN** two games are created from the same bundle, format, seats, and seed, and the walker applies the same actions to both
- **THEN** their canonical states, events, event hashes, and state hashes are equal

#### Scenario: A walk is replayed
- **WHEN** a walk's log of action identifiers, caller arguments, and expected state hashes is replayed from game creation through the untrusted path
- **THEN** every application is accepted with its logged hash, and the replay reaches the live game's state hash and event-hash sequence

#### Scenario: Every listed legal action is applied
- **WHEN** at a walk step each listed legal action is applied to the current state with inputs chosen from its published options
- **THEN** each applies without an error unless the test's reviewed exception list names it

#### Scenario: A forged or stale request reaches the boundary
- **WHEN** at a walk checkpoint a request carries an action identifier that is not listed, the previous state's hash, or another seat's viewer
- **THEN** the library rejects it as an illegal action, a stale state, or an unauthorized viewer, and the state is unchanged

#### Scenario: A rules change alters behavior
- **WHEN** a change alters what a rule does
- **THEN** no pinned vector fails because of it, and the behavior tests that describe the rule are updated in the same change

#### Scenario: A production's golden no longer matches
- **WHEN** a grammar change makes a production produce a different tree for one of its golden texts, or accept its near miss
- **THEN** that production's golden test fails until the golden is reviewed and regenerated in the same change

#### Scenario: A production is added
- **WHEN** a change adds a grammar production
- **THEN** it adds that production's goldens and rule-indexed engine template cases, and its evidence records the reviewed sample with a verdict for each sampled card

#### Scenario: A grammar change alters a walk card
- **WHEN** a grammar change alters the tree or lowered records of a card in the playtest walk fixture
- **THEN** that card's Verified case fails until its pins and assertions are updated in the same change

#### Scenario: A walk card has no Verified case
- **WHEN** a card in the playtest walk fixture has no registered Verified case
- **THEN** the Verified coverage test fails and names the card

### Requirement: Target Replay And Kernel Contract Versioning
The target rules library SHALL bind every replay to the digest of its snapshot bundle, which carries the engine version and the shuffle algorithm. It SHALL verify that digest before applying any recorded action. Replay MUST apply the recorded actions in order through the trusted contract and stop at the first failing action, reporting its error code and zero-based index. The library SHALL publish its hash format, engine version, shuffle algorithm, and capability schema version as one queryable contract. A change to the canonical encoding rules SHALL publish a new hash format identifier and update the pinned format vectors in the same change. A change to rules behavior or to the state model, including a record field added, removed, or renamed, SHALL change the engine version without changing the hash format.

The capability bundle version SHALL be `capabilities-` followed by the lowercase hexadecimal canonical hash, under the caller domain tag `capability-content`, of the bundle's capabilities by card, its unsupported card identities, and each supported card's tier. It SHALL NOT include the build time, the parser version, or the grammar digest, so a grammar or manifest change changes a bundle's version only when it changes that bundle's records, unsupported identities, or tiers. The library SHALL publish the version function so a caller that builds a card set in batches can compute one version over the whole set. No caller SHALL hard-code a capability bundle version; a check of a recorded version SHALL check its form.

#### Scenario: Replay with the matching bundle
- **WHEN** a recorded replay is applied to the bundle whose digest it records
- **THEN** the library reaches the final state hash and event-hash sequence of the game that produced it

#### Scenario: Replay with a different bundle
- **WHEN** a recorded replay names a digest that differs from the supplied bundle's digest
- **THEN** the library returns the snapshot-mismatch outcome and applies no action

#### Scenario: Replay reaches a failing action
- **WHEN** a recorded action is not applicable at its position in the trace
- **THEN** replay stops at that action and reports its index and error code without applying later actions

#### Scenario: A replay was recorded under another engine version
- **WHEN** a replay recorded with a bundle built under an earlier engine version is applied to a bundle built under the current one
- **THEN** the digests differ and replay returns the snapshot-mismatch outcome instead of replaying under different rules

#### Scenario: A canonical-form change is made
- **WHEN** a change alters the canonical encoding rules
- **THEN** the pinned format vectors fail until the change publishes a new hash format identifier and updates the vectors

#### Scenario: A grammar change leaves a bundle's cards alone
- **WHEN** the grammar digest changes but every card of a bundle keeps its lowered records, support, and tier
- **THEN** that bundle's capability version and digest are unchanged

#### Scenario: A card's tier changes
- **WHEN** a supported card of a bundle moves between `covered` and `verified` with the same records
- **THEN** the bundle's capability version changes

### Requirement: Target Viewer Redaction Proof
The target rules library SHALL prove its viewer redaction with properties rather than assert it. The properties SHALL be checked at every checkpoint of its redaction scenario tests and seeded walks, for every non-omniscient viewer: each seat, the public viewer, and a seat identifier that names no seat, which receives the public view.

- **Leaks:** a projection MUST NOT contain the identifier of an object in any library or in another player's hand. Projections have no allowlist entries. The check SHALL compare whole string values and keys exactly, not substrings.
- **Legal-action secrecy:** a seat's legal actions MUST NOT name another seat's hidden objects. They MAY name the seat's own library cards only on paths that a reviewed allowlist names, and that allowlist covers only the seat's own looks at its library: a search's card options and a scry's card payload. A removed payload MUST NOT name any other hidden object.
- **Hidden-card invariance:** object identifiers do not reveal a card, so the proof SHALL also permute the card contents among one player's hidden objects, keeping identifiers, zones, and counts. Commander-designated cards are left out of the permutation, because which card is a commander is public. Every viewer who cannot see those objects MUST then receive byte-identical projections and legal actions, apart from hash fields.
- **Library objects:** the owner's projection SHALL also stay identical. The owner's legal actions SHALL stay identical once the search card options and scry card payloads are removed, because those legitimately show the owner's own library. The removed options, as a set, SHALL match the permuted cards.

#### Scenario: A seat views the table
- **WHEN** a player viewer receives a projection
- **THEN** it contains that player's hand and only counts for libraries and other players' hands, and no hidden object identifier appears anywhere in it

#### Scenario: A public or unknown viewer views the table
- **WHEN** the public selector or a seat identifier that names no seat receives a projection
- **THEN** every hand and library appears only as a count and public zones remain visible

#### Scenario: The omniscient view is requested
- **WHEN** trusted diagnostic code requests the omniscient projection
- **THEN** all zones are returned, and the projection is excluded from the leak property because it is never a player or public view

#### Scenario: Hidden cards are permuted
- **WHEN** the card contents of a player's library objects are permuted at a checkpoint
- **THEN** every non-omniscient viewer's projection, including the owning player's, and every other seat's legal actions are byte-identical apart from hash fields, and the owning player's legal actions are byte-identical once their search card options and scry card payloads are removed

#### Scenario: A hidden identifier leaks
- **WHEN** the leak property finds a hidden object identifier in a projection, or in a seat's legal actions outside the allowlist
- **THEN** the test fails and names the viewer, the checkpoint, and the path

### Requirement: Target Closed Unsupported Outcome Catalog
The target rules library SHALL return every rules failure as a typed result that carries a snake_case code from a closed published set. The unmet-condition, insufficient-mana-with-a-color, and commander-seat-count failures SHALL also carry a typed detail. An unresolved commander zone replacement is a deferral, not a failure: its deferred-effect event SHALL carry the reason `commander_replacement_required` and the commander designation, plus the target for a targeted effect. Capability-schema rejections and scenario failures SHALL be separate typed results with their own closed code sets. Deferred effects SHALL carry a reason from a closed published set. The library MUST NOT throw for a rules outcome. A test SHALL fail when library code produces a code or reason outside its set, or when no test exercises a member of a set. Unimplemented behavior MUST surface as its explicit code or deferred-effect event and MUST NOT be approximated. That includes an unresolved commander zone-replacement choice, more than one blocker per attacker, an unsupported target requirement, an unsupported action type, and an unsupported cost or source. Trusted input whose shape the library cannot apply SHALL return the code `invalid_trusted_input`.

#### Scenario: An unsupported rules path is reached
- **WHEN** a test reaches a commander replacement choice, a multiple-blocker declaration, or an unsupported action, target, cost, or source
- **THEN** the library returns its published error code, or records its deferred-effect event with a published reason, and leaves the game unchanged where the rule requires

#### Scenario: A new error code appears
- **WHEN** library code returns a code that is absent from the published set
- **THEN** the code-set test fails until the set and a test are updated together

#### Scenario: Trusted input is malformed
- **WHEN** a trusted caller passes an action or bundle whose shape the library cannot apply
- **THEN** the library returns `invalid_trusted_input` and does not throw

### Requirement: Target Capability Layer Behavior
The target rules library SHALL provide the capability layer:

- normalized card snapshots built from a published card-facts record that carries every catalog value the normalizer reads, treating an absent value and a null value the same;
- the closed executable schema, expressed through closed record types plus a semantic validator, and the downgrade of a supported candidate that fails it;
- compiled grants from card facts and a support manifest, with the assessment states of "Validated Compiled Capability Grants";
- capability bundles, their unsupported-card lists, and their digest versions;
- classifier requirements with code, category, confidence, and evidence;
- the coverage grouping, counts, and order.

Building a bundle MUST take an explicit build time, normalized to UTC, and MUST NOT read a clock. Text normalization and matching MUST use invariant lowercasing and explicit character classes, and MUST NOT use culture-sensitive or case-insensitive regular-expression matching. Tests over a curated set of cards SHALL specify the layer's behavior. The set covers at least one card per grammar production and characteristic rule, basic lands, unsupported cards, catalog blockers, each assessment state, and semantic-schema downgrades.

#### Scenario: Normalize and build a curated card
- **WHEN** the library normalizes a curated card's facts and builds its capability bundle with a support manifest
- **THEN** the snapshot, capability record, support status, unsupported reasons, and requirements equal what that card's tests specify

#### Scenario: Card facts omit a value or carry null
- **WHEN** two card-facts records differ only in that one omits a value and the other sets it to null
- **THEN** both normalize to the same snapshot

#### Scenario: Build without a clock
- **WHEN** a caller builds a capability bundle
- **THEN** it must supply the build time, and two builds with the same inputs, manifest, and build time produce the same digest

### Requirement: Target Rules Kernel Performance Budget
The target rules library SHALL meet a local performance budget, measured on demand in Release, single-threaded, after warm-up, over games produced by the seeded walker with a cap of 2,500 steps, drawing seeds until walks reach both 1,000 actions and 2,000 events and failing after 50 seeds without one. The measurements SHALL be recorded with machine, runtime, repetitions, and percentiles. Creating a four-seat game from 100-card seats MUST take at most 25 ms at p95. One decision step (the acting seat's legal actions, one legal-action application, and the first seat's projection), in games with up to 2,000 events, MUST take at most 5 ms at p95. Replaying 1,000 actions from game creation MUST take at most 2 seconds. A measured workload that exceeds its budget SHALL fail the performance run.

#### Scenario: Measure a decision step late in a game
- **WHEN** the performance run measures decision steps in walk games that have accumulated up to 2,000 events
- **THEN** the recorded p95 is at most 5 ms

#### Scenario: A budget is missed
- **WHEN** any measured workload exceeds its budget
- **THEN** the performance run fails and names the workload, its budget, and the measured value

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
A read-only `playtest-coverage` runtime mode SHALL produce both coverage reports of "Regeneratable Deterministic Capability Coverage Inventory". Selected-table mode MUST take `--user-email`, `--human-deck-id`, and exactly three `--opponent-deck-id`, derive its seed from those identifiers with the rules library's domain-tagged canonical hash, and run the same readiness and coverage assembly as a start. Catalog mode MUST take `--commander-catalog` and read every Oracle card whose stored Commander legality is legal through a published Catalog contract, in one consistent snapshot, ordered by case-folded name and then identifier, with the facts as stored. Grouping, ordering, and counts MUST come from the rules library. Without `--json` the command MUST print a compact summary; with `--json` the container MUST print the report JSON to standard output and the operator wrapper MUST write it to the named host path. The wrapper MUST stream the container's output to the host file rather than hold it in a bounded buffer, so that a report of any size is either written whole or not written. The command MUST NOT write any database row or container file.

#### Scenario: Report a selected table
- **WHEN** the operator runs selected-table mode twice for the same four owned Commander decks
- **THEN** both reports carry the same counts, groups, fingerprints, and versions, they match the readiness report a start would build for that table, and no table's row count changes

#### Scenario: Report the Commander catalog
- **WHEN** the operator runs catalog mode with `--json`
- **THEN** the wrapper writes a report whose groups and counts equal the rules library's grouping of the fixture catalog's Commander-legal cards, and the container writes no file

#### Scenario: A report larger than any capture buffer is written whole
- **WHEN** the operator runs catalog mode with `--json` over the full Commander-legal catalog, a report of about 97 MB and larger than 64 MiB
- **THEN** the wrapper writes the whole report to the host path, the file parses as JSON, and the command exits 0

### Requirement: Commander Command-Zone Choice After A State-Based Death
The rules library SHALL model the command-zone choice of rule 903.9a for a commander that a state-based action puts into a graveyard. A commander with lethal damage or zero toughness MUST go to its owner's graveyard with the same state-based-action event as any other creature, and the library MUST record a pending command-zone choice for it in the public commander state. While any choice is pending, the owner of the next choice, taken in APNAP order and then in the order the commanders died, MUST have exactly two legal actions of type `choose_commander_zone`, one returning the commander to the command zone and one leaving it in the graveyard, each with its object and destination bound by the engine; every other seat MUST have no legal action, and every other trusted action MUST fail with `commander_zone_choice_pending`. Applying a choice for any object other than the next choice's, by any player other than its owner, or for an object no longer in that owner's graveyard MUST fail with `commander_zone_choice_not_pending`. Returning MUST move the object to its owner's command zone with no damage, untapped, not summoning sick, and controlled by its owner; both choices MUST remove the pending entry and record a `commander_zone_chosen` event with the card, the commander designation, and the destination. Commander tax and commander damage MUST carry on unchanged. A player who loses MUST lose their pending choices, and a game that finishes MUST hold none. Adding the pending choices to the state model MUST change the engine version.

#### Scenario: A commander dies to lethal damage
- **WHEN** a state-based check finds a commander with lethal damage
- **THEN** the commander is in its owner's graveyard, the commander state records its pending choice, its owner has only the two `choose_commander_zone` actions, and no other seat has a legal action

#### Scenario: The owner returns the commander
- **WHEN** the owner applies the command-zone action
- **THEN** the commander is in the command zone with no damage, the choice is gone, priority resumes with the player who held it, and the commander can be cast again with its tax

#### Scenario: The owner leaves the commander in the graveyard
- **WHEN** the owner applies the graveyard action
- **THEN** the commander stays in the graveyard, the choice is gone, and play resumes

#### Scenario: Two commanders die at once
- **WHEN** one state-based check kills two players' commanders
- **THEN** the owner earlier in APNAP order chooses first, and the other owner chooses next

#### Scenario: A trusted caller acts past a pending choice
- **WHEN** a trusted caller applies any other action, or a choice for another object or as another player, while a choice is pending
- **THEN** the library refuses with `commander_zone_choice_pending` or `commander_zone_choice_not_pending` and the state is unchanged

### Requirement: Maintained Staple And Milestone Deck Coverage Tracking
The repository SHALL keep one committed coverage tracking tool and its pinned inputs under `scripts/rules-coverage/`. The inputs are the capability taxonomy, the staple capability map, the deck capability map, the milestone decks, the staple and deck support extracts, and a pins file. The pins file records the digests of those files, of the committed catalog seed and its manifest, and of the catalog coverage report the support extracts were made from. From committed files alone, the tool SHALL produce two outputs: the staple ranking and the deck milestones. Two runs over unchanged inputs SHALL give byte-identical outputs, and the outputs SHALL carry no timestamp and no local path. The archived copies in `analyze-rules-engine-architecture` are history, not inputs.

A check SHALL regenerate both outputs from the committed inputs and the committed catalog seed and compare them byte for byte with the committed outputs. It MUST NOT need a running stack, a database, or any ignored file. It MUST fail when an output differs, naming the file, and when an input's digest differs from its pin, naming the input. When the seed or seed manifest digest differs from its pin, it MUST fail with a distinct seed-mismatch error and exit code. The repository's validation gate and CI SHALL run the check.

A change that does any of the following SHALL, in the same change, update the taxonomy and the maps to match, regenerate both support extracts from a catalog coverage report it generated itself, re-pin, rerun the ranking and the deck milestones twice with byte-identical output, and commit inputs, pins, and outputs together:
- adds, splits, merges, or removes a capability;
- lands a capability, meaning it implements what a taxonomy entry defines, which SHALL also mark that entry present;
- changes a capability's effort or prerequisites;
- changes which cards the rules library supports.

A change that replaces the committed catalog seed SHALL, in the same change:
- re-pin the seed and manifest digests;
- re-derive the staple list;
- re-resolve the milestone decks against the new seed;
- map each card that enters the list and drop each card that leaves it;
- update milestone-deck Oracle IDs that changed;
- regenerate the support extracts and both outputs.

When the derived list and the support facts are unchanged, re-pinning and regenerating is enough.

Progress, meaning staples supported, the staple-curve position, milestone decks playable, and catalog cards supported, SHALL be read from these outputs and the catalog coverage report, never from a hand-kept list. The tool's outputs SHALL be diagnostic only. Running the tool or the check MUST NOT change a card's support, readiness, a deck, catalog data, or rules state. The tool MUST take support only from the coverage report and never decide it.

#### Scenario: Outputs regenerate from committed files without a stack
- **WHEN** the check runs on a checkout with no stack running and no ignored files
- **THEN** it regenerates the staple ranking and the deck milestones from the committed inputs and seed, finds them byte-identical to the committed outputs, and passes

#### Scenario: A stale output fails the check
- **WHEN** a committed input changes and is re-pinned but the outputs are not regenerated
- **THEN** the check fails and names each output that differs from its regenerated bytes

#### Scenario: An input that differs from its pin is refused
- **WHEN** the taxonomy, a map, the milestone decks, or a support extract differs from the digest pinned for it
- **THEN** the tool refuses to run, names that input, and writes no output

#### Scenario: A refreshed seed fails as a seed mismatch
- **WHEN** a change replaces the committed catalog seed without re-pinning it
- **THEN** the check fails with the seed-mismatch error and its distinct exit code, so the refresh cannot land with stale tracking

#### Scenario: A capability lands
- **WHEN** a change implements a capability, whether or not any card's support changes
- **THEN** the same change marks it present, regenerates the support extracts from its own coverage report, re-pins, and commits regenerated outputs that the check reproduces

#### Scenario: Running the tool changes no support
- **WHEN** the tool or the check runs
- **THEN** no card's support, readiness, deck, catalog row, or rules state changes, and a later coverage report is unaffected

### Requirement: Rule-Indexed Behavior Tests And Local Rules Anchor Check
The rules library's engine behavior tests SHALL be indexed by Comprehensive Rules number. A test SHALL declare a rule by number only, through a test-only rule attribute on the test method. The attribute SHALL expose the declared number and each of its ancestors in the rule hierarchy as a test trait, so that filtering on a number, such as 704, selects every test that declares it or a rule beneath it, such as 704.5g. A declared number MUST have the form of a rule number: three digits, optionally followed by a period and a numbered subrule, and optionally one lowercase letter after that. Every test method in the `Grimoire.GameRules.Tests.Engine` namespace or a namespace beneath it SHALL declare either one or more rule numbers or that it checks a library contract rather than a game rule, and MUST NOT declare both. Tests in other namespaces MAY declare rule numbers.

An anchor coverage test in the default run SHALL read the rule anchors and the present flag of every capability in the committed capability taxonomy that the coverage tracking tool maintains. An anchor is covered when some test declares the anchor or a rule beneath it. The test SHALL fail, naming the anchor and its capability, when an anchor of a capability marked present is not covered, and SHALL report the uncovered anchors of capabilities marked absent without failing. A change that marks a capability present therefore tags tests for its anchors in the same change.

An explicit test, which the default test run and the repository validation run skip, SHALL check a local Comprehensive Rules text file that the owner downloaded by hand. It SHALL accept only a regular file inside the ignored catalog import directory, SHALL parse it with the library's ruleset structure parser, and SHALL fail, naming each number, when a taxonomy anchor or a declared test rule number is not an entry of that edition. It SHALL report the file's SHA-256, the edition date the owner gives, the parser version, and the entry count. Given a second local edition, it SHALL report, for each taxonomy anchor and declared number, whether its own line changed, whether a line beneath it changed, or whether it was added or removed, by comparing per-entry digests. With no file it SHALL report itself skipped and never passed. The check MUST NOT print any text taken from the rules file other than rule numbers, and never rule text or headings; its output is limited to rule numbers, statuses, counts, digests, dates, the parser version, capability ids, test names, environment variable names, and fixed status messages. It MUST NOT fetch any source.

#### Scenario: An engine behavior test is unclassified
- **WHEN** a test method in or beneath the `Grimoire.GameRules.Tests.Engine` namespace declares no rule number and no library contract, or declares both
- **THEN** the default-run index test fails and names the test method

#### Scenario: A malformed rule number is declared
- **WHEN** a test declares a rule number that does not have the form of a rule number
- **THEN** the default-run index test fails and names the test method and the value

#### Scenario: Tests are filtered by a rule
- **WHEN** the tests are run with a filter on the rule trait for 704
- **THEN** every test that declares 704 or a rule beneath it, such as 704.5g, is selected

#### Scenario: A present capability's anchor has no test
- **WHEN** a capability marked present in the committed taxonomy has an anchor that no test declares, either itself or through a rule beneath it
- **THEN** the anchor coverage test fails and names the anchor and the capability

#### Scenario: An absent capability's anchor has no test
- **WHEN** a capability marked absent has an anchor that no test covers
- **THEN** the anchor coverage test passes and reports that anchor and its capability as uncovered

#### Scenario: No local rules file is supplied
- **WHEN** the explicit anchor check runs without a local rules file
- **THEN** it reports itself skipped, not passed

#### Scenario: The local edition lacks an anchor
- **WHEN** the explicit anchor check reads a local edition that has no entry for a taxonomy anchor or a declared test rule number
- **THEN** it fails, names each missing number, and prints no rules text

#### Scenario: The rules file is outside the import directory
- **WHEN** the explicit anchor check is given a path that resolves outside the ignored catalog import directory, or that is not a regular file
- **THEN** it fails without reading the file

#### Scenario: Two local editions are compared
- **WHEN** the explicit anchor check is given a current and a previous local edition
- **THEN** it lists each anchored number whose own line changed, whose subtree changed, or that was added or removed, printing no text from either file other than rule numbers

### Requirement: Oracle Text Compilation To Closed Capabilities
The rules library SHALL compile a card's catalog facts into a compilation result by a pure, deterministic function of those facts and the library's grammar, with no I/O, clock, randomness, or culture. Compilation SHALL run only outside a game: in tests, in tools that build capability data, and when a capability bundle is built. No kernel transition SHALL call it, and the kernel SHALL keep receiving only closed capability records.

Compilation SHALL work per Oracle face in four stages. A face's text is that face's own stored Oracle text, empty when absent; the card-level text is used only for a card with no faces.

- **Normalize.** Each reference to the card's own name, the face's name, or, for a legendary card, the part of its name before the first comma SHALL become a self-reference token that keeps its printed form; a possessive ending that follows it SHALL be its own token. Parenthesized reminder text SHALL be removed, and whitespace SHALL be normalized. The text SHALL be split into closed token classes: words, numbers, power and toughness changes, brace symbols, punctuation and other symbol characters, self references, possessive endings, other characters, and line breaks. Words SHALL admit any letter, not only ASCII letters, and each punctuation, symbol, or other character outside a word or brace group SHALL be one token. Matching SHALL use invariant lowercasing and explicit character classes and MUST NOT use culture-sensitive or case-insensitive regular-expression matching. A control character other than a line break or tab, an unbalanced or nested parenthesis, or an unbalanced or nested brace SHALL fail the face.
- **Parse.** A characteristic rule MAY claim one exact ability line of a card it applies to; claims SHALL be checked before any production, and a claimed line SHALL become a node of a closed node kind naming that rule, not an unmapped span, and SHALL NOT be offered to the productions. Productions SHALL be tried in their declared order. Each production is a template of literal tokens and typed slots that must consume a whole ability line. Productions of the spell node kind SHALL be offered only to cards whose card types are exactly Instant or exactly Sorcery; the spell-card shape rule SHALL claim such a card after matching, only when a spell production read at least one of its lines. The self slot SHALL accept a self-reference token, or "this" followed by a card type or subtype on the card's own type line, or "this spell" on an instant or sorcery. The keyword slot SHALL accept a keyword from the grammar's keyword table or from the card's catalog keyword list; a keyword the table does not list SHALL be recognized but not lowerable. A line that no production accepts SHALL be an unmapped span. A line that two or more productions accept SHALL be ambiguous, and no production SHALL be chosen. Each node SHALL record its production or characteristic rule identifier, its node kind from a closed set, and its span: the face index plus start and end UTF-16 offsets into that face's Oracle text as the catalog facts store it, before any trimming. A production MAY recognize wording whose behavior the engine does not execute; its node SHALL be recognized but not lowerable and SHALL name each capability it waits for from the committed capability taxonomy, distinct and in line order, or no capability when the taxonomy has none. The one exception is a record of a closed, published metadata-only list, which a production MAY lower to although the engine keeps it without behavior, only while the engine already treats every player as the record states; the list holds only the no-maximum-hand-size record, which is honest because the engine imposes no maximum hand size on any player. A rule-indexed test SHALL fail as soon as the engine discards a player's cards to a maximum hand size, so the change that adds that rule also makes the record behavioral and removes it from the list. A combat keyword on a card whose types do not include Creature SHALL be recognized but not lowerable.
- **Lower.** Each node SHALL lower through its production or characteristic rule, and the card's characteristics, such as a creature's power and toughness, a basic land's mana, or a nonbasic land's basic land types, SHALL lower through declared characteristic rules, to the closed ability and effect records the kernel executes, assembled in one fixed order by record kind and line. The result MUST pass the capability schema. A characteristic that no characteristic rule models SHALL block lowering and name the characteristic. Exactly one card-shape rule (permanent card, basic land, other land, or instant or sorcery) SHALL claim the card, and a card that none claims SHALL be blocked naming its shape. The keywords the catalog facts list for the card MUST equal the keywords its keyword nodes name together with the keywords that the descriptors of its matched productions declare they account for, such as a keyword action like Scry printed inside an ability.
- **Round trip.** The tree SHALL be rendered back through the same templates, a claimed line through its characteristic rule's template, and the rendered token sequence MUST equal the normalized token sequence, compared ordinally by token class and printed form.

Each card SHALL receive exactly one outcome. **Complete** means every face has a tree, every span is in a node, every node lowers, no characteristic blocks lowering, the keyword facts agree, the round trip is equal, and the lowered capability passes the schema. **Partial** means a tree exists but at least one of those conditions fails. **Failed** means no tree exists; a card with layout `normal` and more than one face SHALL be Failed. Every Partial and Failed card SHALL carry reason codes, and each reason SHALL name its span and capability where it has one. The reason codes SHALL form closed sets that the library emits and that are held to the same closure and reachability checks as the sets of "Target Closed Unsupported Outcome Catalog". The library SHALL publish a parser version string and a grammar digest: the canonical hash, under the caller domain tag `oracle-grammar`, which the compilation layer uses as a caller without adding a library domain tag, of the ordered descriptors of its productions and characteristic rules, each giving its identifier, kind, template, lowering kind, and the catalog keywords it accounts for, together with its keyword table and characteristic blocker table. A change that alters a card's tree or outcome while the facts the compiler reads are unchanged SHALL change the parser version or the grammar digest.

A compilation result alone SHALL NOT grant support: a card is supported only through "Validated Compiled Capability Grants", which requires its manifest tier as well as its compilation.

#### Scenario: A card in tested templates compiles completely
- **WHEN** every Oracle line of a single-faced card is accepted by exactly one production, its characteristics are modeled, a shape rule claims it, and its tree renders back to its normalized text
- **THEN** its outcome is Complete, every node carries its production, node kind, and span, and its lowered capability passes the capability schema

#### Scenario: A near match carries an extra word
- **WHEN** a line matches a production's template except for one extra word, such as an added condition
- **THEN** no production consumes the line, the line is an unmapped span, and the outcome is Partial with a reason naming that span

#### Scenario: Two productions accept the same line
- **WHEN** two productions both accept one ability line
- **THEN** neither is chosen, and the outcome is Partial with an ambiguity reason naming both productions

#### Scenario: Wording is recognized before its handler exists
- **WHEN** a production recognizes a keyword that the engine does not execute
- **THEN** the node is recognized but not lowerable, names the capability from the committed taxonomy, and the outcome is Partial

#### Scenario: A keyword outside the table is printed
- **WHEN** a card's line is a keyword that its catalog keyword list names but the grammar's keyword table does not, such as Devoid
- **THEN** the line is a recognized, not-lowerable keyword node naming that keyword, not an unmapped span, and the outcome is Partial

#### Scenario: A keyword action is printed inside an ability
- **WHEN** a land's catalog keywords list Scry and its enter trigger "scry 1" is read by a production that declares Scry
- **THEN** the keyword facts agree; and when no production reads that line, the outcome is Partial with a keyword-facts reason

#### Scenario: A self reference names the card's own subtype
- **WHEN** an Aura's line refers to itself as "this Aura", or a Vehicle's as "this Vehicle"
- **THEN** the self slot accepts it as it accepts "this creature" on a creature

#### Scenario: No shape rule claims a card
- **WHEN** every line of a card is accepted but no card-shape rule applies, such as an instant with no text or a card of an unmodeled type
- **THEN** the outcome is Partial with a characteristic reason naming the card shape

#### Scenario: A rendered tree differs from its text
- **WHEN** a tree's rendering differs from the normalized text by any token
- **THEN** the outcome is Partial with a round-trip reason, even when every line was accepted

#### Scenario: The keyword facts disagree with the tree
- **WHEN** every line of a card is accepted, but the catalog's keyword list names a keyword that no keyword node names, or omits one that a node names
- **THEN** the outcome is Partial with a keyword-facts reason

#### Scenario: A card's layout is not compiled
- **WHEN** a card has a layout the grammar does not compile, a `normal` layout with more than one face, or text that holds a control character or a nested or unbalanced parenthesis or brace
- **THEN** its outcome is Failed with the matching reason, and no tree is produced

#### Scenario: The same card is compiled twice
- **WHEN** the same catalog facts are compiled twice under the same parser version and grammar digest
- **THEN** both results, their canonical encodings, and their tree digests are equal

### Requirement: Card Support Tiers From Parser And Engine Coverage
The repository SHALL assign every compiled card one support tier, `not_supported`, `covered`, or `verified`, from evidence alone. A card SHALL be `covered` only when all of the following hold:

- its outcome is Complete;
- every production and characteristic rule its compilation uses has at least one passing golden and at least one passing rule-indexed engine template case;
- its generated smoke scenario passes. That scenario builds a synthetic four-seat game from the card's lowered records alone, pays the card's cost by activating synthetic mana sources through the engine's published legal actions, plays, casts, or activates the card through those actions, driving any seat it needs, observes the effect each lowered record declares (a record of the metadata-only list has nothing to observe), reaches no rules error and no deferred effect, and reaches equal state hashes when run twice. Every event whose cause names one of the card's effect kinds MUST have a type that kind's interaction signature emits, or be a bookkeeping type of "Declared Interaction Signatures", and each of the card's records whose signature emits any event type MUST produce at least one of them.

A card SHALL be `verified` when it is `covered` and its Verified case of "Behavioral Test Specification" passes with matching pins. Every other card SHALL be `not_supported`, with closed tier reason codes that the library emits. Tier reasons SHALL appear only on `not_supported` cards, with one exception: a `covered` card whose registered Verified case has pins that differ from its compilation SHALL stay `covered` and carry the reason `verified_pin_mismatch`. Tiers SHALL be granted through "Validated Compiled Capability Grants".

The repository SHALL commit a support manifest at `src/catalog-seed/mtg/rules_support_manifest.jsonl`, in JSON Lines, for every Commander-legal Oracle card in the committed seed, a second one at `tests/Fixtures/playtest/walks/rules_support_manifest.jsonl` for the cards of the playtest walk fixture, and a third one at `tests/Fixtures/playtest/e2e-seed/rules_support_manifest.jsonl` for every Oracle card those three fixture files insert with game `mtg` and provider `scryfall`, the rows the Catalog read contract serves to the browser playtest servers. Only the browser playtest servers read the third one, through their seed-directory setting; the image and production configuration never name it. Each file's first line is a header holding the manifest format, the parser version, the grammar digest, a source object (its kind, `seed` or `fixture`, and the SHA-256 of the source's card file, or for the browser fixture of `tests/Fixtures/catalog/catalog.v1.data.sql`, `tests/Fixtures/decks/deck-catalog.supplement.sql`, and `tests/Fixtures/playtest/playtest-decks.supplement.sql` concatenated in that order, plus of the seed's manifest for a seed source), the number of cards and of rows, and counts of cards by outcome and tier. Then follows one row per face of every card, ordered by Oracle ID and then face index. Each row holds the card-level fields, repeated on every face row of the card: the Oracle ID, the card name, the input digest, the outcome, and the tier with its reasons. The card-level fields also include the records digest: the canonical hash, under the caller domain tag `oracle-records`, of the card's printed mana costs and its lowered abilities and effects, without its identity, name, or legalities, null unless the card is Complete. It also holds the face-level fields: the face index, the text digest, the reasons located on that face with their spans and capabilities (a card-level reason with no span goes on face 0), and the face's tree digest. The text digest is the canonical hash, under the caller domain tag `oracle-text`, of the face's Oracle text as the catalog facts store it (absent text counts as empty). The input digest is the canonical hash, under the caller domain tag `oracle-input`, of the card's normalized catalog snapshot together with its stored Oracle texts, which together hold every catalog fact the compiler reads. The tree digest is the canonical hash under the caller domain tag `oracle-tree`, null without a tree.

A check SHALL regenerate each manifest from committed files alone and compare it byte for byte with the committed file. It MUST NOT need a running stack, a database, or an ignored file. It MUST fail with a distinct source-mismatch message when the source digests differ from the header, and with a distinct version-mismatch message when the parser version or grammar digest differs. Otherwise it MUST fail when any byte differs, listing the changed rows by kind: tier gained, tier lost, outcome changed, and tree changed. The regeneration that writes a manifest MUST refuse to write when a card's tree digests or outcome changed for an unchanged input digest while the parser version and grammar digest are unchanged.

#### Scenario: A card meets every evidence condition
- **WHEN** a Complete card uses only productions with passing goldens and engine template cases, and its generated scenario passes with its signature assertions
- **THEN** its manifest row records `covered`, and every bundle built with that manifest for the card's current facts grants it

#### Scenario: A production lacks engine evidence
- **WHEN** a Complete card uses a production or characteristic rule that has goldens but no engine template case
- **THEN** its row records `not_supported` with an untested-template reason naming the production

#### Scenario: A generated scenario fails
- **WHEN** a Complete card's generated scenario reaches a rules error or a deferred effect, cannot pay the card's cost, or its two runs reach different state hashes
- **THEN** its row records `not_supported` with a scenario-failure reason

#### Scenario: A generated scenario sees an undeclared event
- **WHEN** a Complete card's effect causes an event whose type its kind's signature does not emit, or a record whose signature emits events produces none
- **THEN** its row records `not_supported` with the signature-mismatch reason

#### Scenario: A walk card's pins no longer match
- **WHEN** a covered card of the walk fixture has a registered Verified case whose pins differ from its compilation
- **THEN** its rows record `covered` with `verified_pin_mismatch`, and its Verified test fails

#### Scenario: A walk card passes its Verified case
- **WHEN** a covered card of the walk fixture passes its Verified case with matching pins
- **THEN** its rows in the seed and walk fixture manifests record `verified`

#### Scenario: The seed is refreshed without regenerating the manifest
- **WHEN** the committed seed changes and the manifest is not regenerated
- **THEN** the check fails with the source-mismatch message

#### Scenario: A grammar change rewrites a tree without a version change
- **WHEN** a change alters a card's tree for unchanged compiler inputs but leaves the parser version and grammar digest unchanged
- **THEN** the regeneration refuses to write the manifest, and the committed manifest's check fails

#### Scenario: A seed refresh changes a card's facts but not its text
- **WHEN** a regenerated seed changes a card's keywords, type line, power, toughness, or layout while its Oracle text is unchanged, and the manifest is regenerated
- **THEN** the card's input digest changes, and the regeneration writes the card's new outcome and tree without a version change

### Requirement: Closed Game Event Type Catalog
The rules library SHALL publish every event type it emits as one closed set of snake_case codes, and every event in a game's event list SHALL carry a type from that set. Library code MUST name an event type only through that set's constants. A test SHALL fail when library code emits a type outside the set, when a member of the set is emitted nowhere in the library, or when no test exercises a member.

#### Scenario: A seeded walk is checked against the catalog
- **WHEN** a seeded walk runs to its step cap
- **THEN** every event it produced has a type that is a member of the published set

#### Scenario: Library code names an unpublished event type
- **WHEN** library code emits an event whose type is a string literal or is not a constant of the published set
- **THEN** the code-set closure test fails and names the call site

#### Scenario: A published event type is never emitted
- **WHEN** the published set holds a type that no library code emits or no test exercises
- **THEN** the code-set reachability test fails and names the type

### Requirement: Complete Zone-Change, Damage, And Life Events
The rules library SHALL emit an `object_zone_changed` event for every move of a card object from one zone to another whose origin or destination is the battlefield, a graveyard, exile, the stack, or the command zone. The event SHALL carry the object identifier, the card identifier, the object's owner and its controller before the move, the origin zone, the destination zone, and a reason from a closed published set of zone-change reasons. An effect that moves or damages several objects SHALL emit one event per object, consecutively, before that effect's summary event. Three cases SHALL NOT emit `object_zone_changed`: moves between a library and a hand, which keep their existing events; the initial placement of objects at game creation; and the removal from the game of objects whose owner has lost, including a spell that leaves the stack with no owner to receive it, which has no destination zone and is represented by that player's loss event. A stack item that is not a card, such as a triggered or activated ability, is not a card object and emits none.

The library SHALL emit a `damage_dealt` event for every instance of damage greater than zero marked on a battlefield object or dealt to a player, combat and noncombat, carrying the damaged object with its card identifier and controller, or the damaged player, the amount, and whether it is combat damage. It SHALL emit `life_lost` or `life_gained` with the amount for every change to a player's life total other than a life payment, which keeps its `life_paid` event. A transition whose net effect changes a life total, raises an object's marked damage, or moves a card object as described above MUST NOT complete without a corresponding event. The existing summary events, including `capability_effect_applied` and `combat_damage_dealt`, SHALL remain. A test SHALL fail when a zone-change reason is produced nowhere in the library or no test exercises it.

#### Scenario: A targeted effect destroys a creature
- **WHEN** a destroy effect resolves against a creature that is not indestructible and is not a commander
- **THEN** one `object_zone_changed` event records that object moving from the battlefield to its owner's graveyard with the destroyed reason and its controller before the move, before the effect's `capability_effect_applied` event

#### Scenario: A sweeper destroys several creatures
- **WHEN** a destroy-all-creatures effect destroys three creatures
- **THEN** three consecutive `object_zone_changed` events are recorded, one per creature, each with the destroyed reason, before the effect's summary event

#### Scenario: A permanent spell resolves
- **WHEN** a creature spell is cast from a hand and resolves
- **THEN** one `object_zone_changed` event records the move from the hand to the stack with the cast reason, and a later one records the move from the stack to the battlefield with the resolved reason

#### Scenario: Lethal damage is applied by a state-based action
- **WHEN** a state-based check moves a lethally damaged creature to its owner's graveyard
- **THEN** an `object_zone_changed` event records the move with the lethal-damage reason

#### Scenario: A dead commander returns to the command zone
- **WHEN** a commander's owner chooses the command zone for their commander that a state-based action put into the graveyard
- **THEN** one `object_zone_changed` event records the move from the graveyard to the command zone with the returned-to-command-zone reason and a player-action cause naming that owner and the commander's object and card, before the `commander_zone_chosen` event

#### Scenario: A dead commander stays in the graveyard
- **WHEN** a commander's owner chooses the graveyard for their commander that a state-based action put there
- **THEN** the `commander_zone_chosen` event is recorded and no `object_zone_changed` event is

#### Scenario: An effect deals damage to a player
- **WHEN** a damage effect resolves against a player for 3
- **THEN** a `damage_dealt` event for 3 naming that player and a `life_lost` event for 3 are recorded

#### Scenario: An unblocked attacker deals combat damage
- **WHEN** an unblocked attacker with power 2 deals combat damage to the defending player
- **THEN** a `damage_dealt` event marked as combat damage and a `life_lost` event for 2 are recorded along with the existing `combat_damage_dealt` event

#### Scenario: An attacker with no power deals no damage
- **WHEN** an unblocked attacker with power 0 reaches the combat damage step
- **THEN** no `damage_dealt` or `life_lost` event is recorded for it

#### Scenario: A mass damage effect damages each creature
- **WHEN** a dynamic damage effect resolves with four creatures on the battlefield
- **THEN** four consecutive `damage_dealt` events are recorded before the effect's summary event, one per creature, each for 4 and each naming that creature's card and controller

#### Scenario: A card is drawn
- **WHEN** a player draws a card from their library
- **THEN** the existing `card_drawn` event is recorded and no `object_zone_changed` event is

#### Scenario: A player loses with permanents on the battlefield
- **WHEN** a player loses the game while owning objects on the battlefield
- **THEN** the loss event is recorded and no `object_zone_changed` event is recorded for those objects

#### Scenario: A zone-change reason is never produced
- **WHEN** the published reasons hold a member that no library code produces or no test exercises
- **THEN** the reason reachability test fails and names the member

### Requirement: Event Cause Attribution
Every game event SHALL carry a cause: a typed record whose kind comes from a closed published set that distinguishes setup, a player action, a cost payment, a mana ability, a resolving stack item, combat, a turn rule, and a state-based action. A cause SHALL carry the controlling player of whatever produced the event when one exists, and:

- a stack-item cause SHALL carry the stack item identifier, the source object and card identifiers when the item has a source, the effect kind that produced the event when one did, and the ability index when the item is an ability;
- a mana-ability cause SHALL carry the source object and card, the ability index, and the effect kind when an effect of the ability produced the event;
- a cost cause SHALL carry the object and card being cast, activated, or played, and, for a payment a land makes as it enters, the kind of the land's effect that asks for it;
- a combat cause on a damage or life event SHALL carry the object and card that dealt the damage;
- a turn-rule cause SHALL carry the source object, card, and effect kind when a static effect of a permanent produced the event;
- an event that puts a triggered ability on the stack SHALL carry the cause of the transition that triggered it.

The game state SHALL record, on each battlefield object, the cause of the most recent damage marked on it, and SHALL clear that record when the object's damage is removed or the object leaves the battlefield. It SHALL record, on each player, the cause of that player's most recent life loss, including a life payment. "Most recent" means the last instance the engine applied, in its deterministic application order. A state-based action that destroys a creature for lethal damage, or makes a player lose for a life total of zero or less, SHALL carry that recorded cause as its origin. An origin SHALL NOT itself carry an origin. A loss to commander damage SHALL carry as its origin a combat cause naming the commander that dealt the damage. A state-based action for zero toughness, an invalid attachment, or a draw from an empty library SHALL carry no origin. The cause is part of the event's canonical encoding and hash, and the recorded causes are part of the state's canonical encoding and hash. A test SHALL fail when a cause kind is produced nowhere in the library or no test exercises it.

#### Scenario: A spell's effect is applied
- **WHEN** a spell resolves and one of its effects is applied
- **THEN** each event that effect produced carries a stack-item cause naming the stack item, the spell's source object and card, its controller, and that effect's kind

#### Scenario: A mana ability damages its controller
- **WHEN** a mana ability whose effect deals 1 damage to its controller is activated
- **THEN** the `damage_dealt` and `life_lost` events carry a mana-ability cause naming the source object, its card, and the damage effect, and the player's recorded life-loss cause is that cause

#### Scenario: A creature dies to damage from a spell
- **WHEN** a damage effect marks lethal damage on a creature and the following state-based check destroys it
- **THEN** every event the state-based check records for that death carries a cause with the state-based-action kind and an origin naming the spell's stack item, source card, controller, and damage effect

#### Scenario: A creature dies to combat damage
- **WHEN** combat damage marks lethal damage on a blocking creature and the state-based check destroys it
- **THEN** every event the check records for that death carries an origin with the combat kind naming the attacking object, its card, and its controller

#### Scenario: A player loses to burn
- **WHEN** a damage effect reduces a player's life total to zero and the state-based check makes that player lose
- **THEN** the loss event's origin names the stack item, source card, and effect that caused the last life loss

#### Scenario: A creature dies to zero toughness
- **WHEN** a state-based check moves a creature with toughness zero to its owner's graveyard
- **THEN** the event's cause has the state-based-action kind and no origin

#### Scenario: Damage wears off
- **WHEN** a damaged creature survives until its marked damage is removed
- **THEN** its recorded damage cause is cleared with the damage

#### Scenario: An enters trigger is put on the stack
- **WHEN** a permanent spell resolves and its enters-the-battlefield trigger is put on the stack
- **THEN** the trigger's stack event carries a stack-item cause naming the resolving spell's stack item, equal to the cause of that permanent's move to the battlefield

#### Scenario: A walk's events are checked for causes
- **WHEN** a seeded walk runs to its step cap
- **THEN** every event carries a cause whose kind is a member of the published set; every stack-item cause names a stack item; every mana-ability cause names a source object, a card, and an ability index; every cost cause names an object and a card; every combat cause on a `damage_dealt`, `life_lost`, or `life_gained` event names an object and a card; and no origin carries an origin

#### Scenario: A sacrifice cost is paid
- **WHEN** a player activates an ability whose cost sacrifices its source
- **THEN** the sacrificed object's `object_zone_changed` event has the sacrificed reason and carries a cost cause naming that player, the source object, and its card, and no stack item

#### Scenario: A land pays life as it enters
- **WHEN** a player plays a land that enters untapped by paying life and pays it
- **THEN** the `life_paid` event carries a cost cause naming the land, its card, and the land's pay-life effect kind, and the player's recorded life-loss cause is that cause

#### Scenario: A player pays their last life
- **WHEN** a life payment reduces a player's life total to zero and the state-based check makes that player lose
- **THEN** the loss event's origin has the cost kind and names the object and card the payment was for

#### Scenario: A static effect untaps permanents
- **WHEN** a permanent's static untap effect untaps its controller's artifacts during another player's untap step
- **THEN** the `permanents_untapped` event carries a turn-rule cause naming that permanent, its card, its controller, and the static untap effect kind

#### Scenario: An unblocked attacker's damage names the attacker
- **WHEN** an unblocked attacker deals combat damage to the defending player
- **THEN** the damage and life-loss events carry a combat cause naming the attacking object, its card, and its controller

#### Scenario: A player loses to commander damage
- **WHEN** combat damage from a commander brings a player to 21 or more damage from that commander and the player loses
- **THEN** the loss event's origin has the combat kind and names that commander's object and card

#### Scenario: A cause kind is never produced
- **WHEN** the published cause kinds hold a member that no library code produces or no test exercises
- **THEN** the cause-kind reachability test fails and names the member

### Requirement: Declared Interaction Signatures
The rules library SHALL publish a pure function that returns, for any executable ability or effect record, its interaction signature: a set of entries, each pairing an interaction category with a subject, and the event types that the ability or effect itself can emit when applied. Categories and subjects SHALL each come from a closed published set. The subject says what an entry acts on: the source object itself, the source's controller or that player's objects, the object the source is attached to, a chosen target or player, or everything in a scope. Emitted event types SHALL be members of the event type catalog, SHALL be fixed per ability or effect kind, and SHALL exclude any event a later state-based check produces and four bookkeeping event types: `capability_effect_applied`, `capability_effect_deferred`, and `mana_ability_effect_applied`, which summarize or defer an effect, and `triggered_ability_put_on_stack`. Emitted types are an upper bound that is also reachable: a test SHALL fail when a kind's signature names an event type that no application of that kind produces in the tests.

The function SHALL be total over the closed ability and effect hierarchies: a test SHALL fail when an ability or effect kind has no declared signature, or when a category or subject is produced by no kind and by no profile rule. Entries MAY depend on the record's target kind, recipient, keyword, and optional life-gain fields, and a signature MAY be empty for a kind that produces no interaction. An activated or triggered ability's signature SHALL be the union of its effects' signatures, and a mana ability's signature SHALL be that union plus its own mana-production entry and activation event. Every event whose cause names an effect kind SHALL have a type that the kind's signature emits, or be one of the bookkeeping types above.

Signatures SHALL be derived from the executable records alone. They MUST NOT read Oracle text, classifier requirements, popularity or decklist data, a clock, or any state outside their argument, and declaring or changing a signature MUST NOT change what the engine executes, whether a card is supported, or any state or event hash.

#### Scenario: A targeted destroy effect is asked for its signature
- **WHEN** the signature function is given a destroy effect
- **THEN** it returns one entry, the removal category with the chosen subject, and names `object_zone_changed` among its emitted event types

#### Scenario: A sweeper is asked for its signature
- **WHEN** the signature function is given a destroy-all-creatures effect that gains its controller life per creature
- **THEN** it returns the removal category with the everything subject and the life-gain category with the controller subject

#### Scenario: A damage effect's signature depends on its fields
- **WHEN** the signature function is given a damage effect that may target any target, and a damage effect from a mana ability whose recipient is its controller
- **THEN** the first returns the removal and life-loss categories with the chosen subject, and the second returns only the life-loss category with the controller subject

#### Scenario: An Aura's modifier names the attached object
- **WHEN** the signature function is given a continuous power and toughness modifier that applies to the attached host
- **THEN** it returns the stat-modification category with the attached-object subject

#### Scenario: A triggered ability carries its effect's signature
- **WHEN** the signature function is given a triggered ability whose effect draws its controller a card
- **THEN** it returns the card-advantage category with the controller subject

#### Scenario: A new effect kind is added without a signature
- **WHEN** a sealed effect record is added to the hierarchy and no signature is declared for it
- **THEN** the signature totality test fails and names the kind

#### Scenario: A structural effect has no interaction
- **WHEN** the signature function is given an enters-tapped effect
- **THEN** it returns a signature with no entries

#### Scenario: A walk's effect events are checked against signatures
- **WHEN** a seeded walk runs to its step cap
- **THEN** every event whose cause names an effect kind has a type that kind's signature emits, or is one of the bookkeeping types

#### Scenario: A signature names an event type its kind never produces
- **WHEN** a kind's signature lists an emitted event type that no application of that kind produces in the tests
- **THEN** the emits reachability test fails and names the kind and the type

#### Scenario: A category or subject is never produced
- **WHEN** the published categories or subjects hold a member that no signature and no profile rule produces
- **THEN** the vocabulary reachability test fails and names the member

### Requirement: Diagnostic Card Interaction Profiles
The rules library SHALL build, for every card in a capability bundle, a card interaction profile: the card identifier, its support status, the count of signature entries per category and subject across the card's executable abilities and effects, and the union of the event types they emit. An effect that belongs to an ability SHALL be counted once, through that ability's signature. A supported card whose card types are known and do not include land, and that has a mana ability or an effect that searches a library for a land, SHALL also have one entry for the ramp category with the controller subject; no ability or effect signature carries that category. A card that is not supported SHALL have a profile with no entries and no emitted types that still names the card and its status. Profiles for a bundle SHALL be returned in ordinal order of card identifier, with entries in ordinal order of category name and then subject name, so that the same bundle always yields equal profiles.

Profiles SHALL be diagnostic data: building them MUST NOT mutate the bundle or its digest, change support, or affect legal actions, events, or state hashes. A profile describes only the card's current executable capability, not its Oracle text.

#### Scenario: A removal spell is profiled
- **WHEN** profiles are built for a bundle that holds a supported spell whose one effect destroys a target creature
- **THEN** that card's profile holds one entry, the removal category with the chosen subject and a count of one, and lists `object_zone_changed` among its emitted event types

#### Scenario: A mana rock and a land are profiled
- **WHEN** profiles are built for a bundle that holds a supported artifact with a mana ability and a supported basic land
- **THEN** the artifact's profile holds the mana-production and ramp categories, and the land's profile holds mana production without ramp

#### Scenario: A fetch land is profiled
- **WHEN** profiles are built for a bundle that holds a supported land whose ability searches for a land
- **THEN** its profile holds the land-search category without ramp

#### Scenario: A card with unknown card types is profiled
- **WHEN** profiles are built for a bundle that holds a supported card with a mana ability and no recorded card types
- **THEN** its profile holds mana production without ramp

#### Scenario: An unsupported card is profiled
- **WHEN** profiles are built for a bundle that holds an unsupported card
- **THEN** that card's profile has no entries and no emitted types, and names its identifier and unsupported status

#### Scenario: Profiles are built twice
- **WHEN** profiles are built twice from the same bundle
- **THEN** both results are equal and in the same order, and the bundle's digest is unchanged

#### Scenario: Building profiles does not affect a game
- **WHEN** profiles are built from the bundle of a game in progress
- **THEN** that game's legal actions and state hash are unchanged

### Requirement: Validated Compiled Capability Grants
The rules library SHALL build a capability bundle from card facts and a parsed support manifest that the caller passes in; the library SHALL NOT read the manifest itself. For each card it SHALL normalize the snapshot, compile the facts live, and assess the card against the manifest through one published predicate, which every caller that decides or displays a card's support SHALL use. The assessment is:

- `unavailable` when the caller has no readable manifest, or the manifest's format is not the current one, or its parser version or grammar digest differs from the library's;
- `not_assessed` when the manifest has no row for the card's Oracle ID;
- `stale` when the live compile differs from the row in its face count, any face's text digest or tree digest, its outcome, or its records digest;
- `current` otherwise, carrying the row's tier and tier reasons.

The assessment SHALL NOT compare the input digest, because that digest covers catalog facts the compiler does not read, such as legalities, which may be withheld or change without changing play.

A card SHALL be supported only when its snapshot has no catalog blocker, its assessment is `current`, and its tier is `covered` or `verified`; its capability SHALL then be the live compile's lowered records. Otherwise it SHALL be unsupported with exactly one reason: its snapshot blocker, or `support_manifest_unavailable`, `capability_not_assessed`, `support_manifest_stale`, or `capability_not_covered`. A candidate marked supported but failing the executable schema SHALL be downgraded to unsupported, have its executable abilities/effects removed, and retain an invalid-schema reason. Records already marked unsupported MAY retain non-executable diagnostic shapes and reasons but SHALL NOT be treated as executable.

The library SHALL publish this per-card decision as one function: the card's assessment, its catalog blocker if any, whether it is granted, and its one unsupported reason. The bundle SHALL call that function for each card and add no per-card rule of its own, and the decision SHALL NOT read legalities, so a caller that shows one card's support gets the answer a bundle would give.

The server's `Catalog` feature SHALL read the committed support manifest from the catalog seed directory once per process, before the web host serves requests, and hold it for every caller. It SHALL treat a missing, malformed, or version-mismatched file as an unavailable manifest rather than failing startup, and SHALL record exactly one diagnostic event in each process that loads it: the load, or the unavailability with its reason. A process that never loads the manifest records neither.

#### Scenario: A covered card is granted
- **WHEN** a card's live compile agrees with its manifest row and the row records `covered` or `verified`
- **THEN** the bundle records the compiled capability as supported and executable

#### Scenario: The catalog changed after the manifest
- **WHEN** a card's current facts give a different text digest, tree digest, outcome, or records digest from its manifest row
- **THEN** the card is unsupported with `support_manifest_stale` until the seed and manifest are regenerated

#### Scenario: Only a card's legalities differ
- **WHEN** a card's current facts differ from the facts its row was built from only in legalities, including legalities the Catalog withholds
- **THEN** its assessment is `current`, and its support is unchanged

#### Scenario: A card has no row
- **WHEN** the manifest has no row for a card's Oracle ID
- **THEN** the card is unsupported with `capability_not_assessed`

#### Scenario: The manifest is unavailable
- **WHEN** the manifest file is missing, malformed, or names a parser version or grammar digest the library does not have
- **THEN** every card without a snapshot blocker is unsupported with `support_manifest_unavailable`, and the server records one diagnostic event naming the reason

#### Scenario: A compiled card is not covered
- **WHEN** a card's row agrees with its live compile but records `not_supported`
- **THEN** the card is unsupported with `capability_not_covered`

#### Scenario: A reader asks for one card's decision
- **WHEN** a caller asks the library for one card's decision with the same facts and manifest a bundle receives, with or without the card's legalities
- **THEN** the decision grants the card exactly when the bundle does, with the same unsupported reason

#### Scenario: A compiled shape fails the schema
- **WHEN** a granted capability's abilities or effects fail the closed executable schema
- **THEN** the bundle downgrades it to unsupported, clears executable shapes, and records the schema-validation reason

### Requirement: Verified Typed Primitives And Covered Grammar Templates
Within published executable ability and effect records, the current capability schema SHALL accept only the closed ability, effect, nested cost, target, and condition shapes that the kernel currently consumes. Unknown variants, unsupported values, missing required fields, and unmodeled extra fields within those executable shapes SHALL fail validation rather than being partially executed. Legal actions SHALL separately publish typed caller-input metadata as a description of intended values; this baseline SHALL NOT treat that metadata as proof that every submitted value is runtime-validated. Normalized catalog snapshots SHALL preserve card identity, faces and rules text, mana and type facts, keywords, color identity, legality, characteristics, Commander eligibility, support state, and explicit catalog blockers as immutable engine inputs.

Current coverage SHALL be limited to schema-valid records lowered by the grammar's productions and characteristic rules of "Oracle Text Compilation To Closed Capabilities" for cards at tier `covered` or `verified`. The covered templates are: the implemented combat keywords and Indestructible, Partner as a keyword with no records, simple Auras, mana abilities with fixed, chosen, commander-identity, or opponent-land output and optional mana cost, life cost, land-count condition, or self-damage, land-type mana, activated abilities that draw, scry 1, search for a basic land or a land of listed subtypes, or untap a target artifact, cycling, self enter triggers that draw, scry 1, or exile a target player's graveyard, enters-tapped lands with their conditions, no maximum hand size, scoped cost reduction, static untap of artifacts, single-target destroy and exile with life riders, counterspells, fixed direct damage, card draw with life loss and X, sweepers, land searches to the battlefield, creature characteristics, the card shapes for permanents, basic lands, other lands, instants, and sorceries, and legendary permanents under the legend rule. A template or family name SHALL NOT imply that every card or every variation in that family is supported; a complete parse, the tier evidence, and a closed executable output remain mandatory.

#### Scenario: A normalized card matches covered templates
- **WHEN** a card's compilation is Complete through covered templates, its tier is `covered` or `verified`, and its lowered capability is schema-valid
- **THEN** the bundle records only the typed executable abilities and effects those templates lower to

#### Scenario: A near match contains extra behavior
- **WHEN** a card's line matches a template except for extra rules text, an unsupported keyword, or an unmodeled value
- **THEN** the line is an unmapped span or a not-lowerable node, the card is not Complete, and it stays unsupported instead of executing a partial approximation

#### Scenario: No card is supported by name
- **WHEN** a card's name matches a card that was supported by name before compiled grants
- **THEN** its support depends only on its compilation and tier, and no name table exists to consult

#### Scenario: Catalog facts are insufficient for a derived capability
- **WHEN** the catalog adapter lacks a type line or cannot derive mana production for a purported basic land
- **THEN** the normalized snapshot and capability bundle retain an explicit catalog blocker and do not mark the card supported

### Requirement: Legend Rule Choice
The rules library SHALL model rule 704.5j. When a player controls two or more legendary permanents with the same name, the library MUST make a legend-rule choice pending for that group. A permanent's name is its object name, or else its capability's name, compared ordinally. A permanent with no name MUST match none.

The choice MUST follow every other state-based action, once they reach a fixpoint, so a permanent that a state-based action already removes is never offered. A pending command-zone choice MUST come before it. Groups MUST be taken in APNAP order of their controller, then by name.

While a legend-rule choice is pending:
- the group's controller MUST have exactly one legal action of type `keep_legendary_permanent` per member, each with the ID `keep_legendary_permanent:<object_id>`, exactly the argument `object_id`, its object bound by the engine, and no inputs;
- every other seat MUST have no legal action;
- every other trusted action MUST fail with `legend_rule_choice_pending`.

Applying the action for an object outside the next group, or by any player other than its controller, MUST fail with `legend_rule_choice_not_pending`.

Keeping a permanent MUST put every other member of the group into its owner's graveyard, whether or not it is indestructible. Each move MUST have the zone-change reason `legend_rule`, a state-based cause with no origin, and a `state_based_action_applied` event whose action is `legend_rule`. A commander put into a graveyard this way MUST get the command-zone choice.

The pending choice MUST be derived from the battlefield and not stored, so the state encoding does not change. Adding the rule MUST change the engine version.

The compiler SHALL claim the Legendary supertype of a card with at least one of the card types Artifact, Battle, Creature, Enchantment, Land, or Planeswalker and neither Instant nor Sorcery through the characteristic rule `characteristic.legendary-permanent`, which names `cap.legend-rule` and lowers to no records. The `supertype:Legendary` blocker SHALL apply only to a legendary card that rule does not claim, such as an instant or a sorcery, and SHALL name no capability.

#### Scenario: Two copies of a legendary permanent
- **WHEN** a player controls two legendary permanents with the same name and no other choice is pending
- **THEN** that player has exactly two `keep_legendary_permanent` actions, no other seat has a legal action, and keeping one puts the other into its owner's graveyard with the reason `legend_rule`

#### Scenario: Permanents that do not trigger the rule
- **WHEN** a player controls legendary permanents with different names, two players each control one copy of the same legendary permanent, or a player controls two nonlegendary permanents with the same name
- **THEN** no legend-rule choice is pending and every permanent stays

#### Scenario: An indestructible copy is not kept
- **WHEN** the controller keeps one copy and the other copy is indestructible
- **THEN** the other copy is in its owner's graveyard

#### Scenario: Another action while the choice is pending
- **WHEN** a trusted action of another type is applied while a legend-rule choice is pending
- **THEN** it fails with `legend_rule_choice_pending` and the state does not change

#### Scenario: The wrong object or player
- **WHEN** `keep_legendary_permanent` is applied for an object outside the next group, or by a player other than the group's controller
- **THEN** it fails with `legend_rule_choice_not_pending` and the state does not change

#### Scenario: A legendary creature with no other text compiles Complete
- **WHEN** a legendary creature card whose only text is its stats is compiled
- **THEN** its outcome is Complete, `characteristic.legendary-permanent` is among its applied rules, and no `supertype:Legendary` reason is recorded

#### Scenario: A legendary sorcery stays blocked
- **WHEN** a legendary sorcery is compiled
- **THEN** its outcome is not Complete and its reasons include `supertype:Legendary`, naming no capability

### Requirement: Support Manifest Face Reasons For Callers
The rules library's parsed support manifest SHALL expose, read-only and for each face of each row, the face's reasons as the committed manifest records them: the reason code, the capability or none, the detail or none, and the UTF-16 start and end or none, in file order, each on the face where the manifest records it, so a reason the manifest repeats on every face appears on every face. A reason that is not well formed SHALL make the manifest malformed. Exposing face reasons SHALL NOT change parsing, `SupportManifest.Assess`, `CapabilityBundle.Decide`, any tier, outcome, bundle, digest, or version, and the library SHALL still not read the manifest file itself.

#### Scenario: A caller reads a face's reasons
- **WHEN** a caller parses the committed manifest and reads the faces of a row whose face 0 carries a `not_lowerable` reason naming a capability and an `unmapped_span` reason with a span
- **THEN** face 0 lists both reasons with the same code, capability, detail, start, and end as the file, in the file's order

#### Scenario: Face reasons change no support
- **WHEN** the support manifest tests and the playtest walks run after face reasons are exposed
- **THEN** they pass unchanged, and every card's tier and every bundle's support are the same as before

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
