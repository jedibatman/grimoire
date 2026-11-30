# mtg-rules-capabilities Specification

## Purpose
TBD - created by archiving change baseline-grimoire-current-capabilities. Update Purpose after archive.
## Requirements
### Requirement: Versioned Rules And Banlist Provenance Without Verbatim Redistribution
The system SHALL retain versioned provenance for ingested rules and format-banlist sources. Rules provenance SHALL include the declared rules version and effective date when supplied, source kind and location, a SHA-256 digest computed from the received source rather than trusted caller input, parser version, completion state, structural counts, and ordered numbered hierarchy with per-entry digests. Persisted rule entries SHALL contain structural numbering, parentage, depth, order, and top-level headings but SHALL NOT retain or redistribute comprehensive rule bodies. A source that contains no structural rule entries SHALL retain failed provenance and SHALL NOT become the latest completed ruleset.

Banlist provenance SHALL include format, source kind and location, source version, effective date when supplied, an opaque current-ingestion fingerprint computed from the implementation's versioned source inputs, completion state, entry counts, and unresolved counts. This baseline SHALL NOT treat that fingerprint as a portable semantic digest or define cross-language canonical bytes for it. Each entry SHALL separately retain its restriction and conditional context while distinguishing the resolution outcomes for resolved card concepts, unresolved names, ambiguous local matches, and category restrictions. Selection of the latest completed format snapshot SHALL prefer the latest effective dated snapshot over an undated snapshot. Completed undated snapshots SHALL currently be ordered by second-truncated ingestion time; the current contract has no deterministic final tie-breaker for snapshots ingested within the same second.

#### Scenario: A rules source is ingested successfully
- **WHEN** a local-file or successful HTTP rules source contains numbered structural entries
- **THEN** the system records computed source and entry digests, parser/version provenance, ordered hierarchy and headings without persisting comprehensive source or subrule bodies

#### Scenario: A source has no structural rules
- **WHEN** a readable rules source contains no numbered rule entries
- **THEN** the system records failed provenance with zero structural counts and excludes that record from latest-completed selection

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
The system SHALL NOT infer executable support from Oracle text classification, a provider-family label or registry membership alone, successful replay of unrelated actions, historical coverage status, or the presence of a card in a selected deck. A card SHALL be marked supported only when its normalized facts map to a current executable capability whose published ability/effect shape validates. This mapping MAY include an explicitly authored exact-name/status provider predicate. Missing catalog facts without an independent current provider claim, unclaimed cards, provider conflicts, identity mismatches, and invalid or partial capability shapes SHALL remain explicitly unsupported with machine-readable reasons. A `supported` capability SHALL mean only that the current authored shape passed the current executable gate; it SHALL NOT claim complete Oracle-text or comprehensive Magic conformance.

Coverage classification SHALL remain non-executable diagnostic data: detecting a mechanic requirement MUST NOT change card support. Deterministic scenario summaries SHALL identify unsupported and missing card IDs, caller-declared unsupported rules, snapshot/component versions, and catalog insufficiency. Published runtime blockers SHALL produce explicit error, deferred, or unsupported outcomes instead of silently approximating unimplemented behavior. Current explicit boundaries include the Commander zone-replacement choice for a destroy, sweep, exile, or counter effect, more than one blocker assigned to an attacker, and single-target-only target requirements; schema-recognized no-maximum-hand-size metadata is retained but does not currently enforce a hand-size rule.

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

### Requirement: Regeneratable Deterministic Capability Coverage Inventory
The system SHALL regenerate coverage from current normalized inputs for either a selected four-deck Commander table or the current Commander-legal catalog. Catalog coverage SHALL report supported and unsupported counts. Selected-table coverage SHALL report its unsupported-card count. Both modes SHALL report unsupported card identities and deterministic mechanic-requirement groups containing code, category, confidence, card-type counts, support-status counts, and stably ordered card summaries; evidence sources SHALL remain attached to the individual classified requirements from which those groups are derived. Selected-table coverage SHALL also record its deck, session, and snapshot fingerprints, component versions, and AI-policy version. The current command derives coverage counts/readiness and fingerprint/version fields from sequential independent loads without equality revalidation, so those fields are diagnostic provenance rather than an atomic binding during concurrent source mutation.

