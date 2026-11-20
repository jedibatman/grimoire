## MODIFIED Requirements

### Requirement: Pure Snapshot-Bound Deterministic Kernel Contracts
Rules execution SHALL consume an immutable bundle of ruleset, banlist, normalized catalog, and executable-capability snapshots and SHALL not depend on a mutable repository, application configuration, clock, or external service while a game is running. Application-built playtest bundles SHALL carry the engine, randomization, and component versions supplied by the adapter, and every bundle SHALL produce a deterministic digest for its exact values under the recorded engine contract. Given the same bundle, normalized format, seats, seed, and action trace, the kernel SHALL produce the same initial zones, stable legal-action order, events, event hashes, full-state concurrency/replay hash, and resulting game state. The bundle digest, event hashes, full-state hash, and deterministic library order SHALL be defined by the versioned canonical term hash contract in "Canonical Term Hash Contract", so every conforming implementation produces the same values from the same inputs. Callers SHALL still treat these hashes as opaque identifiers and SHALL NOT derive game facts from them.

Viewer projections SHALL preserve hidden information boundaries: a player MAY see that player's hand but not library contents, opponents and public viewers SHALL receive hand and library counts rather than their contents, and public zones SHALL remain visible. An omniscient projection MAY expose all zones only as a trusted diagnostic view. Public and player projections MAY carry the opaque full-state and event hashes but SHALL NOT disclose hidden zone contents through those projections. The rules kernel SHALL own the projection and redaction semantics of its viewer selectors, treat viewer selection as a trusted redaction input, and SHALL NOT treat the selector itself as authentication proof. Mapping an authenticated application identity to a player seat SHALL remain the responsibility of the playtest/session boundary before it invokes the kernel.

#### Scenario: The same immutable inputs are executed twice
- **WHEN** two games use the same snapshot bundle, format, seats, seed, and ordered actions
- **THEN** their deterministic zones, legal-action ordering, events, event hashes, state hash, and final state are equivalent

#### Scenario: Two conforming implementations execute the same inputs
- **WHEN** the reference implementation and the target rules library execute the same snapshot bundle, format, seats, seed, and ordered actions
- **THEN** they produce byte-identical bundle digests, initial library orders, event hashes, and full-state hashes

#### Scenario: The kernel receives a game-projection selector
- **WHEN** the trusted selector identifies a public viewer, a participating player, or an opponent
- **THEN** the kernel applies that selector's redaction semantics while retaining public state, counts, and deterministic trace identifiers without authenticating or assigning the viewer to a seat

#### Scenario: A replay uses different snapshot inputs
- **WHEN** a replay's recorded snapshot digest does not match the supplied immutable bundle
- **THEN** replay stops with an explicit snapshot-mismatch outcome before applying the trace

## ADDED Requirements

### Requirement: Canonical Term Hash Contract
The rules kernel SHALL define its hashes under the hash contract `etf-sha256-v1`: lowercase hexadecimal SHA-256 of the Erlang External Term Format encoding (version byte 131) of a canonical term. The encoding SHALL use small-integer, 32-bit integer, and small or large big-integer tags by magnitude, new-float encoding, UTF-8 atom tags, binary tags for strings, small or large tuple tags, the nil tag for an empty list, the string tag for a proper list of at most 65,535 integers that are each between 0 and 255, the list tag for every other list, and the map tag for a raw map that the raw-map rule below allows, with integer keys in ascending numeric order followed by binary keys in bytewise order. The kernel SHALL use three canonical forms:

- **Snapshot bundle:** structs become maps that carry their module name as a `__struct__` string, every map becomes a list of pairs sorted by the UTF-8 bytes of the key's string form, and tuples become lists, recursively.
- **Game state:** the game minus its snapshot bundle, seats, and stored state hash; structs and maps become sorted pair lists without `__struct__`, and tuples keep their tuple form without being canonicalized inside.
- **Event:** the event minus its own hash, with maps sorted the same way and tuples kept the same way.

