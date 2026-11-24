## ADDED Requirements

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
