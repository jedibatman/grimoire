## TL;DR

This change adds the Commander playtester to the app: a `Playtesting` feature that keeps four-seat games in the memory of the one `web` process, serves them over `/app-api/playtests/**`, and renders them in a Vue `playtest` feature at `/decks/:id/playtest`. It also owns the ruleset tables, the `rules-ingest` and `banlist-ingest` commands, and the `playtest-coverage` report.

- **Build on what landed.** The rules library (`src/backend/Grimoire.GameRules`, archived 2026-11-24) supplies the game, viewer projections, canonical hashes, seeded ranks, the ruleset parser, and the coverage grouping. The decks change supplies the deck, validation, and banlist contracts. Nothing waits on the rules library any more.
- **Port behavior, not bytes.** The old app (tag `phoenix-final`) describes what playtesting does. Its tests become ordinary .NET and Vue tests; no golden export, no comparison run. Bugs are fixed, and every deliberate difference is in Decision 14, Behavior Changes.
- **Own the ruleset tables.** A version 1 manifest and a `migrate` step at 900 create or verify `mtg_rulesets` and `mtg_rule_entries`; the step also grants the banlist `INSERT` for the writer. No adoption.
- **Import the owner's ruleset rows once** through a `rules` table group. The banlist tables move to the decks change's `banlists` group (this change agrees; Decision 16).
- **Work in parallel lanes** with disjoint files (Decision 20): an orchestrator freeze, then five lanes (session store, rules persistence, adapter, game and AI, Catalog contracts), then readiness and the commands, then transport and coverage, then Vue and performance, each lane committed as soon as it passes review.

## Re-scope (2026-11-24)

**Why.** The owner's direction of 2026-11-23 and 2026-11-24 changed the ground this plan stood on:

- the old app is deleted and readable only at the `phoenix-final` tag; it is a behavior reference, not an oracle, so the plan ports behavior, fixes bugs, and records each difference;
- the code, docs, specs, and plans describe one app in its own terms; `pnpm check:naming` enforces that outside `openspec/changes/**`, and the spec deltas here sync into `openspec/specs/**`, which it checks with no exemption;
- the app creates and owns its database; nothing adopts existing tables, and the owner's data comes in once per table group through `tools/data-import/`;
- integrate early and often.

At the same time, `port-mtg-rules-kernel` archived on 2026-11-24 with a different public surface than this plan assumed (no Erlang term model, no golden export), and `migrate-decks-and-import` was re-scoped and reviewed the same way (its Rounds 7 and 8).

**What changed in this plan:**

| Area | Before | Now |
| --- | --- | --- |
| Evidence | a golden export (`scripts/target/playtest-goldens/export.exs` run through `mix`, load-order and OTP reruns, `traceability.json`), byte-identical adapter, readiness, policy, and session goldens, and coverage compared on parity databases | behavior tests ported from the old playtest tests (read with `git show phoenix-final:<path>`), determinism and replay properties over seeded walks, and the Behavior Changes table (Decisions 14 and 17) |
| Rules library surface | `Term`, `EtfEncoder`, `ElixirDateTime`, a ported adapter canonicalizer, and gates on kernel tasks 2.6, 3.6, and 4.5 | the archived library: `RulesEngine`, `CanonicalHash.Compute`, `SeededRank.Compute`, `RulesValue`, `SnapshotBundle` with typed manifests, `CapabilityBundle.Build` with a `DateTimeOffset` `builtAt`, `RulesetStructureParser`, `CoverageGrouping`, and `CapabilityClassifier`; no gate remains (Decisions 8, 9, and 11) |
| Data | create, or verify and stamp `adopted`; a manifest captured from a database built by the old migrations; cutover adopts the canonical rows | create or verify the app's own v1 shape only; the manifest is written from the old migration's text; the owner's rows arrive through the `rules` import group (Decisions 10 and 16) |
| Banlist tables | imported in this change's `rules` group, waiting for the decks shape | imported in the decks change's `banlists` group; the `rules` group holds only the two ruleset tables and has no parent (Decision 16) |
| Names | `ITargetMigrationStep`, `TargetMigrationStepOrder`, `TargetDiagnosticEvents*`, `target_shape_versions`, `pnpm target:*`, `compose.target.yml`, `target-web`, `.tmp/rules-imports`, `docs/*/target-*.md` | `IMigrationStep`, `MigrationStepOrder`, `DiagnosticEvents.Playtesting.cs`, `grimoire_platform.shape_versions`, `pnpm rules:ingest` and friends, `compose.yml`, `web`, the existing `/imports` directory, `docs/development/development.md` and `docs/operations/operations.md` |
| Spec deltas | "Target …" titles scoped "on the target application", a reference-parity requirement, a reference-remount scenario, MODIFIED deltas of the decks draft's earlier text | canonical titles; a determinism-and-replay requirement instead of parity; the baseline session requirement MODIFIED to one rule; "Commander Banlist Read Access" and "Decks Feature Owns Deck Persistence" rebuilt on the decks change's current ADDED text (Decision 1) |
| Seed | an optional owner-entered seed, else a UUID | 128 server-generated random bits, no owner seed, per the rules library's seed risk (Decision 8, Open Decision OD-2) |
| Sequencing | Slices 2 to 7 gated on kernel and decks slice commits | gated only on named decks tasks: 3.1, 4.2, 4.3, 5.2, 6.2/6.3, and 7.1 (Decision 2) |

**What stays.** The single-process session store, request and response JSON with no push, the per-session gate and check order, the idempotency ledger, expiry and caps, removal without the gate, reload resume from Session Storage (OD-1), the ownership and opponent-check rules, the `/app-api/playtests/**` prefix, readiness through the explicit-input validation form with one load per start, the two ingest commands and their inputs, both coverage modes, the browser transport and Problem types, the Vue feature, step order 900, event block 2100–2199, the single four-entry grant list, the two-context banlist exception, and the resource budgets.

**Tasks.** Tasks 1.1 to 1.5 stay done as history. Task 1.6 runs an independent plan review of this re-scope before any apply work; the remaining tasks are re-sliced in Decision 20.

## Context

`migrate-commander-playtesting` is umbrella child 5.7 (`openspec/changes/modernize-grimoire-platform/`, Decision 2, gate G8, and task 5.7).

**What exists today (2026-11-24):**

- **Features:** `Accounts`, `Analytics` (in flight), `Catalog`, `Collection`, `Operations`, and the start of `Decks` (the parser and report calculator). No `Playtesting` feature.
- **Rules library** (`port-mtg-rules-kernel`, archived 2026-11-24): `RulesEngine` (`NewGame`, `View`, `LegalActions`, `BindLegalAction`, `ApplyAction`, `ApplyLegalAction`, `AdvanceUntilChoice`, `Replay`, `ReplayFromGame`), `Viewer`, `GameView` and `PlayerView`, `SnapshotBundle` with typed `RulesetManifest`, `BanlistManifest`, `CatalogManifest`, and `CapabilityBundle` and a `Digest()`, `CapabilityBundle.Build(snapshots, bundleVersion, includeInitialCapabilities, builtAt)`, `CardSnapshotNormalizer` and `CatalogCardFacts`, `CanonicalHash.Compute(tag, params RulesValue[])` under `canonical-json-sha256-v1`, `SeededRank.Compute(seed, params RulesValue[])` under `sha256-rank-v1`, `RulesetStructureParser` (`structural-v1`), `CoverageGrouping`, and `CapabilityClassifier`. `GameRulesReferenceBoundaryTests` allows only `Decks` and `Playtesting` to reference it; `Grimoire.Server` gains the reference in decks task 3.1. Its design's Risks require the caller that creates a game to generate the seed with at least 128 bits from a cryptographic source and never let a player choose it, because the state hash is public.
- **Decks** (re-scoped 2026-11-24, not yet applied): publishes `IDeckConstructionReader` (with Commander deck summaries), `IDeckCommanderValidation` (default and explicit-input forms), and `IDeckCommanderBanlistReader`, frozen in its task 3.1; owns the banlist tables in its v1 shape at order 800; grants the web role banlist `SELECT` only, with an exact fact-check exception once a step at `MigrationStepOrder.RulesShape` is registered, detected through `IMigrationStep.PrivilegeFactsFor(registeredOrders)`; and publishes `ICatalogDeckCards` from Catalog, which withholds legalities the catalog data has not caught up with.
- **Persistence:** `migrate` runs feature steps by `MigrationStepOrder` (300–750 committed; decks task 3.1, drafted in the working tree on 2026-11-24, adds `DeckShape = 800`, `RulesShape = 900`, and `IMigrationStep.PrivilegeFactsFor`; analytics takes 850). This change reuses them and adds no constant. Shape steps create or verify and record their row in `grimoire_platform.shape_versions`. Tables are registered as `OwnedTable`.
- **Diagnostics:** blocks 1000–1900 are allocated, 1800–1899 to decks and 2000–2099 to analytics (`DiagnosticEvents.Analytics.cs` exists). 2100–2199 is free for this change.
- **Browser conventions:** `/app-api` is session-protected, camelCase, antiforgery-protected on unsafe methods, and fails with Problem Details. Features under `src/frontend/src/features/*` may not import one another. `src/frontend/scripts/check-bundle-budgets.mjs` enforces lazy-group budgets. `expectStorageAllowlist` in `src/frontend/e2e/support/fixtures.ts` allows only Local Storage `grimoire:theme`.
- **Stack:** `compose.yml` driven by `scripts/stack/stack.mjs`; one `web`, one `worker`, a one-shot `migrate`; `web` and `worker` mount `./.tmp/catalog-imports` read-only at `/imports`. One-shot modes (`catalog-bootstrap`, `catalog-sync`, `jobs`) run as removed `web` containers. Profiles `app` (the owner's `grimoire-app` data) and `validate` (disposable). `pnpm validate` is the gate.
- **Import tool:** `tools/data-import/` lists `mtg_rulesets` and `mtg_rule_entries`, and the two banlist tables, as pending in a `rules` group owned by this change. Decks task 7.1 moves the banlist rows to its `banlists` group and teaches the tool to restore the owner's kept backup again for later groups.
- **Naming:** `scripts/naming/terms.json` already lists `openspec/specs/commander-playtesting/spec.md` and `mtg-rules-capabilities/spec.md` under `rulesPaths`, where the "target" forms are off (MTG targets); this change's exemption row is empty.

**Old behavior sources** (read with `git show phoenix-final:<path>`; never run):

| Area | Source |
| --- | --- |
| Entry points | `src/lib/grimoire/decks.ex` 85–206 and 1266–1347 (candidates, request building, readiness, start, fingerprints) |
| Adapter | `src/lib/grimoire/decks/playtest_adapter.ex` (versions at 20–23, fingerprints at 220–290) |
| Readiness | `src/lib/grimoire/decks/playtest_readiness.ex` |
| Coverage | `src/lib/grimoire/decks/playtest_coverage.ex`, `src/lib/mix/tasks/grimoire.playtest.coverage.ex` |
| Session and AI | `src/lib/grimoire/decks/playtest/{session_state,action_log_entry,opponent_policy}.ex`, `playtest_request.ex`, `playtest_session.ex` |
| Browser | `src/lib/grimoire_web/live/deck_live/show.ex` 1246–1345, 1655–1960, 2076–2092; `deck_live/playtester_panel.ex` |
| Rules data | `src/lib/grimoire/mtg.ex` (ruleset and banlist ingestion, `latest_ruleset/0`); migration `src/priv/repo/migrations/20260601121000_create_mtg_rulesets_and_banlists.exs` (ruleset half) |
| Tests to port | `src/test/grimoire/decks_playtest_test.exs` (40), the 15 playtest tests of `src/test/grimoire_web/live/deck_live_test.exs`, the persistence assertions of `src/test/grimoire/mtg/rulesets_test.exs`, and the ingestion assertions of `src/test/grimoire/mtg/banlists_test.exs` |

**Handed-over obligations:**

- **Umbrella task 5.7:** consume the Decks construction reader and Commander validation contract; place the playtester relative to `/decks/:id`; extend the banlist grants with the writer; prove session, concurrency, security, expiry, restart-loss, and browser evidence on the approved single process (G8).
- **Rules library:** build only on its public surface; never expose the omniscient projection; own the Catalog projection for catalog coverage; generate seeds with at least 128 cryptographic bits.
- **Owner decision (2026-11-20):** own the ruleset tables, the banlist writer and its grant, ingestion, every rules and banlist operator command, latest-completed ruleset selection, and the "missing or incomplete ruleset" readiness input.
- **Owner decision OD-1 (2026-11-21):** a playtest survives a browser reload and is still lost on a server restart.
- **One-time import:** add the `rules` group's map entries to `tools/data-import/tables.json` and import it once (`establish-canonical-app` Decision 4).

## Goals / Non-Goals

**Goals:**

- The Commander playtester, its readiness, its AI, its ruleset and banlist writers, and its coverage commands, built to the specs, with every deliberate difference from the old app named.
- The in-process session model for exactly one web process: ownership, ordering, idempotency, expiry, caps, reload resume, and explicit restart loss.
- Two app-owned ruleset tables created by `migrate`, and the owner's ruleset rows imported once.
- Security on the wire, deterministic fingerprints and AI, and browser journeys with accessibility.
- No migration-era names in this change's paths.

**Non-Goals:**

- **Persistence, replication, or failover of sessions;** surviving a server restart; more than one web process (umbrella Decision 9 and G8).
- **Saved games, a replay browser, remote humans, a public simulation API, advanced AI, variable seat counts, or rules approximation.**
- **Rules library changes or new card support:** a later change that bumps `EngineVersion` or the capability bundle version.
- **Deck construction, validation logic, and the banlist table shape:** they stay with `migrate-decks-and-import`.
- **A bearer `/api/v1` playtest operation.**
- **Byte-exact reproduction of the old app:** no harness runs it, and no test compares against it.

## Decisions

### 1. Capabilities and spec deltas

This change modifies the umbrella-assigned `commander-playtesting`, plus `mtg-rules-capabilities`, `modern-dotnet-platform`, `deck-management-and-import`, `vue-frontend-application`, and `delivery-and-operability`:

- **Why `mtg-rules-capabilities`:** ruleset persistence, banlist ingestion, and both coverage modes are requirements of that capability, and the owner assigned their implementation here.
- **Why `modern-dotnet-platform`:** a new feature owns two tables, a migration step, a shape row, grants, an in-process session host, and cross-feature contracts; and granting the banlist `INSERT` from this change's step changes what the decks persistence requirement permits.
- **Why `deck-management-and-import`:** banlist writing moves from "no seam" to this change's `banlist-ingest` mode.
- **Why `vue-frontend-application`:** a new route group with its own budget, and one Session Storage entry for the session handle (OD-1).
- **Why `delivery-and-operability`:** a diagnostic block, three operator commands, and the single-web-process rule.
- **Why no `public-api` or `identity-and-access` delta:** the public surface is unchanged (a contract test proves "Enumerate the public REST operations" still holds), and the owner scope uses the existing Accounts policy.

**Delta shape:**

- **ADDED** canonical requirements: `commander-playtesting` "Single-Process Ephemeral Session Store", "Playtest Session Expiry, Caps, And Restart Loss", "Playtest Command Ordering And Idempotency", "Playtest Browser Transport And Ownership Boundary", "Playtest Readiness Inputs And Snapshot Adapter", "Deterministic Playtest Fingerprints, AI Tie-Breaks, And Replay", "Playtest Reload Resume And Stale Handles", "Playtest Wire Redaction", and "Playtest Resource Budget"; `mtg-rules-capabilities` "Ruleset Persistence And Rules Ingest Command", "Banlist Ingestion Command", and "Capability Coverage Commands"; `modern-dotnet-platform` "Playtesting Feature Owns Sessions And Rules Persistence"; `vue-frontend-application` "Commander Playtester Experience"; `delivery-and-operability` "Playtest Diagnostics" and "Single Web Process And Playtest Commands".
- **MODIFIED** main-spec requirements: `commander-playtesting` "Ephemeral Viewer-Scoped Session With Deterministic Legal-Action AI", so a reload resumes a live session and the page-remount sentence goes (one rule in the synced spec); and "Deterministic Four-Deck Snapshot Adapter And Readiness Report", whose session fingerprint binds the server-generated session seed instead of a request seed (OD-2), otherwise unchanged.
- **MODIFIED** requirements ADDED by the decks change, valid only because `migrate-decks-and-import` archives first (Decision 2): `deck-management-and-import` "Commander Banlist Read Access" (its last sentence and last scenario now name `banlist-ingest`), `modern-dotnet-platform` "Decks Feature Owns Deck Persistence" (its decks text verbatim, except that application code may also insert into the two banlist tables through the `Playtesting` banlist writer), and `vue-frontend-application` "Bounded Frontend Payload And Browser Storage" (the decks text plus the `playtest` group and the Session Storage entry). Task 9.1 rebases all three on the synced text.
- **Archive-time MODIFIED deltas** (task 9.1), from the then-current main text: "Explicit Persistence Ownership" (the context count and list gain `PlaytestingDbContext`; the mode list gains `rules-ingest`, `banlist-ingest`, and `playtest-coverage`), "Release-Shaped Image" (its one-shot mode list gains the three modes), the one-shot scenario of identity's "Identity Persistence And Database Guard" (it gains the writing modes `rules-ingest` and `banlist-ingest`; `migrate-analytics` also modifies that requirement to add `grant-analytics`, so whichever of the two archives later rebases on the other's synced text), and any other synced requirement that enumerates a closed list omitting Playtesting. Decks and analytics modify some of the same lists at their archives, so drafting them now would only go stale.
- **Budget groups across siblings.** Decks, analytics, and this change each modify the budget requirement. Whichever archives later rebases onto the union of every group then synced. This change archives after decks, so task 9.1 carries `decks` forward and adds `analytics` if it archived first.
- **"Authenticated Browser Playtester And Mutation Invalidation" stays as written.** The playtester is a sibling route, so editing the active deck means leaving the route, which ends the session (Decision 13); an edit from another tab is caught by the pre-action freshness check, which covers all four decks.

**Cross-change notes.** This change applied the decks change's notes addressed to it (its Decision 1, cross-change table, items 1 to 5) in this pass. Notes for other changes, applied by the orchestrator:

| Change | Note |
| --- | --- |
| `migrate-decks-and-import` | **Agreement recorded here (its item 4):** this change agrees that `mtg_banlist_snapshots` and `mtg_banlist_entries` leave its `rules` group for the decks `banlists` group, that the `rules` group keeps only `mtg_rulesets` and `mtg_rule_entries` with no parent and no wait on the banlist tables, and that the owner's `banlists` import (decks task 7.3) runs before any `banlist-ingest` against `grimoire-app` (Decision 16). The decks design records the same agreement in its task 1.8 |
| `modernize-grimoire-platform` | task 5.7: append a dated note that the child was re-scoped on 2026-11-24 (no golden export or parity runs, no adoption, the `rules` import group, banlist tables in the decks `banlists` group, the rules library archived, server-generated seeds, gated only on decks tasks); drop any reference to kernel tasks 2.6, 3.6, and 4.5 and to the golden export |

### 2. Dependencies and sequencing

| Dependency | State | Effect |
| --- | --- | --- |
| `port-mtg-rules-kernel` | archived 2026-11-24 | the whole public surface exists; nothing waits |
| `migrate-decks-and-import` task 3.1 | open | the `Grimoire.Server` reference to the library, `DeckShape = 800`, `RulesShape = 900`, `PrivilegeFactsFor`, and the frozen Decks and `DeckCatalog*` contracts. This change's freeze (task 2.1) follows it, because both edit shared files |
| decks task 4.2 (lane P) | open | the banlist tables, their `SELECT` grant, the fact-check exception, and `IDeckCommanderBanlistReader`. Rules step registration with its grant list (task 3.7) and the banlist writer (lane B) wait for it |
| decks task 4.3 (lane K) | open | `ICatalogDeckCards` and its Catalog-internal facts code. This change's lane K builds on it |
| decks task 5.2 (lane S) | open | the construction reader and the default validation form; with it, wave A's explicit-input form (decks task 4.4) is in. Lane R waits for it |
| decks tasks 6.2 and 6.3 (lane V) | open | the workspace "Playtest" link; only the entry-point journey (task 6.4) waits |
| decks task 7.1 (lane I) | open | the tool's later-group restore and the banlist rows moved to `banlists`. This change's `rules` map entries (task 7.1) wait for it, because both edit `tools/data-import/**` |
| decks task 7.3 | owner-operated | the owner's `banlists` import; it must precede any `banlist-ingest` against `grimoire-app` |
| `migrate-analytics` | active | owns order 850 and block 2000–2099; shares the budget requirement and shared files |

