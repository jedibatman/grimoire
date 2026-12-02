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
The system SHALL convert the selected decks into deterministic, persistence-independent game inputs. The adapter MUST preserve seat order, start every seat at forty life, place designated commanders in the command zone, include positive-quantity mainboard cards in libraries, and exclude sideboard and maybeboard cards. The session fingerprint SHALL bind the server-generated session seed, policy settings, AI policy version, versioned ruleset, banlist, catalog and capability snapshots, and selected-deck fingerprints. The readiness report SHALL expose deterministic table and deck blockers together with session and aggregate-snapshot fingerprints, ruleset status/version, banlist snapshot identity/status/unresolved count, catalog readiness, capability-bundle version, and unsupported-card count. Selected-table coverage SHALL additionally expose the selected-deck fingerprints and ruleset, banlist, catalog, capability, and AI-policy versions. Neither report SHALL claim a standalone catalog-data fingerprint.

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
The system SHALL keep authoritative playtest state in memory behind an owner-scoped server boundary. It SHALL map the authenticated owner to the `p1` viewer and each server-controlled AI to its corresponding `p2` through `p4` viewer, and SHALL consume the viewer projections supplied by `mtg-rules-capabilities` rather than exposing raw engine state. Hidden-zone projection semantics are owned by `mtg-rules-capabilities`; this capability SHALL expose common action-log metadata to every viewer and player-private log metadata only to the matching seat. The current local topology supports one application process; a process restart SHALL discard every active session and require a new readiness check and start. A browser reload of the playtest page SHALL resume a live session through its owner-bound handle, and a handle whose session is gone SHALL return the owner to a new readiness check and start.

The direct session command boundary SHALL accept only the human seat, a current legal action identifier, an expected state hash, and declared caller-input keys whose values are within the shapes currently handled by `mtg-rules-capabilities`. It MUST reject a non-human seat, forged action identifier, stale expected hash, or unexpected caller-input key without mutating the game. AI seats SHALL choose only from current legal actions in their viewer-scoped contexts, derive supported inputs from published options and the viewer-scoped state, declare attackers and blockers and answer a commander's command-zone choice as "Deterministic AI Combat And Commander Choices" states, and MAY derive the bounded bottom-of-library choice from the acting viewer's visible hand. They SHALL resolve ties deterministically from stable decision inputs and stop at a human choice, terminal state, no-action state, explicit error, or configured step budget.

#### Scenario: Owner starts a ready ephemeral session
- **WHEN** the authenticated owner starts a table whose readiness result is ready
- **THEN** the system creates an in-memory authoritative session, maps the owner to `p1`, maps the opponents to server-controlled `p2` through `p4`, and returns the `p1` viewer projection rather than raw engine state

#### Scenario: Local process restarts
- **WHEN** the single local application process restarts
- **THEN** the prior session is absent and the owner must check readiness and start again, with no persistence or failover promise

#### Scenario: Playtest page reloads
- **WHEN** the owner reloads the playtest page while its session is still live in the process
- **THEN** the browser resumes the same session through its owner-bound handle; if the session is gone, the owner sees that it ended and must check readiness and start again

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

### Requirement: Single-Process Ephemeral Session Store
The `Playtesting` feature SHALL keep every authoritative playtest session in the memory of the one `web` process, in a store registered only in the `web` runtime mode. The store MUST NOT be registered in the `worker`, `migrate`, or any one-shot command mode. A session entry MUST hold the owner's user identifier, the human deck identifier, the immutable session inputs, the current immutable game value, the action log, the status, the last stop reason, and the idempotency ledger. Each session identifier MUST be 128 random bits from a cryptographic random source, written as unpadded base64url, and MUST NOT be used as a credential. A command MUST publish its next state with one atomic reference swap, so a reader never sees a partly applied command. The game value and the omniscient projection MUST NOT leave the entry. Session state MUST NOT be written to PostgreSQL, a file, Data Protection, or browser storage; the browser MAY keep only the opaque session handle, as "Playtest Reload Resume And Stale Handles" states.

