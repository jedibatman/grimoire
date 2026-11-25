## ADDED Requirements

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

## MODIFIED Requirements

### Requirement: Playtest Readiness Inputs And Snapshot Adapter
Starting a session SHALL load the four constructions, their card facts, the latest completed ruleset, the latest completed Commander banlist snapshot with its entries, and the Commander catalog readiness flag once each, and readiness and the snapshot bundle MUST both be built from those values. Card facts MUST come from the Catalog deck card facts contract, so a card whose legalities that contract withholds is validated without them. The latest completed ruleset MUST be chosen by `ingested_at` and then `inserted_at`, both descending. Each deck MUST be validated through the explicit-input form of the published Decks Commander validation contract with its loaded construction and card facts, no banlist snapshot, and the loaded readiness flag, and the banlist violation blockers MUST come from the loaded banlist entries, so a ban is reported once. The readiness preview MUST evaluate the same inputs and reserve nothing. The adapter MUST map `p1` to the human deck and `p2` to `p4` to the opponents in request order, start every seat at 40 life, place commanders in their deck's commander order, build each library from positive-quantity mainboard copies only, sort the catalog snapshots by case-folded name and then identifier, build the capability bundle `initial-capabilities-v1` with its initial capabilities at the Unix epoch, and carry the ruleset and banlist manifests, including an absent manifest, with the AI policy version `playtester-ai-policy-v2` and the catalog version `deck-playtest-catalog-v1`. The seed of a started session MUST be 128 random bits from a cryptographic random source, and no request field MAY choose it.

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
