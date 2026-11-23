## 1. Plan Approval And Program Alignment

- [x] 1.1 Strictly validate the proposal, design, seven capability deltas, and task graph. Confirm:
  - the deltas match the umbrella handoff for `catalog-management`, `analytics-and-operations`, `modern-dotnet-platform`, and `delivery-and-operability`;
  - the umbrella row and task 5.2 add `public-api`, `vue-frontend-application`, and `identity-and-access` (design Decision 1);
  - archive mode is normal sync;
  - no Phoenix edit and no preserved-database access is planned.

  Inspect the parsed deltas with `--deltas-only`.

  Evidence (2026-11-18): `openspec validate migrate-catalog-ingestion-operations --strict` and `openspec validate modernize-grimoire-platform --strict` pass. The parsed deltas number 22 over the seven capabilities: 10 ADDED, 11 MODIFIED, and 1 RENAMED (`Explicit Legacy and Platform Persistence Ownership` to `Explicit Target Persistence and Identity Inspection Ownership`). Archive mode is normal sync. No file under the Phoenix `src/` paths changes, and no step reads or writes the preserved database. `pnpm run check:openspec`, `pnpm run check:docs`, and `git diff --check` pass. The docs check first failed on two links left stale by the `migrate-catalog-read-api` archive, which were corrected in their own commit.
- [x] 1.2 Complete three independent plan reviews: operations and jobs (G7, Quartz layout, atomic intent, recovery, schedules, failure injection); data and ingestion (manifest v3, create/upgrade/verify, grants, import engine, equivalence, pricing and signals); contract and browser (both administrator transports, the job summary, the session flag, the Vue console, accessibility, and the scenario map). Incorporate material findings, rereview to no material feedback, and record each lane in the design's Plan Review Evidence.

  Evidence (2026-11-18): three independent lanes over three rounds. Round 1 raised 8 operations, 11 data, and 7 contract P1/P2 findings, all incorporated. Round 2 found 2, 2, and 1 new P2s from the edits, all incorporated. Round 3 closed every lane with no material findings. The design's Plan Review Evidence lists each lane and the adopted P3s.
- [x] 1.3 Apply the umbrella edits from design Decision 1:
  - the Decision 2 row and task 5.2 capability list;
  - Decision 10 and the G7 row, recording the owner's Quartz.NET 4.7 choice (2026-11-18) with acceptance pending the entry spike and the Slice 3 in-process suite (design Decision 2);
  - the handoffs appended to tasks 5.3, 5.4, 5.5, and 6.2.

  Commit the approved plan with the umbrella edits.

  Evidence (2026-11-18): the umbrella row and task 5.2 name the three added capabilities; Decision 10 and the G7 row record the owner's Quartz.NET 4.7 choice, pending the entry spike and the Slice 3 suite; tasks 5.3, 5.4, 5.5, and 6.2 carry the dated handoffs. Committed with the plan.

## 2. Scheduler Entry Spike (Gate G7)

- [x] 2.1 Orchestrator: pin `Quartz` 4.7.3 centrally (the three companion packages ship empty since 4.0 and are not referenced). Land the Operations persistence (design Decisions 3 and 5):
  - `OperationsDbContext` with the `jobs` table and an EF migration carrying the pinned 4.7.3 PostgreSQL script with prefix `qrtz_`, with Quartz configured as `SchemaProvisioning = Validate`;
  - the Operations migration step: an `ITargetMigrationStep` class in the Operations feature, ordered by a new `OperationsMigrations = 650` constant in `PlatformPersistenceContracts.cs` and run by the migration role;
  - the web-role grants and fact-check entries for `grimoire_operations` (`SELECT`, `INSERT`, `UPDATE`, `DELETE` on `jobs` and the `qrtz_` tables; no `TRUNCATE`, `REFERENCES`, or `TRIGGER`);
  - the reserved diagnostic blocks 1500–1599 (catalog operations) and 1600–1699 (jobs) in `TargetDiagnosticEvents*.cs`.

  Evidence (2026-11-18): `Features/Operations` holds `OperationsDbContext` (the Decision 5 `jobs` table plus a `max_attempts >= 1` check), the `InitialOperations` and `QuartzStore` migrations, and `OperationsMigrationsStep` at 650 with its grants and facts; `TargetDiagnosticEvents.Operations.cs` reserves both blocks. `validate` and CI check pending model changes for Platform, Accounts, and Operations.