#### Scenario: Start a session in the web process
- **WHEN** the owner starts a ready table
- **THEN** the store holds one new entry bound to that owner and the human deck, no database row or file is written for it, and the browser stores at most its opaque handle

#### Scenario: Inspect a non-web runtime mode
- **WHEN** the architecture suite examines the service registrations of the `worker`, `migrate`, and one-shot command modes
- **THEN** none of them registers the playtest session store

#### Scenario: Read during a command
- **WHEN** a read of a session runs while a command on it is applying
- **THEN** the read returns either the whole state before the command or the whole state after it

### Requirement: Playtest Session Expiry, Caps, And Restart Loss
A playtest session SHALL expire 2 hours after the owner's last successful request for it, and 12 hours after it started, whichever comes first. Both limits MUST be configuration options bounded between 1 minute and 24 hours, and startup MUST fail on a value outside the bounds. Expiry MUST be checked on every lookup, so an expired session is never served, and a periodic sweep on the same injected clock MUST remove expired entries. Each user MAY hold at most 3 live sessions; a fourth start MUST first evict that user's least recently touched session. The process MAY hold at most 16 live sessions; a start at that cap MUST be refused with `503` `playtest-capacity` and a `Retry-After` header, and MUST NOT evict another user's session. The owner MUST be able to end a session explicitly. Removing a session by deletion, eviction, or expiry MUST NOT wait for its command gate and MUST free its cap slot at once; a command that holds or awaits the gate of a removed session MUST publish nothing and answer `404` `playtest-session-not-found`. Stopping, restarting, or crashing the web process MUST lose every session, with no persistence, failover, or catch-up.

#### Scenario: Let a session idle out
- **WHEN** the injected clock passes 2 hours after the owner's last request for a session
- **THEN** the next lookup answers `404` `playtest-session-not-found` even before a sweep runs, and the sweep removes the entry

#### Scenario: Reach the absolute lifetime
- **WHEN** an owner keeps a session active for more than 12 hours after its start
- **THEN** the session expires as if idle and answers `404` `playtest-session-not-found`

#### Scenario: Start a fourth session
- **WHEN** a user with 3 live sessions starts another
- **THEN** that user's least recently touched session is removed and the new session starts

#### Scenario: Start at the global cap
- **WHEN** a user under their own cap starts a session while 16 sessions are live
- **THEN** the start answers `503` `playtest-capacity` with `Retry-After`, and every existing session stays live

#### Scenario: Restart the web process
- **WHEN** the `web` process stops and starts while sessions are live
- **THEN** every earlier session identifier answers `404` `playtest-session-not-found`, no table gained a row, and a new start works

#### Scenario: Evict a session while a command holds its gate
- **WHEN** a delete, a per-user eviction, or an expiry removes a session while one command on it holds the gate and another waits
- **THEN** the removal completes without waiting, the cap slot is free, the held command publishes nothing and answers `404` `playtest-session-not-found`, and the waiting command answers the same `404`

### Requirement: Playtest Command Ordering And Idempotency
Every action and continue command SHALL apply under a per-session gate, one at a time, and commands on different sessions MUST NOT block each other. Waiting for the gate MUST time out after 10 seconds with `409` `playtest-state-conflict`. An action or continue command MUST carry `commandId`, a client-generated UUID, and `expectedStateHash`, the state hash of the view the browser rendered. Under the gate, the server MUST check in this order and stop at the first failure: that the session is still live; the idempotency ledger; the session status; the expected state hash against the current one; for an action, the action identifier and its choices against the current legal actions and published options; the freshness of the four selected decks; and then the rules library's untrusted boundary, to which it passes its own current state hash. The session MUST keep a ledger of the last 16 applied commands with a SHA-256 of each request's canonical JSON: a repeated `commandId` with the same digest MUST return the current view marked as replayed without applying anything, even when its expected state hash is no longer current, and a repeated `commandId` with a different digest MUST answer `409` `playtest-command-reused`. A hash mismatch MUST answer `409` `playtest-state-conflict` with the current view and change nothing. A freshness failure MUST remove the session and answer `409` `playtest-stale` with the stale deck identifiers, sorted. After a successful human action, the server MUST advance the AI seats under the same gate with a budget of 25 steps and report the stop reason and step count; when an AI step fails, the human action and the AI steps before it MUST stay applied and the failure reason MUST be reported. A continue command MUST be accepted only when the last stop reason was `budget_exhausted` and the next choice belongs to an AI seat. Start MUST NOT advance the AI.

