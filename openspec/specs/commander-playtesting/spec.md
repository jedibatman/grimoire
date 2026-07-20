# commander-playtesting Specification

## Purpose
TBD - created by archiving change baseline-grimoire-current-capabilities. Update Purpose after archive.
## Requirements
### Requirement: Four-Seat Same-Rules Readiness-Gated Table
The system SHALL let an authenticated deck owner form a Commander playtest table from exactly one owned human deck and three distinct owned opponent decks. The owner SHALL map to seat `p1`, and the server SHALL map the selected opponents in request order to AI-controlled seats `p2`, `p3`, and `p4`. Every selected deck MUST use the Commander format, the human deck MUST NOT also occupy an opponent seat, and decks outside the authenticated owner's scope MUST be treated as unavailable. All four seats SHALL be evaluated against the same completed ruleset, completed Commander banlist, Commander-ready catalog, Commander construction rules, and current capability bundle before startup is permitted.

#### Scenario: Owner selects a valid four-seat table
- **WHEN** an authenticated owner selects an owned Commander deck and three different owned Commander opponent decks
- **THEN** the system accepts one owner-controlled `p1` seat and three server-controlled AI seats in the selected order

#### Scenario: Selection crosses an ownership or format boundary
- **WHEN** a requested deck is absent, deleted, owned by another user, non-Commander, duplicated as an opponent, also used as the human deck, or the opponent count is not exactly three
- **THEN** the system rejects the table without starting a session or exposing another owner's deck contents

#### Scenario: Shared readiness input is unavailable
- **WHEN** the ruleset or banlist snapshot is missing or incomplete, a banlist entry remains unresolved or ambiguous, or the catalog is not Commander-ready
- **THEN** the system reports the applicable table-scoped blocker and prevents startup

#### Scenario: Selected deck is invalid or unsupported
- **WHEN** a selected deck fails Commander construction, contains a card matching a resolved card-specific `banned` banlist entry, or requires a capability the current playtester does not support
- **THEN** the system reports the applicable deck-scoped blockers and prevents startup without implying broader or complete card coverage

#### Scenario: Entire selected table is ready
- **WHEN** the shared inputs and all four selected decks pass the current readiness checks
- **THEN** the system reports the table ready with no blockers and permits subsequent session construction; the readiness result does not reserve that exact snapshot or guarantee that the later independent load reuses its fingerprint if source data changes concurrently

### Requirement: Deterministic Four-Deck Snapshot Adapter And Readiness Report
The system SHALL convert the selected decks into deterministic, persistence-independent game inputs. The adapter MUST preserve seat order, start every seat at forty life, place designated commanders in the command zone, include positive-quantity mainboard cards in libraries, and exclude sideboard and maybeboard cards. The session fingerprint SHALL bind the request seed, policy settings, AI policy version, versioned ruleset, banlist, catalog and capability snapshots, and selected-deck fingerprints. The readiness report SHALL expose deterministic table and deck blockers together with session and aggregate-snapshot fingerprints, ruleset status/version, banlist snapshot identity/status/unresolved count, catalog readiness, capability-bundle version, and unsupported-card count. Selected-table coverage SHALL additionally expose the selected-deck fingerprints and ruleset, banlist, catalog, capability, and AI-policy versions. Neither report SHALL claim a standalone catalog-data fingerprint.

#### Scenario: Equivalent source data has different load order
- **WHEN** the same selected decks and versioned inputs are loaded in a different persistence or association order
- **THEN** the system produces the same ordered seats, deck fingerprints, aggregate snapshot digest, and session fingerprint

#### Scenario: Deterministic session input changes
- **WHEN** the seed, policy version, versioned snapshot, selected commander, or positive-quantity mainboard contents changes
- **THEN** the affected deck, snapshot, or session fingerprint changes and the resulting inputs remain reproducible

#### Scenario: Snapshot crosses the rules boundary
- **WHEN** selected decks are converted into game-engine inputs
- **THEN** the adapter returns plain deterministic values rather than persistence records and initializes the four canonical seats

#### Scenario: Readiness report is generated
- **WHEN** the selected table is evaluated for readiness
- **THEN** the report groups table and deck blockers and records session and aggregate-snapshot fingerprints plus the bounded readiness status, version, and count facts

#### Scenario: Selected-table coverage is generated
- **WHEN** capability coverage is evaluated for the selected table
- **THEN** the report records session, aggregate-snapshot, and selected-deck fingerprints plus ruleset, banlist, catalog, capability, and AI-policy versions without claiming a standalone catalog-data fingerprint

### Requirement: Ephemeral Viewer-Scoped Session With Deterministic Legal-Action AI
The system SHALL keep authoritative playtest state in memory behind an owner-scoped server boundary. It SHALL map the authenticated owner to the `p1` viewer and each server-controlled AI to its corresponding `p2` through `p4` viewer, and SHALL consume the viewer projections supplied by `mtg-rules-capabilities` rather than exposing raw engine state. Hidden-zone projection semantics are owned by `mtg-rules-capabilities`; this capability SHALL expose common action-log metadata to every viewer and player-private log metadata only to the matching seat. The current local topology supports one application process; a page remount or process restart SHALL discard an active session and require a new readiness check and start.