- [x] 2.2 Run every design Decision 2 spike check as integration tests under `tests/Grimoire.Server.IntegrationTests/Operations/` on PostgreSQL 16:
  - restore and build under the warning and audit policy;
  - schema ownership and the exact web-role privileges on the `qrtz_` tables;
  - enlistment commit and rollback on the same backend process;
  - lock hold;
  - unstarted web scheduler versus started worker;
  - `RequestsRecovery` after a killed scheduler process, and a graceful stop under `ShutdownJobInterruption = Always` that writes nothing, rethrows the shutdown cancellation, and leads to a recovering fire recording `worker stopped during attempt N`, distinct from the one-hour timeout's ordinary failure;
  - UTC cron with `DoNothing` across missed occurrences.

  Also confirm that the migration role installs `pg_trgm` and `fuzzystrmatch` on the Compose and Testcontainers clusters (design Decision 3).

  Evidence (2026-11-18): every check passed; design Decision 2's spike result records each one, and the Compose extension check ran on a rolled-back transaction as the migration role. `pnpm target:validate` passed: 1749 .NET tests, 709 Vitest tests, 417 Playwright tests, and three clean pending-model checks.
- [x] 2.3 Obtain independent operations review of the spike evidence; fix and rereview material findings.
  - **If every check passes:** record the evidence in the design and record G7 in the umbrella (Decision 10 text and G7 row) as "chosen 2026-11-18; spike passed", still pending until task 3.7.
  - **If a check fails:** stop and return to the Repository Owner with the failure and the app-owned fallback before any Slice 3 work.

  Commit the slice.

  Evidence (2026-11-18): the operations lane closed with no material findings after three rounds (design Implementation Review Evidence). The umbrella Decision 10 text and G7 row record "chosen 2026-11-18; spike passed", pending task 3.7. Committed with the slice.

## 3. Foundations: Catalog Persistence And Operations

- [x] 3.1 Lane P: write manifest v3 and `CatalogShapeStep` (order 700, after the Operations step at 650), covering (design Decision 3):
  - create on any database with none of the six tables, including an adopted identity-only one, stamping origin `created`;
  - upgrade of an adopted Phoenix-shaped database in one transaction;
  - exact verify;
  - the read-only preflight: tolerance of a missing `target_shape_versions` table and `grimoire_operations` schema on a first run, the `ownership` refusal, and every catalog refusal before the identity marker stamp on an Adopt run;
  - partial-set and mismatch refusals by object class;
  - the optional `oban_jobs` foreign keys, including on the create path when `public.oban_jobs` exists, with the migration role required to own `oban_jobs` or hold `REFERENCES` on it;
  - the per-database extension install.

  Add the `target_shape_versions` platform migration and catalog stamping. Prove create, upgrade, verify, and every refusal against a clean database and a database built by Phoenix's own migrations, run by `mix ecto.migrate` as the non-superuser migration role.
- [x] 3.2 Lane P, with the orchestrator applying the shared grant and fact lists: register the six tables as adopted, and grant the web role DML and `TEMPORARY`. Revoke `INSERT`, `UPDATE`, and `DELETE` on `target_shape_versions` from the web role explicitly. Extend the fact check (design Decision 3) with violation tests for each forbidden privilege.
- [x] 3.3 Lane P: switch the catalog reads (design Decision 4):
  - add `CatalogDbContext` and move the read service, probes, readiness, and state probe onto it;
  - derive the four catalog states from the target database;
  - remove the legacy catalog connection, context, manifest v2, `inspect-legacy` mode and script, and the legacy verification table, through a platform migration;
  - point the guard's same-database refusal at the identity inspection connection;
  - replace the v2 DDL fixture with the data-only v3 fixture `tests/Fixtures/catalog/catalog.v3.data.sql`, derived from `legacy-catalog.v2.sql` with deterministic filler for the remaining `NOT NULL` columns and loaded after `migrate` by the migration role;
  - rebuild the e2e catalog-state servers from the target database alone (design Decision 4): `not_ready` with no imports, `available` with the v3 data fixture, `absent` with the `catalog` shape row deleted, and `incompatible` with it set to another version, each by fixture SQL run as the migration role; seed administrator e2e users through `promote-admin` in harness setup; drop the `accounts` servers' reliance on `absent` meaning "no legacy connection"; and remove the remaining legacy references in test files and e2e.

  Every existing catalog read test passes on target tables.
- [x] 3.4 Lane O: build the rest of `Features/Operations` on the Slice 2 persistence (design Decisions 5 and 6):
  - `IJobEnqueuer` at `READ COMMITTED`, with the predicate-matching `ON CONFLICT`, the bounded insert-then-select loop, and enlistment; `IJobHandler<TArgs>`, `IJobReader`, and `IJobRecovery`;
  - the per-queue durable Quartz jobs, per-attempt triggers carrying the expected attempt, the separate cron enqueue job, eight threads, and the shutdown settings (`ShutdownJobInterruption = Always`, `RecoverFiringsCancelledByShutdown`, 25-second host shutdown timeout), with the runner telling shutdown cancellation apart from its own timeout;
  - the attempt-guarded claim that stores `fire_instance_id`, and guarded final writes with transient-error retries for standalone final writes only, the cooperative timeout, the `15 + 2^attempt` backoff with jitter, retry, discard, and cancel-on-bad-arguments recording its error;
  - the single recovery rule, the hosted-timer reconciler (lost triggers, including recovery-trigger counting, and stuck-attempt rescue keyed on the stored fire entry, with an in-memory grace period), administrator retry (creating or replacing `job-{id}-{attempt+1}`) and cancel with row locks and the catalog-kind restriction, schedule registration, and the prune in partition `global`.