#### Scenario: Race two commands from one view
- **WHEN** 50 parallel actions carry the same expected state hash and distinct command identifiers
- **THEN** exactly one applies, every other answers `409` `playtest-state-conflict` with the current view, and replaying the log reproduces every retained hash

#### Scenario: Retry a command
- **WHEN** the browser resends an applied command with the same `commandId` and body
- **THEN** the response is the current view marked as replayed and the game is unchanged

#### Scenario: Retry a command after the state moved on
- **WHEN** the browser resends an applied command with the same `commandId` and body after a later command changed the state hash
- **THEN** the ledger answers first: the response is the current view marked as replayed, not `409` `playtest-state-conflict`, and the game is unchanged

#### Scenario: Reuse a command identifier
- **WHEN** a command reuses an applied `commandId` with a different body
- **THEN** it answers `409` `playtest-command-reused` and the game is unchanged

#### Scenario: Send a forged choice while a deck is stale
- **WHEN** an action carries an unrecognized choice key while a selected deck has changed
- **THEN** choice mapping runs before freshness, so it answers `422` `playtest-action-rejected`, the session stays, and no deck is read

#### Scenario: Edit a selected deck mid-session
- **WHEN** the mainboard, commanders, or format of a selected deck changes, or the deck is deleted, and the owner then takes a valid action
- **THEN** the action answers `409` `playtest-stale` with that deck's identifier, the session is removed, and no rules call is made

#### Scenario: Continue after an exhausted budget
- **WHEN** an AI advance stops at `budget_exhausted` with an AI seat to act, and the owner continues
- **THEN** the AI advances up to another 25 steps; a continue in any other state answers `422` `playtest-action-rejected` with reason `nothing_to_advance`

#### Scenario: Fail during AI advancement
- **WHEN** an AI step fails after an applied human action
- **THEN** the human action and the earlier AI steps stay applied, and the response reports the AI failure reason

### Requirement: Playtest Browser Transport And Ownership Boundary
The playtester SHALL be served only through plain JSON request and response operations under `/app-api/playtests/**`, never under the Decks prefix `/app-api/decks/**`, with no server-sent events, WebSocket, or polling. Every operation MUST require the session-cookie `AuthenticatedUser` policy, MUST require antiforgery on unsafe methods, MUST limit request bodies to 16 KiB, and MUST report failures as Problem Details. The operations MUST be: read the setup for an owned deck; preview readiness for selected opponents; start a session; read a session; apply an action; continue the AI; and end a session. An unknown, expired, deleted, evicted, malformed, or foreign session identifier MUST answer the same `404` `playtest-session-not-found` body. An unowned, missing, or malformed human deck identifier MUST answer `404` `deck-not-found` before any opponent check. The opponents MUST then be checked in this order, each failure answering `400` validation on `opponentDeckIds`: a malformed identifier, treated as not found ("One selected deck is no longer available."); a count other than three ("Choose exactly three opponent decks."); a duplicate ("Choose three different opponent decks."); the human deck as an opponent ("The active deck cannot also be an opponent."); an absent, deleted, or foreign deck ("One selected opponent deck is no longer available."); and a non-Commander deck ("Every selected deck must use the Commander format."). Absent and foreign decks MUST share one message. No request field MAY select a seat, an actor, or a viewer: the server MUST always act as `p1` and render the `p1` projection. Each action MUST accept only the choices its published inputs declare (a target object, a target player, a scry-bottom selection, a life payment, an X value, a mana color, a card to reveal, a set of attackers, a set of blockers, a library card, or a set of hand cards to put on the bottom), each value MUST be checked against the published options, any other choice key MUST be rejected as `unexpected_action_args`, and a missing required choice MUST be rejected. No operation MAY be added to the public `/api/v1` surface.