**Archive order.** `migrate-decks-and-import` archives first, so its ADDED requirements are in the main specs before this change's MODIFIED deltas of them sync. This change archives after it, and only after the owner has imported or explicitly skipped the `rules` group (task 7.3) and task 7.4 has run; no import is deferred past archive (umbrella Decisions 2 and 5).

**Shared files (umbrella rule).** Edited by one active change at a time, each edit rebased first, and within this change only by the orchestrator: both OpenAPI documents and `schema.ts`; `check-bundle-budgets.mjs`; `Infrastructure/Diagnostics/DiagnosticEvents*.cs`; `Infrastructure/Persistence/PlatformPersistenceContracts.cs` and `PlatformMigrationRunner.cs`; `Features/Catalog/Internal/CatalogModule.cs`; `Program.cs` and the runtime-mode and guard-policy files; `compose.yml`, `scripts/stack/stack.mjs`, and `scripts/stack/fixtures/**`; `package.json`; `src/frontend/e2e/support/**` and `e2e/fixtures/**`; `src/frontend/src/api/problem.ts` and `index.ts`; `src/frontend/src/app/router.ts`; `tools/data-import/**`; `scripts/naming/terms.json`; and `tests/Grimoire.Server.Tests/ArchitectureBoundaryTests.cs`.

**Naming.** Playtesting code talks about MTG targets, so the orchestrator adds each new playtesting path to `rulesPaths` in `scripts/naming/terms.json` in the commit that lands it (`Features/Playtesting/**`, `tests/**/Playtesting/**`, `tests/Fixtures/playtest/**`, `src/frontend/src/features/playtest/**`, `src/frontend/src/api/playtest.ts` and its test, `src/frontend/e2e/playtest-*.e2e.ts`, and `scripts/perf/playtest/**`, which sends target choices). `Infrastructure/Diagnostics/DiagnosticEvents.Playtesting.cs` stays outside `rulesPaths`: no event names or messages use MTG "target" wording. Every other banned term still applies there. The empty exemption row goes at archive.

### 3. Session store: in-process state for one web process

- **Host:** `PlaytestSessionStore`, a singleton registered only in the `web` runtime mode; `worker`, `migrate`, and every one-shot mode never register it, which an architecture test proves. It holds `PlaytestSessionEntry` values in a `ConcurrentDictionary` keyed by session identifier. This is server code, outside the library's purity rules, and no dictionary order reaches an output.
- **Entry:** the owner's user identifier, the human deck identifier, the immutable session inputs (the request, the snapshot bundle, the seats, the deck fingerprints, and the session fingerprint), the current immutable `GameState`, the action log, the status, the last stop reason, the idempotency ledger (Decision 5), a `SemaphoreSlim(1, 1)` command gate, an `ended` flag, `createdAt`, and `lastTouchedAt`. The gate is never disposed, so a waiter on a removed entry never sees `ObjectDisposedException` (Decision 7).
- **Identifier:** 128 random bits from `RandomNumberGenerator`, unpadded base64url (22 characters). A handle, not a credential (Decision 6).
- **Immutability:** `GameState` is a value. Each command builds the next value, appends to the log, and publishes with one volatile reference swap, so readers never see a half-applied command and never take the gate.
- **Raw state:** the game and the omniscient projection never leave the entry; every read model comes from the `p1` projection (Decision 12).
- **Exactly one process:** two processes behind one origin would split sessions at random, so the stack's configuration check fails when `web` declares `replicas` or `scale` other than one (Decision 15). A host-run development server beside Compose is on another origin, so an identifier from one is simply unknown to the other.

### 4. Transport: request and response JSON, with no push

The AI acts only in response to the human: after each human command and after an explicit continue, within the same request and bounded by the step budget. Each session has one viewer and one tab. So server-sent events (a held connection for no payload), WebSocket (its own authentication and reconnect logic outside the `/app-api` cookie pipeline), and polling (nothing changes between commands) are all rejected. Every operation is an ordinary `/app-api` JSON request under `AuthenticatedUser`, antiforgery, and Problem Details; each response carries the whole current `p1` read model, which TanStack Query writes into the cache. A session that ended, by expiry, restart, deletion, or eviction, is discovered on the next request as `404`.

### 5. Concurrency and ordering per session

- **Serialization:** every action and continue command acquires the entry's gate asynchronously with a 10-second timeout; a timeout answers `409` `playtest-state-conflict`. Different sessions never block each other. Reads take the published state without the gate. Removal never waits for the gate (Decision 7).
- **Check order, pinned.** Under the gate, a command checks in this order and stops at the first failure:
  1. **Live entry:** a removed (`ended`) entry answers `404` `playtest-session-not-found`.
  2. **Idempotency ledger:** each command carries a client-generated `commandId` (a UUID). The ledger keeps the last 16 applied commands with a SHA-256 of the request's canonical JSON. The same `commandId` with the same digest returns the current read model with `replayed: true` and applies nothing, even when its `expectedStateHash` is now old; with a different digest it answers `409` `playtest-command-reused`. Only applied commands enter the ledger, so a retried rejection is evaluated again.
  3. **Session status.** A stale session has already been removed, so this guard matters only inside the session port.
  4. **Expected state hash:** a mismatch answers `409` `playtest-state-conflict` with the current read model. Two commands built from one view produce one success and one conflict.
  5. **Action and choices:** `actionId` resolves against the current legal actions, and choices are mapped and checked against the published options (Decision 6). A failure answers `422` `playtest-action-rejected` with its reason. This runs before freshness, as the old browser did.
  6. **Pre-action freshness:** reload the four constructions through the owner-scoped Decks reader and recompute the deck fingerprints (Decision 8). A changed, deleted, or no-longer-Commander deck makes the session stale: the server removes it and answers `409` `playtest-stale` with the stale deck identifiers, sorted. A Decks-unavailable answer here is `503` `decks-unavailable` and leaves the session live.
  7. **The library's untrusted boundary** (`RulesEngine.ApplyLegalAction`), with the server's own current hash.
- **Publish:** a successful command publishes only while the entry is still live, then records its `commandId`. A command whose entry was removed while it ran discards its result and answers `404`.
- **AI advancement:** after a successful human action, the server advances the AI seats under the same gate with a budget of 25 steps (the session port's loop over `LegalActions` and the policy; the library's `AdvanceUntilChoice` only checks the budget). It returns the stop reason (`human_choice`, `game_over`, `no_legal_actions`, `budget_exhausted`, or an AI failure) and the step count. An AI failure keeps the applied human action and the AI steps before it and reports the reason.
- **Continue:** `POST /app-api/playtests/sessions/{sessionId}/advance` runs one more budget only when the last stop reason was `budget_exhausted` and the next choice belongs to an AI seat; otherwise `422` `playtest-action-rejected` with reason `nothing_to_advance`. It runs checks 1 to 4 and 6.
- **Start:** readiness, the build, and `NewGame` run outside any store lock. Registration takes a short store-wide lock that enforces the caps and inserts the entry. Start does not advance the AI.

### 6. Authorization and IDOR

- **Policy:** every route is under `/app-api`, declares `AccountsPolicies.AuthenticatedUser`, and requires antiforgery on unsafe methods. A bearer token never authenticates (`401`).
- **Session ownership:** a lookup whose owner differs from the current user answers exactly like an unknown, expired, deleted, evicted, or malformed identifier: `404` `playtest-session-not-found`, the same body, no timing branch. The Session Storage handle changes none of this; it is a lookup key, never a credential. Session identifiers never appear in a URL, Local Storage, IndexedDB, logs, or another user's response.
- **Deck ownership:** every deck read goes through the owner-scoped Decks contracts. An unowned, missing, or malformed human deck identifier in the route answers `404` `deck-not-found` before any opponent check. Opponents are then checked in the old request builder's order (`decks.ex` 1266–1347), each failure a `400` validation on `opponentDeckIds`:

  | Order | Reason | Message |
  | --- | --- | --- |
  | 1 | malformed identifier, treated as not found | "One selected deck is no longer available." |
  | 2 | a count other than three | "Choose exactly three opponent decks." |
  | 3 | a duplicate | "Choose three different opponent decks." |
  | 4 | the human deck as an opponent | "The active deck cannot also be an opponent." |
  | 5 | an absent, deleted, or foreign deck | "One selected opponent deck is no longer available." |
  | 6 | a non-Commander deck | "Every selected deck must use the Commander format." |

  Absent and foreign decks share one message, so ownership cannot be probed. The old browser showed rows 2, 3, and 6 as a generic message because its matcher used reasons the request builder never returned; showing the specific message is a fix (Decision 14).
- **Seat and viewer:** no request names a seat, an actor, or a viewer. The server always acts as `p1` and renders the `p1` projection. AI seats never accept a command.
- **Choices:** the browser sends `actionId` and optional `choices` (`targetObjectId`, `targetPlayerId`, `scryBottom`, `payLife`, `xValue`, by D-36 `manaColor` and `revealCardId`, and, by D-37, `attackers`, `blockers`, and `libraryCardId`). The server accepts only the choices the action's published inputs declare, checks each value against the published options, rejects any other key as `unexpected_action_args` and a missing required choice with its reason, and passes only the mapped input to `BindLegalAction`. Engine-bound targets stay bound.
- **Size:** request bodies are limited to 16 KiB (`413` with the existing type).

### 7. Expiry, caps, restart loss, and reload

- **Idle expiry:** 2 hours since the owner's last successful request for the session. **Absolute lifetime:** 12 hours from start. Both are configuration options (`Playtesting:IdleTimeout`, `Playtesting:MaxLifetime`), bounded to 1 minute to 24 hours, with startup failing outside the bounds.
- **Clock:** an injected `TimeProvider`. Lookups check expiry lazily; a `PeriodicTimer` on the same provider sweeps every minute.
- **Per-user cap:** 3 live sessions; a fourth start evicts that user's least recently touched session.
- **Global cap:** 16 live sessions; a start by a user under their own cap answers `503` `playtest-capacity` with `Retry-After: 60`, and no other user's session is evicted.
- **Explicit end:** `DELETE /app-api/playtests/sessions/{sessionId}` answers `204` for the owner. The Vue route calls it on a route leave; a closed tab is reclaimed by expiry and the per-user cap.
- **Restart loss:** session state is never written to PostgreSQL, a file, Data Protection, or the browser; the browser keeps only the opaque handle. Stopping, restarting, or crashing `web` (`dotnet watch` reloads included) loses every session. A handle that outlives its session gets the uniform `404`; the browser removes it, returns to setup, and announces "This playtest has ended. Check readiness and start again." in the polite live region.
- **Reload resumes (OD-1).** The Vue route keeps the handle in Session Storage under `grimoire:playtest` as JSON with exactly `deckId` and `sessionId`. On mount, an entry whose `deckId` matches the route resumes with `GET /app-api/playtests/sessions/{sessionId}`; a `404` removes it and shows the ended message. An entry for another deck is removed, and a best-effort `DELETE` ends that session. The entry is removed on a route leave, a stale or ended answer, sign-out, and `principal-changed`. Session Storage is tab-scoped and cleared when the tab closes, so one tab drives one session; a URL handle would leak into history, bookmarks, and shared links.
- **Removal while a command holds the gate.** Delete, eviction, expiry, and the sweep never wait for the gate. Under the store-wide lock each sets `ended` and removes the entry, freeing its cap slot at once. The command holding the gate finishes, finds `ended` at publish, discards its result, records nothing, and answers `404`; every waiter does the same. Publishing is the only state change, so the game is never half-applied.
- **Graceful stop:** nothing is flushed.

### 8. Readiness inputs and the adapter

- **Deck input:** the Decks construction reader maps onto Playtesting's `PlaytestDeck` record (decks Decision 4, items 1 and 2). Card facts come from `ICatalogDeckCards`, batched over the four decks' Oracle cards; they also supply the Oracle name the commander and mainboard sort keys use. Playtesting maps them onto the library's `CatalogCardFacts` and normalizes them with `CardSnapshotNormalizer`, guarded by a member-completeness test and a test that its mapping equals the Decks mapping for the fixture catalog. Readiness therefore inherits the legalities `ICatalogDeckCards` withholds for a card the catalog data has not caught up with: such a card's validation reports Commander legality as unavailable (the `commander_legality_unavailable` warning), not a legality error, while `ICatalogCommanderLegalCards` still selects by stored Commander legality and streams facts as stored, for a catalog-wide coverage report (Decision 11).
- **One load per start:** start loads the four constructions, their card facts, the latest completed ruleset, the latest Commander banlist with its entries (`IDeckCommanderBanlistReader`), and `ICatalogReadiness.CommanderReady` once each, and builds both readiness and the session from those values.
- **Validation inside readiness:** each deck goes through the explicit-input form of `IDeckCommanderValidation` with its loaded construction, its facts, no banlist snapshot, and the loaded Commander-ready flag, so it reads nothing; the `banlist_violation` blockers come from the loaded entries, so a ban is counted once (the old readiness did the same, `playtest_readiness.ex` 76–90 and 203–227).
- **Readiness endpoint:** a non-mutating preview of the same evaluation; it reserves nothing.
- **Ruleset input:** completed rows only, ordered by `ingested_at` then `inserted_at`, both descending. A missing or mismatched `rules` shape row makes every playtest operation answer only `503` `playtest-unavailable` (Decisions 10 and 12), with no readiness report; the "missing or incomplete ruleset" table blocker applies only when the shape is present and no completed ruleset exists.
- **Adapter:**
  - **Seats:** `p1` is the human deck; `p2` to `p4` are the opponents in request order with `playtester-ai-policy-v1`; every seat starts at 40 life.
  - **Ordering:** the old commander and mainboard sort keys (commander position; Oracle name, then identifiers).
  - **Library:** positive-quantity mainboard copies only.
  - **Catalog:** snapshots sorted by case-folded name and then identifier, in a `CatalogManifest` with version `deck-playtest-catalog-v1`.
  - **Capabilities:** `CapabilityBundle.Build(snapshots, "initial-capabilities-v1", includeInitialCapabilities: true, builtAt: DateTimeOffset.UnixEpoch)`. The fixed instant keeps the bundle digest a function of the inputs, so equal tables get equal digests.
  - **Manifests:** the latest ruleset and banlist as `RulesetManifest` and `BanlistManifest`, null when absent.
- **Fingerprints:** `CanonicalHash.Compute("playtest-deck", …)` over a `RulesValue` map of the deck identifier, format, second-precision `updated_at` as ISO 8601 text, the ordered commanders (Oracle card, exact print or null, position, role), and the positive-quantity mainboard (Oracle card, exact print or null, quantity) in sort-key order; `CanonicalHash.Compute("playtest-session", …)` over the seed, the policy settings (an empty map), the AI policy version, `SnapshotBundle.Digest()`, and the deck fingerprints in seat order (`p1`, then the opponents in request order), so a table with the same decks in other seats gets another fingerprint. Task 2.1 freezes the exact member names in the `Internal/Adapter` contract. The values differ from the old app's term hashes; nothing persisted depends on them (Decision 14).
- **Why not the Decks content fingerprint:** it covers sideboard and maybeboard and leaves out `updated_at` and `format`, so sideboard edits would stale a session and metadata edits would slip through. The adapter fingerprint keeps the baseline's "relevant mainboard" meaning.
- **Seed:** 128 bits from `RandomNumberGenerator`, unpadded base64url, generated at start; no request field chooses it (Open Decision OD-2). The rules library's design requires this, because the state hash is public and a guessable seed would reveal every library order.

### 9. Session, AI, and replay

- **Session:** `PlaytestSessionState` over `RulesEngine`: new game, apply a human action with its check order, the `p1` view, the internal public view (tests only), the viewer-scoped AI decision context, AI advancement, replay, the action view (inputs, options, and costs from `GameAction`, `ActionInput`, `CostRequest`, and `ActivationCostRequest`), and the object-name lookup.
- **Action log:** `ActionLogEntry` keeps the redacted log: public metadata for every viewer, private metadata only for the matching seat.
- **AI:** `OpponentPolicy` keeps the old score table (`opponent_policy.ex`) and input derivations: bottom-hand from the AI's own visible hand, reveal land, scry keep-top, no optional life payment, target player and target object from published options, the largest X, and a required mana color by the same seeded rank as option ties (the engine now publishes that input; the old app supplied none). An action that publishes a library-card input still scores as unsupported, as before. Decisions order by descending score, then by `SeededRank.Compute(seed, playerId, actionId)`; option ties use the same rank over the option identifier. The policy accepts only the viewer-scoped context type and has no overload that takes a `GameState`.
- **Replay:** every session keeps its inputs and the bound `GameAction` list, so `RulesEngine.Replay(RulesEngine.ReplayFromGame(…), bundle)` reproduces it; an integration test replays every journey and walk session and checks every retained hash.

### 10. Ruleset persistence and the two ingest commands

**Rules shape manifest v1** (`Features/Playtesting/Internal/Persistence/RulesShape.v1.json`, in the format of `CollectionShape.v1.json`) covers two tables. Lane P writes it from the old migration's ruleset half (Context), keeping its column names, types (UUID keys, `timestamp(0)` timestamps), defaults, constraint names, and index names, so the import map copies every column unchanged (Decision 16):

| Table | Notes |
| --- | --- |
| `mtg_rulesets` | `rules_version`, `effective_date`, `source_kind` (check `url` or `file`), `source_uri`, `source_sha256`, `parser_version`, `status` (check `started`, `completed`, `failed`), `rule_count` and `heading_count` (default 0), `error_summary`, `ingested_at`, `inserted_at`, `updated_at`; indexes on `rules_version` and `status`; unique `(source_sha256, parser_version)` |
| `mtg_rule_entries` | `ruleset_id` → `mtg_rulesets` cascade; `number`, `parent_number`, `title`, `depth`, `order_index`, `entry_digest`, timestamps; index on `ruleset_id` and on `number`; unique `(ruleset_id, number)` |

**`RulesShapeStep`** (`IMigrationStep`, order `MigrationStepOrder.RulesShape = 900`, after decks at 800 and analytics at 850):

- **Create:** with neither table, it creates v1. **Verify:** with both, it verifies v1 exactly and changes nothing. Either way it records the `rules` row (version 1) in `shape_versions`.
- A partial set or any mismatch refuses with the object class and changes nothing. No upgrade path; a later shape change needs its own change.
- **Preflight:** read-only, with the other preflights; when either table exists, the migration role must own both, else `ownership`.

**Grants and facts.** One grant list on `RulesShapeStep.GrantStatements`, registered once with the step (task 3.7); no later task adds or widens a grant:

| Table | Privileges the rules shape step grants the web role |
| --- | --- |
| `mtg_rulesets` | `SELECT`, `INSERT` |
| `mtg_rule_entries` | `SELECT`, `INSERT` |
| `mtg_banlist_snapshots` | `INSERT` |
| `mtg_banlist_entries` | `INSERT` |

The deck step keeps granting `SELECT` on both banlist tables, so the web role ends with `SELECT` and `INSERT` there. The step's own facts fail on `UPDATE`, `DELETE`, `TRUNCATE`, `REFERENCES`, or `TRIGGER` on any of the four tables. The old app updated a snapshot's counts after inserting its entries; the writer computes the counts first and inserts once, so no `UPDATE` grant is needed. The banlist shape stays in the decks manifest. The decks fact check, through its `PrivilegeFactsFor` override, requires exactly these four entries once a step at `RulesShape` is registered; this change only registers the step.

**Registration gate.** Lane P builds and proves the step in test hosts that register it themselves. The production registration, with the grants and facts (task 3.7), waits for decks task 4.2, which creates the banlist tables and the exception; registering earlier would grant on missing tables and fail `migrate`.

**Two contexts map the banlist tables.** `DecksDbContext` maps them read-only for the reader and validation and owns their shape. `PlaytestingDbContext` maps them for the insert-only writer. The architecture suite names this as its one exception to "a feature context maps only its own tables", covering exactly these two tables and two contexts; a second rule fails on any `Playtesting` LINQ query, raw SQL, `Find`, `Update`, or `Remove` against the two banlist entity types. Only `Add` followed by `SaveChanges`, inside the writer type, may touch them. Every banlist read in Playtesting goes through `IDeckCommanderBanlistReader`.