A key's string form SHALL be its text for a binary, its name for an atom (the empty string for `nil`, and module names with their `Elixir.` prefix), and its decimal text for an integer; a float, tuple, list, or map key in a sorted map is outside the contract. When two keys of one map have the same string form, the pair whose key is a number SHALL come before an atom key, and an atom key before a binary key. The event form SHALL NOT contain a struct. A legal-action digest or projection digest SHALL be the contract hash of the game-state canonical form of that list or projection. A raw map is a map that reaches the encoding as a map because no canonical form turned it into a pair list, such as a map inside a tuple of the game-state or event form or inside a shuffle seed. A hashed term SHALL contain a raw map only when that map has at most one pair, or has at most 32 pairs whose keys are all integers or binaries; raw maps with two or more atom keys, any float or compound key, or more than 32 pairs are outside the contract, because the reference runtime orders them by atom creation order, by a non-term order, or by internal hash. A map of more than 32 pairs SHALL NOT contain two keys with the same string form.

The deterministic library shuffle SHALL order objects by ascending SHA-256 of the encoded `{seed component, player component, object identifier}` tuple, where each shuffle site fixes its components: the game seed and player identifier at creation, the game seed and a `<player>:mulligan:<count>` string for a mulligan, and a `{seed, stack item identifier, library_search}` tuple and the player identifier for a library search. The target rules library MUST refuse to hash a term that contains a raw map outside the raw-map rule, a tied key in a map of more than 32 pairs, or a value outside this encoding table, rather than guess its encoding. The contract identifier SHALL NOT itself be part of any hashed term. `etf-sha256-v1` SHALL remain the kernel's permanent contract: changing any encoding rule, canonical form, or hashed field SHALL require a new contract identifier together with a new engine version, and SHALL NOT redefine `etf-sha256-v1`.

#### Scenario: Encode the boundary terms identically
- **WHEN** a conforming implementation encodes integers at the 255/256 and 32-bit boundaries, big integers, floats, short, long, and non-ASCII atoms, binaries, lists that qualify and do not qualify for the string tag, tuples, and raw maps inside tuples that the raw-map rule allows
- **THEN** its bytes and SHA-256 digests equal the reference implementation's for every term

#### Scenario: A raw map with atom keys reaches a hash
- **WHEN** a hashed term contains, inside a tuple, a map with two or more atom keys
- **THEN** the term is outside the contract: the target rules library refuses to hash it, and the reference export fails instead of recording a digest that depends on atom creation order

#### Scenario: A list of small integers is hashed
- **WHEN** a hashed term contains a list such as the `[0, 0]` produced from a date-time's microsecond tuple
- **THEN** the list is encoded with the string tag and the resulting digest matches the reference implementation

#### Scenario: An unsupported term reaches the encoder
- **WHEN** the target rules library is asked to hash a term that contains a raw map outside the raw-map rule, a tied key in a map of more than 32 pairs, a key without a defined string form, a struct inside an event, or a value outside the encoding table
- **THEN** it refuses with an explicit unsupported-term failure and produces no digest

#### Scenario: A shuffle is computed
- **WHEN** a game is created or a mulligan or library search reshuffles a library with a given seed and player
- **THEN** the resulting library order equals ascending SHA-256 of each object's encoded tuple with that site's seed and player components

#### Scenario: Map keys sort by string form
- **WHEN** a canonical form sorts a map whose keys include `nil`, the empty binary, and integers such as 9 and 10
- **THEN** the pairs follow the bytes of each key's string form, `nil` comes before the empty binary, and 10 comes before 9