The direct session command boundary SHALL accept only the human seat, a current legal action identifier, an expected state hash, and declared caller-input keys whose values are within the shapes currently handled by `mtg-rules-capabilities`. It MUST reject a non-human seat, forged action identifier, stale expected hash, or unexpected caller-input key without mutating the game. AI seats SHALL choose only from current legal actions in their viewer-scoped contexts, derive supported inputs from published options when present, and MAY derive the bounded bottom-of-library choice from the acting viewer's visible hand when that action intentionally publishes no options. They SHALL resolve ties deterministically from stable decision inputs and stop at a human choice, terminal state, no-action state, explicit error, or configured step budget.

#### Scenario: Owner starts a ready ephemeral session
- **WHEN** the authenticated owner starts a table whose readiness result is ready
- **THEN** the system creates an in-memory authoritative session, maps the owner to `p1`, maps the opponents to server-controlled `p2` through `p4`, and returns the `p1` viewer projection rather than raw engine state

#### Scenario: Session is remounted or the local process restarts
- **WHEN** the deck page remounts or the single local application process restarts
- **THEN** the prior session is absent and the owner must check readiness and start again, with no persistence or failover promise

#### Scenario: Direct human command is current
- **WHEN** the direct session boundary receives the human seat, a current legal action identifier, the current expected state hash, and valid required inputs
- **THEN** it applies the action once, advances the state hash, and appends the engine input and before-and-after hashes to the replay log

#### Scenario: Direct command is stale or forged
- **WHEN** the direct session boundary receives an AI seat, non-current action identifier, old expected state hash, or unexpected caller-input key
- **THEN** it rejects the command without mutating the authoritative game or appending a successful action entry

#### Scenario: Viewer reads the session action log
- **WHEN** a public or player viewer receives an action-log entry
- **THEN** every viewer receives the common public metadata and only the matching player seat receives that entry's player-private metadata

#### Scenario: AI evaluates the same legal decision context
- **WHEN** the viewer identity, seed, policy version and settings, legal actions, published input options, and viewer-scoped state are unchanged
- **THEN** the AI selects the same current legal action and supported inputs with the same recorded reason

#### Scenario: Automated advancement reaches a boundary
- **WHEN** AI advancement reaches a human choice, terminal state, no legal actions, unsupported required input, explicit failure, or the configured step budget
- **THEN** the system stops with the applicable reason instead of inventing an illegal choice or running without bound

#### Scenario: Engine action log is replayed with retained hashes
- **WHEN** the log is replayed from its original session inputs
- **THEN** each entry must match its retained before-state hash, successfully apply its retained player, action identifier, and engine input, and produce its retained after-state hash or replay stops at that entry

### Requirement: Authenticated Browser Playtester And Mutation Invalidation
The authenticated deck experience SHALL provide a Commander-only playtester that lets the owner choose three eligible opponents, inspect grouped readiness blockers, start only a ready table, and interact with the `p1` viewer projection, current legal actions, and action results. Browser events SHALL submit an action identifier and applicable published choices; the server SHALL resolve that identifier against the current server-held legal-action view and supply its current state hash to the direct session boundary.

An active-deck Commander or relevant mainboard mutation performed through the deck page SHALL clear that page's active session. A selected opponent's changed Commander or relevant mainboard fingerprint that is visible to the pre-action fingerprint check SHALL make the session stale before that action is applied.

#### Scenario: Owner completes a ready browser journey
- **WHEN** the owner selects three eligible opponents for a ready Commander deck and starts the playtest
- **THEN** the browser presents the `p1` viewer projection, current server-published choices, opponent public information, and action results without exposing raw game state

#### Scenario: Browser submits a missing or forged recognized choice
- **WHEN** a current legal action requires a recognized choice key and the browser omits it or supplies an unoffered value for that key
- **THEN** the server rejects the request or uses only the immutable target already bound into the resolved legal action and does not apply the forged value

#### Scenario: Active deck changes on its page
- **WHEN** the owner changes the active deck's Commander or relevant mainboard contents through the current deck page
- **THEN** the browser clears the active playtest and requires a fresh readiness check and start

#### Scenario: Selected opponent changes elsewhere
- **WHEN** a selected opponent's Commander or relevant mainboard fingerprint has changed by the time the next human action performs its pre-action fingerprint check
- **THEN** that action detects the mismatch, rejects the session as stale, clears the browser session view, and requires a fresh readiness check and start

#### Scenario: Non-Commander deck is opened
- **WHEN** an authenticated owner opens a non-Commander deck
- **THEN** the browser identifies that the current playtester supports Commander decks only and does not offer a startable opponent table