**Availability.** Ruleset reads and writes need the marker match and the `rules` row at v1. Banlist writes also need the `decks` row at v1 (the deck step creates the tables and the `SELECT` grant) and the `catalog` row at the expected version (entries reference `catalog_oracle_cards`, and resolution reads catalog names). A missing or mismatched row refuses before any read or write: browser routes answer `503` `playtest-unavailable` for the `rules` row and `decks-unavailable` through the Decks contracts; commands exit `3`.

**Import directory.** Both ingest commands read files only from the server-local import directory, configured as `Playtesting:ImportDirectory` and set to `/imports` on `web` in `compose.yml` (host `./.tmp/catalog-imports`, already mounted read-only), with the catalog import path confinement rules. No new mount.

**`rules-ingest`** (writer):

| Aspect | Behavior |
| --- | --- |
| Command | `pnpm rules:ingest (--file <name> \| --url <https-url>) [--rules-version <v>] [--effective-date <yyyy-mm-dd>]` |
| URL input | HTTPS only with `HttpClient`, a 30-second timeout, and a 10 MiB response limit (fixes, Decision 14) |
| Parse | `RulesetStructureParser.TryParse`; `parser_version` is `RulesetStructureParser.Version` (`structural-v1`) |
| Defaults | `source_kind` is `file` or `url`; `rules_version` falls back to the body's SHA-256 |
| Store | completed or failed provenance plus structural entries only, never rule bodies, in one transaction, with the received body's SHA-256; the unique `(source_sha256, parser_version)` refuses a repeated source |
| Exit | `0` completed, `1` failed provenance, `2` input, validation, or duplicate error, `3` unavailable |
| Logs | never the body or the URL query |

**`banlist-ingest`** (writer):

| Aspect | Behavior |
| --- | --- |
| Command | `pnpm banlist:ingest --file <name>` |
| Input | `banlist-snapshot-v1` JSON: `format`, optional `sourceKind` (`url`, `file`, `manual`) and `sourceUri`, optional `sourceVersion`, `effectiveDate`, and `sourceBody`, and `entries` of `sourceName`, optional `restrictionKind`, `conditionText`, and `category`. `sourceBody` feeds the fingerprint only and is never stored |
| Defaults | `sourceKind` and `sourceUri` default to `manual`; a stored `source_version` falls back to the fingerprint; `restrictionKind` defaults to `banned` (as `mtg.ex` 81–100 and 231–247 did) |
| Resolution | name normalization (trim, case-fold, collapse Unicode whitespace) and resolution through `ICatalogOracleNameLookup` (an exact `lower(name)` batch over Magic Scryfall Oracle cards, returning every match); one match `resolved`, none `unresolved`, several `ambiguous`; a `category` entry is never resolved |
| Store | the snapshot with precomputed counts and its entries, in one transaction |
| Fingerprint | SHA-256 over canonical, key-sorted UTF-8 JSON of exactly `source_version` (empty string when absent), `effective_date` (ISO 8601 or null), `source_body` (or null), and `entries` as supplied, in file order. Format, source kind, and URI are not inputs, so a different version or date gives a new fingerprint and a different URI alone does not |
| Duplicates | unique `(format, source_sha256)` refuses a repeat, exit `2` |
| Exit | `0` stored, `2` invalid input or duplicate, `3` unavailable (marker, `rules`, `decks`, or `catalog` row) |

Both run as one-shot, removed `web` containers through `stack.mjs`, with the web role and the writer guard policy.

### 11. Coverage commands and the Catalog contracts

**`playtest-coverage`** (read-only):

```
pnpm playtest:coverage --user-email <e> --human-deck-id <id> --opponent-deck-id <id> ×3 [--json <path>]
pnpm playtest:coverage --commander-catalog [--json <path>]
```

- **Modes:** selected-table mode derives its seed with `CanonicalHash.Compute("playtest-coverage-seed", ids…)` (no game is played, so the seed rule of Decision 8 does not apply) and runs the same readiness and coverage assembly as start. Catalog mode streams `ICatalogCommanderLegalCards`.
- **Output:** a compact summary on stdout; with `--json`, the container writes the report JSON to stdout and the wrapper writes it to the host path. The container never writes a file.
- **Purity:** no database row is written; a test proves unchanged row counts on every table.
- **Shared code:** grouping, ordering, and counts come from `CoverageGrouping` and `CapabilityClassifier`. The report assembly follows the old `PlaytestCoverage.build/2` and the old task's catalog report.

**`ICatalogCommanderLegalCards`** streams, for every Oracle card whose stored Commander legality is `legal`, the same facts record `ICatalogDeckCards` returns, with the stored legalities (no withholding: the report is about the whole catalog's capability support, not a deck's legality). One read-only `REPEATABLE READ` transaction, ordered by case-folded name then identifier. **`ICatalogOracleNameLookup`** resolves a batch of normalized names to every matching Oracle card. Both live in new files only: `Features/Catalog/Contracts/PlaytestCatalog*.cs` (frozen in task 2.1) and `Features/Catalog/Internal/PlaytestSupport/**` (lane K). Lane K may call Catalog-internal facts code that decks lane K owns in `Internal/DeckSupport/**` but never edits it; a needed change goes through the orchestrator. The orchestrator adds the two registration lines to `CatalogModule.cs`.

### 12. Browser transport

Every field is camelCase; enumerated values stay lowercase snake_case tokens.

| Operation | Purpose | Success |
| --- | --- | --- |
| `GET /app-api/playtests/decks/{deckId}` | setup: the deck summary, `supported` (Commander only), and the opponent candidates | `200` |
| `POST /app-api/playtests/decks/{deckId}/readiness` | `{opponentDeckIds}` → the grouped readiness report with its facts and fingerprints | `200` |
| `POST /app-api/playtests/decks/{deckId}/sessions` | `{opponentDeckIds}` → start | `201` with the read model and `sessionId` |
| `GET /app-api/playtests/sessions/{sessionId}` | the current read model | `200` |
| `POST /app-api/playtests/sessions/{sessionId}/actions` | `{commandId, expectedStateHash, actionId, choices?}` | `200` with the read model and `{stopReason, aiSteps, replayed}` |
| `POST /app-api/playtests/sessions/{sessionId}/advance` | `{commandId, expectedStateHash}` | `200`, as for actions |
| `DELETE /app-api/playtests/sessions/{sessionId}` | end the session | `204` |

**Why `/app-api/playtests/**`.** Decks owns `/app-api/decks/**` and its `decks-unavailable` gate, and the session routes have no deck in their path. Deck identifiers still travel in the path, and a Decks-unavailable answer from a Decks contract still surfaces as `503` `decks-unavailable`.

