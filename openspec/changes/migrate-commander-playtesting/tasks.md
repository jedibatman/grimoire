Status: draft. Apply is gated on `port-mtg-rules-kernel` (5.6) and `migrate-decks-and-import` (5.5); Slice 2 starts at plan approval (design Decision 2). Only the orchestrator runs `pnpm target:*`, Compose, the Phoenix image, or the parity databases, edits the shared files named in design Decision 2, updates this ledger, and commits. No task reads or writes the preserved database, the `grimoire` Compose project, `grimoire-db-1`, or `grimoire_postgres-data`.

## 1. Plan Approval (Orchestrator)

- [x] 1.1 Run `pnpm exec openspec validate migrate-commander-playtesting --strict` and `pnpm run check:openspec`, and inspect `--deltas-only` output for the six capabilities Done 2026-11-21: strict validation and `check:openspec` pass; `--deltas-only` parses 20 deltas across the six capabilities.
- [x] 1.2 Reconcile the migration order and diagnostic block with the `migrate-analytics` draft, and record the outcome in design Decision 2. Reconciled 2026-11-21: analytics owns order 850 and block 2000–2099, so this child takes order 900 and block 2100–2199
- [x] 1.3 Run independent plan review in three lanes (session, concurrency, and security; parity and rules data; contract, browser, and accessibility), fix and rereview material findings until none remain, and record each round in Plan Review Evidence Done 2026-11-21: three rounds by one independent reviewer covering all three lanes; Round 3 closed with no material feedback (design Plan Review Evidence).
- [x] 1.4 Apply the umbrella edits and the cutover handoff in design Decision 1, including the task 5.7 "content fingerprint" correction. The Decks handoff items 1–6 are already an explicit revision of the `migrate-decks-and-import` draft (2026-11-21); confirm its task 1.6 review closed with no material feedback before its task 4.1 freezes the contracts Done 2026-11-21: applied in the umbrella (Decision 2 row, handoff owners and the `mtg-rules-capabilities` row, Decision 7 playtest row, task 5.5 pointer, task 5.7 fingerprint correction, banlist grant wording, and 5.7 note, task 6.2 handoff). The umbrella has no `deck-management-and-import` handoff row, so none was added. Decks task 1.6 closed with no material feedback.
- [x] 1.5 Commit the approved plan and the umbrella edits together Done 2026-11-21: committed with the umbrella edits.

## 2. Early Foundation (Starts After 1.5 Ungated; The 2.7 Commit Waits On Decks Slice 3 Through 2.5)

- [ ] 2.1 Orchestrator: create the `Features/Playtesting` skeleton and module registration, reserve block 2100–2199 in `TargetDiagnosticEvents*.cs`, add `TargetMigrationStepOrder.RulesShape = 900` to `Infrastructure/Persistence/PlatformPersistenceContracts.cs` unless decks task 3.4 already added it (whichever child lands first adds the constant; the other reuses it, because the decks fact check keys on it), add the Problem type constants from design Decision 12, and freeze the store contract and the `PlaytestDeck` record in the lane briefs
- [ ] 2.2 Lane S (`Features/Playtesting/Internal/Sessions/**` and its tests): build the store, entry, gate, idempotency ledger, the design Decision 5 check order up to the state hash, expiry, caps, removal without the gate, and the sweeper, generic over an opaque state, on an injected `TimeProvider`
- [ ] 2.3 Lane S evidence: pass every session-store row of design Decision 17 with a fake game on `FakeTimeProvider`, including lazy expiry before a sweep, eviction order, the global cap without cross-user eviction, a delete, eviction, expiry, and sweep while a command holds the gate, the ledger replay ahead of the hash check, and the architecture test that only the `web` mode registers the store
- [ ] 2.4 Lane P (`Features/Playtesting/Internal/Persistence/**` and its tests): with the orchestrator running the disposable cluster, capture `RulesShape.v1.json` from a database built by Phoenix's migrations, run by the non-superuser migration role on a labelled disposable cluster, and check it against design Decision 10; build `RulesShapeStep` with its ownership preflight, `PlaytestingDbContext`, the ruleset entities, feature availability, and the latest-completed ruleset reader, proven in test hosts that register the step themselves
- [ ] 2.5 Orchestrator, after the `migrate-decks-and-import` Slice 3 commit (its task 3.4, which adds `DeckShape = 800`, the banlist `SELECT` grant, and the fact-check exception of design Decision 10): register the step at order 900 with its one four-entry grant list (`SELECT` and `INSERT` on `mtg_rulesets` and `mtg_rule_entries`, `INSERT` on `mtg_banlist_snapshots` and `mtg_banlist_entries`) and its fact entries. No later task changes a grant
- [ ] 2.6 Lane P evidence: create, verify, every refusal, ownership, and the ruleset reader pass on a clean database and on a Phoenix-migrated database built in a throwaway container. After task 2.5: the order after 800 (and after 850 once analytics registers its step), the exact decks fact-check exception, and the excess-grant check pass
- [ ] 2.7 Implementation review of Slice 2; fix and rereview until no material findings remain; commit