### Requirement: Target Rules Library Golden Parity
The target rules library SHALL reproduce the Phoenix reference kernel for every golden exported from it. Goldens SHALL be exported by a read-only script from the reference implementation and checked in with a manifest of the reference commit, runtime versions, export version, and hash contract. A golden trace SHALL be a list of typed steps: an untrusted legal-action application, a trusted transition, an injected state that carries the reference's stored state hash, an internal function call with its result, or a query. For each golden trace, the target library MUST produce the recorded snapshot digest, initial zones, each step's outcome with its error code and payload, new events and event hashes, the stored state hash after each step (and the computed hash where the reference's stored hash lags its state), the digest of every recorded legal-action list and viewer projection, and the full lists and projections stored at checkpoints. The state hash SHALL follow the reference's stored-hash semantics: it is set by the transitions that set it in the reference and is otherwise carried unchanged. Function-level goldens SHALL cover the pure functions that reference tests call directly. A traceability map SHALL name, for every test of the reference kernel's in-scope test files, the passing goldens that exercise it, a named ported test where the assertion is structural, or the out-of-scope reason and owning change. Goldens SHALL be regenerated only from the reference implementation while it exists. The export MUST rebuild every term the reference implementation hashes, prove that the rebuilt term hashes to the reference's own digest, check it against the raw-map rule of "Canonical Term Hash Contract", and fail without writing goldens on a violation. It MUST also run in two separate reference runtimes, the second of which reads the kernel's atom names without creating them and creates those that do not yet exist in reverse order before the project loads, prove with a positive control that the reorder changed map encoding, record the atoms that already existed, and fail unless both runs produce byte-identical goldens. The rerun can expose an order only among the atoms it created. The full pure export SHALL also be byte-identical under the reference application image's runtime, ignoring the manifest's runtime fields. Every reference site that iterates a map and lets the order reach a hash, an event sequence, a legal-action list, a projection, an error payload, or a capability record SHALL be inventoried, and SHALL either have at most 32 integer or binary keys or be shown not to affect that output; a site keyed by an atom that existed before the rerun's reorder SHALL be treated as not covered by the rerun.

#### Scenario: Replay a golden trace
- **WHEN** the target library creates the golden's game and replays each recorded step by its kind, applying legal-action steps through the untrusted boundary with the recorded expected state hash
- **THEN** every recorded hash, event, legal-action digest, projection, and outcome is equal, and the first difference fails the test with its scenario, step, and canonical path

#### Scenario: A reference test has no golden
- **WHEN** the traceability map lacks an entry for an in-scope reference kernel test, or names a golden that does not exist or does not pass
- **THEN** the parity suite fails

#### Scenario: Goldens are regenerated
- **WHEN** a developer reruns the export with the pinned reference toolchain
- **THEN** the checked-in goldens are reproduced byte for byte, and the same run under the reference application image's runtime reproduces them byte for byte apart from the manifest's runtime fields

#### Scenario: A test edits state without refreshing the stored hash
- **WHEN** a golden injects a state, or applies a transition that changes state without setting the hash, and then applies a legal action with the reference's stored hash
- **THEN** the target library carries the reference's stored hash unchanged and accepts the action, as the reference does

#### Scenario: The export runs under a different atom load order
- **WHEN** the export runs once with normal module loading and once in a runtime that creates the kernel's not-yet-existing atom names in reverse order before the project loads
- **THEN** the positive control shows that every sampled atom-keyed map, chosen because the normal runtime writes its keys in ascending name order, is written in the opposite order by the second runtime, and both runs produce byte-identical goldens, or the export fails and names the first differing file

#### Scenario: A reference hash input contains a disallowed raw map
- **WHEN** the export finds a raw map outside the raw-map rule in any term the reference implementation hashes
- **THEN** it fails without writing goldens and names the hash site, the canonical path, and the keys

### Requirement: Target Replay And Kernel Contract Versioning
The target rules library SHALL bind every replay to its snapshot bundle digest, which includes the engine version `m4-foundation-v1` and randomization algorithm `sha256-sort-v1` carried by the bundle, and SHALL verify that digest before applying any recorded action. Replay MUST apply the recorded actions in order through the trusted contract and stop at the first failing action, reporting its error code and, as a sanctioned addition that the reference does not return, its index. The library SHALL publish its hash contract identifier, engine version, randomization algorithm, and capability schema version as one queryable contract. After the reference implementation is retired, any change that alters a golden MUST change the engine version, or the capability bundle version for a capability-only change, and MUST replace the affected goldens through its own reviewed change.

#### Scenario: Replay with the matching bundle
- **WHEN** a recorded replay is applied to the bundle whose digest it records
- **THEN** the library reaches the recorded final state hash and event-hash sequence

#### Scenario: Replay with a different bundle
- **WHEN** a recorded replay names a digest that differs from the supplied bundle's digest
- **THEN** the library returns the snapshot-mismatch outcome and applies no action

#### Scenario: Replay reaches a failing action
- **WHEN** a recorded action is not applicable at its position in the trace
- **THEN** replay stops at that action and reports its index and error code without applying later actions

#### Scenario: A behavior change alters a golden after retirement
- **WHEN** a later target change makes any golden hash, event, projection, or outcome differ
- **THEN** that change bumps the engine or capability bundle version and replaces the affected goldens with a reviewed diff, or it fails the parity suite

### Requirement: Target Viewer Redaction Proof
The target rules library SHALL prove its viewer redaction rather than assert it. For every golden checkpoint and every non-omniscient viewer, including each seat, the public viewer, and an unknown viewer identifier, the projection MUST equal the reference projection and MUST NOT contain the identifier of any object that is in any library or in another player's hand. The only exceptions are paths on a reviewed allowlist of public reveal behavior. A seat's legal actions MUST NOT name another seat's hidden objects. Because object identifiers are deck positions and do not reveal a card, the proof SHALL also show that permuting the card contents among one player's hidden objects, while keeping identifiers, zones, and counts, leaves the projection and legal actions of every viewer who cannot see those objects byte-identical apart from hash fields. For library objects, the owner's projection SHALL also stay identical, and the owner's legal actions SHALL stay identical once the search card options and scry card payloads, which legitimately show the owner's own library, are removed. The same leak and invariance properties SHALL run over the reference projections, and a leak found there SHALL stop the work for a Repository Owner decision instead of being preserved or silently fixed.

#### Scenario: A seat views the table
- **WHEN** a player viewer receives a projection
- **THEN** it contains that player's hand and only counts for libraries and other players' hands, and no hidden object identifier appears anywhere in it

#### Scenario: A public or unknown viewer views the table
- **WHEN** the public selector or a viewer identifier that names no seat receives a projection
- **THEN** every hand and library appears only as a count and public zones remain visible

#### Scenario: The omniscient view is requested
- **WHEN** trusted diagnostic code requests the omniscient projection
- **THEN** all zones are returned, and the projection is excluded from the leak property because it is never a player or public view

#### Scenario: Hidden cards are permuted
- **WHEN** the card contents of a player's library objects are permuted at a checkpoint
- **THEN** every non-omniscient viewer's projection, including the owning player's, and every other seat's legal actions are byte-identical apart from hash fields, and the owning player's legal actions are byte-identical once their search card options and scry card payloads are removed

#### Scenario: A reference projection leaks
- **WHEN** the leak property finds a hidden object identifier in a reference projection outside the allowlist
- **THEN** the work stops for a Repository Owner decision before the target diverges from or copies that behavior

### Requirement: Target Closed Unsupported Outcome Catalog
The target rules library SHALL return every rules failure as a typed result whose code equals the reference kernel's error atom, plus the reference tuple's payload for the commander-replacement, unmet-condition, insufficient-mana, and commander-seat-count errors. Capability-schema rejections and scenario failures SHALL be separate typed results with their own closed code sets. It MUST NOT throw for a rules outcome. The library SHALL publish the closed sets of error codes and of deferred-effect reasons, and a test SHALL fail when a golden or test produces a code or reason outside its set or when a member of a set is exercised by no golden or test. Unimplemented behavior, including an unresolved commander zone-replacement choice, more than one blocker per attacker, an unsupported target requirement, an unsupported action type, and an unsupported cost or source, MUST surface as its explicit code or deferred-effect event and MUST NOT be approximated. Malformed trusted input that would raise in the reference implementation SHALL return the code `invalid_trusted_input` instead.

#### Scenario: An unsupported rules path is reached
- **WHEN** a golden reaches a commander replacement choice, a multiple-blocker declaration, or an unsupported action, target, cost, or source
- **THEN** the library returns the reference error code, or records the reference deferred-effect event, and leaves the game unchanged where the reference does

#### Scenario: A new error code appears
- **WHEN** library code returns a code that is absent from the published set
- **THEN** the code-set test fails until the set and a golden or test are updated together

#### Scenario: Trusted input is malformed
- **WHEN** a trusted caller passes an action or bundle whose shape the reference implementation would reject by raising
- **THEN** the library returns `invalid_trusted_input` and does not throw

### Requirement: Target Capability Layer Parity
The target rules library SHALL reproduce the reference capability layer:

- normalized card snapshots from a published card-facts record that carries every catalog value the reference adapter reads, and keeps an absent field distinct from a null one;
- the closed executable schema and its downgrade of invalid supported shapes;
- provider composition in the declared order, with decline, conflict, and identity-mismatch outcomes;
- initial capabilities;
- capability bundles and their unsupported-card lists;
- classifier requirements with code, category, confidence, and evidence;
- the coverage grouping, counts, and order.

Building a bundle MUST take an explicit build time and MUST NOT read a clock. Text normalization and matching MUST reproduce the reference whitespace classes, case mapping, and byte ordering. Parity SHALL be proven on a checked-in curated corpus and on an uncommitted run over every Commander-legal card of a catalog seeded from the committed seed.

#### Scenario: Normalize and build a curated card
- **WHEN** the target library normalizes a curated card's catalog facts and builds its capability bundle
- **THEN** the snapshot, capability record, support status, unsupported reasons, requirements, and bundle digest equal the golden

#### Scenario: Run the full Commander-legal catalog
- **WHEN** the evidence run normalizes, builds, classifies, and groups every Commander-legal card exported from the seeded parity catalog
- **THEN** every snapshot, capability record, requirement, count, group, and unsupported identity equals the reference export and the reference coverage report

#### Scenario: Build without a clock
- **WHEN** a caller builds a capability bundle
- **THEN** it must supply the build time, and two builds with the same inputs and build time produce the same digest

### Requirement: Target Rules Kernel Performance Budget
The target rules library SHALL meet a local performance budget, measured in Release, single-threaded, after warm-up, over the golden walk corpus, and recorded with machine, runtime, repetitions, and percentiles. Creating a four-seat game from 100-card seats MUST take at most 25 ms at p95. One decision step (the acting seat's legal actions, one legal-action application, and the first seat's projection), in games with up to 2,000 events, MUST take at most 5 ms at p95 and 50 ms at most. Replaying a 1,000-action trace from game creation MUST take at most 2 seconds. The complete golden suite MUST run in at most 60 seconds. Normalizing, building, classifying, and grouping every Commander-legal card MUST take at most 20 seconds and 1 GiB peak working set. Reference timings SHALL be recorded as context only. A measured workload that exceeds its budget SHALL fail the performance run.

#### Scenario: Measure a decision step late in a game
- **WHEN** the performance run measures decision steps in walk games that have accumulated up to 2,000 events
- **THEN** the recorded p95 is at most 5 ms and no step exceeds 50 ms

#### Scenario: A budget is missed
- **WHEN** any measured workload exceeds its budget
- **THEN** the performance run fails and names the workload, its budget, and the measured value