#### Scenario: Read another user's session
- **WHEN** a signed-in user requests, acts on, continues, or deletes another user's session
- **THEN** each answers the same `404` `playtest-session-not-found` body as an unknown identifier, and the session is unchanged

#### Scenario: Call with a bearer token
- **WHEN** a request to any playtest operation carries only a bearer access token
- **THEN** it answers `401` and touches no session

#### Scenario: Select a foreign opponent deck
- **WHEN** the owner requests readiness or a start with another user's deck as an opponent
- **THEN** it answers `400` validation on `opponentDeckIds` with the same message as for a missing deck

#### Scenario: Send a malformed opponent identifier
- **WHEN** a readiness or start request names a malformed opponent identifier and only two opponents
- **THEN** it answers `400` validation on `opponentDeckIds` with "One selected deck is no longer available.", because the malformed identifier is checked before the count

#### Scenario: Choose the wrong number of opponents
- **WHEN** a readiness or start request names two valid opponent decks
- **THEN** it answers `400` validation on `opponentDeckIds` with "Choose exactly three opponent decks."

#### Scenario: Send a forged choice
- **WHEN** an action carries a choice key that its published inputs do not declare, or a value outside the published options
- **THEN** it answers `422` `playtest-action-rejected` with its reason code and the game is unchanged

#### Scenario: Enumerate the public surface
- **WHEN** the public OpenAPI document is generated
- **THEN** it contains no playtest operation

#### Scenario: Bottom cards after a second mulligan
- **WHEN** the owner applies `bottom_hand` with `objectIds` naming exactly the owed number of distinct published hand cards
- **THEN** the action applies and those cards go to the bottom of the library; a list of another length or with an unpublished card answers `422` `playtest-action-rejected` and the game is unchanged

### Requirement: Playtest Readiness Inputs And Snapshot Adapter
Starting a session SHALL load the four constructions, their card facts, the latest completed ruleset, the latest completed Commander banlist snapshot with its entries, and the Commander catalog readiness flag once each, and readiness and the snapshot bundle MUST both be built from those values. Card facts MUST come from the Catalog deck card facts contract, so a card whose legalities that contract withholds is validated without them. The latest completed ruleset MUST be chosen by `ingested_at` and then `inserted_at`, both descending. Each deck MUST be validated through the explicit-input form of the published Decks Commander validation contract with its loaded construction and card facts, no banlist snapshot, and the loaded readiness flag, and the banlist violation blockers MUST come from the loaded banlist entries, so a ban is reported once. The readiness preview MUST evaluate the same inputs and reserve nothing. The adapter MUST map `p1` to the human deck and `p2` to `p4` to the opponents in request order, start every seat at 40 life, place commanders in their deck's commander order, build each library from positive-quantity mainboard copies only, sort the catalog snapshots by case-folded name and then identifier, build the capability bundle from the loaded card facts and the process's support manifest through the rules library's compiled grants at the Unix epoch, so the bundle's capability version is its digest version and no fixed version is named, and carry the ruleset and banlist manifests, including an absent manifest, with the AI policy version `playtester-ai-policy-v2` and the catalog version `deck-playtest-catalog-v1`. The seed of a started session MUST be 128 random bits from a cryptographic random source, and no request field MAY choose it.

#### Scenario: Start a ready table
- **WHEN** the owner starts with three valid opponents and a ready table
- **THEN** each input is loaded once, readiness and the bundle use the same values, and the response is `201` with the `p1` view

#### Scenario: Start a blocked table
- **WHEN** a start's readiness reports any table or deck blocker
- **THEN** it answers `422` `playtest-not-ready` with the grouped readiness report and creates no session

#### Scenario: Edit only a sideboard
- **WHEN** the owner changes only the sideboard or maybeboard of a selected deck mid-session
- **THEN** the deck fingerprint is unchanged and the next action is not stale

#### Scenario: Validate a card with withheld legality
- **WHEN** a selected deck holds a card whose legalities the Catalog deck card facts contract withholds
- **THEN** its validation reports that card's Commander legality as unavailable, as Commander validation does for an empty legality map, and does not report a legality error for it

