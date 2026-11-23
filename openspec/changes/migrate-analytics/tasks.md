## 1. Plan Approval And Program Alignment

Gate: nothing below section 1 starts until task 1.5 commits the approved plan.

- [x] 1.1 Record the Repository Owner's answer to OD-1 in the design. Done 2026-11-21: drop `users.analytics_access` at cutover, fix-forward (design Decision 15 and Repository Owner Decisions).
- [x] 1.2 Strictly validate the proposal, design, capability deltas, and task graph. Confirm that: Done 2026-11-21: strict validation of this change and `modernize-grimoire-platform` passes, `--deltas-only` parses 14 deltas, and `check:openspec`, `check:docs`, and `git diff --check` pass.
  - the deltas cover the umbrella handoff for `analytics-and-operations`;
  - the other capabilities carry only ADDED requirements plus the MODIFIED bundle-budget and identity requirements;
  - archive mode is normal sync;
  - no Phoenix edit is planned, and nothing reads or writes the preserved database.

  The MODIFIED deltas are drafted against text that ingestion and collection sync later, so strict validation checks only their format now. Task 7.1 runs the first existence check. Inspect the parsed deltas with `--deltas-only`, and run `openspec validate modernize-grimoire-platform --strict`, `pnpm run check:openspec`, `pnpm run check:docs`, and `git diff --check`.
- [x] 1.3 Complete independent plan review in three lanes until no material feedback remains, recording each round in the design's Plan Review Evidence: Done 2026-11-21: three rounds by one independent reviewer covering all three lanes; Round 3 closed with no material feedback (design Plan Review Evidence).
  - data and concurrency: capture, lock, retry, shape, grants, and the identity v2 upgrade;
  - contract, entitlement, and security: routes, Problem types, IDOR, event validation, product access, and redaction;
  - Vue, browser, and accessibility.
- [x] 1.4 Apply the umbrella edits from design Decision 1 in `openspec/changes/modernize-grimoire-platform/`: the Decision 2 row, the dependency graph edge, the enduring-handoff row, the two compatibility rows (with the decided OD-1 text), the task 5.4 note, and the task 6.2 handoff. No other child plan is edited: this child owns the `JobKind.RedactPayload` member, the date-only `ICatalogDisplayFormatting` member, and the worker-mode registration check itself (design Decision 1; tasks 4.1, 4.3, and 4.4). Done 2026-11-21: applied in the umbrella `design.md` (Decision 2 row, DAG edge, `analytics-and-operations` handoff row, the `analytics_access` and grant-command compatibility rows) and `tasks.md` (5.4 note, 6.2 handoff).
- [x] 1.5 Commit the approved plan with the umbrella edits. Done 2026-11-21: committed with the umbrella edits.

## 2. Pure Rules (After Plan Approval)

Gate: task 1.5 committed. No prerequisite child needs to land.

- [x] 2.1 Orchestrator: lay the foundations (design Decisions 4, 17, and 20):
  - create the `Features/Analytics` skeleton: `AnalyticsModule.cs`, the `Internal` namespaces, and the architecture-test registrations;
  - reserve event block 2000–2099 in `TargetDiagnosticEvents*.cs`;
  - freeze the rule input and output records in the lane brief;
  - spike `scripts/target/analytics-parity/reference.exs`, run through `mix run --no-start` with only `Grimoire.Repo` started, so that it prints position keys, movement, concentration, division, and formatting vectors from Phoenix's own functions.

  Done 2026-11-23: `AnalyticsModule.cs` with empty registrations; no `Contracts` namespace, because analytics publishes none (Decision 4), and an architecture test now asserts that none exists and that nothing outside the feature depends on it. The architecture tests register the nine Decision 4 areas, the layout and product-rule checks, the contract-only rule against Accounts, Catalog, Collection, and Operations, and the legacy-connection rule. `TargetDiagnosticEvents.Analytics.cs` reserves 2000–2099 with the seven Decision 17 sub-blocks and a reserved tail, guarded by a registry test. The rule records are frozen in the lane R brief. The `reference.exs` spike needs no database, so it starts not even `Grimoire.Repo`: it compiles in-memory copies of `Grimoire.Analytics`, `AnalyticsLive.Index`, and `AdminLive.Index` with `@compile :export_all`, so Phoenix's private functions run unchanged. It also swaps in an in-memory `Grimoire.Repo` whose `insert/1` applies the changeset. `--vectors <dir>` writes `position-keys.json`, `dashboard-vectors.json` (capture assembly, movement, concentration, division, percent, delta, usage merge), and `event-vectors.json`, byte-identical across runs. The database half stays with task 6.1. The vectors show that division needs more than .NET `decimal`: `0.01 ÷ 7000` is `0.000001428571428571428571428571429` (scale 33).