- [x] 3.5 Lane O: write the design Decision 14 in-process failure-injection suite, cases 1–21, with the test-only fault-point seam and `FakeTimeProvider`.
- [x] 3.6 Orchestrator: add the `worker` runtime mode, guard policies, and readiness-gated start, with no web hosted services such as `AccountsPruningService`; the web and command modes' unstarted scheduler, resolved after the readiness gate, with a test proving web never starts it; the `target-worker` Compose service (`stop_grace_period: 30s`), the cache volume, and the import mount; `.tmp` in `.dockerignore`; the `stack.mjs` and `scripts/target/fixtures/compose-config.json` updates (`verify` expects `not_ready` and a running worker; no `inspect-legacy`); and the removal of `target:inspect-legacy` from `package.json`. Add `CatalogDbContext` to the pending-model check in both `validate` and CI (Slice 2 already added `OperationsDbContext` and `AccountsDbContext`). Add an architecture test that pins `Quartz` at 4.7.3 and fails on any reference to the empty companion packages.
- [x] 3.7 Integrate lanes P and O, comparing copied files byte for byte. Obtain independent data and operations implementation review; fix and rereview material findings. Run `pnpm target:validate`. When the integrated Decision 14 in-process suite passes, close G7 in the umbrella (G7 row and Decision 10 text); otherwise stop for the Repository Owner before Slice 4. Update Tasks 3.1–3.7 with evidence and commit the slice.

  Evidence (2026-11-20): lanes P and O ran in separate worktrees and were integrated in the main checkout, with the two runtime-mode parser conflicts resolved by hand. Independent data and operations implementation reviews ran to closeout (design Implementation Review Evidence, Slice 3). `pnpm target:validate` passed on the final tree: format and Release build clean; 303 unit and 1,529 integration tests, including Decision 14 cases 1–21 and the case 19 liveness theory; 711 Vitest; 419 Playwright; 136 stack-script tests; the image build; and the stack's clean-volume start, verify, restart gates, and stop. The integrated in-process suite passed, so G7 is closed in the umbrella. The reviewers' one remaining minor (a recovering fire's entry seen before `ActiveFires` registers it) moved to task 4.5.

## 4. Catalog Operations

- [x] 4.1 Orchestrator: freeze `IScryfallSource`, `CatalogWriteLock` (with its fixed 64-bit `Key`), and the audit entity records in the lane briefs, and assign each lane its diagnostic event sub-block.

  Evidence (2026-11-20): the early database-independent Lane I work is integrated on the Slice 3 tree. Frozen in code, with tests:
  - `IScryfallSource`, unchanged from the early lane;
  - `CatalogWriteLock` (`Key` `0x47726D4361745772`), a transaction-scoped advisory lock: the first statement of an import, seed, or bootstrap finalize transaction, with bootstrap waiting at most 15 minutes and exiting `1`; pricing holds it through a `CatalogWriteLockLease` transaction and re-checks it before each chunk;
  - the audit values, statuses, signal decisions, and a 2,000-character import and pricing error-summary bound (the existing job-error bound); signals keep Phoenix's 280 and 500 grapheme bounds;
  - no new audit table or manifest change, since manifest v3 already carries all three audit tables and their `target_job_id` links;
  - the catalog job kinds, schedules, partitions, and argument records;
  - an additive `IJobEnqueuer.EnqueueAsync` overload with a `JobBeforeSchedule` continuation, so a signal evaluation writes its row with the new job's id before the schedule, which stays the transaction's last statement.

  Lane I owns `Ingestion/`, `Scryfall/`, `Seed/`, and events 1550–1579. Lane R owns `Pricing/`, `Signals/`, `Summaries/`, and events 1580–1599. Lane R's stale scan may fail only `started` import rows linked to jobs it discarded. The orchestrator keeps the module, `Persistence/`, `Jobs/`, Operations, runtime modes, the event registry, and the architecture tests. Build and format are clean; the ingestion (128 passed, 2 opt-in Phoenix comparisons skipped), catalog-operations (14), event-registry (4), architecture and symbology (27), Operations (73), OpenAPI (19), and worker-process tests pass.
- [x] 4.2 Lane I: build the Scryfall client and the import engine (design Decision 7):
  - preparation and skip rules, including a local card file paired with the committed set seed;
  - in-memory set loading after the `started` audit, with a parse failure marking it `failed`;
  - single-pass streaming with binary COPY into staging, the compact per-print record (no per-Oracle streaming candidate), last-occurrence deduplication counted once, and a streaming failure marking the audit `failed`;
  - finalize in one transaction under the write lock, re-evaluating the no-op and skip rules first: a skip converts the `started` row to `skipped` with zero counts, and a seed no-op deletes its own `started` row;
  - variation roots (smallest print id in UUID order as cycle roots) and featured prints in Phoenix's family-base order from the injected clock, with Phoenix's payload-free special-print rule and ordinal UTF-8 sort keys;
  - stale deletion;
  - the audit lifecycle, a bounded error summary, and job completion inside the import transaction.

  Write fixture tests for every `catalog-management` ingestion scenario and for the design Decision 10 fixes.

  Evidence (2026-11-21): the engine lives in `Features/Catalog/Internal/Ingestion` and `Scryfall/`, with events 1550–1565.
  - **Source preparation:** `CatalogSourcePreparer` applies the skip rules. A local card file pairs with the committed set seed, is confined under `Catalog:ImportDirectory`, and is confined again when it opens. The sets file is read once, and those bytes are both hashed and loaded.
  - **Import:** `CatalogImportService` runs each step of the task:
    - it loads sets after the `started` audit, so a parse failure marks that audit `failed`;
    - it streams the cards once, through binary COPY into staging (`CatalogImportStaging`), using the compact per-print record;
    - it finalizes in one transaction under `CatalogWriteLock` (`CatalogFinalizePlanner`).
  - **Variation and featured prints:** both follow the Phoenix order from the injected clock, and `PhoenixPayloadJson` reproduces the Phoenix payload text, including Erlang `[short]` floats with scientific notation at 2^53 and above.
  - **Tests:**
    - fixture tests for every ingestion scenario and the Decision 10 import rows (`CatalogImportPostgreSqlTests`, `CatalogImportEdgeComparisonPostgreSqlTests`, `CatalogSourcePreparerTests`, `PhoenixPayloadJsonTests`);
    - the opt-in comparison against Phoenix's own import functions, `GRIMOIRE_PHOENIX_IMPORT_ROWS`, which passed 3/3 over 114,166 prints, 37,474 oracles and 1,041 sets. Its rows come from `scripts/target/catalog-parity/import-rows.exs`, which also regenerates `phoenix-edge-rows.tsv` byte for byte.
- [x] 4.3 Lane I: build `catalog-bootstrap` and the seed job path, with the no-op rules and `--force`, and path confinement under `Catalog:ImportDirectory`. Build `catalog-seed-refresh` with an injected clock and byte-deterministic output, independent artifact promotion, and `--update-symbology-copy`, proven against stubbed Scryfall responses and fixed headers into a scratch directory. Compare it with Phoenix's `SeedBuilder`, run through `mix run` with app-env overrides for `seed_file_path`, `sets_seed_path`, `seed_manifest_path`, and the Symbology `seed_path` pointing at a scratch directory and `SCRYFALL_API_BASE_URL` at the same stub: decoded rows and their order must match, and no Phoenix file changes. Repoint the symbology equality test at the read bundle.

  Evidence (2026-11-21):
  - **`catalog-bootstrap` mode:** `CatalogBootstrapCommand` runs as the `catalog-bootstrap` runtime mode (MarkedWriter guard, web role, route `catalog_bootstrap`). It applies the no-op rules and `--force`, and waits at most 15 minutes for the write lock before exiting `1`.
    - Its route is exposed through `Features/Catalog/Contracts/CatalogBootstrap.cs` and the new `IFeatureHostCommand` seam, so `Program.cs` sees only Catalog contracts. The architecture test now scans compiler-generated method bodies too.
    - `pnpm target:catalog-bootstrap [--force] [--no-build]` runs it against the target stack.
    - `Dockerfile.target` copies the seed bundle to `/app/catalog-seed/mtg`.
  - **Seed job path:** `CatalogRefreshJobHandler` runs the seed job with the same rules.
  - **`catalog-seed-refresh` mode:** this mode runs `CatalogSeedRefreshHost` before the web builder, with no database. It registers only `AddCatalogSeedRefresh()`, so it builds under Development validation. It writes byte-deterministic output from an injected clock, with independent artifact promotion and `--update-symbology-copy`.
    - `CatalogSeedRefreshCommandTests` prove this against stubbed Scryfall responses and fixed headers, into a scratch directory.
  - **Comparison with Phoenix's `SeedBuilder`:** the opt-in test (`GRIMOIRE_SEED_COMPARISON_MIX=1`, with `MIX_ENV=dev` and a scratch `MIX_BUILD_PATH`) passed 2/2: the 114,166-card committed seed plus 18 edge fixtures, with decoded rows and their order equal and no Phoenix file changed. `scripts/target/catalog-parity/README.md` documents both comparisons.
  - **Symbology:** the equality test reads the bundle the target serves (since 7a06fd0).
- [x] 4.4 Lane R: build pricing refresh and refresh signals (design Decision 9):
  - pricing: the readiness and skip audits, chunked updates with Phoenix's change predicate (decimal prices, finish flags, and `jsonb` equality on the five merged payload keys), counts, and the write lock;
  - signals: the baseline comparisons, bounded text, an atomic `queue` decision through the enqueuer, `reuse` on conflict, and `failed` on bad output.

  Then build the freshness calculations and the console read model with independent degraded sections and the 250 ms signal budget, and port every baseline operations scenario as a test.

  Evidence (2026-11-21): pricing, signals and summaries live in `Features/Catalog/Internal/Pricing`, `Signals` and `Summaries`, with events 1580–1586.
  - **Pricing:** `CatalogPricingRefresher` holds `CatalogWriteLockLease` and re-checks it before each chunk. It counts a print id once across the whole run, using the ids returned by `RETURNING`. It finishes or fails only a `started` audit; a run that a stale scan has already failed reports that failed row and logs no completion.
  - **Signals:** `CatalogSignalRunner` writes its evaluation through the `JobBeforeSchedule` continuation, so a `queue` decision commits with the new job, and a conflict records `reuse`.
  - **Summaries:**
    - `CatalogFreshness` computes the freshness values;
    - `CatalogConsoleReadModel` builds the console with independent degraded sections (event 1584);
    - `CatalogStaleRefreshScan` fails `started` audits linked to jobs it discarded, including those an earlier partial scan left behind. It matches them through the published `JobRecoveryErrors.Stale`, and its own failure is best-effort (event 1586).
  - **Design Decision 10:** five pricing rows were added to the table. Tests cover the duplicate id, `jsonb` `1.0 = 1`, the null remote timestamp, and the Phoenix null/null match.
  - **Tests:** every baseline operations scenario is ported, in `CatalogPricingRefreshPostgreSqlTests`, `CatalogPricingPayloadTests`, `CatalogSignalPostgreSqlTests`, `CatalogSignalTextTests`, `CatalogConsolePostgreSqlTests` and `CatalogFreshnessTests`.
- [x] 4.5 Orchestrator, carried from the Slice 3 operations review: in the reconciler's lost-trigger pending set only, count a recovery trigger whose fired entry exists on a checked-in instance as pending without requiring `ActiveFires`, closing the gap between Quartz writing a recovering fire's entry and the runner registering it, as ordinary attempt triggers are already excluded whenever a fired entry exists. Add a test that holds a recovering fire at that gap and asserts no second trigger is created. Rerun Decision 14 case 21 against the Slice 4 enqueue and signal commands.

  Evidence (2026-11-21):
  - **Pending set:** the reconciler's lost-trigger pending set now uses `CheckedInFiresAsync`, which needs no `ActiveFires`. `RecoveringFireBeforeItRegistersKeepsTheReconcilerFromAddingASecond` holds a recovering fire at the new `BeforeFireRegistered` fault point and asserts that no second trigger appears.
  - **Case 21 rerun:** case 21 now runs against the Slice 4 commands.
    - The original flow uses the four-argument continuation overload.
    - Three real `catalog.signal` tests use a guard on every `CatalogDbContext` and the new `AfterEnqueueSchedule` fault point:
      - **queue:** held at `BeforeEnqueueSchedule`, `TRIGGER_ACCESS` stays free and an unrelated serial trigger fired 13–16 ms after it was due. On release, the evaluation, the signal job's completion and the refresh job share one `xmin`, with exactly one `job-{id}-1` trigger and no catalog command after the schedule.
      - **reuse:** no schedule.
      - **throw:** no evaluation, no job and no trigger, and the signal job ends `retryable`.
    - A mutation that adds a command after the enqueue is reported by the guard.
  - **Schedule isolation:** the tests pause the recurring-schedule trigger group before the worker starts, so a daily Catalog schedule at midnight UTC cannot reach their fault handlers.
  - **Case 19 fix:** its fireable-trigger count is scoped to the job. With the start pinned to 23:57 UTC, the old count failed both cases and the scoped one passed.
- [x] 4.6 Integrate lanes I and R. Obtain independent ingestion and operations implementation review; fix and rereview material findings. Run `pnpm target:validate`. Update Tasks 4.1–4.6 with evidence and commit the slice.

  Evidence (2026-11-21):
  - **Integration:** lanes I and R ran in separate worktrees and were integrated in the main checkout. Name collisions were resolved by renaming `NormalizedCatalogPrint` and `CatalogImportAuditReads`, and the events moved into the central registry.
  - **Reviews:** independent ingestion and operations implementation reviews ran to closeout (design Implementation Review Evidence, Slice 4).
  - **Gate:** `pnpm target:validate` passed on the final tree: format and Release build clean; 314 unit and 1,861 integration tests (3 opt-in Phoenix comparisons skipped); 711 Vitest; 419 Playwright; 143 stack-script tests; the image build; and the stack's clean-volume start, verify, restart gates, and stop.

## 5. Administrator Surfaces And Commands

- [x] 5.1 Lane T: build both administrator transports in `Features/Catalog/Internal/Admin` and the session-status flag (design Decision 11):
  - `POST /api/v1/admin/catalog/mtg/import`, with loose binding, the `422`, `400`, and `415` body outcomes, and the `CatalogImportRequest` schema;
  - `/app-api/admin/**` in camelCase, with the validation Problem shape and the `catalog-not-ready`, `job-ineligible`, and `job-not-found` Problem types, and retry, cancel, and job detail limited to catalog and pricing jobs;
  - `isAdministrator`, always present, on the session status.

  Then add the `catalog-sync` and `jobs` commands (design Decision 12), including `jobs run-schedule <name>` through `IScheduler.TriggerJob`, and the administrator-action events inside Lane T's reserved sub-block with redaction tests for the 1500–1599 and 1600–1699 events (design Decision 13). Write contract tests for every field, pinned label value, status, Problem type, and error key, including the three baseline `public-api` "Administrator Catalog Import Contract" scenarios, "Reject a non-administrator catalog importer", "Demote an administrator after token issuance", and the two `identity-and-access` administrator scenarios.

  Evidence (2026-11-21): both transports, the session flag, `catalog-sync`, and `jobs` including `run-schedule` through `IScheduler.TriggerJob` (exit `1` when no worker runs the fire, which is withdrawn, or when its enqueue queues nothing), with events 1520–1525 carrying the request trace id. `Catalog.Admin` integration namespace 52 passed, including every named scenario, a browser `413`, a mid-session demotion, a CLI cancel of a running job, and the two `run-schedule` failure paths; the 1500–1699 redaction registry tests pass.
- [x] 5.2 Orchestrator: regenerate both OpenAPI documents and `schema.ts`, including `CatalogImportRequest` and the complete `CatalogRefreshJobSummary`.

  Evidence (2026-11-21): `grimoire-public.json` and `grimoire-target.json` regenerated with `CatalogImportRequest`, the complete 41-field `CatalogRefreshJobSummary` and its camelCase `AdminCatalogJobSummary`, the `Admin*` console schemas, and `isAdministrator`; `schema.ts` regenerated, the interim `features/admin/contract.ts` deleted, and the adapter typed from `components['schemas']`; `contract:check` passes.
- [x] 5.3 Lane V: build the `admin` feature with `/admin` and `/admin/jobs/:id`, the `requiresAdministrator` guard and denial redirect, session-status invalidation on any admin `403`, Problem-type branching, retry and cancel confirmation, the header link, and the 60 KiB `admin` budget group and boundary rules. Add accessibility matrix rows for loading, results, degraded section, not-found, cancel and retry confirmation, `400` validation field errors, `409` `job-ineligible`, and the denial redirect; the admin and denial journeys, which assert the queued state because e2e runs no worker; and the catalog-state copy change.

  Evidence (2026-11-21): the `admin` feature with both routes, the guard, denial redirect, `403` session invalidation, Problem-type branching, confirmations, header link, and matrix rows; 767 Vitest tests pass; the `admin` group is 16,435 of 61,440 bytes gzip; boundary checks pass.
- [x] 5.4 Integrate lanes T and V. Obtain independent contract and browser implementation review; fix and rereview material findings. Run `pnpm target:validate` and the external-mode e2e. Update Tasks 5.1–5.4 with evidence and commit the slice.

  Evidence (2026-11-21): contract review closed after two rounds (two P2s fixed) and browser review after one (no material findings), recorded in the design's Slice 5 review table with the Slice 4 post-commit audit fixes. `pnpm target:validate` exits `0`: 355 unit, 1,930 integration (3 skipped), 767 frontend, and 485 release e2e tests. External-mode e2e against `pnpm target:start --no-build` (web and worker healthy): 74 passed.

## 6. Evidence And Documentation

- [x] 6.1 Import equivalence (design Decision 7): import the committed seed with Phoenix (`mix catalog.bootstrap mtg` on a disposable parity database) and with the target (`catalog-bootstrap` on a disposable target), on the same UTC day. Compare per-row digests over the canonical text form, sorted by primary key, and the audit fields. The pass condition is zero differences. Build the Phoenix parity database with `mix ecto.migrate` run as the non-superuser migration role.
  - Evidence (2026-11-21, `.tmp/catalog-parity/run/import-equivalence.json`, pass): the Phoenix parity database `grimoire-catalog-parity-db` was migrated with `mix ecto.migrate` as its non-superuser migration role (the scratch run scripts record it; the JSON does not), and both sides imported the committed seed on the same UTC day. Every table matched with zero differences: 1,041 sets, 37,474 Oracle cards, and 114,166 prints. The set digests were equal, and the audit rows matched, including the set digest `9f03da46…`. The Phoenix seed import took 68 s and the target's 19 s.
- [x] 6.2 Differential reads and performance (design Decisions 13 and 14):
  - Rerun `run-target.mjs` and `compare-results.mjs` with the target reading its own imported catalog. The pass condition is zero unsanctioned differences.
  - Recompute the Phoenix baseline (`reference.exs --explain`) on the parity database under the same limits and apply the archived budget formula per workload; every repetition's p95 must meet its budget.
  - Run `EXPLAIN` on every workload and admit indexes only under the Decision 13 rules: a lower median of per-repetition p95s over three repetitions with versus without the index, and an import duration, as the median of three seed bootstraps with and without the index on the same host, no more than 10% longer. Then rerun `perf.mjs`.
  - A remaining budget miss stops for the Repository Owner's decision.

  Update `scripts/target/catalog-parity/README.md` for the target-imported flow.
  - Evidence (2026-11-21, `.tmp/catalog-parity/run/`):
    - `compare-results` (`comparison.json`, pass) ran 304 comparisons: 276 identical, 28 differing only in sanctioned ways (7 sanction types, such as Fix 4 page parsing), and 0 unsanctioned.
    - `perf.json` passes. At concurrency 1, every repetition's p95 meets its budget: browse page 1 at 2.53–2.59 s against 2.896 s, filter-browse at 3.16–3.21 s against 3.913 s, and detail, prints, and print at about 2–16 ms against 300 ms.
    - `target-explain.json` shows sequential scans and sorts on the browse, filter, and search workloads; detail, prints, and print are clean. Every budget passes without an index, so no candidate was trialled and none was admitted; Decision 13 sets only the conditions an admitted index must meet.
    - `scripts/target/catalog-parity/README.md` covers the target-imported flow.
- [x] 6.3 Real-process failure injection and full live import (design Decision 14):
  - SIGKILL the worker mid-import and between enqueue commit and first fire.
  - With the worker limited to 2 CPUs and 2 GiB, run a live `catalog-sync` import, followed by a signal evaluation.
  - Record duration, peak memory, and audit outcomes. A miss stops for the Repository Owner's decision.
  - Evidence (2026-11-21, `.tmp/operations-evidence/`):
    - `s6-fault` F1 passes: a SIGKILL between enqueue commit and first fire leaves the job queued, and it runs on restart.
    - `s6-fault` F2 and F3 failed only in the harness, on the `json_agg` parse error fixed under 6.5. `s6-fault-2` F2 and F3 pass. After a SIGKILL mid-import, recovery runs through event 1607 (`recovering_fire`) and the job finishes about 53 s after the kill. The F3 lock released in 1,744 ms.
    - The first live run (`s6-live`) failed: all 5 attempts reported "Scryfall URLs must use HTTPS." because Scryfall no longer sends `download_uri`. That is not a budget miss; it was fixed forward as 6.3a.
    - The rerun (`s6-live-2`) passes L1 and S1. The worker was limited to 2 CPUs and 2 GiB with no swap. It downloaded `default-cards-20261121100620.jsonl.gz` (81,290,055 bytes) in 1.0 s, streamed 120,211 elements into 120,119 prints (92 skipped) in 9.8 s, and finalized in 11.4 s. Attempt to completion took 23.4 s, and queue to completion 34.2 s. memory.peak was 305 MiB, with no OOM events. The audit completed: 1,069 sets, 39,356 Oracle cards, 120,119 prints.
    - S1's `run-schedule daily-signal` decided `skip`, queued no snapshot, and left the cron's next fire time unchanged.
- [x] 6.3a Read Scryfall's JSON Lines bulk format (design Decision 10, "Scryfall bulk format"), found by the 6.3 live import. Pair `download_uri` with `size`, or else `jsonl_download_uri` with `compressed_size`, in one reader that imports, pricing, signals, and seed regeneration share. Stream `.jsonl` and `.jsonl.gz` card files as JSON Lines, and refuse a top-level value that is not an object. Cover it with tests, then rerun the 6.3 live import and signal.
  - Evidence: a plan review (no blocker; its medium finding, an empty or cut-short JSON Lines file, became the "has no cards" refusal and the gzip trailer check) and an implementation review (no material findings; its low items were fixed in the spec, design, and tests).
    - Tests: Ingestion 221 of 224 (3 skipped, the same 3 as before), Signals 36 of 36, Pricing 35 of 35, plus the 3 trailer-cut cases.
    - Live: the `s6-live-2` rerun under 6.3.
    - 6.1, 6.2, and the fault runs predate 6.3a. Its only effect on them is the gzip trailer check, which now wraps every `.gz` card read. The read paths don't use it, and after the change R1's seed bootstrap and R2–R4's `.json.gz` imports pass under that check.
- [x] 6.4 Run the developer recovery rehearsal (design Decision 14), using each documented command.
  - Evidence (2026-11-21, `.tmp/operations-evidence/s6-recovery`): R1–R5 all pass, 75 checks in total:
    - R1, reset and re-bootstrap;
    - R2, a discarded broken import, the file fixed, then `jobs retry`;
    - R3, `jobs cancel` on a job queued while the stack was stopped;
    - R4, a backlog that drains on `target:start`;
    - R5, `jobs list` filters and the documented exit-2 cases.
- [x] 6.5 Orchestrator: update the documentation, removing its remaining legacy-connection references:
  - `README.md`;
  - `docs/architecture.md` (catalog ownership, Operations, worker, jobs, administrator routes and their pipelines);
  - `docs/development/target-development.md` (bootstrap, seed refresh, and the parity flow, replacing "Connecting A Legacy Catalog");
  - `docs/operations/target-operations.md` (catalog states, worker, commands, diagnostics, recovery).
  - Evidence:
    - Updated `README.md`, `docs/architecture.md` (Target Catalog Ingestion, Target Operations And Jobs, Target Administrator Routes), `docs/development/target-development.md` (including the JSON Lines card files), `docs/operations/target-operations.md` (Worker, Catalog Sync, Job Commands, Job And Import Recovery), and `scripts/target/operations-evidence/README.md`.
    - Links into this change are repointed to the main specs at archive (7.1).
    - The operations-evidence harness now reads row sets with `jsonb_agg`: `json_agg` put newlines between rows, which broke the one-line `parsePsqlJson`. Its 56 tests pass.
- [x] 6.6 Run the full gate:
  - `pnpm target:validate` and the external-mode e2e;
  - strict validation of every change and main spec, `pnpm run check:openspec`, `pnpm run check:docs`, and `git diff --check`;
  - the secret and local-path scans.

  Obtain broad implementation and evidence review; fix and rereview material findings. Record integrated evidence and any accepted limitations in the design's Implementation Evidence. Update Tasks 6.1–6.6 and commit the slice.
  - Evidence (2026-11-21):
    - `pnpm target:validate` exits `0`: format, the Release build, 355 unit and 1,952 integration tests (3 skipped), the EF pending-model checks, 767 frontend tests, 485 release e2e, the target-script tests, the image build, and the clean-volume stack gates.
    - The external-mode e2e against `pnpm target:start --no-build` (catalog `not_ready`): 74 passed.
    - Strict validation passes for all 7 active changes and all 13 main specs. `check:openspec`, `check:docs`, and `git diff --check` pass, and the secret and local-path scans of the diff are clean.
    - The reviews are recorded in the design's "Slice 6 Evidence And Documentation Review", with one accepted limitation.

## 7. Archive

- [x] 7.1 Verify every added and modified requirement and scenario of the seven capabilities, plus:
  - the thirteen handed-over `catalog-management` ingestion scenarios (the archived read change counted twelve; "Reproducible Local Catalog Seed" has six, not five);
  - the baseline operations scenarios;
  - the administrator import operation;
  - the three baseline `public-api` "Administrator Catalog Import Contract" scenarios, and "Reject a non-administrator catalog importer" and "Demote an administrator after token issuance" from "Bearer Actor and Scope Enforcement";
  - the two `identity-and-access` administrator scenarios.

  The handoffs to `migrate-analytics` include the product-access and usage parts of "Internal administrator opens the operator console" and the product-event and analytics-snapshot sources of "Diagnostic source fails".

  Use a proved-or-handed-off list whose only handoffs are those in design Decision 1, and record the scenario map in the design. Rehearse `openspec archive` in a throwaway worktree, archive with normal sync, tick umbrella task 5.2, and commit the archive move with the main-spec mutation.
  - Evidence (2026-11-23): the design's "Task 7.1 Verification Evidence" records the four scenario-map summaries (224 scenarios; every partial and gap closed or accepted there) and the Decision 1 handoffs to `migrate-analytics`, the defects fixed, `pnpm target:validate` exiting `0`, R1 and F1 on the stack, and two review rounds ending with no material feedback. The archive rehearsal passed in a throwaway worktree; the change is archived with normal sync, umbrella task 5.2 is ticked, and the docs links into the change point to the main specs and the archived design.