#### Scenario: Start with a card the manifest no longer matches
- **WHEN** a selected deck holds a card whose current catalog facts differ from its support manifest row
- **THEN** the bundle marks that card unsupported with the stale-manifest reason, and readiness reports it as it reports any unsupported card

### Requirement: Deterministic Playtest Fingerprints, AI Tie-Breaks, And Replay
Deck and session fingerprints SHALL be the rules library's domain-tagged canonical hash of plain values. A deck fingerprint MUST use the tag `playtest-deck` over the deck identifier, format, second-precision `updated_at`, the ordered commanders, and the positive-quantity mainboard in a fixed order, and MUST exclude the sideboard and maybeboard. A session fingerprint MUST use the tag `playtest-session` over the seed, the policy settings, the AI policy version, the snapshot bundle digest, and the deck fingerprints in seat order. The AI policy MUST score each current legal action with a fixed score per action type, or per kind of decision within a type (for example, a commander cast or another cast, or a command-zone return or a graveyard choice), MUST order decisions by descending score and then by the rules library's seeded rank of the seed, the acting seat, and the candidate's identifier, and MUST use the same seeded rank for every option tie it breaks. The AI policy MUST accept only the viewer-scoped decision context and MUST have no entry point that accepts a game value. Every session's action log MUST replay from its session inputs through the rules library's replay and reproduce every retained hash.

#### Scenario: Load the same table in another order
- **WHEN** the adapter builds a table whose decks, entries, and commanders arrive in shuffled association orders
- **THEN** the seats, deck fingerprints, snapshot bundle digest, and session fingerprint are identical to those of the unshuffled build

#### Scenario: Repeat an AI decision
- **WHEN** the AI evaluates the same viewer-scoped context with the same seed twice, in two processes
- **THEN** it selects the same legal action and inputs with the same reason and tie-break ranks

#### Scenario: Replay a played session
- **WHEN** a session's action log is replayed from its session inputs after a browser journey or a seeded walk
- **THEN** every entry reproduces its retained before and after state hashes

### Requirement: Playtest Reload Resume And Stale Handles
A live playtest session SHALL survive a browser reload of `/decks/:id/playtest`, and SHALL still be lost on a server restart. The browser MUST keep the session handle only in the Session Storage entry `grimoire:playtest`, holding exactly the route's deck identifier and the handle, and MUST NOT place it in a URL, Local Storage, or IndexedDB. The handle MUST NOT be a credential: every read and command MUST still be bound to the owner recorded in the entry, and a foreign, expired, deleted, evicted, unknown, or malformed handle MUST answer the same `404` `playtest-session-not-found` body. On a `404` for a stored handle, including after a server restart, the browser MUST remove the entry, show the setup state, and announce in the polite live region that the playtest has ended and readiness must be checked again. The browser MUST remove the entry when the owner leaves the route, signs out, or receives a stale or principal-changed answer. Before a sign-out started from the playtest page's tab, the browser MUST end the live session with its `DELETE` while still signed in, waiting at most two seconds and never blocking the sign-out on it.

#### Scenario: Reload during a live game
- **WHEN** the owner reloads `/decks/:id/playtest` while its session is live
- **THEN** the browser reads the session with the stored handle and renders the same table with the same state hash

#### Scenario: Reload after a server restart
- **WHEN** the web process restarted after the handle was stored and the owner reloads the page
- **THEN** the read answers `404` `playtest-session-not-found`, the browser removes the entry, shows setup, and announces that the playtest has ended

#### Scenario: Use a handle from another user's tab
- **WHEN** a signed-in user presents a handle that belongs to another user's session
- **THEN** it answers the same `404` `playtest-session-not-found` body as an unknown handle, and the owner's session is unchanged

#### Scenario: Open the playtester in a second tab
- **WHEN** the owner opens the same playtest URL in a new tab while a session is live in the first
- **THEN** the new tab starts at setup, because Session Storage is per tab, and the first tab's session is unchanged

