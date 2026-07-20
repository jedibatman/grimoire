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

Coverage classification SHALL remain non-executable diagnostic data: detecting a mechanic requirement MUST NOT change card support. Deterministic scenario summaries SHALL identify unsupported and missing card IDs, caller-declared unsupported rules, snapshot/component versions, and catalog insufficiency. Published runtime blockers SHALL produce explicit error, deferred, or unsupported outcomes instead of silently approximating unimplemented behavior. Current explicit boundaries include unresolved Commander zone-replacement choices, more than one blocker assigned to an attacker, and single-target-only target requirements; schema-recognized no-maximum-hand-size metadata is retained but does not currently enforce a hand-size rule.

#### Scenario: Classification detects mechanics in unsupported card text
- **WHEN** normalized card facts match one or more capability-requirement classifiers
- **THEN** the system reports deterministic requirement codes, categories, confidence, and source evidence while leaving the card unsupported

#### Scenario: A scenario includes missing or unsupported capability data
- **WHEN** a seat references a card absent from the capability bundle or marked unsupported, or the scenario declares an unsupported rule
- **THEN** the deterministic summary lists the missing and unsupported identifiers and rules and marks catalog insufficiency when applicable without claiming full conformance

#### Scenario: A supported effect requires a Commander zone-replacement choice
- **WHEN** a current destroy, exile, counter, sweep, or lethal-damage transition would move a commander and the replacement choice is not modeled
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