## 3. Kernel-Bound Core (Compiles After Kernel Task 2.6; Goldens After Kernel Task 3.6)

Kernel task 2.6 freezes the public surface with lane stubs, so it supports contract compilation only. No golden in this section is claimed before the kernel's task 3.6 commit.

- [ ] 3.1 Lane A (`Internal/Adapter/**`): port `PlaytestAdapter`, `AdapterCanonical` on `Term` and `EtfEncoder`, the deck and session fingerprints, and the `CatalogCardFacts` mapping with its member-completeness test, compiling against the frozen task 2.6 surface
- [ ] 3.2 Lane A (`scripts/target/playtest-goldens/**`, `tests/Fixtures/playtest/**`): write the export with the `adapter`, `readiness`, and `coverage` modes, reusing the kernel export helpers read-only, and the traceability file
- [ ] 3.3 Lane A evidence, after kernel task 3.6 commit (`CapabilityBundle.Build` and `CardSnapshotNormalizer`): the adapter goldens, bundle digest included, pass byte for byte, including the shuffled association orders, the load-order rerun, and the OTP 26 rerun
- [ ] 3.4 Lane G (`Internal/Game/**`): port `PlaytestSessionState`, `ActionLogEntry`, `OpponentPolicy` with the tie-breaker on the canonical term hash, and replay, compiling against the frozen task 2.6 surface; the policy accepts only the viewer-scoped context type
- [ ] 3.5 Lane G (export `policy` and `session` modes): record the policy vectors, the targeted session traces, and the walks
- [ ] 3.6 Lane G evidence, after kernel task 3.6 commit (setup and new game): the targeted session goldens (start, new game, the setup traces, and the initial `p1` view) pass, and replay reproduces their retained hashes. The policy goldens wait for kernel task 4.5 (task 7.1)
- [ ] 3.7 After kernel task 3.6 commit: wire the capability bundle and the readiness capability blockers, and pass the readiness and coverage goldens
- [ ] 3.8 Implementation review of Slice 3; fix and rereview; commit

## 4. Decks And Catalog Wiring (Lane R After Decks Slice 4; Lane B After Decks Slice 3)

- [ ] 4.1 Lane R (`Internal/Readiness/**`, `Internal/Start/**`): map the frozen Decks construction reader, Commander deck summaries, `IDeckCommanderBanlistReader`, and the explicit-input validation form (no banlist snapshot, the loaded Commander-ready flag) onto the adapter; load each input once per start; add the opponent checks in the design Decision 6 order with its messages; add the pre-action freshness check after choice mapping
- [ ] 4.2 Lane R evidence: the readiness goldens pass through the real contracts on the integration database, one load per start is proven, ban errors are not counted twice, the sideboard-only edit is not stale, and each opponent check answers its message in order, a malformed identifier first
- [ ] 4.3 Lane B (`Internal/Commands/**`, `Internal/Banlists/**`, `Features/Catalog/Contracts/CommanderCoverageCatalog*.cs`, `Features/Catalog/Internal/CoverageSupport/**`, and the Oracle-name lookup contract files): build `rules-ingest` on `RulesetStructureParser` (after kernel task 3.6) with HTTPS only, the 30-second timeout, and the 10 MiB limit; the insert-only banlist writer with precomputed counts; `banlist-ingest` with the design Decision 10 fingerprint inputs and defaults; the `decks` and `catalog` availability dependency with exit `3`; `ICatalogCommanderLegalCards`; and `ICatalogOracleNameLookup`
- [ ] 4.4 Lane C (`Internal/Coverage/**`): build the `playtest-coverage` mode in both modes, with `--json` to standard output
- [ ] 4.5 Orchestrator: register the three runtime modes and their guard policies, add the two `CatalogModule.cs` lines, the `.tmp/rules-imports` mount, and the `stack.mjs` wrappers
- [ ] 4.6 Lane B evidence: the `mtg-rules-capabilities` ingestion scenarios, file and offline HTTPS URL paths, an `http` URL refused, an oversized and a slow response refused, failed provenance, path confinement, duplicate refusal, the fingerprint inputs (same entries with a different version or date stored as a new snapshot, with only a different URI refused as a duplicate), the defaults, the unavailable exit, the two-context architecture exception and its insert-only rule, the grants, and the facts pass
- [ ] 4.7 Lane C evidence: coverage parity against Phoenix's output on the parity databases shows zero differences apart from the stdout transport, and the read-only row-count check passes
- [ ] 4.8 Implementation review of Slice 4; fix and rereview; commit