#### Scenario: Sign out during a live game
- **WHEN** the owner signs out in the tab that holds a live session
- **THEN** the browser sends the session's `DELETE` before the sign-out request, the session's slot is free at once, and the entry is gone

### Requirement: Playtest Wire Redaction
Every playtest response SHALL be built only from the `p1` projection and the `p1`-redacted action log. The omniscient projection, the public projection, and every other seat's view MUST NOT be serialized. Permuting card contents among each opponent's hidden hand and library objects, and among `p1`'s library, MUST leave every response body byte-identical apart from its hash fields. An opponent's hidden card name MUST NOT appear in any response or in the rendered page.

#### Scenario: Permute hidden cards
- **WHEN** the redaction suite permutes hidden card contents at every checkpoint of a session and repeats each request
- **THEN** every response body is byte-identical apart from the hash fields

#### Scenario: Inspect the response graph
- **WHEN** a reflection test walks the playtest response types
- **THEN** no type can carry the omniscient or public projection or another seat's view

### Requirement: Playtest Resource Budget
With the app and database limited to 2 CPUs and 2 GiB, concurrency 1, 5 warm-up requests, and 3 repetitions of 20 requests on the validation fixture tables, the playtester SHALL keep a session read at or below 50 ms p95, an action with AI advancement at or below 400 ms p95, a start at or below 2,000 ms p95, and a readiness preview at or below 1,500 ms p95. Sixteen live sessions, each advanced 500 steps, MUST add at most 512 MiB to the process working set. A missed budget MUST NOT be relaxed without the Repository Owner's decision.

#### Scenario: Measure the budgets
- **WHEN** the resource suite runs under the stated limits
- **THEN** every p95 and the memory growth are within their budgets, and the results are recorded as evidence

### Requirement: Deterministic AI Combat And Commander Choices
The AI policy SHALL decide combat and the commander command-zone choice from its viewer-scoped context alone, deterministically, with the seeded rank of the seed, the acting seat, and the candidate's identifier breaking every tie. When it declares attackers it MUST attack a single defending player, the one with the lowest life among those the options name, and MUST attack with each creature of positive power that has an option against that player and that no untapped creature of that player could block, kill, and survive. When it declares blockers it MUST draw every block from the published `declare_blockers` rows, use each blocker at most once and give each attacker at most one blocker, and decide in three passes over the attackers aimed at it, strongest first: first block each attacker with the weakest unused blocker that kills it and survives; then each remaining attacker with the weakest unused blocker that survives; and then, while the unblocked attackers' total power is at least its life or an unblocked commander would bring its commander damage to 21, block the first unblocked attacker that has a published row with an unused blocker, ordering attackers whose commander damage would reach 21 first and then by power, re-evaluating after each block and stopping when no such attacker remains. A creature with no power or toughness counts as 0, and a creature is indestructible exactly when the rules library treats it so. It MUST return its own commander to the command zone. Each decision MUST record its reason (`declare_attacks`, `decline_attacks`, `declare_blocks`, `decline_blocks`, `return_commander_to_command_zone`, or `assign_combat_damage`), and the AI policy version MUST change with these decisions.

#### Scenario: Attack with safe creatures
- **WHEN** an AI seat declares attackers and one of its creatures could be blocked, killed, and survived by the defender's untapped creature while another could not
- **THEN** it attacks the lowest-life opponent with only the second creature and records `declare_attacks`

#### Scenario: No safe attacker
- **WHEN** every creature an AI seat could attack with has a punishing potential blocker
- **THEN** it declares no attackers and records `decline_attacks`

#### Scenario: Block well and survive
- **WHEN** an AI seat is attacked by creatures it can kill and survive, and by unblocked damage that would otherwise be lethal
- **THEN** it makes the killing blocks first and chump-blocks only as needed to survive, and records `declare_blocks`

#### Scenario: The AI's commander dies
- **WHEN** an AI seat's commander dies to a state-based action
- **THEN** the AI returns it to the command zone and records `return_commander_to_command_zone`

#### Scenario: The human's commander dies
- **WHEN** the human's commander dies to a state-based action
- **THEN** AI advancement stops at the human choice, and the human sees the two command-zone actions
