## Context

`migrate-commander-playtesting` is umbrella child 5.7 (`openspec/changes/modernize-grimoire-platform/`: Decision 2, Decision 3, Decision 7's "Playtest session" row, Decision 9, gate G8, and task 5.7). **Status: draft, revised after plan-review Round 1 (2026-11-21).** Apply is gated on `port-mtg-rules-kernel` (5.6) and `migrate-decks-and-import` (5.5). Decision 2 names the parts that start earlier. Its other prerequisites, the bootstrap, identity, and catalog-read children, are archived. `migrate-catalog-ingestion-operations` has committed its Slice 3 shape-version table and its Slice 4 import engine.

**Discovery (2026-11-21).** One read-only pass covered:

- `AGENTS.md`, the umbrella, and the governance spec;
- the kernel, decks, collection, and ingestion drafts;
- the main `commander-playtesting`, `mtg-rules-capabilities`, `deck-management-and-import`, platform, frontend, and delivery specs;
- the Phoenix playtest code and tests;
- the target backend and frontend.

Nothing read or wrote the preserved database.

**The Phoenix reference** (frozen, read only):

| Area | Modules | Notes |
| --- | --- | --- |
| Entry points | `decks.ex` 85–206: `list_playtest_opponent_candidates/3`, `build_playtest_request/4`, `build_playtest_session/3`, `current_playtest_deck_fingerprints/2`, `validate_playtest_readiness/3`, `start_playtest_session/3` | every function is owner-scoped through `%Scope{}`. Start loads the four decks twice, once for readiness and once to build |
| Adapter | `decks/playtest_adapter.ex` (358 lines) | versions `playtester-ai-policy-v1`, `initial-capabilities-v1`, `deck-playtest-catalog-v1`, and `@deterministic_built_at ~U[1970-01-01 00:00:00Z]` (20–23). A deck fingerprint hashes `deck_id`, `format`, `updated_at`, the ordered commanders, and the positive-quantity mainboard. Sideboard and maybeboard are excluded, `updated_at` is included. Its own canonicalizer turns dates into ISO 8601 strings, maps into sorted `{key, value}` tuple lists, and tuples into lists, then applies `term_to_binary` and SHA-256 |
| Readiness | `decks/playtest_readiness.ex` (346) | table blockers (ruleset, banlist snapshot, unresolved banlist entries, Commander catalog) and per-deck blockers (`CommanderValidationReport`, card-specific bans, unsupported capabilities), plus the facts |
| Coverage | `decks/playtest_coverage.ex` (236), `mix/tasks/grimoire.playtest.coverage.ex` (340) | selected-table mode needs `--user-email`, `--human-deck-id`, and three `--opponent-deck-id`, and seeds from `sha256(["playtest-coverage-v1", ids…])`. `--commander-catalog` covers every Commander-legal card. `--json` writes a file |
| Session | `decks/playtest/session_state.ex` (484), `action_log_entry.ex` (62), `playtest_session.ex`, `playtest_request.ex` | an in-memory struct. `apply_human_action/6` checks status, then the human seat, then selected-deck fingerprints, then the kernel boundary. `advance_ai_until_human_choice/2` defaults to `max_steps: 25`. Read models come from `player_view/2`, `public_view/1`, and `ai_decision_context/2`; `replay_action_log/2` replays |
| AI | `decks/playtest/opponent_policy.ex` (401) | a fixed score per action type. Ties break on `sha256(term_to_binary({seed, player_id, value}))` (394–400). It refuses a raw `%Game{}` |
| Browser | `deck_live/show.ex` 1246–1345 and 1655–1960, `deck_live/playtester_panel.ex` (1,484) | the session lives in the socket assigns (`:playtest_session_state`). Start does not advance the AI, and each human action does. The browser maps five recognized choices: `target-object-id` for `activate_ability`, `target-player-id` for `pass_priority`, `scry-bottom` (optional), `pay-life` for `play_land` (optional), and `x-value`. Each choice is validated against the published options, and any other choice key is `unexpected_action_args`. The expected state hash comes from the server-held view. A stale session or a missing or non-Commander selected deck clears the session |
| Process model | none | no GenServer, Registry, PubSub, ETS, timer, or TTL. The session lives and dies with the LiveView process. Expiry is the tab closing, a remount, or a restart |
| Rules data | `mtg.ex` | `ingest_ruleset_from_file/2` and `ingest_ruleset_from_url/2` (through `Req`), and `latest_ruleset/0` (completed only, ordered by `ingested_at` then `inserted_at`, both descending). `ingest_banlist_snapshot/2` resolves each name by `lower(name)` against MTG Scryfall Oracle cards: one match is `resolved`, none is `unresolved`, several are `ambiguous`, and a category is never resolved. Its `source_sha256` is the SHA-256 of `Jason.encode!` over an atom-keyed map (256–262), whose key order depends on the VM. Neither has a Mix task or route |
| Tests | `decks_playtest_test.exs` (40 tests), `deck_live_test.exs` 642–1401 (15 playtest tests), `mtg/rulesets_test.exs` (4; the persistence assertions come to this child), `mtg/banlists_test.exs` (5; the ingestion assertions come to this child) | |

**The target today:**

- **Accounts:** `AccountsPolicies.AuthenticatedUser` (session cookie only, never a bearer token), `ICurrentUserAccessor`, app-API antiforgery, `principal-changed`, and the Problem Details pipeline. The session cookie authenticates only `/app-api`.
- **Catalog:** `ICatalogReadiness` with `CommanderReady`.
- **Platform:** migration step orders 300–700, with 750 reserved by collection, 800 by decks, and 850 by the `migrate-analytics` draft. Diagnostic blocks 1000–1900 are allocated, with 1700 for collection and 1800 for decks, and the analytics draft reserves 2000–2099. `IFeatureHostCommand` and runtime modes exist.
- **Vue:** features under `src/features/*` may not import each other. A closed Problem classifier lives in `src/api/problem.ts`, and `scripts/check-bundle-budgets.mjs` enforces the budgets. `expectStorageAllowlist` in `e2e/support/fixtures.ts` requires Session Storage and IndexedDB to be empty and Local Storage to hold only `grimoire:theme`.
- **Compose:** `compose.target.yml` runs `target-web` and `target-worker` with no restart policy and mounts `.tmp/catalog-imports` read-only at `/imports`.
- **Not yet present:** no `Playtesting` or `Decks` feature exists.

**Handed-over obligations** (umbrella task 5.7, verbatim in substance):

- **From 5.5:** consume the Decks construction reader and the Commander validation contract. Decide where the playtester appears relative to `/decks/:id`. Extend the banlist grants when the writer is added.
- **From 5.6:** build on the library's public surface. Pass the adapter's `builtAt` as the epoch at precision 0, and the manifests as `Term` maps. Port the adapter canonicalizer and the AI hash on `Term` and `EtfEncoder` under the raw-map rule. Never expose the omniscient projection. Extend the golden export. Own the Catalog projection for catalog coverage.
- **Owner decision (2026-11-21):** a playtest survives a browser reload and is still lost on a server restart (OD-1).
- **Owner decision (2026-11-20):** own the ruleset tables, the banlist writers and grant extension, ingestion, every rules and banlist operator command (including rules-ingest on `RulesetStructureParser`), latest-completed ruleset selection, and the "missing or incomplete ruleset" readiness input.
- **Kernel traceability:** the coverage tests `decks_playtest_test.exs` 242 (report assembly), 376, and 419, and the persistence assertions of `rulesets_test.exs`.

## Goals / Non-Goals

**Goals:**

- Move the Commander playtester, its readiness, its AI, its ruleset and banlist writers, and its coverage commands to the target. Match the normative specs and Phoenix's observed behavior, and name every intentional difference.
- Settle the in-process session model for exactly one local web process: ownership, ordering, idempotency, expiry, caps, and explicit restart loss.
- Prove parity with Phoenix-exported goldens, prove security on the wire, and prove the browser journeys with accessibility.

**Non-Goals:**

- **Persistence, replication, or failover of sessions;** surviving a server restart; multi-instance hosting. Each needs a separate state-store and topology change (umbrella Decision 9 and G8). A browser reload resumes a live session (OD-1), which needs no server persistence.
- **Saved games, a replay browser, remote humans, a public simulation API, advanced AI, variable seat counts, or rules approximation.** The umbrella records these as intentionally deferred.
- **Rules kernel changes or new card support:** they belong to `port-mtg-rules-kernel` or a later change that bumps `engine_version`.
- **Deck construction, validation logic, and the banlist table shape:** they stay with `migrate-decks-and-import`.
- **A bearer `/api/v1` playtest operation.**
- **The preserved canonical database:** adopting it belongs to `cut-over-and-retire-phoenix`.

## Decisions

### 1. Capabilities, handoffs, and runtime scope

This child modifies the umbrella-assigned `commander-playtesting`, and also `mtg-rules-capabilities`, `modern-dotnet-platform`, `deck-management-and-import`, `vue-frontend-application`, and `delivery-and-operability`:

- **Why `mtg-rules-capabilities`:** ruleset persistence, banlist ingestion, and both coverage modes are requirements of that capability. The owner moved their target implementation here, and the kernel child lists them as handoffs. This child ADDs target command requirements and proves the baseline ingestion and coverage scenarios without rewording them. It does not touch the kernel child's deltas.
- **Why `modern-dotnet-platform`:** a new feature owns two adopted tables, a migration step, a shape row, grants, an in-process session host, and cross-feature contracts. Granting the banlist `INSERT` from this child's own rules shape step changes the `Decks` persistence requirement from `migrate-decks-and-import`, which that child says a later writer change modifies through its own delta.
- **Why `deck-management-and-import`:** the decks draft's "Target Commander Banlist Read Access" holds the web role to `SELECT` on the banlist tables until this child's rules shape step is registered, and denies every banlist command. Adding `banlist-ingest` and the `INSERT` grant needs a MODIFIED delta of that requirement. Its reader, ordering, and "Decks never writes" rules stay as written.
- **Why `vue-frontend-application`:** a new route group with its own budget, and one Session Storage entry for the session handle (OD-1).
- **Why `delivery-and-operability`:** a diagnostic block, three operator commands, and the single-instance topology rule.
- **Why no `public-api` or `identity-and-access` delta:**
  - The public surface is unchanged. A contract test proves "Enumerate the public REST operations" still holds.
  - The owner scope is enforced here with the existing Accounts policy.
  - The Decks reader and contract additions this child needs were added to the decks draft as a reviewed revision (below) and land in 5.5's own delta. Only the banlist grant and command rule is modified here.
- **ADDED deltas, plus four MODIFIED ones.** Every requirement is ADDED except four:
  - `commander-playtesting` "Ephemeral Viewer-Scoped Session With Deterministic Legal-Action AI", from the synced baseline, so a target reload resumes a live session (OD-1) while a restart and a reference remount still discard it;
  - `vue-frontend-application` "Bounded Frontend Payload And Browser Storage", drafted against the text that ingestion, collection, and decks leave behind;
  - `modern-dotnet-platform` "Decks Feature Owns Deck Persistence", drafted against the decks draft;
  - `deck-management-and-import` "Target Commander Banlist Read Access", drafted against the decks draft.

  The last three are rebased in task 9.1, after their owners archive. Task 9.1 also adds a MODIFIED delta for any synced requirement that enumerates a closed list that omits Playtesting, such as the persistence-context count.
- **Budget groups across siblings.** The decks, analytics, and playtesting drafts each MODIFY the budget requirement, and each draft omits the others' groups (decks omits `playtest` and `analytics`; analytics omits `decks` and `playtest`; this draft omits `analytics`). Whichever of these children archives later rebases its budget delta onto the union of every route group then synced, keeping each sibling's group and budget unchanged. This child archives after decks, so task 9.1 rebases onto at least the `decks` group, and onto `analytics` too when analytics has archived first.
- **Scoped to the target:** every target requirement says "on the target application", so the frozen Phoenix reference stays conformant.

**Umbrella edits, applied in the planning commit (proposed for the orchestrator):**

| Umbrella location | Edit |
| --- | --- |
| Decision 2 child row | capabilities become `commander-playtesting`, `mtg-rules-capabilities`, `modern-dotnet-platform`, `deck-management-and-import`, `vue-frontend-application`, `delivery-and-operability`. Prerequisites become: target identity; the `migrate-decks-and-import` construction reader with Commander deck summaries, Commander validation contract with its explicit-input form, banlist reader, deck shape step, and banlist fact-check exception; the rules kernel's task 2.6, 3.6, and 4.5 commits; the catalog shape step of `migrate-catalog-ingestion-operations`; and the approved single-process topology. The write boundary adds "the `target-web` Compose service runs exactly one instance, checked by the Compose topology test" |
| Enduring handoff table | add this child to the owners of `modern-dotnet-platform`, `deck-management-and-import` (banlist grant and command rule only), and `delivery-and-operability`, and a `mtg-rules-capabilities` row naming `port-mtg-rules-kernel` (kernel) and this child (ruleset persistence, banlist writers, and coverage commands) |
| Decision 7, "Playtest session" row | append "the Compose topology test fails on more than one `target-web` instance; restart loss is proven in process and against the container; a browser reload resumes a live session from a Session Storage handle (Repository Owner, 2026-11-21)" |
| Task 5.7, existing Decks handoff text | replace "consume the Decks construction reader (with its content fingerprint)" with "consume the Decks construction reader with the fields Phoenix's adapter fingerprint hashes; staleness uses the ported adapter fingerprint, not the Decks content fingerprint (`migrate-commander-playtesting` D-7)" |
| Task 5.7 | append the capability list and Decisions 3, 4, 7, 10, and 13 as a dated note: in-process store, request and response JSON without push under `/app-api/playtests/**`, a 2-hour idle and 12-hour absolute expiry, caps of 3 per user and 16 in all, reload resume from a Session Storage handle (owner decision OD-1, 2026-11-21), step order 900, event block 2100–2199, and the sibling route `/decks/:id/playtest` |
| Task 5.5 | append a pointer to the Playtesting handoff revision of the decks draft (its Decision 4 and task 1.6), reviewed before its task 4.1 |
| Task 6.2 | append the cutover handoff below |

**Handoffs:**

| To | Handoff |
| --- | --- |
| `migrate-decks-and-import` (5.5) | **Applied as an explicit revision of the decks draft on 2026-11-21**, in its proposal, Decisions 1, 3, 4, 7, 9, and 12, its spec deltas, and its tasks 1.6, 3.2, 3.4, 4.1, 4.2, and 5.2. Its task 1.6 reviews the revision before its task 4.1 freezes the published contracts. The items: (1) `IDeckConstructionReader` returns, per owned deck: the deck's identifier, name, format, `inserted_at`, and `updated_at` at second precision; each entry's identifier, section, Oracle card identifier, exact print identifier, and quantity; and each commander's identifier, position, role, designation identifier, Oracle card identifier, exact print identifier, and `inserted_at`. These are the fields Phoenix's adapter hashes and sorts on (`playtest_adapter.ex` 228–290); the Oracle-name sort key comes from Catalog's card facts. (2) The reader lists the owner's Commander decks as summaries (identifier, name, format, `inserted_at`, `updated_at`), ordered by PostgreSQL `lower(name)` and then `inserted_at`, as `list_playtest_opponent_candidates/3` does; Playtesting drops the active deck, as Phoenix's default `exclude_active?` does. (3) Decks publishes `IDeckCommanderBanlistReader`, returning the latest completed snapshot for a format (identifier, format, source kind, URI, version, SHA-256, effective date, status, ingestion time, and both counts) with its entries (Oracle card identifier, source and normalized name, restriction kind, condition text, category, resolution status, and notes) in Phoenix's list order (`normalized_name`, then `source_name`). (4) `IDeckCommanderValidation` gains an explicit-input form that takes a construction returned by the reader, its `CatalogCardFacts`, an optional banlist snapshot, and the Commander-ready flag, and reads nothing. Readiness passes no snapshot, as Phoenix's `PlaytestReadiness` calls `CommanderValidationReport.build/2` with `banlist_snapshot: nil` and computes the ban blockers itself (`playtest_readiness.ex` 81–90). The decks requirement "Target Commander Validation Contract" is modified to allow it (Decision 8). (5) The deck workspace shows a "Playtest" `RouterLink` to the path string `/decks/{id}/playtest` for Commander decks, so there is no feature import; it renders only once that path resolves to a registered route, so it appears when this child's task 6.1 registers the route. (6) The decks post-grant fact check requires exactly this child's one four-entry grant list once a step whose `Order` equals `TargetMigrationStepOrder.RulesShape` is registered: `SELECT` and `INSERT` on `mtg_rulesets` and `mtg_rule_entries`, and `INSERT` on both banlist tables; before that it forbids them (Decision 10). Playtesting never reads `DecksDbContext` and adds no Decks seam of its own; a missed item stops lane R for an orchestrator decision |
| `cut-over-and-retire-phoenix` (6.2) | adopt the canonical `mtg_rulesets` and `mtg_rule_entries` through this child's rules shape step, which requires the migration role to own both tables. No playtest session survives cutover, because none is persisted. A target banlist ingestion of a source Phoenix already ingested creates a second snapshot: the target hashes Phoenix's fingerprint inputs, but in a canonical encoding that cannot equal Phoenix's VM-order-dependent one (Decision 10) |

### 2. Dependencies, gates, and what starts early

| Dependency | What Playtesting needs | How the plan avoids blocking |
| --- | --- | --- |
| none beyond plan approval | — | **Slice 2 starts at once:** the feature skeleton, the Problem types, the diagnostic block, the session store engine (generic over an opaque state, proven with a fake game on `FakeTimeProvider`), and the ruleset shape step with its persistence (no parser yet), proven in test hosts that register the step themselves. The shape-version table from ingestion's Slice 3 is already committed |
| `port-mtg-rules-kernel` task 2.6 commit | the frozen `PublicSurface.txt` with the state model, `Term`, `EtfEncoder`, `CanonicalHash`, `SnapshotBundle`, `ElixirDateTime`, and the lane stubs | **contract compilation only.** Slice 3 code (adapter, session, AI) compiles against the frozen surface and its unit tests use fakes. Kernel task 2.6 ships stubs, so no golden is claimed on it. Slice 3 takes its deck input as Playtesting's own `PlaytestDeck` record, so it does not wait for Decks |
| `port-mtg-rules-kernel` task 3.6 commit | `CardSnapshotNormalizer`, `CapabilityBundle.Build`, `CapabilityClassifier`, `CoverageGrouping`, `RulesetStructureParser`, and setup and new game (lane T) | the adapter goldens (bundle digest, deck and session fingerprints, manifest terms), the readiness and coverage goldens, the targeted session goldens (start, new game, the setup traces, and the initial `p1` view), and the rules-ingest parse |
| `port-mtg-rules-kernel` task 4.5 commit | every legal-action family | the AI policy goldens, the walk goldens, and full session parity (Slice 7) |
| `migrate-decks-and-import` Slice 3 commit (its task 3.4) | the banlist tables, `DeckShape = 800`, the banlist `SELECT` grant, and the fact-check exception for this child's grants (handoff item 6) | task 2.5 (grants and step registration), the "order after 800" proof in task 2.6, and the banlist writer (Slice 4 lane B) wait for it |
| `migrate-decks-and-import` task 1.6 review and task 4.1 freeze | handoff items 1–4 in the frozen published contracts | lane R's lane brief is written from the frozen contracts |
| `migrate-decks-and-import` Slice 4 commit | the construction reader, validation, and banlist reader implementations | readiness, start, and the pre-action fingerprint check (Slice 4 lane R) wait for it |
| `migrate-decks-and-import` Slice 5 commit | the workspace link (handoff item 5) | only the entry-point journey waits; the route works by URL before it |
| `migrate-catalog-ingestion-operations` Slice 4 | `catalog-bootstrap` and the v3 fixture | e2e fixtures and the coverage parity run |
| `migrate-analytics` (draft) | nothing at run time | analytics owns step order 850, block 2000–2099, and an `analytics` budget group, so this child takes order 900 and block 2100–2199. Whichever of the two archives later rebases its budget delta onto the union of the synced route groups, and each adds a MODIFIED delta for any synced closed list that omits it (Decision 1) |

**Archive order (orchestrator decision).** This change archives after `port-mtg-rules-kernel` and `migrate-decks-and-import`, which in turn archives after ingestion and collection. So every MODIFIED delta rebases on synced text in task 9.1.

**Shared generated files (umbrella rule).** This child's orchestrator edits these one active child at a time, rebasing each first, in tasks 2.1, 4.5, 5.3, and 6.1:

- both OpenAPI documents and `schema.ts`;
- `check-bundle-budgets.mjs`, `TargetDiagnosticEvents*.cs`, `PlatformPersistenceContracts.cs`, `CatalogModule.cs`, and `Program.cs`;
- `TargetRuntimeMode` and the guard policies;
- `compose.target.yml`, `scripts/target/stack.mjs`, and `scripts/target/fixtures/compose-config.json`;
- the e2e harness;
- `src/api/problem.ts` and `src/api/index.ts`;
- `src/app/router.ts`.

**Reconciled with `migrate-analytics` (task 1.2, 2026-11-21).** Analytics owns step order 850 and block 2000–2099. This child takes step order 900 and block 2100–2199, so neither collides.

### 3. Session store: in-process state for one web process

- **Host:** `PlaytestSessionStore`, a singleton registered only in the `web` runtime mode. The `worker`, `migrate`, and one-shot command modes never register it, and an architecture test proves that. It holds `PlaytestSessionEntry` values in a `ConcurrentDictionary` keyed by session identifier. This is server code, outside the kernel's purity rules, and no ordering of the dictionary reaches an output.
- **Entry:** the owner's user identifier, the human deck identifier, the immutable session inputs (the request, the snapshot bundle, the seats, the deck fingerprints, and the session fingerprint), the current immutable `Game` value, the action log, the status, the last stop reason, the idempotency ledger (Decision 5), a `SemaphoreSlim(1, 1)` command gate, an `ended` flag, `createdAt`, and `lastTouchedAt`. The gate is never disposed, so a waiter on a removed entry never sees `ObjectDisposedException` (Decision 7).
- **Identifier:** 128 random bits from `RandomNumberGenerator`, written as unpadded base64url. It is a handle, not a credential: authorization never relies on it being unguessable (Decision 6).
- **Immutability:** the kernel's `Game` is a value. Each command builds the next value, appends to the log, and publishes the new state with one volatile reference swap, so readers never see a half-applied command and never need the gate.
- **Raw state:** the `Game` and the omniscient projection never leave the entry. Every read model is built from the `p1` projection (Decision 12).
- **Exactly one process:** sessions exist only in the memory of the one `target-web` process. Two processes behind one origin would split sessions at random, so the Compose topology test fails when `target-web` declares `replicas`, `scale`, or any value above one (Decision 15). A second process on its own origin, such as `pnpm target:dev` beside Compose, cannot cause harm: a browser reaches one process, and an identifier from another process is simply unknown.

### 4. Transport: request and response JSON, with no push

The AI acts only in response to the human: after each human command, and after an explicit continue. It finishes within the same request, bounded by the step budget, so the server never has news the browser did not ask for. Each session has one viewer and one tab, so nothing needs a broadcast.

- **Server-sent events:** rejected. A stream would hold a connection per open playtest for no payload, and it complicates antiforgery and timeouts.
- **WebSocket:** rejected. It needs its own authentication and origin handling outside the `/app-api` cookie pipeline, and its own reconnect logic, for no benefit.
- **Polling:** rejected. Nothing changes between commands.

Every operation is an ordinary `/app-api` JSON request under `AuthenticatedUser`, antiforgery, and Problem Details. Each response carries the whole current `p1` read model, and Vue Query writes it into the cache. A session that ended, whether by expiry, restart, deletion, or eviction, is discovered on the next request as `404`.

**Performance basis.** The kernel's budget is a p95 of at most 5 ms per decision step. Phoenix's default of 25 AI steps keeps an advancing command near 150 ms plus four construction reads. Decision 17 sets the budget.

### 5. Concurrency and ordering per session

- **Serialization:** every action and continue command acquires the entry's gate asynchronously, with a 10-second timeout. A timeout answers `409` `playtest-state-conflict`. Commands for one session apply one at a time; different sessions never block each other. Reads (`GET`) take the published state without the gate. Removal (delete, eviction, expiry, or stale) never waits for the gate (Decision 7).
- **Check order, pinned.** Under the gate, a command checks, in this order, and stops at the first failure:
  1. **The entry is live:** a removed (`ended`) entry answers `404` `playtest-session-not-found`.
  2. **The idempotency ledger,** first among the command checks, so an applied retry replays instead of meeting a `409`. Every command carries a client-generated `commandId` (a UUID). The ledger keeps the last 16 applied commands with a SHA-256 of the request's canonical JSON. A repeated `commandId` with the same digest returns the current read model with `replayed: true` and applies nothing, even when its `expectedStateHash` is now old. A repeated `commandId` with a different digest answers `409` `playtest-command-reused`. Only applied commands enter the ledger, so a retried rejection is evaluated again.
  3. **The session status,** as `ensure_session_actionable/1` does. A stale session has already been removed (below), so this guard only matters inside the port.
  4. **The expected state hash:** an action or continue carries `expectedStateHash`, the `stateHash` of the read model the browser rendered. A mismatch with the current stored hash answers `409` `playtest-state-conflict` with the current read model and changes nothing. Two commands built from one view therefore produce one success and one conflict, never two applications.
  5. **The action and its choices:** `actionId` resolves against the current legal actions, and the choices are mapped and checked against the published options (Decision 6). This comes before freshness, as in `deck_live/show.ex` 1295–1340, where `fetch_playtest_browser_action`, the input mapping, and `ensure_playtest_action_browser_input_satisfied` all run before `current_playtest_deck_fingerprints`. A failure answers `422` `playtest-action-rejected` with Phoenix's reason.
  6. **Pre-action freshness:** the command reloads the four constructions through the owner-scoped Decks reader and recomputes the adapter fingerprints (Decision 8). If a deck changed, was deleted, or stopped being Commander, the session becomes stale. The server removes it and answers `409` `playtest-stale` with the stale deck identifiers, sorted, as `apply_human_action/6` reports them. A Decks-unavailable answer here is `503` `decks-unavailable` and leaves the session live.
  7. **The kernel's untrusted boundary,** to which the server passes its own current hash, as the baseline requires. Inside the port, `apply_human_action` keeps Phoenix's own order (status, seat, fingerprints, then the boundary), which the earlier checks make redundant but which the port keeps for parity.
- **Publish:** a successful command publishes its new state with one volatile reference swap, only while the entry is still live, and then records its `commandId`. A command whose entry was removed while it ran discards its result and answers `404` (Decision 7).
- **AI advancement:** after a successful human action, the server runs `advance_ai_until_human_choice` under the same gate with the budget of 25. It returns the stop reason and step count: `human_choice`, `game_over`, `no_legal_actions`, `budget_exhausted`, or an AI failure. An AI failure keeps the applied human action and the AI steps before it, and reports the failure reason, as Phoenix's `{:error, {:ai_advance_failed, …}}` leaves state after the human action. Phoenix discards the whole result instead; Decision 14 lists the difference.
- **Continue:** `budget_exhausted` can leave `p1` with no legal action, a dead end in Phoenix. `POST /app-api/playtests/sessions/{sessionId}/advance` runs one more budget, only when the last stop reason was `budget_exhausted` and the next choice belongs to an AI seat. Otherwise it answers `422` `playtest-action-rejected` with reason `nothing_to_advance` (Decision 14). A continue runs checks 1 to 4 and 6; it has no action to map.
- **Start:** readiness, the build, and `NewGame` run outside any store lock. Registration takes a short store-wide lock that enforces the caps (Decision 7) and inserts the entry. Start does not advance the AI, as in Phoenix.

### 6. Authorization and IDOR

- **Policy:** every route is under `/app-api`, declares `AccountsPolicies.AuthenticatedUser`, and requires antiforgery on unsafe methods. A bearer token never authenticates (`401`).
- **Session ownership:** the entry records the owner's user identifier. A lookup whose owner differs from `ICurrentUserAccessor.GetRequired().UserId` answers exactly like an unknown, expired, deleted, evicted, or malformed identifier: `404` `playtest-session-not-found`, with the same body shape and no timing branch on existence. The handle in Session Storage (Decision 13) changes none of this: it is a lookup key, never a credential, so a handle copied to another user's tab, kept across a sign-out, or left after a restart answers the same `404`. Session identifiers never appear in a URL, Local Storage, or IndexedDB (Decision 13), in logs (Decision 15), or in another user's response.
- **Deck ownership:** every deck read goes through the owner-scoped Decks contracts. An unowned, missing, or malformed human deck identifier in the route answers `404` `deck-not-found`, the existing Decks type, before any opponent check. Opponents are then checked in Phoenix's `build_playtest_request/4` order (`decks.ex` 1266–1347), each failure answering `400` validation on `opponentDeckIds`:

  | Order | Reason (Phoenix value) | Target message |
  | --- | --- | --- |
  | 1 | a malformed identifier (`:invalid_id`, mapped to `:not_found`) | "One selected deck is no longer available." |
  | 2 | a count other than three (`{:invalid_opponent_count, 3}`) | "Choose exactly three opponent decks." |
  | 3 | a duplicate (`:duplicate_opponent_decks`) | "Choose three different opponent decks." |
  | 4 | the human deck as an opponent (`:human_deck_selected_as_opponent`) | "The active deck cannot also be an opponent." |
  | 5 | an absent, deleted, or foreign deck (`{:deck_not_found, id}`) | "One selected opponent deck is no longer available." |
  | 6 | a non-Commander deck (`{:unsupported_playtest_format, id, format}`) | "Every selected deck must use the Commander format." |

  Malformed identifiers are treated as not found, as Phoenix's `:invalid_id` is, and absent and foreign decks share one message, so ownership cannot be probed. Phoenix's browser shows only rows 1, 4, and 5 as written: its `playtest_request_error_message/1` (`deck_live/show.ex` 2076–2092) matches `:invalid_opponent_count`, `:duplicate_opponent_deck`, and `{:deck_not_commander, _}`, which `decks.ex` never returns, so rows 2, 3, and 6 fall through to "The selected table cannot be checked." The target shows the specific messages Phoenix authored for those reasons, a deliberate fix (Decision 14). A non-Commander human deck reaches row 6 only by a forged start, because setup reports it unsupported.
- **Seat and viewer:** no request names a seat, an actor, or a viewer. The server always acts as `p1` and renders the `p1` projection. AI seats never accept a command. The omniscient and public projections and other seats' views are never serialized.
- **Choices:** the browser sends `actionId` and optional `choices` (`targetObjectId`, `targetPlayerId`, `scryBottom`, `payLife`, `xValue`). After the state-hash check and before freshness (Decision 5), the server resolves `actionId` against the current legal actions and maps choices exactly as `show.ex` 1713–1960 does: one recognized choice per action type, each value checked against the published options, any other choice an `unexpected_action_args` rejection, and a required choice that is missing a rejection. Only the mapped input reaches the kernel, whose boundary rejects anything else. Engine-bound targets stay bound.
- **Size:** request bodies are limited to 16 KiB, answering `413` with the existing type.
- **Wire redaction proof:** Decision 16 permutes hidden cards and requires byte-identical JSON responses.

### 7. Expiry, caps, and restart loss

- **Idle expiry:** 2 hours since the owner's last successful request for the session, whether a read or a command. **Absolute lifetime:** 12 hours from start. Both values are configuration options (`Playtesting:IdleTimeout` and `Playtesting:MaxLifetime`, bounded to between 1 minute and 24 hours, with startup failing outside the bounds), so tests and e2e can shorten them.
- **Clock:** an injected `TimeProvider`. Lookups check expiry lazily, so an expired entry is never served even before a sweep. A `PeriodicTimer` on the same `TimeProvider` sweeps every minute.
- **Per-user cap:** 3 live sessions. A fourth start evicts that user's least recently touched session first, so orphaned sessions from closed tabs never block a new game.
- **Global cap:** 16 live sessions. At the cap, a start by a user under their own cap answers `503` `playtest-capacity` with `Retry-After: 60`, and no other user's session is evicted.
- **Explicit end:** `DELETE /app-api/playtests/sessions/{sessionId}` answers `204` for the owner. The Vue route calls it when the user leaves the route in the app. Closing the tab cannot call it, so expiry and the per-user cap reclaim such entries. A reload is not a leave: it keeps the session (OD-1).
- **Restart loss, stated plainly:** session state is never written to PostgreSQL, a file, Data Protection, or the browser; the browser keeps only the opaque handle. Stopping, restarting, or crashing the `target-web` process, `dotnet watch` reloads included, loses every session. A handle that outlives its session, after a restart or an expiry, degrades cleanly: its next request answers the uniform `404`, the browser removes the handle, returns to setup, and announces "This playtest has ended. Check readiness and start again." in the polite live region. The modified baseline scenario "Local process restarts" holds. There is no persistence, failover, or catch-up.
- **Reload resumes (Repository Owner decision OD-1, 2026-11-21).** The Vue route keeps the handle in Session Storage, under the one key `grimoire:playtest`, as JSON with exactly `deckId` (the route's deck identifier) and `sessionId` (22 unpadded base64url characters). On mount, a stored entry whose `deckId` matches the route resumes with `GET /app-api/playtests/sessions/{sessionId}`; a `200` renders the table, and a `404` removes the entry and shows the ended message on the setup state. An entry for another deck is removed, and a best-effort `DELETE` ends that session. The entry is removed on the route leave, on a stale or ended answer, on sign-out, and on `principal-changed`. **Why Session Storage, not the URL:** Session Storage is scoped to one tab and cleared when the tab closes, so it matches "one viewer, one tab". A URL handle would land in browser history, bookmarks, shared links, and every tab that opens the link, so two tabs could drive one session and a copied link would carry it to another browser. The URL stays free of session identifiers, and the browser-storage requirement gains this one entry (the `vue-frontend-application` delta).
- **Removal while a command holds the gate.** Delete, eviction at the per-user cap, idle or lifetime expiry, and the sweep never wait for the gate. Under the store-wide lock, each sets the entry's `ended` flag and removes it from the dictionary, which frees its cap slot at once. The command holding the gate finishes its computation, finds `ended` at publish, discards its result, records nothing in the ledger, and answers `404` `playtest-session-not-found`. Every command waiting for the gate acquires it, finds `ended`, and answers the same `404`. A read after removal answers `404`. The game is never half-applied, because publishing is the only state change.
- **Graceful stop:** nothing is flushed. In-flight commands finish or are cancelled with the request.

### 8. Readiness inputs and the adapter

- **Deck input:** the Decks construction reader (Decision 1, item 1) maps onto Playtesting's `PlaytestDeck` record. Card facts come from Catalog's `ICatalogDeckCards`, batched over the four decks' Oracle cards; they also supply the Oracle name that the adapter's commander and mainboard sort keys use. Playtesting maps them onto the kernel's `CatalogCardFacts` and normalizes them with `CardSnapshotNormalizer`. This mapping copies Decks' mapping. It is guarded by the same member-completeness test against `CatalogCardFacts`, plus a test that both features yield identical facts for the fixture catalog.
- **One load per start:** start loads the four constructions, their card facts, the latest completed ruleset, the latest Commander banlist with its entries (through `IDeckCommanderBanlistReader`), and `ICatalogReadiness.CommanderReady` once each. It builds the session and evaluates readiness from those values. Phoenix loads twice, and the baseline permits either.
- **Validation inside readiness:** each deck is validated through the explicit-input form of `IDeckCommanderValidation` (Decision 1, item 4) with the loaded construction, its `CatalogCardFacts`, no banlist snapshot, and the loaded Commander-ready flag, so it reads nothing. This is what Phoenix's readiness does: it calls `CommanderValidationReport.build/2` with `banlist_snapshot: nil` and the same `catalog_ready?` it reports, and adds the `banlist_violation` blockers itself from the loaded entries (`playtest_readiness.ex` 76–90 and 203–227). The default form reads the latest snapshot at call time, so it would add the ban errors a second time and could see a different snapshot or flag than the bundle. **So the decks requirement "Target Commander Validation Contract" is modified rather than the overload dropped** (handoff revision, 2026-11-21): its call-time reads stay the default, and the explicit-input form computes the same report from caller-supplied inputs.
- **Readiness endpoint:** a non-mutating preview of the same evaluation. As the baseline states, it reserves nothing.
- **Ruleset input:** `latest_ruleset/0` ported: completed rows only, ordered by `ingested_at` and then `inserted_at`, both descending. When the shape row is missing or mismatched, readiness reports the ruleset table blocker and the feature reports `playtest-unavailable` (Decision 12).
- **Adapter:** `PlaytestAdapter` is ported field for field:
  - **Ordering:** Phoenix's commander and mainboard sort keys.
  - **Seats:** `p1` is human; `p2` to `p4` are AI with `playtester-ai-policy-v1`; every seat starts at life 40.
  - **Library:** positive-quantity mainboard copies only.
  - **Catalog:** the snapshots sorted by case-folded name and then identifier.
  - **Capabilities:** `CapabilityBundle.Build(snapshots, initial-capabilities-v1, initial capabilities on, builtAt = ElixirDateTime epoch at precision 0)`.
  - **Manifests:** the ruleset and banlist manifests as `TermMap`s with Phoenix's keys, missing manifests included.
  - **Fingerprints:** `AdapterCanonical`, a port of the adapter's canonicalizer, feeds `EtfEncoder` under the raw-map rule. It produces dates as ISO 8601 binaries, maps as sorted `{key, value}` tuple lists, and tuples as lists.
- **Why not the Decks content fingerprint:** it covers sideboard and maybeboard, and leaves out `updated_at` and `format`. Using it would make sideboard edits stale a session that Phoenix keeps, and let metadata edits through that Phoenix rejects. The adapter fingerprint keeps the baseline's "relevant mainboard" meaning and Phoenix's exact behavior.
- **Seed:** an optional owner-entered seed, trimmed, empty meaning none, at most 128 UTF-8 bytes. Otherwise a new UUID string, as `build_playtest_request/4` does. `policy_settings` is the empty map.

### 9. Session, AI, and replay ports

- **Session:** `PlaytestSessionState` ports `session_state.ex`: `new`, `apply_human_action` with its check order, `player_view`, `public_view` (internal; tests only), `ai_decision_context`, `advance_ai_until_human_choice`, `replay_action_log`, `action_view` with `ActionInput`, `CostRequest`, and `ActivationCostRequest` through their `ToTerm()`, and the object-name lookup.
- **Action log:** `ActionLogEntry` ports the redacted log. Every viewer sees public metadata; private metadata goes only to the matching seat.
- **AI:** `OpponentPolicy` ports the score table, the input derivations (bottom-hand from the AI's own visible hand, reveal land, scry keep-top, no optional life payment, target player and target object from published options, and the largest X), and the tie-breaker. The tie-breaker is SHA-256 over `etf-sha256-v1` of the raw tuple `{seed, player_id, value}`, which contains no map. The policy accepts only the viewer-scoped context type; it has no overload that takes a `Game`, which replaces Phoenix's `raw_game_state_not_allowed` guard with a compile-time one.
- **Replay:** an integration test replays every session's log after each journey and must reproduce every retained hash.

### 10. Ruleset persistence and the two ingest commands

**Rules shape manifest v1** (`RulesShape.v1.json` under `Features/Playtesting/Internal/Persistence/`, in the identity manifest's format) describes `mtg_rulesets` and `mtg_rule_entries` exactly as migration `20260601121000_create_mtg_rulesets_and_banlists` leaves them: columns, types, defaults, keys, the `ruleset_id` cascade, checks, and indexes, with no target additions. As the collection and analytics drafts do, task 2.4 **captures** the exact file from a database built by Phoenix's migrations, run by the non-superuser migration role on a labelled disposable cluster, and checks it against this description; nobody writes it by hand from the migration source.

**`RulesShapeStep`** (order `TargetMigrationStepOrder.RulesShape = 900`) runs after `DeckShape` at 800 and the analytics shape at 850, so every product shape exists before grants. It mirrors the deck step:

- it creates the shape on a database with neither table and stamps the `rules` shape row `created`;
- otherwise it verifies the shape exactly and stamps `adopted` on an adopted match;
- it refuses a partial set or a mismatch by object class, changing nothing;
- its preflight requires the migration role to own both tables when either exists, and refuses with `ownership` otherwise.

**Registration gate.** Lane P builds and proves the step in Slice 2 with test hosts that register it themselves. The production registration, the grants, and the fact entries (task 2.5) wait for the Decks Slice 3 commit (decks task 3.4), which adds `DeckShape = 800`, the banlist `SELECT` grant, and the fact-check exception below. Until then the decks fact check forbids every privilege this child adds, so registering earlier would fail `migrate`. The "order after 800" proof in task 2.6 also needs `DeckShape` to exist, so it runs after that commit.

**Grants and facts.** One grant list, owned by `RulesShapeStep.GrantStatements` and registered once, with the step, in task 2.5. No later task adds or widens a grant:

| Table | Privileges the rules shape step grants the web role |
| --- | --- |
| `mtg_rulesets` | `SELECT`, `INSERT` |
| `mtg_rule_entries` | `SELECT`, `INSERT` |
| `mtg_banlist_snapshots` | `INSERT` |
| `mtg_banlist_entries` | `INSERT` |

The deck shape step at 800 keeps granting `SELECT` on both banlist tables, so the web role ends with `SELECT` and `INSERT` there. The banlist `INSERT` exists from task 2.5, before the writer lands in Slice 4; nothing else writes those tables, and the insert-only architecture rule below holds from the start. The fact check fails on `UPDATE`, `DELETE`, `TRUNCATE`, `REFERENCES`, or `TRIGGER` on any of the four tables. Phoenix updates a banlist snapshot's counts after inserting its entries. The target computes the counts first and inserts once, so no `UPDATE` grant is needed. The banlist shape stays in the decks manifest. This child does not take it over, which avoids a deck manifest v2.

**Fact-check handoff (decks handoff item 6).** The decks draft's fact check forbids any privilege on the ruleset tables and `INSERT` on the banlist tables. The decks draft now states, in its platform and deck deltas and its task 3.4, that once this child's rules shape step is registered, the check requires exactly the four entries in the table above and nothing more. Decks detects the registration without referencing Playtesting: it looks for a registered `ITargetMigrationStep` whose `Order` equals `TargetMigrationStepOrder.RulesShape`. Before that registration the exception is absent. This child's MODIFIED deltas restate the result.

**Two contexts map the banlist tables.** `DecksDbContext` maps them read-only for the reader and validation, and owns their shape. `PlaytestingDbContext` maps them for the insert-only writer. The architecture suite names this as its one exception to "a feature context maps only its own tables": the exception covers exactly these two tables and these two contexts. A second rule fails on any `Playtesting` LINQ query, raw SQL, `Find`, `Update`, or `Remove` against the two banlist entity types; only `Add` followed by `SaveChanges`, inside the banlist writer type, may touch them. Every banlist read in Playtesting goes through `IDeckCommanderBanlistReader`.

**Availability:** ruleset reads and writes require the target-database marker match and the `rules` shape row at v1. Banlist writes depend on two more shape rows, because the rows they insert belong to the Decks shape and reference the catalog:

- the `decks` row at v1, because the deck shape step creates or verifies the banlist tables and the web role's banlist grants exist only after it;
- the `catalog` row at the version the running code expects, because `mtg_banlist_entries.oracle_card_id` references `catalog_oracle_cards` and resolution reads catalog names through `ICatalogOracleNameLookup`.

A missing or mismatched row refuses before any read or write: the browser routes answer `503` `playtest-unavailable` for the `rules` row, the existing `decks-unavailable` through the Decks contracts, and the commands exit `3`.

**`rules-ingest`** (runtime mode, writer):

| Aspect | Behavior |
| --- | --- |
| Command | `pnpm target:rules-ingest (--file <name> \| --url <https-url>) [--rules-version <v>] [--effective-date <yyyy-mm-dd>]` |
| File input | `--file` reads from a new read-only mount, `.tmp/rules-imports` at `/rules-imports`, with the catalog import path confinement rules |
| URL input | `--url` fetches over HTTPS only with `HttpClient`, with a 30-second timeout and a 10 MiB response limit. Phoenix's `Req.get(url)` uses Req's defaults: no size limit, `http` allowed, and Req's own timeouts. All three are deliberate fixes (Decision 14) |
| Parse | `RulesetStructureParser` |
| Defaults | `source_kind` is `file` or `url`; `rules_version` falls back to the body's SHA-256 when `--rules-version` is absent, as `Map.put_new("rules_version", source_sha256)` does |
| Store | completed or failed provenance plus structural entries only, never rule bodies, in one transaction, with the received body's SHA-256 (decision record 0002). The unique `(source_sha256, parser_version)` refuses a repeated source |
| Exit | `0` completed, `1` failed provenance, `2` input, validation, or duplicate error, `3` unavailable (marker or `rules` row) |
| Logs | never the body or the URL query |

**`banlist-ingest`** (runtime mode, writer):

| Aspect | Behavior |
| --- | --- |
| Command | `pnpm target:banlist-ingest --file <name>` |
| Input | a target-defined JSON document, `banlist-snapshot-v1`: `format`, optional `sourceKind` (`url`, `file`, or `manual`) and `sourceUri`, optional `sourceVersion`, `effectiveDate`, and `sourceBody`, and `entries` of `sourceName`, optional `restrictionKind`, `conditionText`, and `category`. Phoenix has no file format, only a code entry point. `sourceBody` feeds the fingerprint only and is never stored |
| Defaults | as `ingest_banlist_snapshot/2` and `build_banlist_entry_attrs/2` apply them (`mtg.ex` 81–100 and 231–247): `sourceKind` and `sourceUri` default to `manual`; a stored `source_version` falls back to the fingerprint (`source_sha256`); `restrictionKind` defaults to `banned` |
| Resolution | ports `normalize_card_name/1` (trim, case-fold, collapse Unicode whitespace) and `resolve_banlist_entry/2` through a new Catalog contract, `ICatalogOracleNameLookup` (an exact `lower(name)` batch over MTG Scryfall Oracle cards, returning every match). An entry whose restriction kind is `category` is never resolved |
| Store | the snapshot with its counts and its entries, inserted in one transaction |
| Fingerprint | the inputs are exactly Phoenix's `banlist_digest_source/2` inputs (`mtg.ex` 256–262): `source_version` (the empty string when absent; the stored fallback above does not apply here), `effective_date` (an ISO 8601 date string, or null), `source_body` (or null), and `entries` as the file supplies them, in file order. Format, source kind, and source URI are not inputs. The target hashes a SHA-256 over the canonical, key-sorted UTF-8 JSON of those four members. Phoenix's digest hashes `Jason.encode!` of an atom-keyed map, whose key order depends on the VM, so no portable value exists to reproduce (the baseline calls it opaque). With the same inputs, the baseline scenario "Banlist source provenance changes while entries remain the same" behaves as in Phoenix: a different source version or effective date gives a different fingerprint, and a different URI alone does not |
| Duplicates | the unique `(format, source_sha256)` refuses a repeated source, with exit `2`, as Phoenix's insert fails |
| Exit | `0` stored, `2` invalid input or duplicate, `3` unavailable (marker, `rules`, `decks`, or `catalog` row) |

Both commands run as one-shot `target-web` containers through `stack.mjs`, with the web role and the guard policy for writer modes.

### 11. Coverage commands and the Catalog projection

**`playtest-coverage`** (runtime mode, read-only):

```
pnpm target:playtest-coverage --user-email <e> --human-deck-id <id> --opponent-deck-id <id> ×3 [--json <path>]
pnpm target:playtest-coverage --commander-catalog [--json <path>]
```

- **Modes:** selected-table mode builds the request with Phoenix's derived seed and runs the same readiness and coverage assembly as start. Catalog mode streams `ICatalogCommanderLegalCards`.
- **Output:** a compact summary on stdout, as Phoenix prints. With `--json`, the container writes the report JSON to stdout instead, and the `pnpm` wrapper writes it to the host path. The container never writes a file.
- **Purity:** it writes no database row, and a test proves an unchanged row count on every table.
- **Shared code:** grouping, ordering, and counts come from the kernel's `CoverageGrouping` and `CapabilityClassifier`. The report assembly ports `PlaytestCoverage.build/2` and the task's catalog report.

**`ICatalogCommanderLegalCards`** is a new Catalog contract in new files only (`Features/Catalog/Contracts/CommanderCoverageCatalog*.cs` and `Features/Catalog/Internal/CoverageSupport/**`). It streams the `ICatalogDeckCards` facts record for every Oracle card whose Commander legality Phoenix's coverage task selects. It reads in one `REPEATABLE READ` transaction, ordered by case-folded name and then identifier. The orchestrator adds its one registration line, and the one for `ICatalogOracleNameLookup`, to `CatalogModule.cs`.

### 12. Browser transport

Every field name is camelCase, because no public resource mirrors these routes (the cross-draft casing convention). Enumerated values stay lowercase snake_case tokens.

| Operation | Purpose | Success |
| --- | --- | --- |
| `GET /app-api/playtests/decks/{deckId}` | setup: the deck summary, `supported` (Commander only), and the opponent candidates | `200` |
| `POST /app-api/playtests/decks/{deckId}/readiness` | `{opponentDeckIds}` → the grouped readiness report with its facts and fingerprints | `200` |
| `POST /app-api/playtests/decks/{deckId}/sessions` | `{opponentDeckIds, seed?}` → start | `201` with the read model and `sessionId` |
| `GET /app-api/playtests/sessions/{sessionId}` | the current read model | `200` |
| `POST /app-api/playtests/sessions/{sessionId}/actions` | `{commandId, expectedStateHash, actionId, choices?}` | `200` with the read model and `{stopReason, aiSteps, replayed}` |
| `POST /app-api/playtests/sessions/{sessionId}/advance` | `{commandId, expectedStateHash}` | `200`, as for actions |
| `DELETE /app-api/playtests/sessions/{sessionId}` | end the session | `204` |

**Why `/app-api/playtests/**`, not the Decks prefix.** The decks draft owns `/app-api/decks/**` and answers `503` `decks-unavailable` on every route under it when its shape is unavailable. A playtest route there would sit inside another feature's route group and its availability gate, and the session routes have no deck in their path at all. Every playtest route lives under one Playtesting-owned prefix. Deck identifiers still travel in the path, and a Decks-unavailable answer from a Decks contract still surfaces as `503` `decks-unavailable`.

**Read model:** `sessionId`, `status`, `sessionFingerprint`, `stateHash`, `stopReason`, and the following:

- `table`: phase, step, the active and priority seats, and the stack, typed from the kernel's `GameProjection`;
- `players`: per seat, life, counts, public zones, commander damage, and tax, typed from `PlayerProjection`, with `p1`'s hand;
- `legalActions`: identifier, type, object name, inputs with options, and costs, from `action_view` (the open `args` and payload maps travel as engine JSON: atom and binary keys as strings, tuples as arrays);
- `actionLog`: the `p1`-redacted entries.

**Problem types:**

| Type | Status | When |
| --- | --- | --- |
| `urn:grimoire:problem:playtest-session-not-found` | `404` | an unknown, expired, deleted, evicted, or foreign session, or a malformed identifier |
| `urn:grimoire:problem:playtest-not-ready` | `422` | start on a blocked table, with the `readiness` extension member |
| `urn:grimoire:problem:playtest-stale` | `409` | a pre-action freshness failure; the session is removed; `staleDeckIds` |
| `urn:grimoire:problem:playtest-state-conflict` | `409` | an expected hash mismatch or a gate timeout; `current` holds the current read model |
| `urn:grimoire:problem:playtest-command-reused` | `409` | a `commandId` reused with a different body |
| `urn:grimoire:problem:playtest-action-rejected` | `422` | an unknown action, a rejected choice, or a kernel rules error; `reason` holds Phoenix's code, and the browser shows Phoenix's message |
| `urn:grimoire:problem:playtest-capacity` | `503` | the global cap, with `Retry-After` |
| `urn:grimoire:problem:playtest-unavailable` | `503` | the rules shape is missing or mismatched; `playtestState` is `absent` or `incompatible` |

The existing types also apply: `deck-not-found`, `decks-unavailable`, `validation`, `antiforgery`, `unauthenticated`, `principal-changed`, and `payload-too-large`. The application OpenAPI document gains these operations, and the public document stays unchanged, which a contract test asserts.

### 13. Vue playtest feature

- **Route:** a lazy `playtest` feature owns `/decks/:id/playtest`, a sibling of the deck workspace, because features cannot import each other. It is `requiresSession`, titled "Playtest", and reached from the workspace link (Decision 1, item 5) and by URL. The URL holds only the deck identifier. The session handle lives in the Session Storage entry `grimoire:playtest` (Decision 7), so a reload resumes a live session; the selected opponents and the seed stay component-local, so a reload with no live session returns to an empty setup.
- **Setup:** a non-Commander deck shows "The playtester supports Commander decks only" and offers no table. Otherwise an opponent picker allows at most three, keyboard operable, a readiness panel groups table and deck blockers with their facts, an optional seed field is shown, and Start is enabled only when readiness is ready.
- **Table:** the `p1` hand and zones, the opponents' public information, the stack, the phase, and priority. The action list renders each legal action's published choices as native radio groups, a select, or a number input limited to the published X values. The AI's last stop reason is announced politely, Continue appears only for `budget_exhausted`, and the action log is shown.
- **States:** loading, resuming (a stored handle is being read), the ended state on `playtest-session-not-found` (remove the handle, return to setup, and announce the ended message), stale (remove the handle, announce, return to setup), state conflict (adopt the `current` read model and announce), capacity (retry after), not ready (render the blockers), unavailable, rejected action (Phoenix's message by `reason`), and unexpected error. Every branch keys on Problem `type`.
- **Shared files:** the orchestrator adds these kinds to `src/api/problem.ts` and `src/api/index.ts` under the shared-files rule. A pending command disables the action controls, and each command sends a fresh `commandId`.
- **Leaving:** a route leave calls `DELETE` and removes the handle. A reload is not a route leave, so it keeps both. No `unsavedWork` guard is used, because the game is meant to be ephemeral.
- **Storage allowlist:** the orchestrator extends `expectStorageAllowlist` in `e2e/support/fixtures.ts` (a shared e2e file) to allow exactly one Session Storage key, `grimoire:playtest`, whose value parses as JSON with exactly `deckId` (a UUID) and `sessionId` (22 base64url characters). Local Storage and IndexedDB keep their current rules.
- **Dependencies and budget:** no new dependency. The `playtest` budget group is 81,920 bytes gzip, a MODIFIED delta of the budget requirement.

### 14. Deliberate fixes and sanctioned differences

| Item | Phoenix | Target |
| --- | --- | --- |
| Session host | LiveView assigns | an in-process store in the one web process, with opaque owner-bound handles |
| Browser reload | the LiveView remounts and the session is lost | the Session Storage handle resumes a live session; a restart still loses it (OD-1) |
| Expiry | the tab or process lifetime | 2-hour idle, 12-hour absolute, explicit delete, per-user and global caps |
| Expected state hash | supplied by the server from its view | echoed by the browser and compared first; the server then supplies its own to the kernel |
| Duplicate submit | not possible in one LiveView process | `commandId` idempotency ledger, checked before status, the state hash, choice mapping, freshness, and the kernel, so an applied retry replays |
| AI failure after a human action | the whole result is discarded with a flash; the socket keeps the pre-action state | the applied human action and earlier AI steps are kept; the failure is reported |
| Budget exhausted with an AI choice pending | dead end | Continue |
| Start loads | twice | once, with explicit validation inputs |
| Ruleset and banlist ingestion | code only | `rules-ingest` and `banlist-ingest` commands; banlist rows inserted once with precomputed counts |
| Ruleset URL fetch | `Req.get(url)` with Req's defaults: no response size limit, `http` allowed, and Req's own timeouts | HTTPS only, a 30-second timeout, and a 10 MiB response limit |
| Opponent request messages | `playtest_request_error_message/1` matches atoms `decks.ex` never returns, so a wrong count, a duplicate, and a non-Commander deck all show "The selected table cannot be checked." | the messages Phoenix authored for those reasons: "Choose exactly three opponent decks.", "Choose three different opponent decks.", and "Every selected deck must use the Commander format." (Decision 6) |
| Human deck in the start request | part of `build_playtest_request/4`'s checks, reported as an opponent message | the route's deck, checked first, answering `404` `deck-not-found` |
| Banlist fingerprint | VM-order-dependent `Jason` digest of `source_version`, `effective_date`, `source_body`, and `entries` | the same four inputs in canonical key-sorted JSON, SHA-256, opaque |
| Coverage `--json` | writes a file from the VM | the report on stdout, written to the host path by the wrapper |
| Not-ready start | flash plus blockers | `422` with the readiness report |
| Policy input guard | a runtime `raw_game_state_not_allowed` | a compile-time context type |

Everything else matches Phoenix: seat mapping, adapter and session fingerprints, readiness blockers and facts, the AI scores and tie-breaks, the step budget of 25, the choice mapping and its errors, the choice mapping before freshness, log redaction, stale semantics, start without AI advancement, the opponent check order and the messages Phoenix shows today (malformed, the active deck as an opponent, and an unavailable deck), the banlist ingestion defaults, and replay.

### 15. Diagnostics and topology

**Diagnostic block 2100–2199**, reserved by the orchestrator in `TargetDiagnosticEvents*.cs` in Slice 2:

| Range | Events |
| --- | --- |
| 2100–2119 | store: started, ended by reason (`deleted`, `idle_expired`, `lifetime_expired`, `evicted`), capacity refusal, sweep, and live count |
| 2120–2149 | commands: applied, rejected by reason, state conflict, stale, reused command, replayed, and AI advance with steps and stop reason |
| 2150–2169 | readiness and start: the outcome, blocker counts by scope, and elapsed time |
| 2170–2199 | `rules-ingest`, `banlist-ingest`, and `playtest-coverage` |

- **Fields:** event identifier, elapsed time, outcome codes, counts, the AI policy and capability versions, and a 12-hex-character prefix of the session fingerprint for correlation.
- **Never logged:** session identifiers, deck identifiers or names, seeds, card names or identifiers, action identifiers, choice values, state hashes, read models, rules text, URLs beyond the host, and file paths beyond the base name.
- **Request logs:** they keep the route-template-only rule.

**Topology:** `scripts/target/fixtures/compose-config.json` and its check assert that `target-web` declares no `replicas` or `scale` other than one and that `target-worker` hosts no playtest store (it runs `worker`). Compose gains the `.tmp/rules-imports` mount for the one-shot modes only. `docs/operations/target-operations.md` states the restart loss.

### 16. Parity: extending the golden export

`scripts/target/playtest-goldens/export.exs` reuses the kernel export's helpers from `scripts/target/rules-goldens/` read-only: the toolchain, `mix run --no-start`, the hash-site capture, the raw-map check, the load-order rerun, the deterministic writer, and `TermJson`. It adds these modes:

| Mode | Phoenix calls | Records |
| --- | --- | --- |
| `adapter` | `PlaytestAdapter.build/3` over in-memory `%Deck{}`, `%Entry{}`, and `%Commander{}` structs with preloaded `%OracleCard{}`, fixed identifiers, and `updated_at`, in shuffled association orders | seats, deck fingerprints, the bundle digest, the session fingerprint, and each manifest term |
| `readiness` | `PlaytestReadiness.build/4` with explicit inputs over the same structs (missing and incomplete ruleset, missing snapshot, unresolved and ambiguous entries, not Commander-ready, construction errors, bans, unsupported cards, ready) | the report with its blockers and facts |
| `coverage` | `PlaytestCoverage.build/2` and the catalog report over the kernel's curated corpus | the grouped report |
| `policy` | `OpponentPolicy.choose_action/1` over recorded contexts | the decision, reason, inputs, and tie-break hashes |
| `session` | `SessionState` walks: start, human actions chosen by the walk driver, `advance_ai_until_human_choice`, `player_view` for `p1` to `p4`, every AI context, action logs, and `replay_action_log` | read model digests (full content at checkpoints), stop reasons, the log, and replay |

**Gates.** The export can record every mode once the frozen Phoenix reference runs, but the target passes a mode only after the kernel commit that implements what it exercises: `adapter`, `readiness`, `coverage`, and the targeted `session` goldens (start, new game, the setup traces, and the initial `p1` view) after the kernel's task 3.6 commit; `policy` and the `session` walks after its task 4.5 commit. The kernel's task 2.6 commit supports contract compilation only.

The goldens live in `tests/Fixtures/playtest/`, with a 10 MB cap and the kernel's compression rule. `traceability.json` maps all 40 tests of `decks_playtest_test.exs`, the persistence assertions of `rulesets_test.exs`, the 5 tests of `banlists_test.exs`, and the 15 playtest tests of `deck_live_test.exs` to a golden, a named target test, or a browser journey.

### 17. Evidence

| Evidence | Pass condition |
| --- | --- |
| Golden parity | every `adapter`, `readiness`, `coverage`, `policy`, and `session` golden is byte-identical, including the load-order rerun and the OTP 26 rerun of the pure modes; the adapter, readiness, coverage, and targeted session goldens pass after the kernel's task 3.6 commit (Slice 3), and the policy goldens, the 24 policy walks, and the full corpus after its task 4.5 commit (task 7.1) |
| Session store | `FakeTimeProvider` tests: idle and absolute expiry (with lazy refusal before a sweep), eviction order at the per-user cap, refusal at the global cap without cross-user eviction, delete, the sweeper, and an architecture test that only the `web` mode registers the store; with a fault point holding a command inside the gate, a delete, a per-user eviction, an expiry, and a sweep each remove the entry at once and free its cap slot, the held command answers `404` and publishes nothing, a queued command answers `404`, and no `ObjectDisposedException` occurs |
| Concurrency | a multi-client suite against one session: 50 parallel commands from one view (exactly one applies, the rest answer `409`); duplicate `commandId` races (one application); a retry of an applied command after a later command changed the state hash (it replays, never `409`); reused `commandId` with a different body; the check order of Decision 5 (a command failing two checks reports the earlier one, and a forged choice on a stale deck answers `422`, not `409`); a read during a command (only before or after states); a gate timeout; parallel starts at both caps (never over a cap); and a deck mutation racing an action (stale or applied, never both). It asserts the replayed hashes after every case |
| Authorization | every session route with another user's identifier, a malformed one, and an expired one gives identical `404` bodies; foreign and absent opponent decks give the same `400` message; a malformed opponent identifier gives Phoenix's not-found message before the count check; each row of the Decision 6 table gives its message in its order; a bearer token gets `401`; a missing antiforgery token gets `400`; no request field selects a seat or viewer; the omniscient and public projections are never serialized, by a reflection test over the DTO graph and a scan of every captured response |
| Wire redaction | at every checkpoint of the journey and walk sessions, permuting card contents among each opponent's hidden hand and library objects, and among `p1`'s library, leaves every response body byte-identical apart from the hash fields; no opponent hidden card name appears in any response or in the rendered DOM (the Phoenix HTML test, ported) |
| Restart loss | in process: a new `WebApplicationFactory` host against the same database answers `404` for every earlier identifier, and no table gained a row. Against the container: `docker compose restart target-web` mid-session, then a reload or the next action finds the stored handle stale, the browser removes it, returns to setup, announces the ended message, and a new start works |
| Ingest commands | `mtg-rules-capabilities` ingestion scenarios, the file and offline-HTTPS URL paths, failed provenance, the duplicate refusal, the grants, and the facts |
| Coverage commands | both modes against Phoenix's output on the parity databases: zero differences in the JSON report apart from the documented stdout transport; the read-only row-count check |
| Resource | with the app limited to 2 CPUs and 2 GiB and concurrency 1, after 5 warm-ups and 3 repetitions of 20 requests on the e2e fixture tables: read-model `GET` p95 at most 50 ms; an action with AI advancement p95 at most 400 ms; start p95 at most 2,000 ms; readiness p95 at most 1,500 ms. 16 live sessions, each advanced 500 steps, add at most 512 MiB to the working set. A miss stops for the Repository Owner |
| Browser | Decision 18 |
| Contracts | both OpenAPI documents and `schema.ts` without drift; the public document unchanged |

### 18. Browser evidence

Release-mode Playwright on the e2e stack, at 390 and 1440 pixels in the matrix's three color schemes, with axe and zero unexpected console errors. The fixtures are the ingestion child's v3 catalog, the decks supplement, a playtest supplement (`tests/Fixtures/playtest/playtest-decks.supplement.sql`, four ready Commander decks, one blocked deck, and one non-Commander deck), and ruleset and banlist rows loaded through the two ingest commands.

- **Accessibility matrix rows:** non-Commander deck; setup with no selection; three selected and blocked, with grouped blockers; ready; a started table; an action with each choice kind; budget exhausted with Continue; ended; stale; state conflict; capacity; unavailable; rejected action.
- **Journeys:**
  - workspace link to the playtester;
  - select, check readiness, start, take a land action, and pass priority through to the next human choice;
  - each choice kind;
  - edit an opponent in a second page, after which the next action is stale;
  - reload mid-game, which resumes the same table with the same `stateHash`; a reload after the session expired or was deleted, which removes the handle and returns to setup with the ended message;
  - a second tab opened on the same URL, which starts at setup and does not attach to the first tab's session;
  - the restart-loss journey (Decision 17);
  - leaving the route sends `DELETE`;
  - a keyboard-only journey from the picker to an action with a target choice, asserting focus after each step and announcements in the polite live region.
- **Storage and URL:** the existing harness check that storage and URLs hold no secret, with the allowlist extended to the one `grimoire:playtest` Session Storage entry (Decision 13). The journeys assert that no session identifier appears in the URL, Local Storage, or IndexedDB, that the entry is absent after a route leave, sign-out, an ended answer, and a stale answer, and that its value holds only `deckId` and `sessionId`.

### 19. Validation and acceptance gates

| Gate | Pass condition |
| --- | --- |
| Spec | strict validation of every active change and main spec, `pnpm run check:openspec`, `--deltas-only` inspection, the task 9.1 rebase, and an archive rehearsal in a throwaway worktree |
| Scenario map | every added or modified requirement and scenario of the six capabilities, every baseline `commander-playtesting` scenario, the `mtg-rules-capabilities` ingestion and coverage scenarios the kernel child handed off, and `public-api` "Enumerate the public REST operations" name a passing test or journey |
| Evidence | every Decision 17 and 18 row passes |
| Full | `pnpm target:validate` with the topology check and external-mode e2e. `mix precommit` is not required, because no Phoenix file changes |
| Review | independent plan review in three lanes (session, concurrency, and security; parity and rules data; contract, browser, and accessibility), then implementation and evidence review per slice, until no material feedback remains |

### 20. Slices, ownership, and concurrency

- **Slice 1, plan approval:** strict validation, the three plan-review lanes, the umbrella edits and handoffs in Decision 1, and one commit.
- **Slice 2, early foundation.** It starts ungated at plan approval, but task 2.5 waits for the Decks Slice 3 commit, so the Slice 2 commit (task 2.7) waits for it too. The orchestrator first creates the `Features/Playtesting` skeleton, reserves block 2100–2199, adds `RulesShape = 900` to `PlatformPersistenceContracts.cs` unless decks task 3.4 already added it, and freezes the store contract and the `PlaytestDeck` record in the lane briefs.

  | Lane | Owns | Done when |
  | --- | --- | --- |
  | S, session store | `Features/Playtesting/Internal/Sessions/**` (store, entry, gate, ledger, expiry, caps, sweeper) and its tests | every session-store row of Decision 17 passes with a fake game |
  | P, ruleset persistence | `Features/Playtesting/Internal/Persistence/**` (the captured manifest, `RulesShapeStep`, `PlaytestingDbContext`, ruleset entities, availability, the latest-ruleset reader) and its tests | create, verify, every refusal, ownership, and the ruleset reader pass on clean and Phoenix-migrated databases in test hosts that register the step; the order after 800 and the grant and fact checks pass after the Decks Slice 3 commit (task 2.6) |

  The orchestrator owns the grant and fact lists, the Problem type constants, and the shared files. It registers the step with its four-entry grant list only after the Decks Slice 3 commit (Decision 10).
- **Slice 3, kernel-bound core,** compiled after the kernel's task 2.6 commit, with goldens after its task 3.6 commit:

  | Lane | Owns | Done when |
  | --- | --- | --- |
  | A, adapter and export | `Internal/Adapter/**` (`PlaytestAdapter`, `AdapterCanonical`, fingerprints, the `CatalogCardFacts` mapping), `scripts/target/playtest-goldens/**`, `tests/Fixtures/playtest/**` (the adapter, readiness, and coverage sets) | the code compiles against the frozen task 2.6 surface; after the kernel's task 3.6 commit, the adapter goldens (bundle digest included) and the readiness and coverage goldens pass |
  | G, game session and AI | `Internal/Game/**` (`PlaytestSessionState`, `ActionLogEntry`, `OpponentPolicy`, replay) and the `policy` and `session` golden sets | the code compiles against the frozen task 2.6 surface; after the kernel's task 3.6 commit, the targeted session goldens (start, new game, setup traces, initial `p1` view) pass and replay reproduces their hashes. The policy goldens wait for the kernel's task 4.5 commit (Slice 7) |
- **Slice 4, Decks and Catalog wiring,** after the Decks Slice 4 commit (lane R) and Slice 3 commit (lane B):

  | Lane | Owns | Done when |
  | --- | --- | --- |
  | R, readiness and start | `Internal/Readiness/**`, `Internal/Start/**`, the Decks contract mapping, and the pre-action freshness check | the readiness goldens pass through the real contracts; one load per start is proven |
  | B, banlist and rules commands | `Internal/Commands/**` (`rules-ingest`, `banlist-ingest`), `Internal/Banlists/**` (the writer), `Features/Catalog/Contracts/CommanderCoverageCatalog*.cs`, `Features/Catalog/Internal/CoverageSupport/**`, and the name-lookup contract files | the ingest evidence rows pass |
  | C, coverage | `Internal/Coverage/**` and the `playtest-coverage` mode | coverage parity and the read-only check pass |

  The orchestrator owns the runtime modes, guard policies, `CatalogModule.cs` lines, Compose, and `stack.mjs`. No grant changes here: task 2.5 already granted the banlist `INSERT`.
- **Slice 5, transport:** lane T owns `Internal/Http/**`, the DTOs, the choice mapping, the Problem mapping, and the authorization, redaction, and concurrency suites. The orchestrator regenerates both documents and `schema.ts`.
- **Slice 6, Vue:** the orchestrator first registers the route with a placeholder lazy view and the budget group, and adds the Problem kinds. Lane V then owns `src/features/playtest/**`, `src/api/playtest.ts`, its Vitest tests, the playtest fixture supplement, the matrix rows, and the journeys.
- **Slice 7, evidence:** the policy goldens and the full session walks (after the kernel's task 4.5 commit), restart loss against the container, resource, and the full browser suite.
- **Slice 8, documentation and full gate:**
  - `README.md`;
  - `docs/architecture.md` for the routes, their `/app-api` session pipeline, the in-process store, and restart loss;
  - `docs/development/target-development.md` for the golden export and the ingest and coverage commands;
  - `docs/operations/target-operations.md` for diagnostics, restart loss, and expiry;
  - `pnpm target:validate`;
  - broad review.
- **Slice 9, archive,** after `port-mtg-rules-kernel` and `migrate-decks-and-import` archive.

Only the orchestrator runs `pnpm target:*`, Compose, the Phoenix image, or the parity databases, and only the orchestrator commits. Never touch the `grimoire` Compose project, `grimoire-db-1`, or `grimoire_postgres-data`. No step reads or writes the preserved database.

## Orchestrator Decisions

Each is decided here with its reason; none needs the Repository Owner.

| ID | Decision | Reason |
| --- | --- | --- |
| D-1 | in-process `ConcurrentDictionary` store in the `web` mode only | G8 approves one local process; no state store is assumed (umbrella Decision 9) |
| D-2 | request and response JSON with no SSE, WebSocket, or polling | the AI runs inside the human's request, so there is nothing to push |
| D-3 | a per-session async gate; the `commandId` ledger checked first, then status, the expected hash, choice mapping, freshness, and the kernel; a 16-entry ledger | linearizable commands, a lost race answers `409`, an applied retry replays instead of conflicting, and Phoenix's choice-before-freshness order is kept |
| D-4 | a 2-hour idle and 12-hour absolute expiry, configurable within bounds | long enough for a hobby session, while still reclaiming memory |
| D-5 | caps of 3 per user (evict that user's least recent) and 16 in all (refuse) | bounds memory without ever evicting another user's game |
| D-6 | one `404` for unknown, expired, deleted, evicted, foreign, and malformed sessions; malformed opponent identifiers are not found, as Phoenix's `:invalid_id` is | no existence oracle |
| D-7 | the adapter fingerprint, not the Decks content fingerprint, for staleness | keeps Phoenix's "relevant mainboard" semantics and golden parity |
| D-8 | one load per start, with the explicit-input validation form, made possible by modifying the decks "Target Commander Validation Contract" requirement rather than dropping the overload | readiness and the bundle see one set of inputs, and readiness validates with no snapshot as Phoenix does, so ban errors are not counted twice |
| D-9 | the sibling route `/decks/:id/playtest` with a workspace link by path | features cannot import each other; nesting would need a Decks-owned `RouterView` |
| D-10 | the session handle in one Session Storage entry, `grimoire:playtest`, not in the URL | applies OD-1: tab-scoped, cleared on tab close, and never in history, bookmarks, or shared links, so one tab drives one session |
| D-11 | Continue after `budget_exhausted` | removes Phoenix's dead end at negligible cost |
| D-12 | keep applied steps when the AI fails after a human action | the human action was legal and applied; discarding it hides what happened |
| D-13 | banlist shape stays in the decks manifest; this child's rules shape step grants the banlist `INSERT` in its one grant list | avoids a deck manifest v2; least privilege with precomputed counts |
| D-14 | `rules-ingest` with `--file` and `--url`, `banlist-ingest` with a `banlist-snapshot-v1` JSON file | parity with Phoenix's file and URL ingestion; banlists need some file format |
| D-15 | an opaque canonical-JSON banlist fingerprint | Phoenix's digest is VM-order dependent, so it cannot be reproduced |
| D-16 | coverage `--json` through stdout | no container file writes or new mounts |
| D-17 | step order 900 and event block 2100–2199 | after decks at 800 and analytics at 850, and after analytics' block 2000–2099; reconciled in task 1.2 |
| D-18 | Playtesting maps Catalog facts onto `CatalogCardFacts` itself, guarded by an equality test with Decks' mapping | both features may reference the kernel, and Catalog may not; the coverage projection needs the same mapping |
| D-19 | every playtest route under `/app-api/playtests/**` | the Decks prefix belongs to Decks and its `decks-unavailable` gate |
| D-20 | the specific opponent messages Phoenix authored, as a deliberate fix | Phoenix's atom mismatch shows one generic message for three distinct, fixable mistakes |
| D-21 | removal never waits for the command gate; a command on a removed entry discards its result and answers `404` | eviction and expiry stay prompt, and nothing is published for a session that no longer exists |
| D-22 | the handoff to Decks is an explicit revision of the decks draft, reviewed before its task 4.1; Playtesting never reads `DecksDbContext` | one owner per contract, and no fallback seam that bypasses Decks |

## Risks / Trade-offs

- **Decks freezes its contracts without the handoff fields.** The handoff is now part of the decks draft itself (its Decision 4, its spec deltas, and tasks 1.6 and 4.1), so a miss is a review defect in that draft, caught by its task 1.6 review. If an item still misses, lane R stops and the orchestrator routes a correction through `migrate-decks-and-import`; Playtesting does not read `DecksDbContext` or publish a Decks seam itself.
- **The decks fact check lands without the exception.** Task 2.5 waits for decks task 3.4, and the excess-grant tests in task 2.6 prove the exception is exact.
- **Kernel slips.** Slice 2 proceeds, and Slice 3 code compiles against the task 2.6 surface. Its goldens wait for task 3.6, and the AI and walk goldens for task 4.5.
- **Memory under the caps.** One session holds an immutable game and its event history. The resource row measures 16 sessions at 500 steps, and a miss stops for the owner.
- **A user loses a game on a restart or an idle timeout.** This is accepted by G8 and stated in the UI and docs. A reload no longer loses it (OD-1), and a stale handle degrades to setup with an announcement.
- **A Session Storage handle outlives its owner's sign-in.** The handle is never a credential: another user's request with it answers the uniform `404`, and the browser removes it on sign-out and `principal-changed`.
- **Pre-action reads add latency.** Four construction reads per action are inside the 400 ms budget. Phoenix makes the same reads.
- **Two mappings onto `CatalogCardFacts`.** An equality test and the member-completeness test catch drift.
- **A second web process behind one origin.** The Compose topology test blocks it. Any other topology is out of scope, as G8 states.
- **Budget and closed-list drift with sibling drafts.** Each budget delta omits a sibling's group; the later archive rebases onto the union (Decision 1).

## Migration Plan

Target-only. On an existing developer target database, `migrate` creates `mtg_rulesets` and `mtg_rule_entries` (step 900), and that step grants the web role the ruleset privileges and `INSERT` on the banlist tables. No data moves and no session state exists to migrate. Rolling back means checking out the previous revision and running `pnpm target:reset`. The canonical database is untouched; `cut-over-and-retire-phoenix` adopts its ruleset rows through the verify path.

## Repository Owner Decisions

| ID | Date | Decision | Where applied |
| --- | --- | --- | --- |
| — | 2026-11-20 | This child owns the ruleset tables, the banlist writers and grant extension, ingestion, every rules and banlist operator command (including rules-ingest on `RulesetStructureParser`), latest-completed ruleset selection, and the "missing or incomplete ruleset" readiness input | Decisions 1, 8, 10, and 11 |
| OD-1 | 2026-11-21 | A playtest session survives a browser reload of `/decks/:id/playtest`, and is still lost on a server restart. The handle lives in Session Storage (D-10), stays bound to its owner, answers the uniform `404` when foreign, expired, or unknown, and a stale handle after a restart degrades to setup with an announced message | Decisions 1, 6, 7, 13, 14, and 18; the MODIFIED `commander-playtesting` session requirement and the `vue-frontend-application` deltas |

## Open Decisions

None. OD-1 was decided by the Repository Owner on 2026-11-21.

## Plan Review Evidence

### Round 1 (2026-11-21)

One independent plan-review lane covered all three task 1.3 lanes. The Repository Owner decided OD-1 and the analytics step order in the same pass. The orchestrator verified each finding against the cited Phoenix code or sibling draft before acting; none was rejected.

| # | Finding | Severity | Disposition | Incorporated change |
| --- | --- | --- | --- | --- |
| OD | OD-1 open; analytics owns order 850 | owner decision | applied | reload resume from a Session Storage handle (Decisions 7 and 13, D-10, the MODIFIED session requirement, the storage allowlist); `RulesShape = 900` everywhere; OD-1 moved to Repository Owner Decisions |
| P1-1 | Kernel task 2.6 ships only stubs, so no golden can pass on it | P1 | accepted, verified (`port-mtg-rules-kernel` tasks 2.5–2.6) | contract compilation only on 2.6; adapter, readiness, coverage, and targeted session goldens on 3.6; AI and walk goldens on 4.5 (Decisions 2, 16, 17, and 20; tasks 3.3, 3.6, and 7.1) |
| P1-2 | The decks fact check forbids every privilege this child grants | P1 | accepted, verified | task 2.5 and the "order after 800" proof gated on decks task 3.4; decks handoff item 6 adds the exact exception from step 900 onward, in both plans (Decisions 1, 2, and 10) |
| P1-3 | The handoff was "confirm with the owner", with a `DecksDbContext` fallback | P1 | accepted | the decks draft now carries items 1–6 in its specs, design, and tasks before its task 4.1, with its own review task 1.6; the fallback is gone (Decision 1, D-22, Risks) |
| P2-1 | The explicit-input overload contradicts the decks "latest snapshot at call time" rule | P2 | accepted; requirement modified, overload kept | Phoenix readiness validates with `banlist_snapshot: nil` and its own flag and adds ban blockers itself, so the call-time form would double ban errors (Decision 8, D-8, decks spec) |
| P2-2 | Playtest routes under `/app-api/decks/**` sit inside the Decks `503` gate | P2 | accepted | routes moved to `/app-api/playtests/**` (Decision 12, D-19) |
| P2-3 | Phoenix shows "The selected table cannot be checked." for three reasons, because its message atoms do not match | P2 | accepted, verified (`decks.ex` 1266–1347, `deck_live/show.ex` 2076–2092) | the specific messages are a listed deliberate fix (Decisions 6 and 14, D-20) |
| P2-4 | The ledger check after the hash check turns an applied retry into `409` | P2 | accepted | the ledger is checked first (Decision 5, D-3, spec) |
| P2-5 | Banlist fingerprint inputs and defaults unlisted | P2 | accepted, verified (`mtg.ex` 81–100 and 231–262) | the four inputs, the excluded attributes, and every default are listed (Decision 10, spec) |
| P2-6 | Two contexts map the banlist tables with no architecture exception, and the write dependency on the `decks` and `catalog` rows is implicit | P2 | accepted | the named exception and the insert-only rule, plus the availability dependency with exit `3` (Decision 10, platform delta) |
| Both | Each budget delta omits the sibling's route groups; analytics missing from the dependency table | P2 | accepted | the later archive rebases onto the union of the groups (Decision 1, task 9.1); analytics row added (Decision 2) |
| P3-1 | Phoenix's `Req.get` has no size limit and allows `http` | P3 | accepted, verified | HTTPS only, 30 s, and 10 MiB listed as deliberate fixes (Decisions 10 and 14) |
| P3-2 | The rules manifest was written from the migration | P3 | accepted | captured from a Phoenix-migrated database, as collection and analytics do (Decision 10, task 2.4) |
| P3-3 | Check order of choice mapping and freshness unpinned | P3 | accepted, verified (`deck_live/show.ex` 1295–1340) | choice mapping before freshness (Decision 5) |
| P3-4 | Umbrella task 5.7 says "content fingerprint", against D-7 | P3 | accepted; umbrella not edited here | a proposed umbrella edit row for the orchestrator (Decision 1) |
| P3-5 | A session evicted while a command holds its gate is undefined | P3 | accepted | removal never waits; the held command discards and answers `404` (Decision 7, D-21, Decision 17) |
| P3-6 | Malformed opponent identifiers unmapped | P3 | accepted, verified (`decks.ex` 129 and 1266–1273) | not found, first in the check order (Decision 6) |

Closeout: Round 1 findings incorporated; Round 2 rereviewed them.

### Round 2 (2026-11-21)

| # | Finding | Severity | Disposition | Incorporated change |
| --- | --- | --- | --- | --- |
| P2-C | The banlist `INSERT` grant had three owners and two times (decks, task 2.5, and task 4.5) | P2 | accepted | one four-entry grant list on the rules shape step, registered once in task 2.5; task 4.5 no longer widens grants; the ADDED and MODIFIED platform deltas and the banlist delta say the rules shape step grants the `INSERT` (Decision 10, D-13, tasks 2.5 and 4.5) |
| P3-B | The Slice 2 heading said "No Kernel Or Decks Gate", but task 2.5 waits for decks Slice 3 | P3 | accepted | Slice 2 starts ungated, and its task 2.7 commit waits for decks Slice 3 through task 2.5 (tasks heading, Decision 20) |
| P3-C | How the decks fact check detects step 900 was unspecified | P3 | accepted | a registered `ITargetMigrationStep` whose `Order` equals `TargetMigrationStepOrder.RulesShape`; whichever child lands first adds the constant (Decision 10, task 2.1, decks Decision 3 and task 3.4) |

Closeout: open after Round 2.

### Round 3 (2026-11-21)

The same lane rechecked the Round 2 fixes: the single four-entry grant list on step 900, the Slice 2 heading, and the `RulesShape` detection are closed, and the dependency rows, registration gate, and tasks 2.5 and 2.6 agree. No new findings.

Closeout: no further material feedback. Approval still waits on decks task 1.6, which this round's review of the decks revision closes.