- [x] 2.2 Lane R, `Features/Analytics/Internal/Rules/**` and `tests/Fixtures/analytics/{position-keys,dashboard-vectors,event-vectors}.json`: implement the position key, capture assembly, history ordering, movement and concentration selection, `ElixirDecimal.Divide` and percent and sign formatting, the event vocabulary and normalization, and the usage merge as `*ProductRule` types. Done when the unit tests match every golden vector exactly.
- [x] 2.3 Orchestrator: review lane R until no material feedback remains, and commit.

  Done 2026-11-23: lane R delivered eleven rule files (`ElixirDecimal` on `BigInteger`, `AnalyticsText` with Elixir's 25 trim code points, and the position key, capture assembly, history, usage merge, movement, concentration, division, display, and product-event rules) and the three vector files from `reference.exs --vectors`. All 92 `*Analytics*` tests and the 49 architecture tests pass; the Release build has no warnings. The independent review found nothing material. It regenerated the vectors byte for byte, fuzzed `ElixirDecimal` against Decimal 2.4.1 on 200,000 pairs with no mismatch, enumerated Elixir's trim set up to U+10FFFF, and traced every Phoenix call site of the event rule. Its minor items are fixed and pinned by tests: `Round` now applies the 28-digit context before rounding to the places, as `normalize/1` does; event identifiers must be exactly 8-4-4-4-12 hex digits, so `+` and `0x` inside a group are refused; concentration returns nothing unless the total is positive; and tests now cover a dropped `saveMode` on `repeat_maintenance_saved`, an omitted `from` or `setCode`, and a priced prior with no estimate. `pnpm target:validate` passed on the combined decks and analytics tree (379 unit and 2,652 integration tests, 3 skipped, and the 31 restart-gate checks). The set-code limit stays counted after uppercasing, which only matters for codes that grow when uppercased. Carried forward to Slices 4 and 6: two groups whose names differ only by surrounding whitespace get the same position key, so the capture fails on Phoenix's unique constraint; the capture service's tests must pin the target's behavior.

## 3. Persistence, Events, And Entitlement Backend

Gate: lanes P and E wait for the `migrate-catalog-ingestion-operations` Slice 5 commit, which provides the console conventions; lane I waits for the ingestion archive, which hands back its identity requirement text and leaves no active owner on lane I's files. Lanes run in worktrees reset to the Slice 2 commit, with the write scopes of design Decision 20.

- [ ] 3.1 Orchestrator: capture `AnalyticsShape.v1.json` from a database built by Phoenix's migrations, run as the non-superuser migration role on a labelled disposable cluster, and check it against design Decision 3. Add the following, each in its shared file, in one commit before the lanes start:
  - `TargetMigrationStepOrder.AnalyticsShape = 850` (playtesting reserves 900);
  - the three `TargetAdoptedTable` registrations, grants, and fact-check entries;
  - the `grant-analytics` runtime mode, its writer guard policy, and `package.json` `target:grant-analytics`;
  - the frozen route request and response records, regenerated into the application OpenAPI document and `schema.ts`.
- [ ] 3.2 Lane P, persistence and events:
  - `AnalyticsDbContext` with its gate-aware interceptor, and `AnalyticsShapeStep` with create, verify, partial-set and mismatch refusal, the `ownership` preflight, and the `analytics` shape row;
  - the product-event service and `POST /app-api/analytics/events` (design Decisions 10 and 13);
  - the usage service and `GET /app-api/admin/analytics/usage`, with per-source 250 ms bounds and the retry counts through `IJobReader` (design Decision 12).

  Done when the shape, gating, event, and usage tests pass against Testcontainers PostgreSQL 16, including a database built by Phoenix's migrations.
- [ ] 3.3 Lane E, entitlement:
  - `IAccountAccessDirectory` and its Accounts implementation (design Decision 4);
  - the product-access lookup and update routes and the `grant-analytics` command (design Decision 11).

  Done when the policy matrix, lookup, update, final-administrator (including two concurrent demotions), self-demotion, and command exit-code tests pass. The session flag lands in the Slice 5 foundations.
- [ ] 3.4 Lane I, identity version 2 (design Decision 15), within the Decision 20 write scope:
  - `LegacyIdentityShape.v2.json`, both manifests loaded, and `CreateSql` without `analytics_access`;
  - the identity shape step accepting a v1 marker and v1 tables on every intent and upgrading them in the step transaction, with the 5-second `lock_timeout` and its `identity-upgrade-lock-timeout` refusal, the divergent-row count, the `ownership` preflight, and the marker version update on a verify run;
  - readiness reading a v1 marker as pending, `promote-admin` refusing it, and inspection reporting the matched version.

  Done when every Decision 18 identity v2 case passes and every existing identity, guard, and adoption suite passes.
- [ ] 3.5 Orchestrator: integrate the lanes, register services in `AnalyticsModule.cs`, rebase and regenerate both OpenAPI documents and `schema.ts`, and prove the public document byte-identical. Run implementation review per lane until no material feedback remains, then commit.

## 4. Capture And Dashboard

Gate: lane C waits for the `migrate-collection` task 3.4 commit, which lands the real `ICollectionReader` and `ICollectionMutationObserver`, and compiles against the contracts frozen at that child's Slice 2 commit (its task 2.5 commit). Lane T and task 4.4 wait for the `migrate-collection` archive, which hands back the `ICatalogDisplayFormatting` contract and the Collection and Catalog registrations.

- [ ] 4.1 Lane C, `Features/Analytics/Internal/{Capture,Jobs}/**` and the `RedactPayload` lines in `Features/Operations/**`:
  - the capture service with the per-owner advisory lock, the read after the lock, the header upsert, and binary `COPY` positions;
  - the observer subscriber with its 30-second bound and the retry enqueue;
  - `bool RedactPayload = false` on the Operations `JobKind` contract, with `[redacted]` in place of `args` and `unique_key` in the `jobs list` output, the console's job views, and Operations job diagnostics (ingestion has archived, design Decision 1);
  - the `analytics.snapshot_capture` kind on queue `analytics` with `RedactPayload` set, and its handler (design Decisions 5 and 6).

  Done when design Decision 18 capture items (1) to (10) and (12) pass.
- [ ] 4.2 Orchestrator: register the subscriber and job kind in `AnalyticsModule.cs`, rebase and regenerate the documents and `schema.ts`, and run the database-backed suites. Run implementation review of lane C until no material feedback remains, then commit.
- [ ] 4.3 Lane T, `Features/Analytics/Internal/Dashboard/**`, `Internal/Http/Dashboard/**`, and the date-only member on `ICatalogDisplayFormatting` with its Catalog implementation:
  - the date-only member, built on the existing `DateDisplayProductRule` (Phoenix `Localization.format_date`), with unit tests on that rule's vectors and no other Catalog behavior change;
  - the dashboard service and `POST /app-api/analytics/dashboard`, with the load capture, history, movement, concentration, valuation freshness, and display formatting (design Decisions 8, 9, and 13).

  Done when the date-only member tests and the dashboard contract, IDOR, and freshness tests pass against a seeded history.
- [ ] 4.4 Orchestrator: run design Decision 18 capture item (11), the worker composition test, and fix any Collection or Catalog registration gated to `web` in its owning module. Register the dashboard in `AnalyticsModule.cs`, rebase and regenerate the documents and `schema.ts`, and run the database-backed suites. Run implementation review of lane T and the registration fix until no material feedback remains, then commit.

## 5. Vue

Gate: the foundations and lanes A and M wait for the `migrate-collection` task 3.4 commit, by which time ingestion has archived (collection task 2.1); lane N waits for the collection archive; task 5.4 also waits for the task 4.4 commit, because the release e2e needs the dashboard route. Before the lanes start, the orchestrator commits the foundations: `hasAnalyticsCapability` in the Accounts session status with its test, `src/shared/session.ts`, the `requiresAnalytics` guard, the header link, the `/analytics` placeholder lazy route with the `analytics` bundle group, the `analytics-unavailable` Problem kind, the `account-not-found` classification, and the `src/api/index.ts` exports.

- [ ] 5.1 Lane A, `src/features/analytics/**` and `src/api/analytics.ts`: the dashboard page, its denial and load-failure redirects with their announced messages, and its tables and copy (design Decision 14). Add Vitest tests, journeys, and accessibility matrix rows in three color schemes for results, empty history, single snapshot, unpriced only, and denial.
- [ ] 5.2 Lane N:
  - `src/shared/deviceClass.ts` and `src/api/productEvents.ts`;
  - the collection-index panel and the emitter calls in `src/features/collection/**`, and the emitter calls in `src/features/catalog/**`, at the design Decision 14 moments, passing the route's normalized `acquisition_context` on the create and edit events.

  Add Vitest tests, a request-spy journey covering every event row, panel matrix rows in both states, and a test that a failing events route changes nothing on the page.
- [ ] 5.3 Lane M: the product-access and usage sections in `src/features/admin/**`, plus `src/api/productAccess.ts` and `src/api/usage.ts`. Add Vitest tests, journeys (tier change followed by access; self-demotion), and matrix rows for results, empty, degraded, and validation.
- [ ] 5.4 Orchestrator: integrate the lanes, run the bundle budgets (a miss in `admin` or `analytics` is a material finding), the release e2e, and the accessibility matrix. Run implementation review per lane until no material feedback remains, then commit.

## 6. Evidence And Documentation

- [ ] 6.1 Run the differential parity harness (`scripts/target/analytics-parity/`, `tests/Fixtures/analytics/parity-fixture.sql`) on two disposable databases. Record zero differences outside design Decision 16.
- [ ] 6.2 Run the performance evidence at 2 CPUs and 2 GiB: capture of 5,000 groups at p95 ≤ 1.5 s, a dashboard load over 30 snapshots of 5,000 positions at p95 ≤ 750 ms, an event post at p95 ≤ 50 ms, and collection's create, quantity update, and delete at 1,000 groups with the subscriber attached at p95 ≤ 600 ms each (design Decision 18), with the Phoenix reference measured at 4,000 groups. A miss stops for the Repository Owner.
- [ ] 6.3 Run the recovery rehearsal:
  - `grant-analytics` for grant, unchanged, and not found;
  - a forced capture failure whose retry drains on the worker;
  - worker downtime that leaves retries `available` until restart;
  - `migrate` refusing an analytics ownership mismatch;
  - the identity upgrade on an existing developer database at `migrate`, and on a Phoenix-migrated database during its first adoption run.
- [ ] 6.4 Update `README.md`, `docs/architecture.md`, `docs/development/target-development.md`, and `docs/operations/target-operations.md`:
  - `docs/architecture.md` gets the analytics and admin routes with their pipelines, policies, and the session and capability boundary;
  - `docs/development/target-development.md` gets the parity flow;
  - `docs/operations/target-operations.md` gets `grant-analytics`, snapshot retry diagnostics, shape refusals, and the identity upgrade with its pending readiness state and its `identity-upgrade-lock-timeout` refusal and remedy;
  - `README.md` gets the current runnable commands.

  Update `stack.mjs verify` for the `analytics` shape row and the anonymous `401` on the dashboard route.
- [ ] 6.5 Run `pnpm target:validate` with external-mode e2e and the full OpenSpec checks. Run broad implementation and evidence review until no material feedback remains, then commit the evidence and documentation.

## 7. Verification And Archive

Gate: `migrate-catalog-ingestion-operations` and `migrate-collection` are both archived with normal sync.

- [ ] 7.1 Rebase on the synced main specs:
  - the MODIFIED `vue-frontend-application` bundle-budget requirement, keeping exactly the synced route groups plus `analytics`, and the storage sentences and storage scenario exactly as synced, so playtesting's `grimoire:playtest` wording stays only if playtesting has archived (design Decision 1);
  - the MODIFIED `identity-and-access` "Target Adopted Identity Persistence" requirement, on ingestion's synced text;
  - a new MODIFIED `modern-dotnet-platform` "Explicit Target Persistence and Identity Inspection Ownership" delta from its then-current text, adding the analytics context, the `grant-analytics` mode, the analytics web-role privileges, and the clean-boot scenario;
  - a MODIFIED delta, with a targeted review, for any other synced closed list (modes, shapes, diagnostic blocks, commands) that omits Analytics.

  Recheck that the synced ingestion console requirement needs no change (design Decision 1), then re-run strict validation and an archive rehearsal in a throwaway worktree.
- [ ] 7.2 Verify every gate of design Decision 19, with the scenario map naming a passing test for every scenario it lists.
- [ ] 7.3 Tick umbrella task 5.4 with a dated evidence note, archive with normal sync, and commit the archive move and the main-spec changes together.