## 5. Browser Transport (After Slices 3 And 4)

- [ ] 5.1 Lane T (`Internal/Http/**`): build the seven `/app-api/playtests/**` operations, the DTOs mapped only from the `p1` projection, the ported choice mapping in the design Decision 5 order, and the Problem mapping
- [ ] 5.2 Lane T evidence: the authorization suite (identical `404` bodies, bearer `401`, antiforgery, opponent messages in order, no seat selector, and no route under `/app-api/decks/**`), the concurrency suite of design Decision 17, the reflection test over the DTO graph, and the hidden-card permutation suite pass
- [ ] 5.3 Orchestrator: regenerate both OpenAPI documents and `schema.ts`, and prove the public document is unchanged
- [ ] 5.4 Implementation review of Slice 5 with a targeted security lane; fix and rereview; commit

## 6. Vue Playtester (After 5.3)

- [ ] 6.1 Orchestrator: register `/decks/:id/playtest` with a placeholder lazy view, add the `playtest` budget group of 81,920 bytes, add the Problem kinds to `src/api/problem.ts` and `src/api/index.ts`, and extend `expectStorageAllowlist` in `e2e/support/fixtures.ts` with the one `grimoire:playtest` Session Storage entry (design Decision 13)
- [ ] 6.2 Lane V (`src/features/playtest/**`, `src/api/playtest.ts`, and their Vitest tests): build setup, readiness, the table, the choice controls, the action log, every Problem branch, the Session Storage handle with resume on reload and removal on leave, sign-out, `principal-changed`, ended, and stale, and the route-leave `DELETE`
- [ ] 6.3 Lane V (`tests/Fixtures/playtest/playtest-decks.supplement.sql`, the matrix rows, and the journeys): add the fixture supplement, the accessibility matrix rows, and the journeys of design Decision 18
- [ ] 6.4 After the `migrate-decks-and-import` Slice 5 commit: confirm the workspace "Playtest" link (decks handoff item 5) renders once task 6.1 registers the route, and pass the entry-point journey. A missing or wrong link is routed to `migrate-decks-and-import`; this child does not edit `src/features/decks/**`
- [ ] 6.5 Implementation review of Slice 6 with a targeted accessibility lane; fix and rereview; commit

## 7. Evidence (After Kernel Task 4.5 Commit)

- [ ] 7.1 After kernel task 4.5 commit: pass the policy goldens and the full session parity corpus, including the 24 policy walks, and every traceability entry
- [ ] 7.2 Prove restart loss in process (a new host answers `404` for every earlier identifier and no table gained a row) and against the container (`docker compose restart target-web` mid-journey, after which the stored handle degrades to setup with the announced ended message)
- [ ] 7.3 Run the resource suite of design Decision 17 and record the results; stop for the Repository Owner on any miss
- [ ] 7.4 Run the full release browser suite at 390 and 1440 pixels in three color schemes with axe, including the storage and URL assertions
- [ ] 7.5 Map every added or modified requirement and scenario, every baseline `commander-playtesting` scenario, and the handed-off `mtg-rules-capabilities` scenarios to a passing test or journey
- [ ] 7.6 Implementation and evidence review of Slice 7; fix and rereview; commit

## 8. Documentation And Full Gate

- [ ] 8.1 Update `README.md` and `docs/architecture.md` with the routes, their `/app-api` session pipeline, the in-process store, and restart loss
- [ ] 8.2 Update `docs/development/target-development.md` with the golden export and the ingest and coverage commands, and `docs/operations/target-operations.md` with diagnostics, expiry, caps, and restart loss
- [ ] 8.3 Run `pnpm target:validate` with the topology check and external-mode e2e
- [ ] 8.4 Broad implementation review across all slices; fix and rereview until no material findings remain; commit

## 9. Archive (After `port-mtg-rules-kernel` And `migrate-decks-and-import` Archive)

- [ ] 9.1 Rebase the three MODIFIED deltas drafted against sibling drafts on the synced main specs, rebasing the budget delta onto the union of every synced route group (`decks`, and `analytics` if it archived first), re-read the MODIFIED baseline session requirement, and add a MODIFIED delta for any synced requirement whose closed list omits Playtesting
- [ ] 9.2 Run strict validation, `pnpm run check:openspec`, and an archive rehearsal in a throwaway worktree
- [ ] 9.3 Archive with normal spec sync and commit the archive move with the main-spec changes