Coverage output SHALL be diagnostic only: generating or serializing it MUST NOT mutate card support, readiness, decks, catalog data, or rules state. Every report MUST derive its current counts and identifiers from normalized inputs rather than substituting fixed totals or local identifiers; for unchanged selected-table inputs, the recorded results and fingerprints MUST remain coherent. A catalog-mode `complete` result SHALL mean only that the currently queried Commander-legal rows have no unsupported capability records; it SHALL NOT prove catalog readiness, a complete Commander card universe, or comprehensive rules conformance.

#### Scenario: Selected-table coverage is regenerated from unchanged inputs
- **WHEN** the same normalized selected table, capability version, and deterministic build inputs are used
- **THEN** the semantic counts, ordering, groups, unsupported identities, component versions, and selected-table fingerprints are equivalent

#### Scenario: Catalog coverage is regenerated from unchanged inputs
- **WHEN** the same currently queried Commander-legal rows, capability version, and deterministic build inputs are used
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

### Requirement: Validated Composable Capability Providers
Capability providers SHALL be composed in a deterministic declared order and SHALL either decline a normalized card snapshot or return one capability for that same card identity. Provider-authored behavior SHALL remain opt-in to the executable-capability build. For a card not handled by the separate supported-basic-land derivation, zero matching providers SHALL leave the card unsupported, one matching provider SHALL produce a candidate that must pass the executable schema, and multiple matching providers SHALL produce an unsupported conflict rather than selecting a winner.

A provider identity mismatch SHALL leave the original card identity unsupported. A candidate marked supported but failing the executable schema SHALL be downgraded to unsupported, have its executable abilities/effects removed, and retain an invalid-schema reason. Records already marked unsupported MAY retain non-executable diagnostic shapes and reasons but SHALL NOT be treated as executable.

#### Scenario: Exactly one provider authors a valid matching capability
- **WHEN** provider composition is enabled and exactly one provider returns a same-identity capability whose complete shape validates
- **THEN** the versioned bundle records that capability as supported and executable

#### Scenario: Providers conflict or return a different identity
- **WHEN** more than one provider claims a snapshot or a provider returns a different card identity
- **THEN** the original card remains unsupported with a provider-conflict or identity-mismatch reason and no provider is chosen implicitly

#### Scenario: A provider returns an invalid supported shape
- **WHEN** a provider marks a capability supported but its abilities or effects fail the closed executable schema
- **THEN** the bundle downgrades it to unsupported, clears executable shapes, and records the schema-validation reason

### Requirement: Verified Typed Primitives And Authored Provider Coverage
Within published executable ability and effect records, the current capability schema SHALL accept only the closed ability, effect, nested cost, target, and condition shapes that the kernel currently consumes. Unknown variants, unsupported values, missing required fields, and unmodeled extra fields within those executable shapes SHALL fail validation rather than being partially executed. Legal actions SHALL separately publish typed caller-input metadata as a description of intended values; this baseline SHALL NOT treat that metadata as proof that every submitted value is runtime-validated. Normalized catalog snapshots SHALL preserve card identity, faces and rules text, mana and type facts, keywords, color identity, legality, characteristics, Commander eligibility, support state, and explicit catalog blockers as immutable engine inputs.

Current authored coverage SHALL be limited to schema-valid outputs supplied by the basic-land derivation and the declared provider families for initial exact cards, selected mana sources, basic-land searchers, fetch lands, Forest-search spells, card draw, Chain Reaction, cost reducers, untap effects, sweepers, targeted removal, simple Auras, self enter-the-battlefield draw triggers, ordinary permanents, and the implemented combat keywords. Current provider predicates include both exact-name/status matches and conservative closed-structure matches. A family name SHALL NOT imply that every card or every variation in that family is supported; the provider's current eligibility predicate and a closed executable output remain mandatory.

#### Scenario: A normalized card matches a verified authored shape
- **WHEN** a basic land has known mana production or a declared provider recognizes the card through its current exact-name/status or closed-structure predicate and returns a schema-valid capability
- **THEN** the bundle records only the typed executable abilities and effects proven for that shape

#### Scenario: A structure-sensitive near match contains extra behavior
- **WHEN** a closed-structure provider encounters extra rules text, an unsupported keyword, an unknown ability/effect, or an unmodeled executable field
- **THEN** provider matching or schema validation leaves the card unsupported instead of executing a partial approximation

#### Scenario: An exact-name provider recognizes a current card
- **WHEN** a current exact-name/status provider recognizes its configured identity even though it does not structurally parse all normalized card facts
- **THEN** the provider returns its fixed authored capability for schema validation without extending support to any other identity