**Read model:** `sessionId`, `status`, `sessionFingerprint`, `stateHash`, `stopReason`, and `table` (phase, step, active and priority seats, stack, from `GameView`), `players` (per seat: life, counts, public zones, commander damage, tax, from `PlayerView`, with `p1`'s hand), `legalActions` (identifier, type, object name, inputs with options, costs; open argument maps as JSON from `RulesValue`), and `actionLog` (the `p1`-redacted entries).

**Problem types:**

| Type | Status | When |
| --- | --- | --- |
| `urn:grimoire:problem:playtest-session-not-found` | `404` | an unknown, expired, deleted, evicted, or foreign session, or a malformed identifier |
| `urn:grimoire:problem:playtest-not-ready` | `422` | start on a blocked table, with the `readiness` member |
| `urn:grimoire:problem:playtest-stale` | `409` | a pre-action freshness failure; the session is removed; `staleDeckIds` |
| `urn:grimoire:problem:playtest-state-conflict` | `409` | an expected hash mismatch or a gate timeout; `current` holds the current read model |
| `urn:grimoire:problem:playtest-command-reused` | `409` | a `commandId` reused with a different body |
| `urn:grimoire:problem:playtest-action-rejected` | `422` | an unknown action, a rejected choice, or a rules error; `reason` holds the code, and the browser shows its message |
| `urn:grimoire:problem:playtest-capacity` | `503` | the global cap, with `Retry-After` |
| `urn:grimoire:problem:playtest-unavailable` | `503` | the rules shape is missing or mismatched; `playtestState` is `absent` or `incompatible` |

The existing `deck-not-found`, `decks-unavailable`, `validation`, `antiforgery`, `unauthenticated`, `principal-changed`, and `payload-too-large` also apply. The application OpenAPI document gains these operations; the public document stays unchanged, which a contract test asserts.

### 13. Vue playtest feature

- **Route:** a lazy `playtest` feature owns `/decks/:id/playtest`, a sibling of the deck workspace (features cannot import each other), `requiresSession`, titled "Playtest", reached from the workspace "Playtest" link (decks Decision 4, item 5) and by URL. The URL holds only the deck identifier; the handle lives in `grimoire:playtest` (Decision 7); the selected opponents stay component-local.
- **Setup:** a non-Commander deck shows "The playtester supports Commander decks only" and offers no table. Otherwise a keyboard-operable picker of at most three opponents, a readiness panel grouping table and deck blockers with their facts, and Start enabled only when ready. No seed field (OD-2).
- **Table:** the `p1` hand and zones, the opponents' public information, the stack, the phase, and priority; each legal action's published choices as native radio groups, a select, or a number input limited to the published X values; the AI stop reason announced politely; Continue only for `budget_exhausted`; the action log.
- **States:** loading, resuming, ended (remove the handle, return to setup, announce), stale (remove, announce, setup), state conflict (show the `current` read model and announce), capacity (retry after), not ready, unavailable, rejected action (the message for its `reason`), and unexpected error, each keyed on Problem `type`. A pending command disables the action controls; each command sends a fresh `commandId`.
- **Leaving:** a route leave calls `DELETE` and removes the handle; a reload is not a leave. No `unsavedWork` guard, because the game is ephemeral.
- **Storage allowlist:** the orchestrator extends `expectStorageAllowlist` to allow exactly one Session Storage key, `grimoire:playtest`, whose value parses as JSON with exactly `deckId` (a UUID) and `sessionId` (22 base64url characters).
- **Budget:** no new dependency; a `playtest` group of 81,920 bytes gzip.

### 14. Behavior Changes

Every deliberate difference from the old app. Everything not listed keeps the old behavior: seat mapping, readiness blockers and facts, AI scores and input derivations, the 25-step budget, choice mapping and its errors, choice mapping before freshness, log redaction, stale semantics, start without AI advancement, the opponent check order and the messages for rows 1, 4, and 5, the banlist ingestion defaults, and replay.

| Item | Old app | App |
| --- | --- | --- |
| Session host | page process assigns | an in-process store in the one web process, with opaque owner-bound handles |
| Browser reload | the page remounts and the session is lost | the Session Storage handle resumes a live session; a restart still loses it (OD-1) |
| Expiry | tab or process lifetime | 2-hour idle, 12-hour absolute, explicit delete, per-user and global caps |
| Expected state hash | supplied by the server from its view | echoed by the browser and compared first; the server then passes its own to the boundary |
| Duplicate submit | not possible in one page process | `commandId` ledger, checked first, so an applied retry replays |
| AI failure after a human action | the whole result discarded; the pre-action state kept | the applied human action and earlier AI steps kept; the failure reported |
| Budget exhausted with an AI choice pending | dead end | Continue |
| Budget stop reason | `budget_exhausted` at step 25 even when the human or nobody was next | `budget_exhausted` only while an AI choice is still pending; otherwise the real reason (`human_choice`, `game_over`, `no_legal_actions`) |
| Start loads | twice | once, with explicit validation inputs |
| Fingerprints and AI tie-breaks | SHA-256 over Erlang term encodings | `CanonicalHash` (`playtest-deck`, `playtest-session`) and `SeededRank`; different values, same inputs; nothing persisted depends on them |
| Fingerprint fields | deck rows carried the commander designation identifier and the entry section; the session hashed deck fingerprints by deck | deck rows carry only what changes play (Decision 8); the session hashes the deck fingerprints in seat order, so moving a deck to another seat gives another fingerprint |
| Missing ruleset or banlist | placeholder `ruleset-missing-v1` and `banlist-missing-v1` manifests in the bundle | no manifest (null); readiness blocks a missing ruleset |
| Seed | optional owner-entered text, else a UUID | 128 server-generated random bits; no owner seed (OD-2) |
| Capability bundle instant | the epoch at second precision | `DateTimeOffset.UnixEpoch`; same meaning |
| Ruleset and banlist ingestion | code only | `rules-ingest` and `banlist-ingest`; banlist rows inserted once with precomputed counts |
| Ruleset URL fetch | no response size limit, `http` allowed, library default timeouts | HTTPS only, 30 seconds, 10 MiB |
| Repeated rule numbers | a source that repeats a rule number (the contents list of the published rules) fails the insert on the unique `(ruleset_id, number)` index | each number is stored once, from its first line in the source |
| Ruleset URL with user info | accepted and stored in `source_uri` | refused before any fetch, exit `2` |
| Unstorable rule entry (a NUL character, or a number or parent over 255 characters) | the insert fails and nothing is stored | failed provenance with the summary `unstorable_rule_entry`, exit `1` |
| Opponent request messages | a count, duplicate, or non-Commander mistake showed "The selected table cannot be checked." | the specific messages of Decision 6 |
| Human deck in the start request | checked among the opponent checks | the route's deck, checked first, `404` `deck-not-found` |
| Banlist fingerprint | a digest whose key order depended on the runtime | the same four inputs in canonical key-sorted JSON, SHA-256, opaque |
| Coverage `--json` | wrote a file | the report on stdout, written to the host path by the wrapper |
| Coverage summary | each seat line names the deck and its identifier | each seat line names the seat (`p1 (human)`, `p2`, ...), so no deck name reaches stderr beside the logs |
| Coverage report JSON | `ready?`; requirement `text`; a null `support_status`; catalog cards without reasons | `ready`, a `report_type` member, and a `readiness` section with the facts and blockers; no requirement text (the rules library has none); `"unknown"` for a missing status; catalog cards carry `reasons` |
| Coverage unknown email | an error naming the email, exit `1` | a fixed message without the email, exit `2` |
| Not-ready start | flash plus blockers | `422` with the readiness report |
| Undeclared choice members | ignored; the action applied without them | refused as `unexpected_action_args` (Decision 6) |
| Stale session | the session state kept and marked stale, refusing actions with `stale_playtest_session`; the page then cleared it | removed at once in the store; the stale answer is `409` `playtest-stale`, and later requests get `404` `playtest-session-not-found` |
| Caller-supplied source digest | ignored | refused, exit `2`: the command computes the digest itself (`--source-sha256` for rules, a `sourceSha256` member for a banlist file) |
| Ruleset file `source_uri` | the path as given | the path inside the import directory, such as `rules.txt` |
| Deck deleted before start | the refusal named the missing deck's identifier | the opponent refusal names no deck: an absent and a foreign deck share one message (Decision 6, row 5) |
| Policy input guard | a runtime refusal of raw game state | a compile-time context type |

### 15. Diagnostics and topology

**Block 2100–2199** in `Infrastructure/Diagnostics/DiagnosticEvents.Playtesting.cs`, frozen by the orchestrator in task 2.1 with every event's ID and `LoggerMessage` signature; lanes call the frozen methods and never edit the file:

| IDs | Events | Emitted by |
| --- | --- | --- |
| 2100–2119 | store: started, ended by reason (`deleted`, `idle_expired`, `lifetime_expired`, `evicted`, `stale`), capacity refusal, sweep; the live count is a field of each, not an event of its own | lane S |
| 2120–2149 | commands: applied, rejected by reason, state conflict or gate timeout, stale, reused command, replayed, AI advance with steps and stop reason | lanes G and T |
| 2150–2169 | readiness and start: outcome with blocker counts by scope, request refusal by reason, and playtest unavailable (`PlaytestDependencyUnavailable`, naming the browser route, the `decks`, `catalog`, or `rules` dependency, and its state; the ingest and coverage commands report unavailability through their own refusal events instead) | lanes R and T |
| 2170–2179 | rules shape step: created, verified, refused, ownership refused | lane P |
| 2180–2189 | `rules-ingest` completed, failed, refused; `banlist-ingest` completed, refused | lane B |
| 2190–2199 | `playtest-coverage` completed, refused | lane C |

- **Fields:** event identifier, elapsed time, outcome codes, counts, the AI policy and capability versions, and a 12-hex-character prefix of the session fingerprint.
- **Never logged:** session identifiers, deck identifiers or names, seeds, card names or identifiers, action identifiers, choice values, state hashes, read models, rules text, URLs beyond the host, and file paths beyond the base name. Request logs keep the route-template-only rule.

**Topology:** the stack's configuration check (`scripts/stack/stack.mjs` and `scripts/stack/fixtures/compose-config.*.json`) asserts that `web` declares no `replicas` or `scale` other than one and that `worker` runs `worker`, which never registers the store. `docs/operations/operations.md` states the restart loss.

### 16. One-time data import

The tool (`establish-canonical-app` Decision 4, extended by decks Decision 15) imports one table group per run, each once, after its parents are verified. This change owns one group:

| Group | App tables (foreign-key order) | Parents | Source tables | Missing-parent rows |
| --- | --- | --- | --- | --- |
| `rules` | `mtg_rulesets`, `mtg_rule_entries` | none | same names | none can occur: the only reference is `mtg_rule_entries.ruleset_id`, inside the group |

- **Columns:** every source column copied unchanged under its own name; the tool's completeness rule refuses on any column the map omits, and a difference is fixed forward in the map or the manifest.
- **Shape check:** the `rules` shape row at v1.
- **Keys:** UUID primary keys; no sequence to advance.
- **Digests:** the tool's standard per-table count and content digest.
- **Banlist tables:** in the decks `banlists` group, not here (agreed, Decision 1). The owner's `banlists` import (decks task 7.3) must run before any `banlist-ingest` against `grimoire-app`, or the group refuses as non-empty; the operations guide says so.
- **When:** the owner's run (task 7.3) comes after the rules step is registered on `main` (task 3.7), the map entries and rehearsal (tasks 7.1 and 7.2), and the owner's go-ahead, and before the owner runs `rules-ingest` against `grimoire-app`, which would make the group refuse as non-empty. It uses the decks change's later-group restore of the owner's kept backup.
- **Tool lifetime (umbrella Decisions 2 and 5):** every import group is imported or explicitly skipped by the owner before its owning change archives; nothing is deferred past archive. The last import-owning change to archive deletes `tools/data-import/`, removes "One-Time Data Import" through a REMOVED delta, and removes or rewrites the tool's other references: the `delivery-and-operability` naming-guard bullet and stack sentence that name it, its scan entry in `scripts/naming/terms.json`, and its case in `scripts/naming/cases.json` (task 7.4).

### 17. Evidence

| Evidence | Pass condition |
| --- | --- |
| Old tests | every test of `decks_playtest_test.exs` (40), the 15 playtest tests of `deck_live_test.exs`, the persistence assertions of `rulesets_test.exs`, and the ingestion assertions of `banlists_test.exs` maps, in the design's Test Mapping (written during apply), to a passing .NET test, Vitest test, or Playwright journey, or to a Behavior Changes row |
| Adapter and fingerprints | unit tests of seat mapping, ordering, library, catalog order, manifests, and bundle; a property test that shuffled association orders give identical seats, fingerprints, digest, and session fingerprint; the sideboard-only edit keeps the deck fingerprint; a changed commander, mainboard quantity, format, or `updated_at` changes it |
| Readiness | each table and deck blocker of "Four-Seat Same-Rules Readiness-Gated Table" on explicit inputs and through the real contracts; one load per start; a ban counted once; the withheld-legality case |
| AI and session | unit tests of every score, derivation, and tie-break; 24 seeded walks over the curated fixture decks, each run twice in separate hosts with identical decisions, ranks, and hashes, and each replayed through `RulesEngine.Replay` to every retained hash |
| Session store | `FakeTimeProvider` tests: idle and absolute expiry with lazy refusal before a sweep, eviction order at the per-user cap, refusal at the global cap without cross-user eviction, delete, the sweeper, the architecture test that only `web` registers the store; with a fault point holding a command in the gate, a delete, eviction, expiry, and sweep each remove at once and free the slot, the held and queued commands answer `404` and publish nothing, and no `ObjectDisposedException` occurs |
| Concurrency | 50 parallel commands from one view (one applies, the rest `409`); duplicate `commandId` races; a retry after a later command (replays); a reused `commandId` with a different body; the check order (a forged choice on a stale deck answers `422`); a read during a command; a gate timeout; parallel starts at both caps; a deck mutation racing an action (stale or applied, never both); replayed hashes after every case |
| Authorization | identical `404` bodies for foreign, malformed, and expired sessions; foreign and absent opponents share one `400` message; each Decision 6 row in order; bearer `401`; missing antiforgery `400`; no seat or viewer field; a reflection test over the DTO graph and a scan of captured responses for omniscient or public projections |
| Wire redaction | permuting hidden cards at every checkpoint of the journey and walk sessions leaves every response byte-identical apart from hash fields; no opponent hidden card name in any response or the rendered DOM |
| Restart loss | in process: a new host on the same database answers `404` for every earlier identifier and no table gained a row; against the container: `web` restarted mid-session, then the stored handle degrades to setup with the ended message, and a new start works |
| Rules persistence | create, verify with rows, every refusal class, ownership, order after 800, the grant list, excess-grant refusals, and the decks exception passing with the real step registered |
| Ingest commands | every `mtg-rules-capabilities` ingestion scenario, file and offline-HTTPS URL paths, an `http` URL, oversized and slow responses, failed provenance, path confinement, duplicates, the fingerprint inputs, the defaults, the unavailable exit, and the insert-only architecture rule |
| Coverage | both modes on the e2e fixtures: selected-table output equals the readiness assembly's facts and is stable across two runs; catalog output equals `CoverageGrouping` over the fixture's Commander-legal facts; unchanged row counts |
| Diagnostics | each event fires with its fields; a sentinel scan of all captured output finds no forbidden value |
| Resource | `scripts/perf/playtest/perf.mjs` against `grimoire-validate`, app and database limited to 2 CPUs and 2 GiB, concurrency 1, five warm-ups, three repetitions of 20 requests: read p95 ≤ 50 ms, action with AI p95 ≤ 400 ms, start p95 ≤ 2,000 ms, readiness p95 ≤ 1,500 ms; 16 sessions advanced 500 steps add ≤ 512 MiB. A miss stops for the owner |
| Import | the tool's tests with the `rules` group mapped; a rehearsal into `grimoire-validate` with matching counts and digests |
| Contracts | both OpenAPI documents and `schema.ts` without drift; the public document unchanged |

### 18. Browser evidence

Release-mode Playwright on the validation stack, at 390 and 1440 pixels in the matrix's three color schemes, with axe and zero unexpected console errors. Fixtures: the catalog fixture, the decks supplement, a playtest supplement (`tests/Fixtures/playtest/playtest-decks.supplement.sql`: the catalog rows the ready decks need), and ruleset and banlist rows loaded through the two ingest commands from `tests/Fixtures/playtest/e2e-ingest/`. Each test signs in a fresh user and imports its own ready, blocked, and non-Commander decks through the decks API (D-33).

- **Accessibility matrix rows:** non-Commander deck; setup with no selection; three selected and blocked; ready; a started table; an action with each choice kind; budget exhausted with Continue; ended; stale; state conflict; capacity; unavailable; rejected action.
- **Journeys:** the workspace link to the playtester; select, check readiness, start, play a land, and pass priority to the next human choice; each choice kind; an opponent edited in a second page, after which the next action is stale; a reload mid-game resuming the same `stateHash`, and a reload after expiry or delete returning to setup with the ended message; a second tab starting at setup; the restart-loss journey; a route leave sending `DELETE`; a keyboard-only journey from the picker to a targeted action, asserting focus and polite announcements.
- **Storage and URL:** the harness check with the one `grimoire:playtest` entry allowed; no session identifier in the URL, Local Storage, or IndexedDB; the entry absent after a route leave, sign-out, an ended answer, and a stale answer.

### 19. Validation and acceptance gates

| Gate | Pass condition |
| --- | --- |
| Spec | strict validation of every active change and main spec, `pnpm run check:openspec`, `--deltas-only` inspection, the task 9.1 rebase, and an archive rehearsal in a throwaway worktree |
| Scenario map | every added and modified requirement and scenario of the six capabilities, every baseline `commander-playtesting` scenario, the `mtg-rules-capabilities` ingestion and coverage scenarios, and "Enumerate the public REST operations" name a passing test or journey |
| Evidence | every Decision 17 and 18 row passes |
| Naming | `pnpm check:naming` passes with this change's paths under `rulesPaths` and its exemption row removed |
| Full | `pnpm validate` |
| Review | independent plan review of the re-scope (task 1.6), implementation review per lane, and a broad review before archive, each until no material feedback remains |

### 20. Slices, lanes, and ownership

The orchestrator owns this change's artifacts, the task ledger, every shared file (Decision 2), integration, and every commit. Each lane works in its own worktree, writes only its listed paths, and is committed on its own as soon as it passes review and its checks. Only the orchestrator runs `pnpm validate`, the stack, or the import tool; nothing touches `grimoire-app` data except the owner-approved import run.

**Slice 2, freeze (orchestrator, one commit, after task 1.7 and decks task 3.1).** The `Features/Playtesting` skeleton and `PlaytestingModule`; architecture-test registrations for its areas, plus the architecture tests that only `web` registers the store and that the two-context banlist exception covers exactly two tables and two contexts with insert-only use (shared `ArchitectureBoundaryTests.cs`, orchestrator-owned); the 2100–2199 sub-block test in the diagnostic event registry tests (shared, orchestrator-owned); `DiagnosticEvents.Playtesting.cs` with every event (Decision 15); the Problem type constants; the internal contracts lanes build against (the store contract, `PlaytestDeck`, the adapter, session, policy, and readiness interfaces, and the fingerprint member names); `Features/Catalog/Contracts/PlaytestCatalog*.cs`; the `rulesPaths` entries. It compiles and changes no behavior.

**Slice 3, wave A (five lanes in parallel, after Slice 2):**

| Lane | Owns | Done when |
| --- | --- | --- |
| S, session store | `Features/Playtesting/Internal/Sessions/**` and `tests/Grimoire.Server.IntegrationTests/Playtesting/Sessions/**` | the session-store row of Decision 17 passes with a fake game; its events fire |
| P, rules persistence | `Internal/Persistence/**` (manifest, `RulesShapeStep`, `PlaytestingDbContext` with the ruleset entities and the insert-only banlist entity mappings, availability, latest-ruleset reader) and `tests/**/Playtesting/Persistence/**` | create, verify, refusals, ownership, and the reader pass in test hosts that register the step; its events fire |
| A, adapter | `Internal/Adapter/**` (adapter, fingerprints, `CatalogCardFacts` mapping) and `tests/**/Playtesting/Adapter/**` | the adapter and fingerprint row passes with fake facts |
| G, game and AI | `Internal/Game/**` (`PlaytestSessionState`, `ActionLogEntry`, `OpponentPolicy`, replay), `tests/**/Playtesting/Game/**`, and `tests/Fixtures/playtest/walks/**` | the AI and session row passes on curated fixture decks |
| K, Catalog contracts (after decks task 4.3) | `Features/Catalog/Internal/PlaytestSupport/**` and `tests/Grimoire.Server.IntegrationTests/Catalog/PlaytestSupport/**` | both contracts pass on the catalog fixture, including stored legalities and every-match name lookup |

Then the orchestrator registers the rules step with its grant list and facts (task 3.7, after lane P and decks task 4.2).

**Slice 4, wave B (after wave A and task 3.7):**

| Lane | Owns | Done when |
| --- | --- | --- |
| R, readiness and start (after decks task 5.2) | `Internal/Readiness/**`, `Internal/Start/**`, the Decks contract mapping and freshness check, `tests/**/Playtesting/Readiness/**` | the readiness row passes through the real contracts |
| B, ingest commands | `Internal/Commands/**`, `Internal/Banlists/**` (the banlist writer only; the entity mappings are lane P's), `tests/**/Playtesting/Commands/**` | the ingest row passes |

The orchestrator registers the three runtime modes and guard policies, the `CatalogModule.cs` lines, the `Playtesting__ImportDirectory` setting, the `stack.mjs` commands, and the package scripts.

**Slice 5, wave C (after lane R):**

| Lane | Owns | Done when |
| --- | --- | --- |
| T, transport | `Internal/Http/**`, `tests/**/Playtesting/Http/**`; composes checks 5 to 7 of Decision 5, AI advancement, and publish through the interfaces frozen in task 2.1 (lane S's store, lane G's session and policy, lane R's freshness check), editing none of them | the authorization, concurrency (including the forged-choice-on-a-stale-deck check-order test), redaction, restart-in-process, and diagnostics rows pass |
| C, coverage (after lanes R and K) | `Internal/Coverage/**`, `tests/**/Playtesting/Coverage/**` | the coverage row passes |

The orchestrator regenerates both OpenAPI documents and `schema.ts` after T.

**Slice 6, wave D (after lane T):** the orchestrator registers the route with a placeholder lazy view, the budget group, the Problem kinds, and the storage allowlist. Lane V owns `src/frontend/src/features/playtest/**`, `src/frontend/src/api/playtest.ts` and its test, `src/frontend/e2e/playtest-*.e2e.ts` (the accessibility matrix rows are in `playtest-accessibility.e2e.ts`), and `tests/Fixtures/playtest/playtest-decks.supplement.sql`. Lane F owns `scripts/perf/playtest/**`.

**Slice 7, import (orchestrator, after decks task 7.1 and task 3.7):** the `rules` map entries, rehearsal, and the owner's run.

**Slice 8, evidence and documentation (orchestrator).** **Slice 9, archive (orchestrator).**

## Orchestrator Decisions

Each is decided here with its reason; none needs the owner.

| ID | Decision | Reason |
| --- | --- | --- |
| D-1 | in-process `ConcurrentDictionary` store in the `web` mode only | G8 approves one local process; no state store is assumed |
| D-2 | request and response JSON with no SSE, WebSocket, or polling | the AI runs inside the human's request, so there is nothing to push |
| D-3 | a per-session async gate; ledger first, then status, hash, choices, freshness, boundary; a 16-entry ledger | linearizable commands; an applied retry replays; the old choice-before-freshness order |
| D-4 | 2-hour idle and 12-hour absolute expiry, configurable within bounds | long enough for a hobby session, still reclaims memory |
| D-5 | caps of 3 per user (evict that user's least recent) and 16 in all (refuse) | bounds memory without evicting another user's game |
| D-6 | one `404` for unknown, expired, deleted, evicted, foreign, and malformed sessions | no existence oracle |
| D-7 | the adapter fingerprint, not the Decks content fingerprint, for staleness | keeps the "relevant mainboard" meaning |
| D-8 | one load per start, with the explicit-input validation form | readiness and the bundle see one set of inputs; bans counted once |
| D-9 | sibling route `/decks/:id/playtest` with a workspace link by path | features cannot import each other |
| D-10 | the handle in one Session Storage entry, not the URL | applies OD-1: tab-scoped, never in history or links |
| D-11 | Continue after `budget_exhausted` | removes a dead end |
| D-12 | keep applied steps when the AI fails after a human action | the human action was legal and applied |
| D-13 | banlist shape stays in the decks manifest; this change's step grants the banlist `INSERT` in its one grant list | no deck manifest v2; least privilege with precomputed counts |
| D-14 | `rules-ingest` with `--file` and `--url`; `banlist-ingest` over `banlist-snapshot-v1` JSON | file and URL ingestion as before; banlists need a file format |
| D-15 | an opaque canonical-JSON banlist fingerprint | the old digest's key order depended on the runtime |
| D-16 | coverage `--json` through stdout | no container file writes or new mounts |
| D-17 | step order 900 and event block 2100–2199 | after decks 800 and analytics 850, and after analytics' block; verified against the analytics design and `DiagnosticEvents.Analytics.cs` on 2026-11-24 |
| D-18 | Playtesting maps Catalog facts onto `CatalogCardFacts` itself, with an equality test against the Decks mapping | Catalog may not reference the library |
| D-19 | every playtest route under `/app-api/playtests/**` | the Decks prefix carries Decks' availability gate |
| D-20 | the specific opponent messages | the old matcher showed one generic message for three fixable mistakes |
| D-21 | removal never waits for the gate; a command on a removed entry answers `404` | prompt eviction and expiry; nothing published for a gone session |
| D-22 | Playtesting never reads `DecksDbContext`; a missing Decks contract field stops lane R for a correction routed through the decks change | one owner per contract |
| D-23 | fingerprints through `CanonicalHash` with `playtest-deck` and `playtest-session` tags, AI ties through `SeededRank`, the bundle at `DateTimeOffset.UnixEpoch` | the library's public hashing API; deterministic and domain-separated |
| D-24 | behavior tests from the old tests, seeded walks with replay, and a Test Mapping; no golden export | owner direction 2026-11-23: a behavior reference, not an oracle |
| D-25 | the `rules` group with both ruleset tables, every column copied, no parents; the banlist tables in the decks `banlists` group | one owner per table group; the ruleset tables reference nothing outside the group |
| D-26 | ingest files from the existing `/imports` directory, no new mount | the directory is already mounted read-only on `web`; one less topology change |
| D-27 | playtesting paths under `rulesPaths`, not an exemption | the code talks about MTG targets for good; every other banned term still applies |
| D-28 | closed-list deltas ("Explicit Persistence Ownership", "Release-Shaped Image") at archive time | decks and analytics change the same lists first |
| D-29 | the freeze review (task 2.2) settles: `IPlaytestAdapter.MapFacts` is the one Playtesting facts mapping, used by the adapter and by readiness; a preparation answers `CatalogUnavailable` when the catalog facts or readiness cannot be read; a replayed command answers the current read model with no AI steps; the rules shape events carry the manifest version as an integer | one mapping, one place for every unavailable dependency, and a closed numeric field |
| D-30 | the AI decision context keeps the session seed | Decision 9 keys every AI tie-break on `SeededRank.Compute(seed, …)`; the policy is server code that never answers the browser, so the seed reaches no viewer |
| D-31 | the session port and the policy obtain their own `RulesError` values (`illegal_action_id`, `unexpected_action_args`, `stale_game_state`, `invalid_seed`) from the engine's public boundary failing on purpose, pinned by a test of each code | `RulesError` has no public constructor; this keeps every reason in the library's closed code set without changing the library |
| D-32 | session, snapshot, table, and AI-context records print only non-secret members | a stray interpolation must never put a seed, a handle, a hidden card, or a game into a log |
| D-33 | browser tests sign in a fresh user per test and import their own decks; the playtest supplement holds only the catalog rows those decks need | the per-user cap of 3 evicts sessions, so shared seeded decks would let parallel workers end one another's games |
| D-34 | the matrix rows and journeys for each choice kind render real session reads whose legal actions are rewritten with `page.route`, and check the request bodies they send; capacity and unavailable are fulfilled the same way from real Problem bodies | the session seed is random and has no browser input (OD-2), so a live game cannot be steered to each choice kind; the server side of each choice is covered by the transport tests |
| D-35 | the browser restart-loss journey restarts the release `web` process of its own e2e server (`playtest-restart`), not a Compose container | the release-mode harness runs the published app without Compose; the process restart loses the in-memory store exactly as a container restart does, and only that server is ever restarted |
| D-36 | the browser carries two more choices, `manaColor` (the engine's `color` input on a mana ability that makes a chosen color) and `revealCardId` (the optional `reveal_card_id` input on `play_land`), with the same checks as the other five; the `commander-playtesting` delta's list of choice kinds names both | the 8.7 implementation review found that the human could not activate Command Tower, Arcane Signet, or any other chosen-color mana ability, or reveal a land: the engine publishes both inputs, and the earlier app's engine asked for neither, so the human could use those sources there |
| D-37 | the browser carries three more choices: `attackers` and `blockers` (lists of the published rows of the engine's optional `attackers` and `blockers` inputs, each row's value sent unchanged) and `libraryCardId` (the optional `library_card_id` input of a library search, such as a fetch land); an optional input with no options is not offered; and readiness and start refuse a malformed route deck before reading the body, and an unknown or foreign one before any opponent check, so both answer `404` `deck-not-found` as the spec requires | the D-36 review found that the human always declared no attackers and no blockers and that a library search silently found nothing, because the transport had no key for those inputs; the same review found the body validated before the route deck. After D-37 every engine input a human can be offered has a browser key except `object_ids` on `bottom_hand`, which stays shown as unsupported |

## Risks / Trade-offs

- **A Decks contract misses a field.** The contracts are frozen in decks task 3.1 from its Decision 4 handoff items; a miss stops lane R and the orchestrator routes a correction through the decks change.
- **Losing old-behavior detail without goldens.** The old source and tests stay readable at the tag; the Test Mapping makes each old test's disposition explicit; review checks each ported test against its source.
- **The owner ingests before importing.** A `rules-ingest` against `grimoire-app` before the `rules` import, or a `banlist-ingest` before the decks `banlists` import, makes that group refuse as non-empty. The operations guide and the import task order say so; the fix is to discard the ingested rows or skip the group.
- **Memory under the caps.** The resource row measures 16 sessions at 500 steps; a miss stops for the owner.
- **A user loses a game on a restart or an idle timeout.** Accepted by G8 and stated in the UI and docs; a reload no longer loses it.
- **A Session Storage handle outlives its owner's sign-in.** It is never a credential; another user's request with it gets the uniform `404`, and the browser removes it on sign-out and `principal-changed`.
- **Two mappings onto `CatalogCardFacts`.** The equality and member-completeness tests catch drift.
- **A second web process behind one origin.** The configuration check blocks it; other topologies are out of scope (G8).
- **Budget and closed-list drift with siblings.** Each later archive rebases onto the union (Decision 1).

## Migration Plan

Fix forward. On an existing database, `migrate` creates `mtg_rulesets` and `mtg_rule_entries` (step 900) and grants the web role the ruleset privileges and the banlist `INSERT`. No session state exists to migrate. The owner's ruleset rows come in once through the `rules` group (Decision 16). A broken disposable database is rebuilt with `pnpm reset --profile validate`.

## Open Decisions

None blocking; the plan proceeds on each default.

- **OD-2, owner-entered seed.** The old playtester let the owner type a seed to replay a shuffle. The rules library's design requires game seeds of at least 128 cryptographic bits that no player chooses, because the state hash is public and a known seed reveals every library order. **Default:** drop the seed field; the server generates the seed (Decision 8, Behavior Changes). The owner could instead keep an owner-entered seed for reproducible games, accepting that it reveals opponents' libraries; that would need a spec and UI change.
- **OD-3, the owner's ruleset rows.** Resolved 2026-11-25: the owner imported the group (task 7.3), and task 7.4 then deleted the tool. The owner could have skipped the `rules` group and regenerated instead (the tool's README, "Skipping a group", now in Git history). **Default:** import it (Decision 16): it keeps the owner's provenance and makes readiness work at once without re-sourcing the rules text. Skipping means the owner runs `rules-ingest` after the feature lands.

## Repository Owner Decisions

| Date | ID | Decision | Where applied |
| --- | --- | --- | --- |
| 2026-11-20 | — | this change owns the ruleset tables, the banlist writer and grant extension, ingestion, every rules and banlist operator command, latest-completed ruleset selection, and the "missing or incomplete ruleset" readiness input | Decisions 1, 8, 10, and 11 |
| 2026-11-21 | OD-1 | a playtest session survives a browser reload of `/decks/:id/playtest` and is still lost on a server restart; the handle lives in Session Storage, stays bound to its owner, answers the uniform `404` when foreign, expired, or unknown, and a stale handle degrades to setup with an announced message | Decisions 6, 7, 13, 14, and 18; the session, reload, and storage deltas |
| 2026-11-23/24 | OD-4 | the old app is deleted and readable at `phoenix-final`; port behavior, fix bugs, list differences; no parity, no adoption, no migration-era naming; one-time import per table group; integrate early and often | Re-scope; Decisions 10, 14, 16, 17, and 20 |

## Plan Review Evidence

Rounds 1 to 3 reviewed the plan before the 2026-11-24 re-scope. They are kept as history; their findings that still apply (the check order, removal without the gate, the single grant list, the two-context exception, the opponent messages, the `/app-api/playtests/**` prefix) survive in the decisions above, and their golden, kernel-gate, adoption, and capture findings were superseded by the re-scope. Task 1.6 reviewed the re-scope as Round 4.

### Round 1 (2026-11-21)

One independent lane covered session, concurrency, and security; parity and rules data; and contract, browser, and accessibility. The owner decided OD-1 and the analytics step order in the same pass. Every finding was accepted: P1 findings on stub-only kernel gates, the decks fact check forbidding this change's grants, and a `DecksDbContext` fallback; P2 findings on the explicit-input validation form, routes inside the Decks `503` gate, the old generic opponent message, the ledger after the hash check, unlisted banlist fingerprint inputs and defaults, the two-context exception, and sibling budget groups; P3 findings on URL fetch limits, a hand-written manifest, the choice-before-freshness order, the umbrella's "content fingerprint" wording, eviction during a held gate, and malformed opponent identifiers. Closeout: incorporated; Round 2 rereviewed.

### Round 2 (2026-11-21)

P2: the banlist `INSERT` had three owners and two times; fixed with one four-entry grant list on the rules step. P3: the Slice 2 heading claimed no gate; fixed. P3: the decks fact check's detection of step 900 was unspecified; fixed through the `RulesShape` order. Closeout: open after Round 2.

### Round 3 (2026-11-21)

The same lane rechecked the Round 2 fixes; no new findings. Closeout: no further material feedback.

### Round 4 (2026-11-24, re-scope)

One independent reviewer checked the re-scoped design, the six deltas, and the ledger against the archived rules library, the decks design and tasks, the persistence contracts, `compose.yml`, and `tools/data-import/`. No material findings; eight minor ones, all accepted and fixed in this pass: the banlist read delta now says `banlist-ingest` is the only runtime mode that writes the tables (the import tool also writes them); a MODIFIED delta of "Deterministic Four-Deck Snapshot Adapter And Readiness Report" replaces "the request seed" with the server-generated session seed (OD-2); a missing `rules` shape row answers only `503` `playtest-unavailable`, and the ruleset blocker applies only with the shape present (Decision 8); lane T composes checks 5 to 7, AI advancement, and publish through the frozen interfaces and owns the forged-choice check-order test; lane P maps the banlist entity types and lane B owns only the writer; the store-registration and two-context architecture tests and the 2100–2199 registry test move into the freeze as orchestrator-owned shared files; the archive waits for tasks 7.3 and 7.4; `scripts/perf/playtest/**` joins `rulesPaths` and `DiagnosticEvents.Playtesting.cs` stays out of it with no MTG "target" wording. The program-wide import rule (umbrella Decisions 2 and 5) was applied in the same pass (Decisions 2 and 16, task 7.4). Closeout: no material feedback; the minor fixes need no rereview.

## Implementation Evidence

Tasks 8.4 and 8.6 record here the old tests' disposition and the scenario map. Per-task evidence stays in `tasks.md`.

### Test Mapping

Every old test named in Decision 17 maps below: 65 rows (40 from `decks_playtest_test.exs`, 16 from `deck_live_test.exs`, 4 from `rulesets_test.exs`, 5 from `banlists_test.exs`). Each row names a passing test or a Behavior Changes row (Decision 14). Rows give `Class.Method` for .NET tests and the quoted title for Vitest and Playwright tests. The file key below gives each file's path.

#### File Key

| Name | Path |
| --- | --- |
| `PlaytestAdapterTableTests`, `PlaytestAdapterFingerprintTests` | `tests/Grimoire.Server.IntegrationTests/Playtesting/Adapter/` |
| `BanlistIngestPostgreSqlTests`, `RulesIngestPostgreSqlTests` | `tests/Grimoire.Server.IntegrationTests/Playtesting/Commands/` |
| `PlaytestCoverageModePostgreSqlTests`, `PlaytestCoverageReportsTests` | `tests/Grimoire.Server.IntegrationTests/Playtesting/Coverage/` |
| `OpponentPolicyTests`, `PlaytestActionViewsTests`, `PlaytestAiScenarioTests`, `PlaytestSessionTests` | `tests/Grimoire.Server.IntegrationTests/Playtesting/Game/` |
| `PlaytestHttpAuthorizationTests`, `PlaytestHttpCommandTests`, `PlaytestHttpConcurrencyTests`, `PlaytestHttpRedactionTests`, `PlaytestHttpStartTests` | `tests/Grimoire.Server.IntegrationTests/Playtesting/Http/` |
| `PlaytestDeckFreshnessPostgreSqlTests`, `PlaytestReadinessEvaluatorTests`, `PlaytestReadinessPostgreSqlTests`, `PlaytestRequestChecksPostgreSqlTests` | `tests/Grimoire.Server.IntegrationTests/Playtesting/Readiness/` |
| `TriggerTests` | `tests/Grimoire.GameRules.Tests/Engine/Resolution/TriggerTests.cs` |
| Vitest `PlaytestView.test.ts` | `src/frontend/src/features/playtest/PlaytestView.test.ts` |
| Playwright `playtest-journeys` | `src/frontend/e2e/playtest-journeys.e2e.ts` |

#### `decks_playtest_test.exs` (40)

| Old Test | Ported To | Notes |
| --- | --- | --- |
| `builds pure deterministic inputs for all four selected seats` | `PlaytestAdapterTableTests.BuildsDeterministicInputsTheEngineAccepts`, `.BuildsFourSeatsWithTheHumanDeckFirst`, `.LibrariesHoldOneCardPerPositiveCopyInSortOrder`, `.CapabilityBundleIsBuiltAtTheEpochWithInitialCapabilities` | Epoch value: Behavior Changes "Capability bundle instant" |
| `canonical deck expansion is independent of preload order` | `PlaytestAdapterFingerprintTests.ShuffledInputOrdersGiveTheSameTable` | |
| `session fingerprint binds seed, AI policy, snapshots, and deck contents` | `PlaytestAdapterFingerprintTests.SessionFingerprintBindsSeedSnapshotsAndDeckContents`, `.SessionFingerprintCoversExactlyTheFrozenMembers`, `.ContentAndMetadataChangesChangeTheDeckFingerprint` | The AI policy version is now fixed, so it is checked as a frozen member rather than varied. Different values: "Fingerprints and AI tie-breaks", "Fingerprint fields" |
| `stale requests report the missing selected deck id` | `PlaytestRequestChecksPostgreSqlTests.EachRefusalCarriesItsSentence`, `PlaytestDeckFreshnessPostgreSqlTests.ADeletedOrNonCommanderDeckIsStale`, `PlaytestHttpConcurrencyTests.AStaleDeckRemovesTheSession` | Partial: before start the refusal names no deck (Decision 6, row 5); after start the stale answer lists the deck IDs |
| `returns ready when all four Commander decks and table inputs are supported` | `PlaytestReadinessEvaluatorTests.AReadyTableHasNoBlockerAndRecordsItsFacts`, `PlaytestReadinessPostgreSqlTests.AReadyTableLoadsEachInputOnceAndBuildsTheTableFromThem` | |
| `collapses table-level missing input blockers` | `PlaytestReadinessEvaluatorTests.MissingTableInputsBlockInOrder`, `.IncompleteInputsAndUnresolvedEntriesBlockWithTheirDetails`; `PlaytestReadinessPostgreSqlTests.AMissingRulesetIsATableBlockerWhileTheShapeIsPresent`, `.AMissingBanlistSnapshotIsATableBlocker`, `.UnresolvedEntriesOfTheLatestBanlistAreATableBlocker`, `.ACatalogThatIsNotCommanderReadyIsATableBlocker` | The old test combined a missing snapshot with unresolved entries. Entries now belong to a snapshot, so this is two cases. `ruleset_incomplete` and `banlist_snapshot_incomplete` are reached only in the evaluator test. "Missing ruleset or banlist" |
| `groups unsupported capabilities by selected deck` | `PlaytestReadinessEvaluatorTests.UnsupportedCardsGroupBySelectedDeck`, `PlaytestReadinessPostgreSqlTests.UnsupportedCommandersBlockEachDeck` | |
| `coverage report groups unsupported cards by mechanic requirements` | `PlaytestCoverageReportsTests.TheTableReportGroupsEachSeatsUnsupportedCardsByRequirement`, `.TheTableJsonCarriesTheReadinessFactsFingerprintsAndVersionsButNoSeed` | JSON shape: "Coverage report JSON" |
| `groups Commander construction errors by selected deck` | `PlaytestReadinessEvaluatorTests.ConstructionErrorsGroupByCodeOnTheirDeck`, `PlaytestReadinessPostgreSqlTests.ConstructionErrorsBlockTheirDeck` | |
| `groups banlist violations by selected deck without treating unresolved entries as card bans` | `PlaytestReadinessEvaluatorTests.ABanIsReportedOnceFromTheLoadedEntries`, `PlaytestReadinessPostgreSqlTests.ABanIsCountedOnceFromTheLoadedBanlist` | |
| `prints compact grouped coverage and writes detailed JSON` | `PlaytestCoverageModePostgreSqlTests.ASelectedTableReportsAStartsReadinessStablyAndChangesNothing`, `PlaytestCoverageReportsTests.TheSummaryNamesSeatsAndCodesButNoDeckOrCard` | "Coverage `--json`", "Coverage summary" |
| `prints taxonomy-only Commander catalog coverage` | `PlaytestCoverageModePostgreSqlTests.TheCatalogReportIsTheLibraryGroupingOfTheCommanderLegalCards`, `PlaytestCoverageReportsTests.TheCatalogReportEqualsTheLibraryGroupingWhateverTheBatchSize` | |
| `start_playtest_session/3 gates startup on readiness` | `PlaytestHttpStartTests.ABlockedStartAnswersNotReadyAndHoldsNoSlot`, `.AStartAnswersCreatedWithoutALocation`, `PlaytestSessionTests.StartsAWaitingGameFromTheTable` | "Not-ready start" |
| `player and AI read models redact other seats' hidden zones` | `PlaytestSessionTests.RedactsOtherSeatsHiddenCardsFromEveryReadModel`, `.GivesAContextOnlyToAiSeats`, `.ViewsTheGameAsTheHumanSeat`, `PlaytestHttpRedactionTests.OtherSeatsHiddenZonesAreCounts` | |
| `action logs expose only viewer-owned private metadata` | `PlaytestSessionTests.ShowsPrivateLogMetadataOnlyToItsSeat`, `PlaytestHttpRedactionTests.TheLogShowsOnlyTheHumansPrivateMetadata` | |
| `apply_human_action/6 applies only current human legal action IDs and logs replay input` | `PlaytestSessionTests.AppliesTheHumansActionAndLogsItForReplay`, `.LogsTheHumansMappedInput`, `.BindsOnlyTheHumansCurrentActionsAndDeclaredKeys` | |
| `player read model serializes legal action input metadata` | `PlaytestActionViewsTests.PublishesBottomHandInputMetadata`, `PlaytestHttpRedactionTests.LegalActionInputsCarryTheirMetadataAndBrowserChoice` | |
| `player read model serializes legal action cost metadata` | `PlaytestActionViewsTests.PublishesCastingAndActivationCosts` | |
| `apply_human_action/6 rejects non-human seats and forged or stale action input` | `PlaytestSessionTests.BindsOnlyTheHumansCurrentActionsAndDeclaredKeys`, `PlaytestHttpConcurrencyTests.AStaleExpectedHashConflictsBeforeTheActionIsResolved`, `PlaytestHttpAuthorizationTests.TheWireTypesCarryNoSeatViewerOrProjection` | Indirect: no request can name a seat, so `not_human_seat` and `unknown_human_seat` cannot arise. A stale hash is now a `409` state conflict: "Expected state hash" |
| `apply_human_action/6 stale-marks sessions when selected deck fingerprints change` | `PlaytestHttpConcurrencyTests.AStaleDeckRemovesTheSession`, `PlaytestDeckFreshnessPostgreSqlTests.AChangedMainboardOrCommanderIsStale` | Partial: the stale session is removed, not kept and marked (Behavior Changes row "Stale session"). Fingerprint sensitivity to each field is in `PlaytestAdapterFingerprintTests` |
| `chooses only a current legal AI action from the redacted decision context` | `OpponentPolicyTests.ChoosesOnlyActionsTheContextPublishes` | |
| `uses deterministic tie-breaking from seed, seat, and action id` | `OpponentPolicyTests.BreaksScoreTiesBySeededRankOfSeatAndActionId` | "Fingerprints and AI tie-breaks" |
| `generates legal bottom-hand input from the AI seat's own hand` | `OpponentPolicyTests.BottomHandReadsTheHandNotTheOptions`, `.BottomsTheOwedCountFromTheSeatsOwnHandInRankOrder` | |
| `generates legal reveal-land input from published action options` | `OpponentPolicyTests.RevealsTheLowestOrdinalOptionForARevealLand` | |
| `defaults optional scry input to keeping the top card` | `OpponentPolicyTests.PassesAScryTriggerWithoutAChoiceSoTheCardStaysOnTop` | |
| `omits optional shock-land life payment by default` | `OpponentPolicyTests.LeavesOutTheOptionalLifePaymentOfAShockLand` | |
| `chooses a target player from published pass-priority options` | `OpponentPolicyTests.TargetsTheFullestOpponentGraveyardAndBreaksTiesByRank` | |
| `falls back to the first legal opponent target when opponent graveyards are empty` | `OpponentPolicyTests.TargetsTheFirstPublishedOpponentWhenNoGraveyardHasCards` | |
| `chooses a target artifact from published activated ability options` | `OpponentPolicyTests.TargetsATappedObjectFirstThenByRank` | |
| `does not choose activated abilities with unsupported required inputs` | `OpponentPolicyTests.ScoresUnsupportedRequiredInputsBelowEverything`, `.ScoresALibrarySearchAsUnsupportedEvenWhenItsCardChoiceIsOptional` | |
| `chooses the largest published X value for X spell cast inputs` | `OpponentPolicyTests.CastsAnXSpellForTheLargestPublishedX` | |
| `rejects raw omniscient game state as policy input` | `OpponentPolicyTests.AcceptsNoGameState` | Compile-time now: "Policy input guard" |
| `stops immediately when the next choice belongs to the human seat` | `PlaytestSessionTests.StopsAtOnceWhenTheHumanChoosesNext` | |
| `advances AI setup choices until the next human choice and replays to the same hash` | `PlaytestSessionTests.AdvancesTheAiSetupChoicesUntilTheHumanAndReplaysToTheSameHash`, `.ReplayRefusesALogThatDoesNotMatchItsHashes` | |
| `AI can decline optional reveal-land input and play the land tapped` | `PlaytestAiScenarioTests.PlaysARevealLandTappedWhenItHasNothingToReveal` | |
| `AI can pass through an optional scry trigger with the keep-top default` | `PlaytestAiScenarioTests.PassesAScryTriggerKeepingTheTopCard` | |
| `AI can pass through an optional activated scry ability with the keep-top default` | `PlaytestAiScenarioTests.PassesAnActivatedScryKeepingTheTopCard` | Partial: `p1` activates and the policy decides `p1`'s pass. The old test used an AI seat |
| `AI can pass through a cycling draw ability from hand-zone activation` | `PlaytestAiScenarioTests.CyclesFromHandAndPassesThroughTheDraw` | |
| `AI can choose a target player for a graveyard-exile trigger` | `OpponentPolicyTests.TargetsTheFirstPublishedOpponentWhenNoGraveyardHasCards`, `.TargetsTheFullestOpponentGraveyardAndBreaksTiesByRank`, `TriggerTests.ExileGraveyardTriggersRequireATargetPlayerChoice` | Partial: the choice is tested through the real session, and the exile through the rules library. No single test takes an AI seat from the trigger to the exile |
| `stops at the explicit AI step budget` | `PlaytestSessionTests.StopsAtTheStepBudgetWhileAnAiChoiceIsPending` | "Budget stop reason" |

#### `deck_live_test.exs` Playtest Tests (16)

The design counts 15. The 16th, `renders non-Commander decks as outside the current playtester target`, is also counted among the 19 non-playtest tests that `src/frontend/e2e/decks-journeys.e2e.ts` carries. It is mapped here as well.

| Old Test | Ported To | Notes |
| --- | --- | --- |
| `renders playtester opponent selection and grouped readiness blockers` | Vitest `PlaytestView.test.ts` 'picks at most three opponents in seat order and groups table and deck blockers'; Playwright `playtest-journeys` 'opponent selection caps at three, and readiness groups blockers by seat' | |
| `renders non-Commander decks as outside the current playtester target` | Vitest 'states that only Commander decks are supported and offers no picker or table'; Playwright 'a non-Commander deck shows the Commander-only notice and no picker' | Shared with the decks journeys |
| `starts a playtest when the selected table is ready` | Playwright 'select, check readiness, start, keep, play a land, and pass to the next human choice'; Vitest 'starts a ready table, stores only the handle, and renders the p1 view', 'sends a fresh commandId with the state hash, renders the answer, and announces the AI stop politely'; `PlaytestHttpStartTests.AStartAnswersCreatedWithoutALocation` | |
| `rejects forged playtest actions that need browser input` | `PlaytestHttpCommandTests.ABottomHandWithoutItsBrowserInputIsRejected`; Playwright 'forged commands for input the browser cannot give are rejected and change nothing'; Vitest 'renders an action whose required input has no browser choice as disabled, with why' | |
| `clears active playtest sessions after deck mutations` | Playwright 'the human deck edited, or its commander removed, in a second page makes the next action stale'; Vitest 'removes the handle on a stale answer and returns to setup with the opponents still selected'; `PlaytestHttpConcurrencyTests.AStaleDeckRemovesTheSession`; `PlaytestDeckFreshnessPostgreSqlTests.AChangedMainboardOrCommanderIsStale` | Indirect: the deck workspace is another route now, so the edit makes the next action stale instead of clearing the panel in place |
| `clears active playtest sessions after commander mutations` | Same Playwright, Vitest, and .NET tests as the row above | As above |
| `clears stale playtest sessions after selected opponent deck changes` | Playwright 'an opponent edited in a second page makes the next action stale'; Vitest 'removes the handle on a stale answer and returns to setup with the opponents still selected' | |
| `does not persist playtest sessions across deck page remounts` | Behavior Changes "Browser reload"; Vitest 'resumes the same table on reload, with the handle only in Session Storage'; Playwright 'a reload resumes the same state, and a reload after DELETE returns to setup ended' | Behavior reversed on purpose |
| `keeps opponent hidden-zone card names out of the playtester HTML` | `PlaytestHttpRedactionTests.NoOpponentHiddenCardNameReachesAnyResponse`, `.PermutingOpponentsHiddenCardsLeavesResponsesIdenticalApartFromHashes`, `.PermutingTheHumansHiddenLibraryLeavesResponsesIdenticalApartFromHashes`; Vitest 'shows opponents only by public information'; Playwright 'select, check readiness, start, keep, play a land, and pass to the next human choice' | The wire is byte-identical through start and the keeps. Later checkpoints are covered by `RedactionWalkTests.RedactionHoldsAtEveryWalkCheckpoint` (`tests/Grimoire.GameRules.Tests/Properties/Redaction/`, which uses `RedactionProperties`) |
| `renders engine-bound target choices and ignores forged browser target params` | Vitest 'labels an engine-bound target and sends no choice for it'; Playwright 'forged commands for input the browser cannot give are rejected and change nothing' | Partial: an undeclared choice is now rejected as `unexpected_action_args`, not ignored (Behavior Changes row "Undeclared choice members") |
| `renders and submits optional scry choices from the browser` | Vitest 'offers an optional scry choice as a radio group'; Playwright 'each choice kind is offered with a native control and sent as published' | |
| `renders and submits optional shock-land pay-life choices from the browser` | Vitest 'offers an optional pay-life choice as a radio group and sends only what was chosen', 'sends the chosen pay-life value'; Playwright 'each choice kind is offered with a native control and sent as published' | |
| `renders and submits required target-permanent choices from the browser` | Vitest 'offers a required target permanent as a select of the published options only'; Playwright 'each choice kind is offered with a native control and sent as published' | |
| `renders X value cast choices in the playtester panel` | Vitest 'limits the X number input to the published values'; Playwright 'each choice kind is offered with a native control and sent as published' | |
| `renders and submits required target-player choices from the browser` | Vitest 'offers a required target player as a radio group of the published seats'; Playwright 'each choice kind is offered with a native control and sent as published' | |
| `surfaces unsupported playtester cards as grouped selected-deck blockers` | Vitest 'groups unsupported cards under the deck that holds them, with the count'; `PlaytestReadinessPostgreSqlTests.UnsupportedCommandersBlockEachDeck` | Vitest only in the browser: no catalog card is known to stay unsupported for a journey |

#### `rulesets_test.exs` (4)

| Old Test | Ported To | Notes |
| --- | --- | --- |
| `ingest_ruleset_from_file/2 stores provenance and structural entries without rule bodies` | `RulesIngestPostgreSqlTests.AFileStoresProvenanceAndStructuralEntriesWithoutRuleBodies` | `source_uri` is now the name inside the import directory, not the file path (Behavior Changes row "Ruleset file `source_uri`") |
| `ingest_ruleset_from_file/2 computes source digest instead of trusting caller input` | `RulesIngestPostgreSqlTests.TheDigestComesFromTheBytesAndTheVersionFallsBackToIt` | `--source-sha256` is refused with exit `2`, not ignored |
| `ingest_ruleset_from_url/2 stores URL provenance through an offline Bypass source` | `RulesIngestPostgreSqlTests.AnHttpsUrlStoresUrlProvenanceThroughAnOfflineHandler`, `.AnUnacceptableUrlIsRefusedWithoutAFetch` | HTTPS only: "Ruleset URL fetch" |
| `ingest_ruleset_from_file/2 records failed provenance for non-rules input` | `RulesIngestPostgreSqlTests.ASourceWithoutRuleEntriesStoresFailedProvenanceAndExitsOne` | |

#### `banlists_test.exs` (5)

| Old Test | Ported To | Notes |
| --- | --- | --- |
| `ingest_banlist_snapshot/2 stores resolved, unresolved, category, and conditional entries` | `BanlistIngestPostgreSqlTests.ABanlistStoresResolvedUnresolvedCategoryAndConditionalEntries`, `.ACategoryEntryIsNeverLookedUp` | Now a command: "Ruleset and banlist ingestion" |
| `ingest_banlist_snapshot/2 marks duplicate local names as ambiguous` | `BanlistIngestPostgreSqlTests.ANameTwoCardsShareIsAmbiguous` | |
| `ingest_banlist_snapshot/2 versions identical entries by source version and date` | `BanlistIngestPostgreSqlTests.IdenticalEntriesAreVersionedBySourceVersionAndDate` | |
| `ingest_banlist_snapshot/2 ignores caller digests that would collapse versions` | `BanlistIngestPostgreSqlTests.ACallerSuppliedDigestIsRefused`, `.EachFingerprintInputChangesIt` | A `sourceSha256` member is refused, not ignored. "Banlist fingerprint" |
| `latest_banlist_snapshot/1 prefers dated snapshots over undated snapshots` | `BanlistIngestPostgreSqlTests.TheLatestSnapshotPrefersDatedOverUndated` | |

#### Indirect Or Partial

- **Seat errors.** `not_human_seat` and `unknown_human_seat` cannot arise because no request type carries a seat (`PlaytestHttpAuthorizationTests.TheWireTypesCarryNoSeatViewerOrProjection`).
- **Missing deck ID.** A deleted opponent before start gets a refusal that names no deck (Decision 6, row 5). After start, the stale answer lists the deck IDs.
- **Graveyard-exile trigger.** It is split between the policy's choice through the real session and the rules library's exile test. No test runs an AI seat through both.
- **Activated scry.** It runs on `p1` with the policy deciding, not on an AI seat.
- **Fingerprint sensitivity.** `AChangedMainboardOrCommanderIsStale` checks staleness end to end. The adapter fingerprint tests check sensitivity to each field.
- **Redaction.** The HTTP redaction tests compare bytes only through start and the keeps. `RedactionWalkTests` covers the later checkpoints at the projection level.
- **Unsupported cards.** In the browser, these are Vitest only. On the server, `PlaytestReadinessPostgreSqlTests.UnsupportedCommandersBlockEachDeck` covers them.
- **Remounts.** "does not persist ... across deck page remounts" is reversed by the Behavior Changes row "Browser reload".
- **AI policy version.** It is a fixed frozen member of the session fingerprint, so it is not varied as the old test did.

No old test is left untested. Four differences found while mapping are now Behavior Changes rows: "Undeclared choice members", "Stale session", "Caller-supplied source digest", and "Ruleset file `source_uri`".

### Scenario Map

Task 8.6 maps every added and modified requirement and scenario of the six capabilities, every scenario of the synced `commander-playtesting` baseline (the two modified requirements by their modified scenarios), the ingestion and coverage scenarios of `mtg-rules-capabilities`, and `public-api` "Enumerate the public REST operations" to passing tests: 119 rows, no gap. The rows are 97 delta scenarios (67 added, 30 modified), 10 baseline `commander-playtesting` scenarios outside the two modified requirements, 11 `mtg-rules-capabilities` scenarios ("Versioned Rules And Banlist Provenance Without Verbatim Redistribution" and "Regeneratable Deterministic Capability Coverage Inventory"), and 1 `public-api` scenario. The baseline session scenario "Session is remounted or the local process restarts" is replaced by the modified scenarios "Local process restarts" and "Playtest page reloads". Every named test was checked to exist by its exact name and passed in `pnpm validate` on 2026-11-25.

Some proofs are indirect, and each is accepted:

- **No file for a session:** the store holds only in-memory values and the feature has no file seam. The tests prove that no row is written (`PlaytestHttpRestartLossTests.SessionsLiveOnlyInTheProcessAndWriteNoRow`) and that the browser keeps only the handle.
- **Restart loss:** proven by a new in-process host on the same database and by the release journey that restarts the e2e stack's `playtest-restart` server process. Task 8.1 restarted the Compose `web` container of `grimoire-validate` mid-journey: the reload and the next action each answered `404` and returned to setup ended, and each new start answered `201`.
- **Reload after a restart:** no single test reloads after a restart. The restart journey (the next action answers `404` and the page returns to setup ended), the reload-after-`DELETE` journey, and the Vitest stored-session-gone case together cover it.
- **Two processes:** each seeded walk runs twice in separate service providers inside one test process, not in two operating-system processes.
- **Replay after a browser journey:** replay is asserted after the in-process HTTP command sequences (the concurrency tests replay every retained hash) and the 24 seeded walks, not after a Playwright journey.
- **Resource budget:** proven only by the resource-suite run of `scripts/perf/playtest/perf.mjs` against `grimoire-validate` recorded in `scripts/perf/README.md` (task 8.2). The suite's own tests prove its plan, budgets, and judging, not the measured numbers.
- **Diagnostics in a browser journey:** proven on the in-process HTTP transport and by the store, readiness, and ingest event tests, each with a sentinel scan. No Playwright run captures server output.
- **Coverage wrapper:** the host write is proven on the stack script's own functions, and the mode's output purity and unchanged database in process. No test runs the Docker wrapper end to end.
- **Excess grant to the web role:** the tests grant the privilege to `PUBLIC`, column-level, because `migrate`'s own revokes remove a direct web-role grant. The facts check the effective privilege.
- **Incomplete grant list:** the tests revoke `INSERT` on `mtg_rulesets`, `SELECT` on `mtg_rule_entries`, and `INSERT` on each banlist table. The scenario's `SELECT` on `mtg_rulesets` has the same violation class. That a failed run rolls its grants back is proven by the excess-grant tests.
- **Banlist outside the process:** no public route, application route, or Decks mode ingests or lists banlists. This is proven by the pinned public and application path lists, the runtime-mode guard table, and the insert-only architecture rule, not by a search for a named route.
- **Active deck changes on its page (baseline):** the playtester is now its own route, so a deck edit happens either after leaving the route, which ends the session, or in a second page, which makes the next action stale. The two journeys prove each path.
- **Coverage after an input change (baseline):** both reports are pure functions of the inputs a run reads. This is proven by equality with the readiness assembly and with the library grouping of the given rows, plus the fingerprint-change tests. No test regenerates one report against two different input sets.
- **All queried rows supported (baseline):** proven on the empty row set, which holds no unsupported capability and is labeled complete. No test uses a non-empty, fully supported row set.
- **Game over:** the rules library finishes a game only through its own boundary, which no 25-step walk reaches, so `StopsAtOnceAtAFinishedGame` sets the finished status on a copy of a live game.
- **AI policy version:** the session fingerprint binds the fixed policy version as a frozen member; no test varies it, since only one version exists.
- **Wire redaction (Decision 17):** the HTTP permutation tests compare whole responses byte for byte through start and the keeps; every later checkpoint of the journey and walk sessions is proven at the projection that every response is built from (`RedactionWalkTests.RedactionHoldsAtEveryWalkCheckpoint`), not over HTTP.
- **Bundle budgets:** proven by `src/frontend/scripts/check-bundle-budgets.mjs` in every `pnpm validate` run.
- **Browser storage:** proven by the `storageGuard` auto fixture after every Playwright test, plus `expectNoHandleInUrl` in the playtest journeys and matrix rows.
- **One-time import:** no mapped scenario concerns the import. The `rules` group's tool tests and the rehearsal (tasks 7.1 to 7.3) are Decision 17 evidence, not scenario proofs.

Test files: .NET classes live under `tests/Grimoire.Server.IntegrationTests/` unless marked unit. Playtesting: `Playtesting/Sessions/` (`PlaytestSessionStoreLifecycleTests`, `PlaytestSessionStoreCommandTests`, `PlaytestSessionOptionsTests`), `Playtesting/Http/` (`PlaytestHttpAuthorizationTests`, `PlaytestHttpCommandTests`, `PlaytestHttpConcurrencyTests`, `PlaytestHttpDiagnosticsTests`, `PlaytestHttpRedactionTests`, `PlaytestHttpRestartLossTests`, `PlaytestHttpStartTests`), `Playtesting/Readiness/` (`PlaytestReadinessEvaluatorTests`, `PlaytestReadinessPostgreSqlTests`, `PlaytestRequestChecksPostgreSqlTests`, `PlaytestDeckFreshnessPostgreSqlTests`, `PlaytestReadinessDiagnosticsTests`, `PlaytestSeedsTests`), `Playtesting/Adapter/` (`PlaytestAdapterTableTests`, `PlaytestAdapterFingerprintTests`, `PlaytestFactsMappingTests`), `Playtesting/Game/` (`PlaytestSessionTests`, `OpponentPolicyTests`, `PlaytestWalkTests`), `Playtesting/Commands/` (`RulesIngestPostgreSqlTests`, `BanlistIngestPostgreSqlTests`, `PlaytestIngestModePostgreSqlTests`), `Playtesting/Coverage/` (`PlaytestCoverageModePostgreSqlTests`, `PlaytestCoverageReportsTests`), `Playtesting/Persistence/` (`RulesShapePostgreSqlTests`, `RulesShapeGrantsAndFactsTests`, `RulesShapeRegistrationPostgreSqlTests`, `PlaytestRulesetReaderPostgreSqlTests`, `PlaytestingContextPostgreSqlTests`), and `Playtesting/PlaytestModesProcessTests`. Others: `Decks/Banlists/DeckCommanderBanlistReaderTests`, `Decks/Persistence/` (`DeckShapePostgreSqlTests`, `DeckRulesStepPostgreSqlTests`, `DeckPrivilegeFactsTests`, `DecksAvailabilityPostgreSqlTests`), `Decks/Validation/CommanderReadinessValidationTests`, `OpenApi/` (`PublicOpenApiDocumentTests`, `AppOpenApiDocumentTests`), `Diagnostics/DiagnosticEventRegistryTests`, and `Persistence/DatabaseGuardPostgreSqlTests`. Unit: `tests/Grimoire.Server.Tests/` (`ArchitectureBoundaryTests`, `DatabaseGuardContractTests`) and `tests/Grimoire.GameRules.Tests/Capabilities/CapabilityCoverageTests`. Vitest: `src/frontend/src/features/playtest/` (`PlaytestView.test.ts`, `presentation.test.ts`). Playwright: `src/frontend/e2e/` (`playtest-journeys.e2e.ts`, `playtest-accessibility.e2e.ts`, `support/fixtures.ts`). Node: `scripts/stack/stack.test.mjs` and `scripts/perf/playtest/playtest-perf.test.mjs`.

| Capability | Requirement | Scenario | Proving Test |
| --- | --- | --- | --- |
| commander-playtesting | Single-Process Ephemeral Session Store | Start a session in the web process | `PlaytestSessionStoreLifecycleTests.RegisterIssuesAnOpaqueHandleAndFindTouchesTheSession`; `PlaytestHttpRestartLossTests.SessionsLiveOnlyInTheProcessAndWriteNoRow`; `PlaytestView.test.ts › starts a ready table, stores only the handle, and renders the p1 view` |
| commander-playtesting | Single-Process Ephemeral Session Store | Inspect a non-web runtime mode | `ArchitectureBoundaryTests.OnlyTheWebModeRegistersThePlaytestSessionStore`; `ArchitectureBoundaryTests.TheWebModeRegistersThePlaytestSessionStoreOnceItExists` |
| commander-playtesting | Single-Process Ephemeral Session Store | Read during a command | `PlaytestHttpConcurrencyTests.AReadDuringACommandSeesThePublishedState` |
| commander-playtesting | Playtest Session Expiry, Caps, And Restart Loss | Let a session idle out | `PlaytestSessionStoreLifecycleTests.IdleSessionsAreRefusedLazilyBeforeAnySweep`; `PlaytestSessionStoreLifecycleTests.SweepRemovesOnlyExpiredSessions`; `PlaytestSessionStoreLifecycleTests.TheSweeperSweepsEveryMinuteOnTheStoreClock` |
| commander-playtesting | Playtest Session Expiry, Caps, And Restart Loss | Reach the absolute lifetime | `PlaytestSessionStoreLifecycleTests.SessionsExpireAtTheAbsoluteLifetimeHoweverRecentlyUsed`; `PlaytestSessionOptionsTests.TheDefaultsAreTwoHoursIdleAndTwelveHoursInAll` |
| commander-playtesting | Playtest Session Expiry, Caps, And Restart Loss | Start a fourth session | `PlaytestSessionStoreLifecycleTests.AStartAtThePerUserCapEvictsThatUsersLeastRecentlyTouchedSession`; `PlaytestSessionStoreLifecycleTests.ExpiredUnsweptSessionsHoldNoPerUserCapSlot` |
| commander-playtesting | Playtest Session Expiry, Caps, And Restart Loss | Start at the global cap | `PlaytestSessionStoreLifecycleTests.TheGlobalCapRefusesAUserUnderTheirCapWithoutEvictingAnotherUser`; `PlaytestHttpConcurrencyTests.ParallelStartsRespectBothCaps` (`503` with `Retry-After: 60`); `PlaytestSessionStoreLifecycleTests.ExpiredUnsweptSessionsHoldNoGlobalCapSlot` |
| commander-playtesting | Playtest Session Expiry, Caps, And Restart Loss | Restart the web process | `PlaytestHttpRestartLossTests.ANewHostAnswersEveryEarlierHandleAsNotFound`; `PlaytestHttpRestartLossTests.SessionsLiveOnlyInTheProcessAndWriteNoRow`; `playtest-journeys.e2e.ts › a server restart loses the session, and the next action returns to setup ended` |
| commander-playtesting | Playtest Session Expiry, Caps, And Restart Loss | Evict a session while a command holds its gate | `PlaytestSessionStoreCommandTests.RemovalNeverWaitsForAHeldCommand` (theory: delete, eviction, expiry, and sweep, each with a held and a queued command); `PlaytestSessionStoreCommandTests.AGateTimeoutAfterRemovalAnswersNotFound`; `PlaytestSessionStoreCommandTests.ASessionThatExpiresWhileItsCommandRunsPublishesNothing`; `PlaytestHttpConcurrencyTests.ADeleteWhileACommandHoldsTheGateWins` |
| commander-playtesting | Playtest Command Ordering And Idempotency | Race two commands from one view | `PlaytestHttpConcurrencyTests.FiftyParallelCommandsFromOneViewApplyOnce`; `PlaytestSessionStoreCommandTests.FiftyParallelCommandsFromOneViewApplyOnce` |
| commander-playtesting | Playtest Command Ordering And Idempotency | Retry a command | `PlaytestHttpConcurrencyTests.DuplicateCommandIdentifiersApplyOnceAndReplayTheRest`; `PlaytestSessionStoreCommandTests.AnAppliedCommandPublishesTheNextStateAndEntersTheLedger`; `PlaytestSessionStoreCommandTests.TheLedgerKeepsOnlyTheLastSixteenAppliedCommands` |
| commander-playtesting | Playtest Command Ordering And Idempotency | Retry a command after the state moved on | `PlaytestHttpConcurrencyTests.ARetryAfterALaterCommandReplaysTheCurrentState`; `PlaytestSessionStoreCommandTests.AReplayAnswersTheCurrentStateEvenWithAnOldExpectedHash` |
| commander-playtesting | Playtest Command Ordering And Idempotency | Reuse a command identifier | `PlaytestHttpConcurrencyTests.AReusedCommandIdentifierWithAnotherBodyConflicts`; `PlaytestSessionStoreCommandTests.AReusedCommandIdWithAnotherDigestIsRefusedBeforeTheHash` |
| commander-playtesting | Playtest Command Ordering And Idempotency | Send a forged choice while a deck is stale | `PlaytestHttpConcurrencyTests.AForgedChoiceOnAStaleDeckIsRejectedBeforeFreshness` |
| commander-playtesting | Playtest Command Ordering And Idempotency | Edit a selected deck mid-session | `PlaytestHttpConcurrencyTests.AStaleDeckRemovesTheSession`; `PlaytestDeckFreshnessPostgreSqlTests.AChangedMainboardOrCommanderIsStale`; `PlaytestDeckFreshnessPostgreSqlTests.AMetadataEditMakesThatDeckStale`; `PlaytestDeckFreshnessPostgreSqlTests.ADeletedOrNonCommanderDeckIsStale`; `PlaytestHttpConcurrencyTests.ADeckChangeRacingAnActionIsStaleOrAppliedNeverBoth`; `playtest-journeys.e2e.ts › an opponent edited in a second page makes the next action stale` |
| commander-playtesting | Playtest Command Ordering And Idempotency | Continue after an exhausted budget | `PlaytestHttpConcurrencyTests.ContinueAfterAnExhaustedBudgetAdvancesTheAi`; `PlaytestHttpConcurrencyTests.ContinueWithoutAnExhaustedBudgetHasNothingToAdvance`; `PlaytestSessionTests.StopsAtTheStepBudgetWhileAnAiChoiceIsPending` |
| commander-playtesting | Playtest Command Ordering And Idempotency | Fail during AI advancement | `PlaytestHttpCommandTests.AnAiFailureKeepsTheHumansActionAndTheStepsBeforeIt`; `PlaytestSessionTests.KeepsEveryStepBeforeAnAiFailure`; `PlaytestView.test.ts › announces an AI failure while keeping the applied action` |
| commander-playtesting | Playtest Browser Transport And Ownership Boundary | Read another user's session | `PlaytestHttpAuthorizationTests.EveryMissingSessionAnswersTheSameNotFound`; `PlaytestSessionStoreLifecycleTests.AForeignSessionAnswersExactlyLikeAnUnknownOneAndIsNeverTouched` |
| commander-playtesting | Playtest Browser Transport And Ownership Boundary | Call with a bearer token | `PlaytestHttpAuthorizationTests.ABearerTokenWithEveryScopeIsUnauthenticated` |
| commander-playtesting | Playtest Browser Transport And Ownership Boundary | Select a foreign opponent deck | `PlaytestHttpAuthorizationTests.AForeignAndAnAbsentOpponentShareOneAnswer`; `PlaytestRequestChecksPostgreSqlTests.EachRefusalCarriesItsSentence` |
| commander-playtesting | Playtest Browser Transport And Ownership Boundary | Send a malformed opponent identifier | `PlaytestRequestChecksPostgreSqlTests.TheRefusalsApplyInOrder` (a malformed identifier among two opponents); `PlaytestHttpAuthorizationTests.EachOpponentRowIsAValidationErrorWithItsMessage` |
| commander-playtesting | Playtest Browser Transport And Ownership Boundary | Choose the wrong number of opponents | `PlaytestRequestChecksPostgreSqlTests.EachRefusalCarriesItsSentence`; `PlaytestHttpAuthorizationTests.EachOpponentRowIsAValidationErrorWithItsMessage` |
| commander-playtesting | Playtest Browser Transport And Ownership Boundary | Send a forged choice | `PlaytestHttpCommandTests.AChoiceOutsideItsPublishedOptionsIsRejected`; `PlaytestHttpCommandTests.ABottomHandWithoutItsBrowserInputIsRejected`; `PlaytestHttpConcurrencyTests.AForgedChoiceOnAStaleDeckIsRejectedBeforeFreshness` (`unexpected_action_args`); `PlaytestSessionTests.BindsOnlyTheHumansCurrentActionsAndDeclaredKeys`; `playtest-journeys.e2e.ts › forged commands for input the browser cannot give are rejected and change nothing` |
| commander-playtesting | Playtest Browser Transport And Ownership Boundary | Enumerate the public surface | `PublicOpenApiDocumentTests.DocumentsAreSeparate`; `PublicOpenApiDocumentTests.DocumentHasNoBrowserProtocolOrDocumentationRoute`; `PublicOpenApiDocumentTests.ServedDocumentIsTheCommittedFile` |
| commander-playtesting | Playtest Readiness Inputs And Snapshot Adapter | Start a ready table | `PlaytestReadinessPostgreSqlTests.AReadyTableLoadsEachInputOnceAndBuildsTheTableFromThem`; `PlaytestReadinessPostgreSqlTests.TheRegisteredServicesPrepareThroughTheRealContracts`; `PlaytestHttpStartTests.AStartAnswersCreatedWithoutALocation` |
| commander-playtesting | Playtest Readiness Inputs And Snapshot Adapter | Start a blocked table | `PlaytestHttpStartTests.ABlockedStartAnswersNotReadyAndHoldsNoSlot`; `PlaytestView.test.ts › shows the readiness a not-ready start answers` |
| commander-playtesting | Playtest Readiness Inputs And Snapshot Adapter | Edit only a sideboard | `PlaytestAdapterFingerprintTests.EditsOutsideThePlaytestDeckKeepTheDeckFingerprint`; `PlaytestDeckFreshnessPostgreSqlTests.ASideboardOrMaybeboardEditKeepsTheTableFresh` |
| commander-playtesting | Playtest Readiness Inputs And Snapshot Adapter | Validate a card with withheld legality | `PlaytestReadinessPostgreSqlTests.AWithheldLegalityIsUnavailableNotALegalityError`; `PlaytestReadinessEvaluatorTests.AWithheldLegalityWarnsAndAStoredOneBlocks` |
| commander-playtesting | Deterministic Playtest Fingerprints, AI Tie-Breaks, And Replay | Load the same table in another order | `PlaytestAdapterFingerprintTests.ShuffledInputOrdersGiveTheSameTable` |
| commander-playtesting | Deterministic Playtest Fingerprints, AI Tie-Breaks, And Replay | Repeat an AI decision | `PlaytestWalkTests.WalksDeterministicallyAndReplays` (each walk twice, in separate service providers); `OpponentPolicyTests.BreaksScoreTiesBySeededRankOfSeatAndActionId`; `OpponentPolicyTests.AcceptsNoGameState` |
| commander-playtesting | Deterministic Playtest Fingerprints, AI Tie-Breaks, And Replay | Replay a played session | `PlaytestWalkTests.WalksDeterministicallyAndReplays`; `PlaytestHttpConcurrencyTests.FiftyParallelCommandsFromOneViewApplyOnce` (with every other concurrency case that replays); `PlaytestSessionTests.AdvancesTheAiSetupChoicesUntilTheHumanAndReplaysToTheSameHash` |
| commander-playtesting | Playtest Reload Resume And Stale Handles | Reload during a live game | `playtest-journeys.e2e.ts › a reload resumes the same state, and a reload after DELETE returns to setup ended`; `PlaytestView.test.ts › resumes the same table on reload, with the handle only in Session Storage` |
| commander-playtesting | Playtest Reload Resume And Stale Handles | Reload after a server restart | `playtest-journeys.e2e.ts › a server restart loses the session, and the next action returns to setup ended`; `playtest-journeys.e2e.ts › a reload resumes the same state, and a reload after DELETE returns to setup ended`; `PlaytestView.test.ts › removes the handle, shows setup, and announces the end when the stored session is gone`; `PlaytestHttpRestartLossTests.ANewHostAnswersEveryEarlierHandleAsNotFound` |
| commander-playtesting | Playtest Reload Resume And Stale Handles | Use a handle from another user's tab | `PlaytestHttpAuthorizationTests.EveryMissingSessionAnswersTheSameNotFound`; `PlaytestSessionStoreLifecycleTests.AForeignSessionAnswersExactlyLikeAnUnknownOneAndIsNeverTouched` |
| commander-playtesting | Playtest Reload Resume And Stale Handles | Open the playtester in a second tab | `playtest-journeys.e2e.ts › a second tab of the same deck starts at setup`; `PlaytestView.test.ts › starts at setup when Session Storage holds nothing, as a second tab does` |
| commander-playtesting | Playtest Wire Redaction | Permute hidden cards | `PlaytestHttpRedactionTests.PermutingOpponentsHiddenCardsLeavesResponsesIdenticalApartFromHashes`; `PlaytestHttpRedactionTests.PermutingTheHumansHiddenLibraryLeavesResponsesIdenticalApartFromHashes`; `PlaytestHttpRedactionTests.NoOpponentHiddenCardNameReachesAnyResponse` |
| commander-playtesting | Playtest Wire Redaction | Inspect the response graph | `PlaytestHttpAuthorizationTests.TheWireTypesCarryNoSeatViewerOrProjection`; `PlaytestHttpAuthorizationTests.CapturedResponsesCarryNoSeatOrProjectionMember`; `PlaytestHttpRedactionTests.OtherSeatsHiddenZonesAreCounts` |
| commander-playtesting | Playtest Resource Budget | Measure the budgets | the resource-suite run of `scripts/perf/playtest/perf.mjs` (task 8.2); `playtest-perf.test.mjs › is the Decision 17 shape, caps, and budgets`; `playtest-perf.test.mjs › passes a workload whose every repetition p95 is within budget`; `playtest-perf.test.mjs › judges memory growth by medians, and only when every session reached its steps` |
| commander-playtesting | Ephemeral Viewer-Scoped Session With Deterministic Legal-Action AI (MODIFIED by this change; mapped to the MODIFIED scenarios) | Owner starts a ready ephemeral session | `PlaytestHttpStartTests.AStartAnswersCreatedWithoutALocation`; `PlaytestSessionTests.StartsAWaitingGameFromTheTable`; `PlaytestSessionTests.ViewsTheGameAsTheHumanSeat`; `PlaytestSessionTests.GivesAContextOnlyToAiSeats` |
| commander-playtesting | Ephemeral Viewer-Scoped Session With Deterministic Legal-Action AI (MODIFIED by this change; mapped to the MODIFIED scenarios) | Local process restarts | `PlaytestHttpRestartLossTests.ANewHostAnswersEveryEarlierHandleAsNotFound`; `playtest-journeys.e2e.ts › a server restart loses the session, and the next action returns to setup ended` |
| commander-playtesting | Ephemeral Viewer-Scoped Session With Deterministic Legal-Action AI (MODIFIED by this change; mapped to the MODIFIED scenarios) | Playtest page reloads | `playtest-journeys.e2e.ts › a reload resumes the same state, and a reload after DELETE returns to setup ended`; `PlaytestView.test.ts › resumes the same table on reload, with the handle only in Session Storage`; `PlaytestView.test.ts › removes the handle, shows setup, and announces the end when the stored session is gone` |
| commander-playtesting | Ephemeral Viewer-Scoped Session With Deterministic Legal-Action AI (MODIFIED by this change; mapped to the MODIFIED scenarios) | Direct human command is current | `PlaytestSessionTests.AppliesTheHumansActionAndLogsItForReplay`; `PlaytestSessionTests.LogsTheHumansMappedInput` |
| commander-playtesting | Ephemeral Viewer-Scoped Session With Deterministic Legal-Action AI (MODIFIED by this change; mapped to the MODIFIED scenarios) | Direct command is stale or forged | `PlaytestSessionTests.BindsOnlyTheHumansCurrentActionsAndDeclaredKeys` (an AI seat's turn, an unknown identifier, an undeclared key); `PlaytestHttpConcurrencyTests.AStaleExpectedHashConflictsBeforeTheActionIsResolved`; `PlaytestSessionStoreCommandTests.AStaleExpectedHashConflictsAndARetriedRejectionIsEvaluatedAgain`; `PlaytestSessionTests.RejectsChoicesOutsideTheirOptionsWithTheEngineReason` |
| commander-playtesting | Ephemeral Viewer-Scoped Session With Deterministic Legal-Action AI (MODIFIED by this change; mapped to the MODIFIED scenarios) | Viewer reads the session action log | `PlaytestSessionTests.ShowsPrivateLogMetadataOnlyToItsSeat`; `PlaytestHttpRedactionTests.TheLogShowsOnlyTheHumansPrivateMetadata` |
| commander-playtesting | Ephemeral Viewer-Scoped Session With Deterministic Legal-Action AI (MODIFIED by this change; mapped to the MODIFIED scenarios) | AI evaluates the same legal decision context | `OpponentPolicyTests.BreaksScoreTiesBySeededRankOfSeatAndActionId`; `OpponentPolicyTests.TakesTheHighestScoreWhateverTheOrder`; `OpponentPolicyTests.ChoosesOnlyActionsTheContextPublishes`; `PlaytestWalkTests.WalksDeterministicallyAndReplays` |
| commander-playtesting | Ephemeral Viewer-Scoped Session With Deterministic Legal-Action AI (MODIFIED by this change; mapped to the MODIFIED scenarios) | Automated advancement reaches a boundary | `PlaytestSessionTests.StopsAtOnceWhenTheHumanChoosesNext`; `PlaytestSessionTests.StopsAtTheStepBudgetWhileAnAiChoiceIsPending`; `PlaytestSessionTests.FailsAnAiDecisionTheEngineRefuses`; `PlaytestSessionTests.KeepsEveryStepBeforeAnAiFailure`; `OpponentPolicyTests.ScoresALibrarySearchAsUnsupportedEvenWhenItsCardChoiceIsOptional`; `OpponentPolicyTests.FailsWithoutActionsOrSeed`; `PlaytestSessionTests.StopsAtOnceAtAFinishedGame`; `PlaytestSessionTests.StopsWhenNoSeatOfTheTableHasALegalAction` |
| commander-playtesting | Ephemeral Viewer-Scoped Session With Deterministic Legal-Action AI (MODIFIED by this change; mapped to the MODIFIED scenarios) | Engine action log is replayed with retained hashes | `PlaytestSessionTests.ReplayRefusesALogThatDoesNotMatchItsHashes`; `PlaytestWalkTests.WalksDeterministicallyAndReplays`; `PlaytestSessionTests.AdvancesTheAiSetupChoicesUntilTheHumanAndReplaysToTheSameHash` |
| commander-playtesting | Deterministic Four-Deck Snapshot Adapter And Readiness Report (MODIFIED by this change; mapped to the MODIFIED scenarios) | Equivalent source data has different load order | `PlaytestAdapterFingerprintTests.ShuffledInputOrdersGiveTheSameTable`; `PlaytestAdapterTableTests.CommandersOrderByPositionThenTimeThenNameThenIdentifiers`; `PlaytestAdapterTableTests.MainboardOrdersByCaseFoldedNameThenIdentifiersAndDropsNonPositiveQuantities` |
| commander-playtesting | Deterministic Four-Deck Snapshot Adapter And Readiness Report (MODIFIED by this change; mapped to the MODIFIED scenarios) | Deterministic session input changes | `PlaytestAdapterFingerprintTests.ContentAndMetadataChangesChangeTheDeckFingerprint`; `PlaytestAdapterFingerprintTests.SessionFingerprintBindsSeedSnapshotsAndDeckContents`; `PlaytestAdapterFingerprintTests.ADeckOnlyChangeChangesItsDeckFingerprintAndTheSessionFingerprintButNotTheBundle`; `PlaytestAdapterFingerprintTests.AFactsOnlyChangeChangesTheSessionFingerprintButNoDeckFingerprint`; `PlaytestSeedsTests.ASeedIsSixteenRandomBytesInBase64Url` |
| commander-playtesting | Deterministic Four-Deck Snapshot Adapter And Readiness Report (MODIFIED by this change; mapped to the MODIFIED scenarios) | Snapshot crosses the rules boundary | `PlaytestAdapterTableTests.BuildsDeterministicInputsTheEngineAccepts`; `PlaytestAdapterTableTests.BuildsFourSeatsWithTheHumanDeckFirst`; `PlaytestAdapterTableTests.LibrariesHoldOneCardPerPositiveCopyInSortOrder`; `PlaytestAdapterTableTests.CapabilityBundleIsBuiltAtTheEpochWithInitialCapabilities` |
| commander-playtesting | Deterministic Four-Deck Snapshot Adapter And Readiness Report (MODIFIED by this change; mapped to the MODIFIED scenarios) | Readiness report is generated | `PlaytestReadinessEvaluatorTests.AReadyTableHasNoBlockerAndRecordsItsFacts`; `PlaytestHttpStartTests.ReadinessAnswersTheGroupedReportAndReservesNothing`; `PlaytestHttpStartTests.ABlockedReadinessPreviewIsAReportNotAProblem` |
| commander-playtesting | Deterministic Four-Deck Snapshot Adapter And Readiness Report (MODIFIED by this change; mapped to the MODIFIED scenarios) | Selected-table coverage is generated | `PlaytestCoverageReportsTests.TheTableJsonCarriesTheReadinessFactsFingerprintsAndVersionsButNoSeed`; `PlaytestCoverageModePostgreSqlTests.ASelectedTableReportsAStartsReadinessStablyAndChangesNothing` |
| commander-playtesting | Four-Seat Same-Rules Readiness-Gated Table (baseline) | Owner selects a valid four-seat table | `PlaytestAdapterTableTests.BuildsFourSeatsWithTheHumanDeckFirst`; `PlaytestAdapterTableTests.OpponentsTakeSeatsInRequestOrder`; `PlaytestHttpStartTests.AStartAnswersCreatedWithoutALocation` |
| commander-playtesting | Four-Seat Same-Rules Readiness-Gated Table (baseline) | Selection crosses an ownership or format boundary | `PlaytestRequestChecksPostgreSqlTests.EachRefusalCarriesItsSentence`; `PlaytestRequestChecksPostgreSqlTests.TheRefusalsApplyInOrder`; `PlaytestRequestChecksPostgreSqlTests.TheRoutesDeckIsCheckedFirst`; `PlaytestHttpAuthorizationTests.AForeignOrUnknownRouteDeckIsNotFound`; `PlaytestHttpAuthorizationTests.AForeignAndAnAbsentOpponentShareOneAnswer` |
| commander-playtesting | Four-Seat Same-Rules Readiness-Gated Table (baseline) | Shared readiness input is unavailable | `PlaytestReadinessPostgreSqlTests.AMissingRulesetIsATableBlockerWhileTheShapeIsPresent`; `PlaytestReadinessPostgreSqlTests.AMissingBanlistSnapshotIsATableBlocker`; `PlaytestReadinessPostgreSqlTests.UnresolvedEntriesOfTheLatestBanlistAreATableBlocker`; `PlaytestReadinessPostgreSqlTests.ACatalogThatIsNotCommanderReadyIsATableBlocker`; `PlaytestReadinessEvaluatorTests.MissingTableInputsBlockInOrder`; `PlaytestReadinessEvaluatorTests.IncompleteInputsAndUnresolvedEntriesBlockWithTheirDetails` |
| commander-playtesting | Four-Seat Same-Rules Readiness-Gated Table (baseline) | Selected deck is invalid or unsupported | `PlaytestReadinessPostgreSqlTests.ConstructionErrorsBlockTheirDeck`; `PlaytestReadinessPostgreSqlTests.ABanIsCountedOnceFromTheLoadedBanlist`; `PlaytestReadinessPostgreSqlTests.UnsupportedCommandersBlockEachDeck`; `PlaytestReadinessEvaluatorTests.ConstructionErrorsGroupByCodeOnTheirDeck`; `PlaytestReadinessEvaluatorTests.UnsupportedCardsGroupBySelectedDeck`; `PlaytestReadinessEvaluatorTests.ABanIsReportedOnceFromTheLoadedEntries` |
| commander-playtesting | Four-Seat Same-Rules Readiness-Gated Table (baseline) | Entire selected table is ready | `PlaytestReadinessEvaluatorTests.AReadyTableHasNoBlockerAndRecordsItsFacts`; `PlaytestHttpStartTests.ReadinessAnswersTheGroupedReportAndReservesNothing`; `PlaytestReadinessPostgreSqlTests.AReadyTableLoadsEachInputOnceAndBuildsTheTableFromThem` |
| commander-playtesting | Authenticated Browser Playtester And Mutation Invalidation (baseline) | Owner completes a ready browser journey | `playtest-journeys.e2e.ts › select, check readiness, start, keep, play a land, and pass to the next human choice`; `PlaytestView.test.ts › shows opponents only by public information`; `PlaytestHttpRedactionTests.NoOpponentHiddenCardNameReachesAnyResponse` |
| commander-playtesting | Authenticated Browser Playtester And Mutation Invalidation (baseline) | Browser submits a missing or forged recognized choice | `PlaytestHttpCommandTests.ABottomHandWithoutItsBrowserInputIsRejected`; `PlaytestHttpCommandTests.AChoiceOutsideItsPublishedOptionsIsRejected`; `PlaytestSessionTests.RejectsBottomHandInputOutsideThePublishedOptions`; `PlaytestView.test.ts › labels an engine-bound target and sends no choice for it`; `playtest-journeys.e2e.ts › forged commands for input the browser cannot give are rejected and change nothing` |
| commander-playtesting | Authenticated Browser Playtester And Mutation Invalidation (baseline) | Active deck changes on its page | `playtest-journeys.e2e.ts › leaving the route sends DELETE and removes the handle`; `playtest-journeys.e2e.ts › the human deck edited, or its commander removed, in a second page makes the next action stale` |
| commander-playtesting | Authenticated Browser Playtester And Mutation Invalidation (baseline) | Selected opponent changes elsewhere | `playtest-journeys.e2e.ts › an opponent edited in a second page makes the next action stale`; `PlaytestHttpConcurrencyTests.AStaleDeckRemovesTheSession`; `PlaytestView.test.ts › removes the handle on a stale answer and returns to setup with the opponents still selected` |
| commander-playtesting | Authenticated Browser Playtester And Mutation Invalidation (baseline) | Non-Commander deck is opened | `PlaytestView.test.ts › states that only Commander decks are supported and offers no picker or table`; `playtest-journeys.e2e.ts › a non-Commander deck shows the Commander-only notice and no picker` |
| deck-management-and-import | Commander Banlist Read Access (MODIFIED by this change) | Select the latest snapshot | `DeckCommanderBanlistReaderTests.TheLatestCompletedDatedSnapshotIsSelectedWithItsFields`; `DeckCommanderBanlistReaderTests.UndatedSnapshotsWithDistinctSecondsPreferTheLaterIngestion`; `BanlistIngestPostgreSqlTests.TheLatestSnapshotPrefersDatedOverUndated` |
| deck-management-and-import | Commander Banlist Read Access (MODIFIED by this change) | Read the published banlist contract | `DeckCommanderBanlistReaderTests.ThePublishedReaderResolvesFromTheFeature`; `DeckCommanderBanlistReaderTests.TheEntriesKeepEveryResolutionOutcomeInNormalizedNameOrder`; `DeckCommanderBanlistReaderTests.EntriesSharingANormalizedNameFollowTheirSourceNames`; `PlaytestAdapterTableTests.BanlistEntriesOrderByNormalizedNameThenSourceNameThenOracleCard` |
| deck-management-and-import | Commander Banlist Read Access (MODIFIED by this change) | Validate without a banlist snapshot | `DeckCommanderBanlistReaderTests.NoCompletedSnapshotReadsAsNullAndWritesNothing`; `CommanderReadinessValidationTests.ReadinessSourcesOnlyWarn` |
| deck-management-and-import | Commander Banlist Read Access (MODIFIED by this change) | Attempt a banlist write as the web role | `DeckCommanderBanlistReaderTests.TheWebRoleCannotWriteTheBanlistTables` (update, delete, truncate); `DeckRulesStepPostgreSqlTests.WithoutTheRulesStepNoRulesetTableIsEvaluated` (insert before the rules step); `BanlistIngestPostgreSqlTests.TheWebRoleOnlyReadsAndInsertsBanlistRows` |
| deck-management-and-import | Commander Banlist Read Access (MODIFIED by this change) | Reach the banlist from outside the process | `PublicOpenApiDocumentTests.DocumentsAreSeparate`; `AppOpenApiDocumentTests.DocumentCoversOnlyAccountAdminAnalyticsCatalogCollectionDecksPlaytestsSignInAndHealthOperations`; `DatabaseGuardContractTests.EveryModeHasAnExplicitGuardPolicy` (unit); `ArchitectureBoundaryTests.PlaytestingOnlyInsertsBanlistRows`; `ArchitectureBoundaryTests.FeatureContextsShareOnlyTheBanlistTablesBetweenDecksAndPlaytesting` |
| delivery-and-operability | Playtest Diagnostics | Play a session with diagnostics captured | `PlaytestHttpDiagnosticsTests.EveryTransportEventFiresWithItsFieldsAndNoForbiddenValue`; `PlaytestSessionStoreLifecycleTests.StoreEventsCarryTheirFieldsAndNoIdentifiers`; `PlaytestReadinessDiagnosticsTests.NoDeckCardSeedOrFingerprintIsLogged`; `DiagnosticEventRegistryTests.PlaytestingEventsSitInTheirSubBlocks`; `DiagnosticEventRegistryTests.PlaytestingEventsCarryOnlyTokensAndNumbers`; `DiagnosticEventRegistryTests.PlaytestingEventsReduceHostileValuesToTokens` |
| delivery-and-operability | Single Web Process And Playtest Commands | Scale the web service | `stack.test.mjs › the configuration check keeps one web instance and the worker in worker mode` |
| delivery-and-operability | Single Web Process And Playtest Commands | Restart the web container mid-session | `playtest-journeys.e2e.ts › a server restart loses the session, and the next action returns to setup ended`; `PlaytestHttpRestartLossTests.ANewHostAnswersEveryEarlierHandleAsNotFound` |
| delivery-and-operability | Single Web Process And Playtest Commands | Run a coverage report through the wrapper | `stack.test.mjs › playtest-coverage keeps --json for the host and forwards a bare --json`; `stack.test.mjs › the JSON report is written only for a successful run that printed JSON`; `PlaytestCoverageModePostgreSqlTests.TheCatalogReportIsTheLibraryGroupingOfTheCommanderLegalCards`; `DatabaseGuardPostgreSqlTests.ReadOnlyOneShotModeSessionsRefuseWrites` |
| modern-dotnet-platform | Playtesting Feature Owns Sessions And Rules Persistence | Create the rules shape on a clean database | `RulesShapePostgreSqlTests.CleanDatabaseGetsTheV1ShapeAndIsStamped`; `RulesShapePostgreSqlTests.TheRulesStepRunsAfterTheDeckAndAnalyticsSteps`; `RulesShapePostgreSqlTests.TheManifestDeclaresTheColumnsChecksCascadeAndNamedIndexes`; `RulesShapeRegistrationPostgreSqlTests.AFreshMigrateGrantsExactlyTheFourEntryListAndASecondChangesNothing` |
| modern-dotnet-platform | Playtesting Feature Owns Sessions And Rules Persistence | Verify an existing rules shape | `RulesShapePostgreSqlTests.ASecondRunVerifiesTheShapeAndKeepsEveryRow`; `RulesShapePostgreSqlTests.ThePlanReadsOnlyAndAnswersVerifyOnAMigratedDatabase` |
| modern-dotnet-platform | Playtesting Feature Owns Sessions And Rules Persistence | Refuse a partial or mismatched ruleset table set | `RulesShapePostgreSqlTests.APartialTableSetIsRefusedWithoutChanges`; `RulesShapePostgreSqlTests.AMismatchedShapeIsRefusedByObjectClassWithoutChanges` |
| modern-dotnet-platform | Playtesting Feature Owns Sessions And Rules Persistence | Refuse ruleset tables the migration role does not own | `RulesShapePostgreSqlTests.ATableTheMigrationRoleDoesNotOwnIsRefusedAsOwnership`; `RulesShapePostgreSqlTests.OwnershipIsCheckedBeforeThePartialSet` |
| modern-dotnet-platform | Playtesting Feature Owns Sessions And Rules Persistence | Grant the web role an excess ruleset privilege | `RulesShapePostgreSqlTests.AForbiddenPrivilegeFailsTheFactCheck`; `RulesShapeGrantsAndFactsTests.TheFactsForbidEveryOtherPrivilegeOnTheFourTables`; `DeckRulesStepPostgreSqlTests.AnExtraPrivilegeFailsTheCheckWithTheRulesStep` |
| modern-dotnet-platform | Playtesting Feature Owns Sessions And Rules Persistence | Reach into another feature | `ArchitectureBoundaryTests.PlaytestingNeverDependsOnAnotherFeaturesInternals`; `ArchitectureBoundaryTests.NothingDependsOnPlaytesting`; `ArchitectureBoundaryTests.PlaytestingInternalsFollowTheDesignLayout`; `PlaytestFactsMappingTests.MappingEqualsTheDecksMappingForFixtureFacts` |
| modern-dotnet-platform | Playtesting Feature Owns Sessions And Rules Persistence | Query a banlist table from Playtesting | `ArchitectureBoundaryTests.PlaytestingOnlyInsertsBanlistRows`; `ArchitectureBoundaryTests.FeatureContextsShareOnlyTheBanlistTablesBetweenDecksAndPlaytesting`; `ArchitectureBoundaryTests.BanlistUseProbesAreRejected`; `PlaytestingContextPostgreSqlTests.TheWebRoleInsertsThroughTheContext` |
| modern-dotnet-platform | Playtesting Feature Owns Sessions And Rules Persistence | Ingest a banlist without the deck or catalog shape | `BanlistIngestPostgreSqlTests.BanlistIngestIsUnavailableWithoutEveryShape` |
| modern-dotnet-platform | Decks Feature Owns Deck Persistence (MODIFIED by this change) | Create the deck shape on a clean database | `DeckShapePostgreSqlTests.CleanDatabaseGetsTheV1ShapeAndIsStamped`; `DeckShapePostgreSqlTests.TheDeckStepRunsAfterTheCollectionStep`; `DeckShapePostgreSqlTests.TheManifestDeclaresTheForeignKeysAndPartialIndexes` |
| modern-dotnet-platform | Decks Feature Owns Deck Persistence (MODIFIED by this change) | Verify an existing deck shape | `DeckShapePostgreSqlTests.ASecondRunVerifiesTheShapeAndKeepsEveryRow` |
| modern-dotnet-platform | Decks Feature Owns Deck Persistence (MODIFIED by this change) | Refuse a partial or mismatched deck table set | `DeckShapePostgreSqlTests.APartialTableSetIsRefusedWithoutChanges`; `DeckShapePostgreSqlTests.AMismatchedShapeIsRefusedByObjectClassWithoutChanges` |
| modern-dotnet-platform | Decks Feature Owns Deck Persistence (MODIFIED by this change) | Refuse deck tables the migration role does not own | `DeckShapePostgreSqlTests.ATableTheMigrationRoleDoesNotOwnIsRefusedAsOwnership`; `DeckShapePostgreSqlTests.OwnershipIsCheckedBeforeThePartialSet` |
| modern-dotnet-platform | Decks Feature Owns Deck Persistence (MODIFIED by this change) | Refuse deck access on a shape version mismatch | `DecksAvailabilityPostgreSqlTests.AMissingOrMismatchedShapeRowMakesDecksUnavailable`; `DecksAvailabilityPostgreSqlTests.EveryDeckContractRefusesOnAShapeMismatch`; `DecksAvailabilityPostgreSqlTests.ApplicationReadinessIsUnchangedWhileDecksAreUnavailable` |
| modern-dotnet-platform | Decks Feature Owns Deck Persistence (MODIFIED by this change) | Grant the web role an excess deck privilege | `DeckShapePostgreSqlTests.AForbiddenPrivilegeFailsTheFactCheck`; `DeckRulesStepPostgreSqlTests.ABanlistInsertFailsTheCheckWithoutTheRulesStep`; `DeckPrivilegeFactsTests.TheGrantListGivesTheBanlistTablesSelectOnly` |
| modern-dotnet-platform | Decks Feature Owns Deck Persistence (MODIFIED by this change) | Register the playtesting rules shape step | `DeckRulesStepPostgreSqlTests.TheRulesStepWithItsFourEntryListPasses`; `DeckRulesStepPostgreSqlTests.AnExtraPrivilegeFailsTheCheckWithTheRulesStep`; `DeckPrivilegeFactsTests.WithTheRulesStepTheFourEntryListIsRequired`; `RulesShapeRegistrationPostgreSqlTests.TheProductionRunnerChoosesTheDeckRulesException` |
| modern-dotnet-platform | Decks Feature Owns Deck Persistence (MODIFIED by this change) | Register the rules shape step with an incomplete grant list | `RulesShapeRegistrationPostgreSqlTests.TheProductionFactCheckRequiresEachEntryOfTheList`; `RulesShapePostgreSqlTests.ARevokedGrantIsRestoredByTheNextRun`; `DeckPrivilegeFactsTests.WithTheRulesStepTheFourEntryListIsRequired` |
| modern-dotnet-platform | Decks Feature Owns Deck Persistence (MODIFIED by this change) | Query catalog tables from the Decks feature | `ArchitectureBoundaryTests.DecksNeverDependsOnAnotherFeaturesInternals`; `ArchitectureBoundaryTests.DecksSqlNeverQueriesCatalogOrCollectionTables`; `ArchitectureBoundaryTests.ProviderFeaturesNeverDependOnDecks` |
| mtg-rules-capabilities | Ruleset Persistence And Rules Ingest Command | Ingest a rules file | `RulesIngestPostgreSqlTests.AFileStoresProvenanceAndStructuralEntriesWithoutRuleBodies`; `RulesIngestPostgreSqlTests.TheDigestComesFromTheBytesAndTheVersionFallsBackToIt`; `PlaytestModesProcessTests.RulesIngestStoresAFileFromTheImportDirectory` |
| mtg-rules-capabilities | Ruleset Persistence And Rules Ingest Command | Ingest an unparseable source | `RulesIngestPostgreSqlTests.ASourceWithoutRuleEntriesStoresFailedProvenanceAndExitsOne`; `PlaytestRulesetReaderPostgreSqlTests.TheLatestCompletedRulesetIsReadAsTheManifest` |
| mtg-rules-capabilities | Ruleset Persistence And Rules Ingest Command | Name a file outside the import directory | `RulesIngestPostgreSqlTests.AFileOutsideTheImportDirectoryIsRefused` |
| mtg-rules-capabilities | Ruleset Persistence And Rules Ingest Command | Fetch rules over plain HTTP or past the size limit | `RulesIngestPostgreSqlTests.AnUnacceptableUrlIsRefusedWithoutAFetch` (`http`); `RulesIngestPostgreSqlTests.AFetchThatStopsWritesNothing` (past 10 MiB, declared or not); `RulesIngestPostgreSqlTests.ASlowResponseIsAbandonedAtThirtySeconds` |
| mtg-rules-capabilities | Ruleset Persistence And Rules Ingest Command | Ingest the same rules source twice | `RulesIngestPostgreSqlTests.TheSameSourceTwiceIsADuplicate` |
| mtg-rules-capabilities | Banlist Ingestion Command | Ingest a banlist | `BanlistIngestPostgreSqlTests.ABanlistStoresResolvedUnresolvedCategoryAndConditionalEntries`; `BanlistIngestPostgreSqlTests.ANameTwoCardsShareIsAmbiguous`; `PlaytestIngestModePostgreSqlTests.AValidRequestOnAMigratedDatabaseIsGuardedAndStored` |
| mtg-rules-capabilities | Banlist Ingestion Command | Ingest the same source twice | `BanlistIngestPostgreSqlTests.TheSameFileTwiceIsADuplicate` |
| mtg-rules-capabilities | Banlist Ingestion Command | Change only the source URI | `BanlistIngestPostgreSqlTests.ChangingOnlyTheUriKindOrSpellingKeepsTheFingerprint` |
| mtg-rules-capabilities | Banlist Ingestion Command | Show unresolved entries in readiness | `PlaytestReadinessPostgreSqlTests.UnresolvedEntriesOfTheLatestBanlistAreATableBlocker`; `PlaytestReadinessEvaluatorTests.IncompleteInputsAndUnresolvedEntriesBlockWithTheirDetails` |
| mtg-rules-capabilities | Capability Coverage Commands | Report a selected table | `PlaytestCoverageModePostgreSqlTests.ASelectedTableReportsAStartsReadinessStablyAndChangesNothing`; `PlaytestCoverageReportsTests.TheSeedIsTheCoverageTagOverTheDeckIdentifiersInRequestOrder` |
| mtg-rules-capabilities | Capability Coverage Commands | Report the Commander catalog | `PlaytestCoverageModePostgreSqlTests.TheCatalogReportIsTheLibraryGroupingOfTheCommanderLegalCards`; `PlaytestCoverageReportsTests.TheCatalogReportEqualsTheLibraryGroupingWhateverTheBatchSize`; `stack.test.mjs › the JSON report is written only for a successful run that printed JSON` |
| mtg-rules-capabilities | Versioned Rules And Banlist Provenance Without Verbatim Redistribution (ingestion and reader scenarios) | A rules source is ingested successfully | `RulesIngestPostgreSqlTests.AFileStoresProvenanceAndStructuralEntriesWithoutRuleBodies`; `RulesIngestPostgreSqlTests.AnHttpsUrlStoresUrlProvenanceThroughAnOfflineHandler`; `RulesIngestPostgreSqlTests.TheDigestComesFromTheBytesAndTheVersionFallsBackToIt` |
| mtg-rules-capabilities | Versioned Rules And Banlist Provenance Without Verbatim Redistribution (ingestion and reader scenarios) | A source has no structural rules | `RulesIngestPostgreSqlTests.ASourceWithoutRuleEntriesStoresFailedProvenanceAndExitsOne`; `PlaytestRulesetReaderPostgreSqlTests.TheLatestCompletedRulesetIsReadAsTheManifest`; `PlaytestRulesetReaderPostgreSqlTests.TheOrderIsIngestedThenInsertedOverCompletedRulesets` |
| mtg-rules-capabilities | Versioned Rules And Banlist Provenance Without Verbatim Redistribution (ingestion and reader scenarios) | Banlist names have different resolution outcomes | `BanlistIngestPostgreSqlTests.ABanlistStoresResolvedUnresolvedCategoryAndConditionalEntries`; `BanlistIngestPostgreSqlTests.ANameTwoCardsShareIsAmbiguous`; `BanlistIngestPostgreSqlTests.ACategoryEntryIsNeverLookedUp`; `BanlistIngestPostgreSqlTests.NamesAreNormalizedBeforeResolution` |
| mtg-rules-capabilities | Versioned Rules And Banlist Provenance Without Verbatim Redistribution (ingestion and reader scenarios) | Banlist source provenance changes while entries remain the same | `BanlistIngestPostgreSqlTests.IdenticalEntriesAreVersionedBySourceVersionAndDate`; `BanlistIngestPostgreSqlTests.EachFingerprintInputChangesIt`; `BanlistIngestPostgreSqlTests.TheLatestSnapshotPrefersDatedOverUndated` |
| mtg-rules-capabilities | Versioned Rules And Banlist Provenance Without Verbatim Redistribution (ingestion and reader scenarios) | Completed undated banlists have different ingestion seconds | `DeckCommanderBanlistReaderTests.UndatedSnapshotsWithDistinctSecondsPreferTheLaterIngestion` |
| mtg-rules-capabilities | Versioned Rules And Banlist Provenance Without Verbatim Redistribution (ingestion and reader scenarios) | Completed undated banlists share an ingestion second | `DeckCommanderBanlistReaderTests.UndatedSnapshotsSharingASecondAnswerOneOfThem` |
| mtg-rules-capabilities | Regeneratable Deterministic Capability Coverage Inventory (baseline) | Selected-table coverage is regenerated from unchanged inputs | `PlaytestCoverageModePostgreSqlTests.ASelectedTableReportsAStartsReadinessStablyAndChangesNothing` (two runs, same bytes) |
| mtg-rules-capabilities | Regeneratable Deterministic Capability Coverage Inventory (baseline) | Catalog coverage is regenerated from unchanged inputs | `PlaytestCoverageModePostgreSqlTests.TheCatalogReportIsTheLibraryGroupingOfTheCommanderLegalCards` (two runs agree); `PlaytestCoverageReportsTests.TheCatalogReportEqualsTheLibraryGroupingWhateverTheBatchSize` |
| mtg-rules-capabilities | Regeneratable Deterministic Capability Coverage Inventory (baseline) | Selected decks change | `PlaytestCoverageModePostgreSqlTests.ASelectedTableReportsAStartsReadinessStablyAndChangesNothing`; `PlaytestCoverageReportsTests.TheTableReportGroupsEachSeatsUnsupportedCardsByRequirement`; `PlaytestAdapterFingerprintTests.ADeckOnlyChangeChangesItsDeckFingerprintAndTheSessionFingerprintButNotTheBundle` |
| mtg-rules-capabilities | Regeneratable Deterministic Capability Coverage Inventory (baseline) | Queried catalog rows change | `PlaytestCoverageReportsTests.TheCatalogReportEqualsTheLibraryGroupingWhateverTheBatchSize`; `PlaytestCoverageModePostgreSqlTests.TheCatalogReportIsTheLibraryGroupingOfTheCommanderLegalCards`; `CapabilityCoverageTests.GroupsSeveralCardsWithCountsCardOrderAndTheHighestConfidence` (unit) |
| mtg-rules-capabilities | Regeneratable Deterministic Capability Coverage Inventory (baseline) | The queried catalog rows are all supported | `PlaytestCoverageReportsTests.AnEmptyCatalogIsCompleteAndItsJsonSaysSo` |
| vue-frontend-application | Commander Playtester Experience | Open the playtester for a non-Commander deck | `PlaytestView.test.ts › states that only Commander decks are supported and offers no picker or table`; `playtest-journeys.e2e.ts › a non-Commander deck shows the Commander-only notice and no picker`; `playtest-accessibility.e2e.ts › playtest accessibility, each scheme › setup rows: non-Commander, no selection, blocked, ready, readiness failure, capacity, unavailable, and unexpected` |
| vue-frontend-application | Commander Playtester Experience | Start and act | `playtest-journeys.e2e.ts › select, check readiness, start, keep, play a land, and pass to the next human choice`; `playtest-journeys.e2e.ts › each choice kind is offered with a native control and sent as published`; `PlaytestView.test.ts › sends a fresh commandId with the state hash, renders the answer, and announces the AI stop politely`; `PlaytestView.test.ts › offers a required target permanent as a select of the published options only` |
| vue-frontend-application | Commander Playtester Experience | Reload during a game | `playtest-journeys.e2e.ts › a reload resumes the same state, and a reload after DELETE returns to setup ended`; `PlaytestView.test.ts › resumes the same table on reload, with the handle only in Session Storage`; `playtest/presentation.test.ts › stores exactly the deck and the session handle, and reads it back` |
| vue-frontend-application | Commander Playtester Experience | Reload after the session ended | `playtest-journeys.e2e.ts › a reload resumes the same state, and a reload after DELETE returns to setup ended`; `PlaytestView.test.ts › removes the handle, shows setup, and announces the end when the stored session is gone` |
| vue-frontend-application | Commander Playtester Experience | Lose the session to a restart | `playtest-journeys.e2e.ts › a server restart loses the session, and the next action returns to setup ended`; `PlaytestView.test.ts › removes the handle on an ended answer and offers to check readiness again` |
| vue-frontend-application | Commander Playtester Experience | Play with the keyboard alone | `playtest-journeys.e2e.ts › keyboard only: from the picker to a targeted action, with focus and polite announcements`; `PlaytestView.test.ts › moves focus to the problem heading when a problem replaces the focused control`; `playtest-accessibility.e2e.ts › playtest accessibility, each scheme › table rows: started, each choice kind, budget exhausted, rejected, conflict, ended, and stale` |
| vue-frontend-application | Bounded Frontend Payload And Browser Storage (MODIFIED by this change) | Check release bundle budgets | `src/frontend/scripts/check-bundle-budgets.mjs` (`pnpm budget:check`, run by the frontend `check` script in validate; the `playtest` group at 81,920 bytes; fails on JavaScript outside every budget group) |
| vue-frontend-application | Bounded Frontend Payload And Browser Storage (MODIFIED by this change) | Inspect browser storage | `e2e/support/fixtures.ts › storageGuard` (auto fixture after every Playwright test; allows only `grimoire:theme` and a well-formed `grimoire:playtest`); `playtest-journeys.e2e.ts › a reload resumes the same state, and a reload after DELETE returns to setup ended` (`expectNoHandleInUrl`); `playtest-accessibility.e2e.ts › playtest accessibility, each scheme › table rows: started, each choice kind, budget exhausted, rejected, conflict, ended, and stale` (`expectStorageAllowlist`, `expectNoHandleInUrl`) |
| public-api | Bounded Public REST Surface (unchanged; the public document lists no playtest operation) | Enumerate the public REST operations | `PublicOpenApiDocumentTests.DocumentsAreSeparate`; `PublicOpenApiDocumentTests.CollectionOperationsDeclareScopeBodyAndStatuses`; `PublicOpenApiDocumentTests.ServedDocumentIsTheCommittedFile` |