#### Scenario: Catalog facts are insufficient for a derived capability
- **WHEN** the catalog adapter lacks a type line or cannot derive mana production for a purported basic land and no current provider independently claims it
- **THEN** the normalized snapshot and capability bundle retain an explicit catalog blocker and do not mark the card supported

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
The target rules library's behavior SHALL be specified by its own tests, not by recorded outputs of another implementation. Tests SHALL be named after the behavior they check and SHALL build game states through the library's typed state model. Together they SHALL cover setup and mulligans, turns and priority, the stack, mana and costs, lands, casting and commander tax, activation, resolution and targets, attachments and modifiers, triggers, state-based actions, combat, the untrusted boundary, viewer projections, replay, scenarios, the capability layer, and the ruleset structure parser.

Determinism SHALL be proven as properties over at least 32 seeds, each driving a seeded walker that chooses legal actions and their inputs by seeded rank:

- the same seed and actions produce equal canonical state, events, and hashes;
- replaying a walk's log of action identifiers, caller arguments, and expected state hashes through the untrusted path reproduces every logged hash and the live game's event hashes;
- a memoized state hash equals a fresh computation;
- every listed legal action, with inputs chosen from its published options, applies without an error, apart from reviewed exceptions recorded in the test;
- forged action identifiers, stale state hashes, and mismatched viewers are rejected.

A small set of pinned format vectors SHALL fix the canonical bytes and hashes of sample values, one shuffle order, one seeded rank, and one event chain. No pinned value SHALL depend on rules behavior.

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

### Requirement: Target Replay And Kernel Contract Versioning
The target rules library SHALL bind every replay to the digest of its snapshot bundle, which carries the engine version and the shuffle algorithm. It SHALL verify that digest before applying any recorded action. Replay MUST apply the recorded actions in order through the trusted contract and stop at the first failing action, reporting its error code and zero-based index. The library SHALL publish its hash format, engine version, shuffle algorithm, and capability schema version as one queryable contract. A change to the canonical encoding rules SHALL publish a new hash format identifier and update the pinned format vectors in the same change. A change to rules behavior or to the state model, including a record field added, removed, or renamed, SHALL change the engine version without changing the hash format. A change only to capability authoring SHALL change the capability bundle version.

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
- provider composition in the declared order, with decline, conflict, and identity-mismatch outcomes;
- initial capabilities;
- capability bundles and their unsupported-card lists;
- classifier requirements with code, category, confidence, and evidence;
- the coverage grouping, counts, and order.

Building a bundle MUST take an explicit build time, normalized to UTC, and MUST NOT read a clock. Text normalization and matching MUST use invariant lowercasing and explicit character classes, and MUST NOT use culture-sensitive or case-insensitive regular-expression matching. Tests over a curated set of cards SHALL specify the layer's behavior. The set covers every provider family, basic lands, unsupported cards, catalog blockers, provider conflicts, identity mismatches, and semantic-schema downgrades.

#### Scenario: Normalize and build a curated card
- **WHEN** the library normalizes a curated card's facts and builds its capability bundle
- **THEN** the snapshot, capability record, support status, unsupported reasons, and requirements equal what that card's tests specify

#### Scenario: Card facts omit a value or carry null
- **WHEN** two card-facts records differ only in that one omits a value and the other sets it to null
- **THEN** both normalize to the same snapshot

#### Scenario: Build without a clock
- **WHEN** a caller builds a capability bundle
- **THEN** it must supply the build time, and two builds with the same inputs and build time produce the same digest

### Requirement: Target Rules Kernel Performance Budget
The target rules library SHALL meet a local performance budget, measured on demand in Release, single-threaded, after warm-up, over games produced by the seeded walker with a cap of 2,500 steps, drawing seeds until walks reach both 1,000 actions and 2,000 events and failing after 50 seeds without one. The measurements SHALL be recorded with machine, runtime, repetitions, and percentiles. Creating a four-seat game from 100-card seats MUST take at most 25 ms at p95. One decision step (the acting seat's legal actions, one legal-action application, and the first seat's projection), in games with up to 2,000 events, MUST take at most 5 ms at p95. Replaying 1,000 actions from game creation MUST take at most 2 seconds. A measured workload that exceeds its budget SHALL fail the performance run.

#### Scenario: Measure a decision step late in a game
- **WHEN** the performance run measures decision steps in walk games that have accumulated up to 2,000 events
- **THEN** the recorded p95 is at most 5 ms

#### Scenario: A budget is missed
- **WHEN** any measured workload exceeds its budget
- **THEN** the performance run fails and names the workload, its budget, and the measured value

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

